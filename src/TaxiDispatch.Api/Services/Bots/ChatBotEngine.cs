using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TaxiDispatch.Api.Controllers;
using TaxiDispatch.Api.Data;
using TaxiDispatch.Api.Entities;
using TaxiDispatch.Api.Infrastructure;
using TaxiDispatch.Api.Services.Geo;

namespace TaxiDispatch.Api.Services.Bots;

/// <summary>
/// The ordering conversation, the same on every platform (user's choices): phone number → pickup (shared location,
/// one of the last pickups, or a typed address with up to 3 matches) → destination or Skip (info price) → Order taxi /
/// Change / Cancel. Only immediate rides: there is no pre-booking in the chat. While a ride is open, any message gets its
/// status and a Cancel button; after the ride the stars buttons save a rating and the next text its comment.
/// </summary>
public class ChatBotEngine(TaxiDbContext db, IEnumerable<IChatChannel> channels, RideEditor editor, PhoneNormalizer phones,
    NominatimClient nominatim, RideCancel cancel, RideRatings ratings, DispatchNotifier notify, RideTracking tracking,
    ILogger<ChatBotEngine> log)
{
    /// <summary>An order being put together is dropped after this long without an answer.</summary>
    public static readonly TimeSpan DraftLifetime = TimeSpan.FromMinutes(30);

    private const int MaxChoices = 3;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Handles one customer message and sends the answers.</summary>
    public async Task HandleAsync(ChatBotConfig bot, ChatIncoming m, CancellationToken ct = default)
    {
        var s = await SessionAsync(m, ct);
        var draft = Draft(s);
        List<ChatReply> replies;
        try { replies = await StepAsync(s, draft, m, ct); }
        catch (DbUpdateException e)
        {
            log.LogError(e, "Chat bot: saving failed for {Channel} chat {ChatId}", m.Channel, m.ChatId);
            replies = [Say(s, "Sorry, the order didn't go through. Please call us.")];
        }
        // the last buttons are remembered: some keyboards send only the label back
        draft.Buttons = [.. replies.LastOrDefault()?.Buttons ?? []];
        s.Draft = JsonSerializer.Serialize(draft, Json);
        s.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        foreach (var reply in replies) await SendAsync(bot, s.ChatId, reply, ct);
    }

    /// <summary>The first message when a Viber user opens the chat (sent back in the webhook answer).</summary>
    public async Task<ChatReply> WelcomeAsync(ChatIncoming m, CancellationToken ct = default)
    {
        var s = await SessionAsync(m, ct);
        var reply = s.Phone is null ? await GreetingAsync(s, ct) : await AskPickupAsync(s, Draft(s), first: false, ct);
        s.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        return reply;
    }

    /// <summary>Sends a message; a platform error is logged, never thrown (the customer's message was handled).</summary>
    public async Task SendAsync(ChatBotConfig bot, string chatId, ChatReply reply, CancellationToken ct = default)
    {
        try { await channels.First(c => c.Channel == bot.Channel).SendAsync(bot, chatId, reply, ct); }
        catch (Exception e) when (e is ChatPlatformException or HttpRequestException or TaskCanceledException or JsonException)
        {
            log.LogWarning(e, "Chat bot: sending to {Channel} chat {ChatId} failed", bot.Channel, chatId);
        }
    }

    // ---- the conversation ----

    private async Task<List<ChatReply>> StepAsync(ChatSession s, ChatDraft draft, ChatIncoming m, CancellationToken ct)
    {
        var data = m.Data;
        var text = m.Text?.Trim();
        if (data is null && !string.IsNullOrEmpty(text))
        {
            // a tapped keyboard button may send only its label (Telegram reply keyboard) or its payload (Viber)
            var hit = draft.Buttons.FirstOrDefault(b => b.Data == text || string.Equals(b.Text, text, StringComparison.OrdinalIgnoreCase));
            if (hit is not null) (data, text) = (hit.Data, null);
        }
        var start = text is "/start" || (text is not null && text.StartsWith("/start ", StringComparison.Ordinal));
        if (start) text = null;

        // stars after a ride
        if (data is not null && data.StartsWith("rate:") && int.TryParse(data[5..], out var stars) && s.RideId is { } ratedRide)
        {
            if (await ratings.SaveChatAsync(ratedRide, s.Id, stars, null, ct) is null) return [];
            s.State = ChatState.RateComment;
            return [Say(s, "Thank you! Add a comment if you like, or just close the chat.")];
        }

        // the phone number
        if (m.Phone is not null)
        {
            var phone = m.Phone.Length == 0 ? null : phones.Normalize(International(m.Phone));
            if (phone is null || phone == PhoneNormalizer.Anonymous)
            {
                if (s.Phone is not null && m.Channel == ChatChannel.Whatsapp) { /* keep the known one */ }
                else return [Say(s, m.Phone.Length == 0 ? "Please share your own phone number with the button below."
                        : "That phone number isn't valid. Please share it with the button below.", ask: ChatAsk.Phone)];
            }
            else if (s.Phone != phone) await LinkPhoneAsync(s, phone, ct);
        }
        if (s.Phone is null)
        {
            var first = s.State != ChatState.NeedPhone || s.Draft is null;
            s.State = ChatState.NeedPhone;
            return [first ? await GreetingAsync(s, ct) : Say(s, "Please share your own phone number with the button below.", ask: ChatAsk.Phone)];
        }
        if (await BlockedAsync(s.Phone, ct))
            return [Say(s, "We can't take orders from this number in the chat. Please call us."), .. await CallUsAsync(s, ct)];

        // an open ride: its status, or cancel it
        if (s.RideId is { } rideId && await db.Rides.FirstOrDefaultAsync(r => r.Id == rideId, ct) is { } ride
            && Ride.OpenStatuses.Contains(ride.Status))
        {
            if (data == "cancelride")
            {
                if (!await cancel.CancelAsync(ride, null, "Cancelled by the customer in " + ChannelName(s.Channel)))
                    return [Say(s, "The ride can't be cancelled any more. Please call us."), .. await CallUsAsync(s, ct)];
                s.LastStatusSent = ToDb(RideStatus.Cancelled);
                s.State = ChatState.NeedPickup;
                Reset(draft);
                return [Say(s, "Your ride is cancelled. Write any time to order a taxi again.")];
            }
            return [await RideStatusAsync(s, ride, ct)];
        }

        // the comment after the stars
        if (s.State == ChatState.RateComment && text is { Length: > 0 } && m.Location is null && s.RideId is { } commented)
        {
            await ratings.SaveChatAsync(commented, s.Id, null, text, ct);
            s.State = ChatState.NeedPickup;
            Reset(draft);
            return [Say(s, "Thank you for your comment.")];
        }

        // an order left half-way too long ago starts over
        if (s.State is ChatState.PickPickup or ChatState.NeedDestination or ChatState.PickDestination or ChatState.Confirm
            && DateTime.UtcNow - draft.StartedAt > DraftLifetime)
        {
            Reset(draft);
            s.State = ChatState.NeedPickup;
        }

        switch (s.State)
        {
            case ChatState.PickPickup:
            case ChatState.NeedDestination:
            case ChatState.PickDestination:
                if (start) break;
                var pickup = s.State == ChatState.PickPickup;
                if (data == "skip" && !pickup)
                {
                    draft.NoDestination = true;
                    return [await ConfirmAsync(s, draft, ct)];
                }
                return await PlaceAsync(s, draft, pickup, data, text, m.Location, ct);

            case ChatState.Confirm:
                if (start) break;
                switch (data)
                {
                    case "order": return [await OrderAsync(s, draft, ct)];
                    case "change":
                        Reset(draft);
                        return [await AskPickupAsync(s, draft, first: false, ct)];
                    case "cancel":
                        Reset(draft);
                        s.State = ChatState.NeedPickup;
                        draft.Asked = null;
                        return [Say(s, "The order is cancelled. Write any time to order a taxi again.")];
                }
                return [await ConfirmAsync(s, draft, ct)];

            case ChatState.NeedPickup when draft.Asked == "pickup" && !start && (text is not null || m.Location is not null || data is not null):
                return await PlaceAsync(s, draft, pickup: true, data, text, m.Location, ct);
        }

        // anything else (hello, a finished ride, a new start): the pickup question
        var firstAfterPhone = s.State == ChatState.NeedPhone;
        Reset(draft);
        // a location sent right away is the pickup
        if (m.Location is not null)
        {
            s.State = ChatState.NeedPickup;
            return await PlaceAsync(s, draft, pickup: true, null, null, m.Location, ct);
        }
        return [await AskPickupAsync(s, draft, firstAfterPhone, ct)];
    }

    /// <summary>A pickup or destination from a tapped choice, a shared location or a typed address.</summary>
    private async Task<List<ChatReply>> PlaceAsync(ChatSession s, ChatDraft draft, bool pickup, string? data, string? text,
        GeoPoint? location, CancellationToken ct)
    {
        ChatPlace? place = null;
        if (data is not null && data.StartsWith("pick:") && int.TryParse(data[5..], out var i) && i >= 0 && i < draft.Choices.Count)
            place = draft.Choices[i];
        else if (data == "retype")
        {
            draft.Choices = [];
            s.State = pickup ? ChatState.NeedPickup : ChatState.NeedDestination;
            return [pickup ? await AskPickupAsync(s, draft, first: false, ct, withRecent: false) : AskDestination(s, draft)];
        }
        else if (location is not null)
        {
            var found = await nominatim.ReverseAsync(location, ct);
            place = new ChatPlace(found is not null ? Short(found.DisplayName) : string.Create(CultureInfo.InvariantCulture, $"{location.Lat:F5}, {location.Lng:F5}"),
                location.Lat, location.Lng);
        }
        else if (text is not null)
        {
            if (text.Length < 3) return [Say(s, "Please type at least 3 letters of the address.", ask: AskFor(pickup))];
            var found = await GeoController.SearchPlacesAsync(db, nominatim, text, MaxChoices, ct);
            if (found.Count == 0)
                return [Say(s, "I couldn't find that address. Please type it with the street, number and town, or send your location.",
                    ask: AskFor(pickup))];
            var places = found.Take(MaxChoices).Select(p => new ChatPlace(Short(p.DisplayName), p.Lat, p.Lng)).ToList();
            if (places.Count == 1) place = places[0];
            else
            {
                draft.Choices = places;
                s.State = pickup ? ChatState.PickPickup : ChatState.PickDestination;
                return [Say(s, "I found more than one place. Which is it?",
                    [.. places.Select((p, n) => new ChatButton(p.Address, "pick:" + n)),
                        new ChatButton(BotTexts.T(s.Language, "None of these: type again"), "retype")])];
            }
        }
        if (place is null)
            return [pickup ? await AskPickupAsync(s, draft, first: false, ct) : AskDestination(s, draft)];

        draft.Choices = [];
        if (pickup)
        {
            draft.Pickup = place;
            draft.StartedAt = DateTime.UtcNow;
            s.State = ChatState.NeedDestination;
            return [AskDestination(s, draft)];
        }
        draft.Destination = place;
        draft.NoDestination = false;
        return [await ConfirmAsync(s, draft, ct)];
    }

    private static ChatAsk AskFor(bool pickup) => pickup ? ChatAsk.Location : ChatAsk.None;

    private async Task<ChatReply> GreetingAsync(ChatSession s, CancellationToken ct)
    {
        var name = await db.InvoiceSetup.AsNoTracking().Select(i => i.IssuerName).FirstOrDefaultAsync(ct);
        s.State = ChatState.NeedPhone;
        return new ChatReply(BotTexts.T(s.Language, "Hello! I'm the {0} bot. To order a taxi, first share your phone number so the driver can call you.",
            string.IsNullOrWhiteSpace(name) ? BotTexts.T(s.Language, "taxi") : name.Trim()), Ask: ChatAsk.Phone, Language: s.Language);
    }

    /// <summary>"Where should we pick you up?" with "Send my location" and the last 3 pickups of this phone.</summary>
    private async Task<ChatReply> AskPickupAsync(ChatSession s, ChatDraft draft, bool first, CancellationToken ct, bool withRecent = true)
    {
        s.State = ChatState.NeedPickup;
        draft.Asked = "pickup";
        draft.Choices = withRecent ? await RecentPickupsAsync(s, ct) : [];
        return Say(s, first ? "Thank you. Where should we pick you up? Send your location or type the address."
                : "Where should we pick you up? Send your location or type the address.",
            [.. draft.Choices.Select((p, n) => new ChatButton(p.Address, "pick:" + n))], ChatAsk.Location);
    }

    private ChatReply AskDestination(ChatSession s, ChatDraft draft)
    {
        draft.Asked = "destination";
        return new ChatReply(BotTexts.T(s.Language, "Pickup: {0}. Where are you going? Send a location, type the address, or skip.",
            draft.Pickup!.Address), [new ChatButton(BotTexts.T(s.Language, "Skip"), "skip")], Language: s.Language);
    }

    /// <summary>The summary with the info price, and Order taxi / Change / Cancel.</summary>
    private async Task<ChatReply> ConfirmAsync(ChatSession s, ChatDraft draft, CancellationToken ct)
    {
        s.State = ChatState.Confirm;
        draft.Asked = "confirm";
        var lang = s.Language;
        var lines = new List<string>
        {
            BotTexts.T(lang, "Your order"),
            "A: " + draft.Pickup!.Address,
            draft.Destination is { } d ? "B: " + d.Address : BotTexts.T(lang, "Destination: not given"),
        };
        if (draft.Destination is { } dest)
        {
            var (companyId, clientId) = await OwnerAsync(s, ct);
            var (estimate, _) = await editor.EstimateAsync(new EstimateRequest((decimal)draft.Pickup.Lat, (decimal)draft.Pickup.Lng,
                (decimal)dest.Lat, (decimal)dest.Lng, null, companyId, clientId), ct);
            if (estimate is { DistanceKm: { } km, DurationMin: { } min })
                lines.Add(BotTexts.T(lang, "{0} km · {1} min", km.ToString("0.#", BotTexts.Culture(lang)), min));
            if (estimate is { PriceMin: { } lo, PriceMax: { } hi })
                lines.Add(BotTexts.T(lang, "Price about {0} (info price)",
                    lo == hi ? BotTexts.Money(lo, lang) : BotTexts.Money(lo, lang) + " – " + BotTexts.Money(hi, lang)));
        }
        lines.Add("");
        lines.Add(BotTexts.T(lang, "The taxi comes as soon as possible. Ordering for later isn't possible here."));
        return new ChatReply(string.Join("\n", lines),
        [
            new ChatButton(BotTexts.T(lang, "Order taxi"), "order"),
            new ChatButton(BotTexts.T(lang, "Change"), "change"),
            new ChatButton(BotTexts.T(lang, "Cancel"), "cancel"),
        ], Language: lang);
    }

    /// <summary>Creates the ride (Ordered, no pickup time = as soon as possible) like the order form would.</summary>
    private async Task<ChatReply> OrderAsync(ChatSession s, ChatDraft draft, CancellationToken ct)
    {
        var adminId = await db.Users.Where(u => u.Role.Name == Roles.Administrator && u.DisabledAt == null)
            .OrderBy(u => u.Id).Select(u => (int?)u.Id).FirstOrDefaultAsync(ct);
        if (adminId is not { } userId || draft.Pickup is not { } p)
        {
            log.LogError("Chat bot: no active administrator to record the ride under");
            return Say(s, "Sorry, the order didn't go through. Please call us.");
        }
        var number = s.PhoneNumberId is { } numberId ? await db.PhoneNumbers.AsNoTracking().FirstOrDefaultAsync(x => x.Id == numberId, ct) : null;
        var r = new Ride
        {
            CreatedById = userId, CreatedAt = DateTime.UtcNow,
            PhoneNumberId = number?.Id, ClientId = number?.ClientId, CompanyId = number?.CompanyId,
        };
        var d = draft.Destination;
        var req = new RideRequest(null, SourceOf(s.Channel), null, null, Cut(s.DisplayName, 200), s.Phone, 1, Cut(p.Address, 300)!,
            (decimal)p.Lat, (decimal)p.Lng, Cut(d?.Address, 300), (decimal?)d?.Lat, (decimal?)d?.Lng, null, null, null, null,
            "Ordered via " + ChannelName(s.Channel), MailLanguage: s.Language);
        if (await editor.ApplyAsync(r, req, isNew: true, userId) is { } error)
        {
            log.LogWarning("Chat bot: ride not created for {Channel} chat {ChatId}: {Error}", s.Channel, s.ChatId, error);
            return Say(s, "Sorry, the order didn't go through. Please call us.");
        }
        db.Rides.Add(r);
        await db.SaveChangesAsync(ct);
        await notify.RideChanged(r.Id);

        s.RideId = r.Id;
        s.LastStatusSent = ToDb(RideStatus.Ordered);
        s.ArrivedSentAt = null;
        s.State = ChatState.Ride;
        Reset(draft);
        return new ChatReply(BotTexts.T(s.Language, "Taxi ordered (no. {0}). Looking for the nearest car…", r.Id),
            [new ChatButton(BotTexts.T(s.Language, "Cancel ride"), "cancelride")], Language: s.Language);
    }

    /// <summary>The open ride's status for a customer who writes in the meantime.</summary>
    private async Task<ChatReply> RideStatusAsync(ChatSession s, Ride r, CancellationToken ct)
    {
        var lang = s.Language;
        string text;
        if (r.Status == RideStatus.Assigned && r.VehicleId is { } vehicleId)
        {
            var plate = await db.Vehicles.Where(v => v.Id == vehicleId).Select(v => v.Registration).FirstOrDefaultAsync(ct);
            text = BotTexts.T(lang, "Your ride no. {0}: car {1} is on the way.", r.Id, Plate(plate));
        }
        else if (r.Status == RideStatus.PickedUp) text = BotTexts.T(lang, "Your ride no. {0} is under way.", r.Id);
        else text = BotTexts.T(lang, "Your ride no. {0} is ordered. We're looking for the nearest car.", r.Id);
        if (r.Status is RideStatus.Assigned or RideStatus.PickedUp && tracking.Link(r.Id, lang) is { } link)
            text += "\n\n" + BotTexts.T(lang, "See where your car is: {0}", link);
        return RideCancel.CanCancel(r.Status)
            ? new ChatReply(text, [new ChatButton(BotTexts.T(lang, "Cancel ride"), "cancelride")], Language: lang)
            : new ChatReply(text, Language: lang);
    }

    // ---- helpers ----

    private async Task<ChatSession> SessionAsync(ChatIncoming m, CancellationToken ct)
    {
        var s = await db.ChatSessions.FirstOrDefaultAsync(x => x.Channel == m.Channel && x.ChatId == m.ChatId, ct);
        var now = DateTime.UtcNow;
        if (s is null)
        {
            s = new ChatSession
            {
                Channel = m.Channel, ChatId = m.ChatId, CreatedAt = now, UpdatedAt = now, State = ChatState.NeedPhone,
                Language = LanguageOf(m.Language) ?? await SettingsController.RideEmailLanguageAsync(db, ct),
            };
            db.ChatSessions.Add(s);
        }
        if (!string.IsNullOrWhiteSpace(m.Name)) s.DisplayName = Cut(m.Name.Trim(), 200);
        return s;
    }

    /// <summary>The platform's language code → en / sl / de / sr (Croatian, Bosnian, Montenegrin read Serbian Latin); null = unknown.</summary>
    public static string? LanguageOf(string? code)
    {
        if (string.IsNullOrWhiteSpace(code) || code.Length < 2) return null;
        var two = code[..2].ToLowerInvariant();
        return two switch
        {
            "hr" or "bs" or "sh" or "me" or "cn" => "sr",
            _ => Languages.IsSupported(two) ? two : null,
        };
    }

    private async Task LinkPhoneAsync(ChatSession s, string phone, CancellationToken ct)
    {
        s.Phone = phone;
        var number = await db.PhoneNumbers.FirstOrDefaultAsync(p => p.Phone == phone, ct);
        if (number is null)
        {
            // like a first call: added automatically (created_by NULL)
            number = new PhoneNumber { Phone = phone, CreatedAt = DateTime.UtcNow };
            db.PhoneNumbers.Add(number);
        }
        s.PhoneNumber = number;
    }

    /// <summary>Blocked like on the phone: the number's client is blocked, or a blocked app user has this phone.</summary>
    private async Task<bool> BlockedAsync(string phone, CancellationToken ct) =>
        await db.PhoneNumbers.AnyAsync(p => p.Phone == phone && p.Client != null && p.Client.IsBlocked, ct)
        || await db.MobileUsers.AnyAsync(u => u.Phone == phone && u.Blocked, ct);

    private async Task<(int? CompanyId, int? ClientId)> OwnerAsync(ChatSession s, CancellationToken ct) =>
        s.PhoneNumberId is { } id
            ? await db.PhoneNumbers.Where(p => p.Id == id).Select(p => new ValueTuple<int?, int?>(p.CompanyId, p.ClientId)).FirstOrDefaultAsync(ct)
            : default;

    /// <summary>The last 3 different pickup addresses of this phone (live rides, newest first).</summary>
    private async Task<List<ChatPlace>> RecentPickupsAsync(ChatSession s, CancellationToken ct)
    {
        var rides = await db.Rides.AsNoTracking()
            .Where(r => (r.PassengerPhone == s.Phone || (s.PhoneNumberId != null && r.PhoneNumberId == s.PhoneNumberId))
                && r.PickupLat != null && r.PickupLng != null && r.Status != RideStatus.Deleted)
            .OrderByDescending(r => r.CreatedAt).Take(30)
            .Select(r => new { r.PickupAddress, r.PickupLat, r.PickupLng })
            .ToListAsync(ct);
        return [.. rides.DistinctBy(r => r.PickupAddress.ToUpperInvariant()).Take(MaxChoices)
            .Select(r => new ChatPlace(r.PickupAddress, (double)r.PickupLat!.Value, (double)r.PickupLng!.Value))];
    }

    private async Task<List<ChatReply>> CallUsAsync(ChatSession s, CancellationToken ct) =>
        await db.InvoiceSetup.AsNoTracking().Select(i => i.Phone).FirstOrDefaultAsync(ct) is { Length: > 0 } phone
            ? [Say(s, BotTexts.T(s.Language, "Please call us: {0}", phone))]
            : [];

    private static ChatReply Say(ChatSession s, string key, IReadOnlyList<ChatButton>? buttons = null, ChatAsk ask = ChatAsk.None) =>
        new(BotTexts.T(s.Language, key), buttons, ask, s.Language);

    private static ChatDraft Draft(ChatSession s)
    {
        if (string.IsNullOrEmpty(s.Draft)) return new ChatDraft();
        try { return JsonSerializer.Deserialize<ChatDraft>(s.Draft, Json) ?? new ChatDraft(); }
        catch (JsonException) { return new ChatDraft(); }
    }

    private static void Reset(ChatDraft d)
    {
        d.Pickup = d.Destination = null;
        d.NoDestination = false;
        d.Choices = [];
        d.StartedAt = DateTime.UtcNow;
    }

    /// <summary>
    /// Nominatim's long names → "street number, town": "3, Trg republike, Center, Ljubljana, Upravna enota Ljubljana, 1000,
    /// Slovenija" → "Trg republike 3, Ljubljana". POI titles (no commas) stay as they are.
    /// </summary>
    public static string Short(string name)
    {
        var parts = name.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToList();
        if (parts.Count <= 2) return name;
        var street = parts[0];
        var rest = parts.Skip(1).ToList();
        if (char.IsDigit(parts[0][0]) && parts.Count > 1)
        {
            street = parts[1] + " " + parts[0];
            rest = [.. parts.Skip(2)];
        }
        // administrative parts, the post code and the country end the useful part; the town is the last one before them
        var useful = rest.TakeWhile(p => !char.IsDigit(p[0]) && !p.StartsWith("Upravna enota", StringComparison.OrdinalIgnoreCase)
            && !p.StartsWith("Občina", StringComparison.OrdinalIgnoreCase) && !p.StartsWith("Mestna občina", StringComparison.OrdinalIgnoreCase)
            && p != "Slovenija" && p != "Slovenia").ToList();
        return useful.Count == 0 ? street : street + ", " + useful[^1];
    }

    /// <summary>Telegram and Viber send shared numbers without the "+" ("38641123456"): an international number then.</summary>
    public static string International(string phone)
    {
        var p = phone.Trim();
        return p.Length >= 10 && p.All(char.IsDigit) && p[0] != '0' ? "+" + p : p;
    }

    private static string? Cut(string? s, int max) => s is null ? null : s.Length <= max ? s : s[..max];

    public static string Plate(string? registration) => registration ?? "";

    public static RideSource SourceOf(ChatChannel c) => c switch
    {
        ChatChannel.Telegram => RideSource.Telegram,
        ChatChannel.Whatsapp => RideSource.Whatsapp,
        ChatChannel.Viber => RideSource.Viber,
        _ => RideSource.Signal,
    };

    public static string ChannelName(ChatChannel c) => c switch
    {
        ChatChannel.Whatsapp => "WhatsApp",
        _ => c.ToString(),
    };

    public static string ToDb(RideStatus s) => SnakeCaseEnumConverter<RideStatus>.ToDb(s);
}

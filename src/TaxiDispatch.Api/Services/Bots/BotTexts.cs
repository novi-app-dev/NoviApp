using System.Globalization;

namespace TaxiDispatch.Api.Services.Bots;

/// <summary>
/// The chat bot's texts in en (the key) / sl / de / sr. Kept apart from Infrastructure/Messages because these
/// templates carry addresses and prices: looked up by key, then filled in.
/// </summary>
public static class BotTexts
{
    private record Entry(string Sl, string De, string Sr);

    private static readonly Dictionary<string, Entry> Texts = new()
    {
        ["Hello! I'm the {0} bot. To order a taxi, first share your phone number so the driver can call you."] = new(
            "Pozdravljeni! Sem bot {0}. Za naročilo taksija najprej delite svojo telefonsko številko, da vas voznik lahko pokliče.",
            "Hallo! Ich bin der {0}-Bot. Um ein Taxi zu bestellen, teilen Sie zuerst Ihre Telefonnummer, damit der Fahrer Sie anrufen kann.",
            "Zdravo! Ja sam {0} bot. Da biste naručili taksi, prvo podelite svoj broj telefona da bi vas vozač mogao pozvati."),
        ["taxi"] = new("taksi", "Taxi", "taksi"),
        ["See where your car is: {0}"] = new("Kje je vaš avto: {0}", "Hier sehen Sie, wo Ihr Auto ist: {0}", "Gde je vaš automobil: {0}"),
        ["Share phone number"] = new("Deli telefonsko številko", "Telefonnummer teilen", "Podeli broj telefona"),
        ["Please share your own phone number with the button below."] = new(
            "Delite svojo telefonsko številko z gumbom spodaj.", "Bitte teilen Sie Ihre eigene Telefonnummer mit der Schaltfläche unten.",
            "Podelite svoj broj telefona dugmetom ispod."),
        ["Thank you. Where should we pick you up? Send your location or type the address."] = new(
            "Hvala. Kje vas poberemo? Pošljite svojo lokacijo ali vpišite naslov.",
            "Danke. Wo sollen wir Sie abholen? Senden Sie Ihren Standort oder geben Sie die Adresse ein.",
            "Hvala. Gde da vas pokupimo? Pošaljite svoju lokaciju ili upišite adresu."),
        ["Where should we pick you up? Send your location or type the address."] = new(
            "Kje vas poberemo? Pošljite svojo lokacijo ali vpišite naslov.",
            "Wo sollen wir Sie abholen? Senden Sie Ihren Standort oder geben Sie die Adresse ein.",
            "Gde da vas pokupimo? Pošaljite svoju lokaciju ili upišite adresu."),
        ["Send my location"] = new("Pošlji mojo lokacijo", "Meinen Standort senden", "Pošalji moju lokaciju"),
        ["Send location"] = new("Pošlji lokacijo", "Standort senden", "Pošalji lokaciju"),
        ["Or choose one of your last pickups:"] = new("Ali izberite enega od zadnjih naslovov:",
            "Oder wählen Sie eine Ihrer letzten Abholadressen:", "Ili izaberite jednu od poslednjih adresa:"),
        ["I found more than one place. Which is it?"] = new("Našel sem več krajev. Kateri je pravi?",
            "Ich habe mehrere Orte gefunden. Welcher ist es?", "Našao sam više mesta. Koje je pravo?"),
        ["None of these: type again"] = new("Nič od tega: vpišem znova", "Keiner davon: neu eingeben", "Ništa od toga: upisujem ponovo"),
        ["I couldn't find that address. Please type it with the street, number and town, or send your location."] = new(
            "Tega naslova nisem našel. Vpišite ulico, hišno številko in kraj ali pošljite lokacijo.",
            "Ich konnte diese Adresse nicht finden. Bitte geben Sie Straße, Hausnummer und Ort ein oder senden Sie Ihren Standort.",
            "Nisam pronašao tu adresu. Upišite ulicu, broj i mesto ili pošaljite lokaciju."),
        ["Please type at least 3 letters of the address."] = new("Vpišite vsaj 3 črke naslova.",
            "Bitte geben Sie mindestens 3 Buchstaben der Adresse ein.", "Upišite bar 3 slova adrese."),
        ["Pickup: {0}. Where are you going? Send a location, type the address, or skip."] = new(
            "Prevzem: {0}. Kam greste? Pošljite lokacijo, vpišite naslov ali preskočite.",
            "Abholung: {0}. Wohin möchten Sie? Senden Sie einen Standort, geben Sie die Adresse ein oder überspringen Sie.",
            "Polazak: {0}. Gde idete? Pošaljite lokaciju, upišite adresu ili preskočite."),
        ["Skip"] = new("Preskoči", "Überspringen", "Preskoči"),
        ["Your order"] = new("Vaše naročilo", "Ihre Bestellung", "Vaša porudžbina"),
        ["Destination: not given"] = new("Cilj: ni podan", "Ziel: nicht angegeben", "Odredište: nije navedeno"),
        ["{0} km · {1} min"] = new("{0} km · {1} min", "{0} km · {1} Min.", "{0} km · {1} min"),
        ["Price about {0} (info price)"] = new("Cena približno {0} (informativna cena)", "Preis etwa {0} (unverbindlich)",
            "Cena oko {0} (informativna cena)"),
        ["The taxi comes as soon as possible. Ordering for later isn't possible here."] = new(
            "Taksi pride čim prej. Naročila za kasneje tukaj niso mogoča.",
            "Das Taxi kommt so schnell wie möglich. Bestellungen für später sind hier nicht möglich.",
            "Taksi dolazi što pre. Porudžbine za kasnije ovde nisu moguće."),
        ["Order taxi"] = new("Naroči taksi", "Taxi bestellen", "Naruči taksi"),
        ["Change"] = new("Spremeni", "Ändern", "Promeni"),
        ["Cancel"] = new("Prekliči", "Abbrechen", "Otkaži"),
        ["Cancel ride"] = new("Prekliči vožnjo", "Fahrt stornieren", "Otkaži vožnju"),
        ["Taxi ordered (no. {0}). Looking for the nearest car…"] = new(
            "Taksi je naročen (št. {0}). Iščemo najbližje vozilo…", "Taxi bestellt (Nr. {0}). Wir suchen das nächste Auto…",
            "Taksi je naručen (br. {0}). Tražimo najbliže vozilo…"),
        ["The order is cancelled. Write any time to order a taxi again."] = new(
            "Naročilo je preklicano. Pišite kadarkoli za novo naročilo.",
            "Die Bestellung ist storniert. Schreiben Sie jederzeit, um wieder ein Taxi zu bestellen.",
            "Porudžbina je otkazana. Pišite bilo kada za novu porudžbinu."),
        ["Your ride is cancelled. Write any time to order a taxi again."] = new(
            "Vaša vožnja je preklicana. Pišite kadarkoli za novo naročilo.",
            "Ihre Fahrt ist storniert. Schreiben Sie jederzeit, um wieder ein Taxi zu bestellen.",
            "Vaša vožnja je otkazana. Pišite bilo kada za novu porudžbinu."),
        ["The ride can't be cancelled any more. Please call us."] = new(
            "Vožnje ni več mogoče preklicati. Pokličite nas.", "Die Fahrt kann nicht mehr storniert werden. Bitte rufen Sie uns an.",
            "Vožnja se više ne može otkazati. Pozovite nas."),
        ["Your ride no. {0} is ordered. We're looking for the nearest car."] = new(
            "Vaša vožnja št. {0} je naročena. Iščemo najbližje vozilo.", "Ihre Fahrt Nr. {0} ist bestellt. Wir suchen das nächste Auto.",
            "Vaša vožnja br. {0} je naručena. Tražimo najbliže vozilo."),
        ["Your ride no. {0}: car {1} is on the way."] = new("Vaša vožnja št. {0}: vozilo {1} je na poti.",
            "Ihre Fahrt Nr. {0}: Auto {1} ist unterwegs.", "Vaša vožnja br. {0}: vozilo {1} je na putu."),
        ["Your ride no. {0} is under way."] = new("Vaša vožnja št. {0} poteka.", "Ihre Fahrt Nr. {0} läuft.", "Vaša vožnja br. {0} je u toku."),
        ["A car is on the way: {0}."] = new("Vozilo je na poti: {0}.", "Ein Auto ist unterwegs: {0}.", "Vozilo je na putu: {0}."),
        ["driver {0}"] = new("voznik {0}", "Fahrer {0}", "vozač {0}"),
        ["Arriving in about {0} min."] = new("Prispe v približno {0} min.", "Ankunft in etwa {0} Min.", "Stiže za oko {0} min."),
        ["Your taxi {0} is here."] = new("Vaš taksi {0} je prispel.", "Ihr Taxi {0} ist da.", "Vaš taksi {0} je stigao."),
        ["Have a nice ride!"] = new("Prijetno vožnjo!", "Gute Fahrt!", "Prijatnu vožnju!"),
        ["The car had to be changed. We're looking for another one."] = new(
            "Vozilo je bilo treba zamenjati. Iščemo drugo.", "Das Auto musste gewechselt werden. Wir suchen ein anderes.",
            "Vozilo je moralo da se promeni. Tražimo drugo."),
        ["Thank you for riding with us. Price: {0}. How was the ride?"] = new(
            "Hvala za vožnjo z nami. Cena: {0}. Kako je bilo?", "Danke, dass Sie mit uns gefahren sind. Preis: {0}. Wie war die Fahrt?",
            "Hvala što ste se vozili sa nama. Cena: {0}. Kakva je bila vožnja?"),
        ["Thank you for riding with us. How was the ride?"] = new("Hvala za vožnjo z nami. Kako je bilo?",
            "Danke, dass Sie mit uns gefahren sind. Wie war die Fahrt?", "Hvala što ste se vozili sa nama. Kakva je bila vožnja?"),
        ["The driver waited but couldn't find you, so the order is closed. Write any time to order again."] = new(
            "Voznik je čakal, a vas ni našel, zato je naročilo zaključeno. Pišite kadarkoli za novo naročilo.",
            "Der Fahrer hat gewartet, Sie aber nicht gefunden; die Bestellung ist geschlossen. Schreiben Sie jederzeit für eine neue.",
            "Vozač je čekao, ali vas nije našao, pa je porudžbina zatvorena. Pišite bilo kada za novu."),
        ["Thank you! Add a comment if you like, or just close the chat."] = new(
            "Hvala! Če želite, dodajte komentar ali preprosto zaprite klepet.",
            "Danke! Schreiben Sie gern einen Kommentar oder schließen Sie einfach den Chat.",
            "Hvala! Ako želite, dodajte komentar ili jednostavno zatvorite ćaskanje."),
        ["Thank you for your comment."] = new("Hvala za komentar.", "Danke für Ihren Kommentar.", "Hvala na komentaru."),
        ["We can't take orders from this number in the chat. Please call us."] = new(
            "S te številke v klepetu ne moremo sprejeti naročila. Pokličite nas.",
            "Von dieser Nummer können wir im Chat keine Bestellung annehmen. Bitte rufen Sie uns an.",
            "Sa ovog broja ne možemo primiti porudžbinu u ćaskanju. Pozovite nas."),
        ["Please call us: {0}"] = new("Pokličite nas: {0}", "Bitte rufen Sie uns an: {0}", "Pozovite nas: {0}"),
        ["That phone number isn't valid. Please share it with the button below."] = new(
            "Ta telefonska številka ni veljavna. Delite jo z gumbom spodaj.",
            "Diese Telefonnummer ist ungültig. Bitte teilen Sie sie mit der Schaltfläche unten.",
            "Taj broj telefona nije ispravan. Podelite ga dugmetom ispod."),
        ["Sorry, the order didn't go through. Please call us."] = new(
            "Žal naročilo ni uspelo. Pokličite nas.", "Leider hat die Bestellung nicht geklappt. Bitte rufen Sie uns an.",
            "Nažalost porudžbina nije uspela. Pozovite nas."),
        ["Choose"] = new("Izberi", "Auswählen", "Izaberi"),
        ["Ordered via {0}"] = new("Naročeno prek {0}", "Bestellt über {0}", "Naručeno preko {0}"),
    };

    /// <summary>The text in en / sl / de / sr with the values filled in; unknown keys come back as they are.</summary>
    public static string T(string lang, string key, params object?[] args)
    {
        var text = lang == "en" || !Texts.TryGetValue(key, out var e) ? key : lang switch
        {
            "sl" => e.Sl,
            "de" => e.De,
            "sr" => e.Sr,
            _ => key,
        };
        return args.Length == 0 ? text : string.Format(CultureInfo.InvariantCulture, text, args);
    }

    /// <summary>Every key, for the tests (each must have all three translations).</summary>
    public static IEnumerable<string> Keys => Texts.Keys;

    /// <summary>A price in euros: "40,20 €" (sl / de / sr) or "€40.20" (en); never the culture's own currency (RSD).</summary>
    public static string Money(decimal amount, string lang) =>
        lang == "en" ? "€" + amount.ToString("N2", Culture(lang)) : amount.ToString("N2", Culture(lang)) + " €";

    public static CultureInfo Culture(string lang) => CultureInfo.GetCultureInfo(lang switch
    {
        "sl" => "sl-SI",
        "de" => "de-AT",
        "sr" => "sr-Latn-RS",
        _ => "en-IE",
    });
}

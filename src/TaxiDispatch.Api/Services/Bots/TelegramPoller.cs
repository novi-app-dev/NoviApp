using TaxiDispatch.Api.Entities;

namespace TaxiDispatch.Api.Services.Bots;

/// <summary>
/// Reads Telegram messages with getUpdates (long polling) when there is no public HTTPS address for a webhook
/// (App:PublicUrl empty or http, e.g. on a developer's computer). Off with Bots:TelegramPolling = false (tests).
/// Checks the settings every 15 s while the bot is off or not set up.
/// </summary>
public class TelegramPoller(IServiceScopeFactory scopes, IConfiguration config, TelegramChannel telegram, ILogger<TelegramPoller> log)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        if (!config.GetValue("Bots:TelegramPolling", true)) return;
        long offset = 0;
        string? pollingToken = null;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                ChatBotConfig? bot;
                bool polls;
                using (var scope = scopes.CreateScope())
                {
                    var store = scope.ServiceProvider.GetRequiredService<ChatBotStore>();
                    bot = await store.GetAsync(ChatChannel.Telegram, ct);
                    polls = store.TelegramPolls;
                }
                if (bot is not { Ready: true } || !polls)
                {
                    pollingToken = null;
                    await Task.Delay(TimeSpan.FromSeconds(15), ct);
                    continue;
                }
                if (pollingToken != bot.Token)
                {
                    // a webhook left from before blocks getUpdates
                    await telegram.ConnectAsync(bot, null, ct);
                    pollingToken = bot.Token;
                    offset = 0;
                    log.LogInformation("Telegram bot: reading messages by polling (no public HTTPS address)");
                }
                var updates = await telegram.GetUpdatesAsync(bot, offset, 25, ct);
                foreach (var update in updates)
                {
                    offset = Math.Max(offset, update.GetProperty("update_id").GetInt64() + 1);
                    var (message, callbackId) = TelegramChannel.Parse(update);
                    log.LogInformation("Telegram update {Id}: {Kind}", update.GetProperty("update_id").GetInt64(),
                        callbackId is not null ? "button" : message is null ? "ignored" : "message");
                    if (callbackId is not null) await telegram.AnswerCallbackAsync(bot, callbackId, ct);
                    if (message is null) continue;
                    using var scope = scopes.CreateScope();
                    await scope.ServiceProvider.GetRequiredService<ChatBotEngine>().HandleAsync(bot, message, ct);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (Exception e)
            {
                log.LogWarning(e, "Telegram polling failed; trying again in 15 s");
                pollingToken = null;
                try { await Task.Delay(TimeSpan.FromSeconds(15), ct); }
                catch (OperationCanceledException) { return; }
            }
        }
    }
}

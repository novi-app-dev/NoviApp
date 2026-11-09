using Microsoft.EntityFrameworkCore;
using TaxiDispatch.Api.Data;

namespace TaxiDispatch.Api.Services;

/// <summary>
/// Keeps only the last month of calls. Runs at startup and then every 24 hours.
/// Counters on phone_numbers are not affected.
/// </summary>
public class CallRetentionService(IServiceScopeFactory scopes, ILogger<CallRetentionService> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(24));
        do
        {
            try
            {
                using var scope = scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<TaxiDbContext>();
                var cutoff = DateTime.UtcNow.AddMonths(-1);
                var deleted = await db.Calls.Where(c => c.CallAt < cutoff).ExecuteDeleteAsync(ct);
                log.LogInformation("Deleted {Count} calls older than {Cutoff:u}", deleted, cutoff);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogError(ex, "Call cleanup failed");
            }
        } while (await timer.WaitForNextTickAsync(ct));
    }
}

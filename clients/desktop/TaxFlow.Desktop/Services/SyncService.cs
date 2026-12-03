using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TaxFlow.Desktop.Core;
using TaxFlow.Desktop.Core.Sync;

namespace TaxFlow.Desktop.Services
{
    /// <summary>
    /// Sends queued blocks every minute (and right away on request). Offline: everything stays
    /// queued, encrypted. Revoked by the firm: the device unpairs itself and drops unsent activity.
    /// </summary>
    public sealed class SyncService(
        IOptions<CaptureOptions> options,
        AgentState state,
        SyncEngine engine,
        ILogger<SyncService> logger) : BackgroundService
    {
        private readonly SemaphoreSlim _now = new(0, 1);

        /// <summary>Send without waiting for the next round (after pairing, from the menu).</summary>
        public void SyncNow()
        {
            if (_now.CurrentCount == 0) _now.Release();
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await _now.WaitAsync(options.Value.SyncInterval, stoppingToken);
                }
                catch (OperationCanceledException) { break; }

                var device = state.Device;
                if (device is null) continue;
                try
                {
                    var result = await engine.SyncOnceAsync(device, stoppingToken);
                    if (result.Outcome == SyncOutcome.Revoked)
                    {
                        logger.LogWarning("Device revoked: {Message}", result.Message);
                        state.Unpaired("This computer was disconnected from TaxFlow by your firm. Unsent activity was removed. Pair it again to continue.");
                        continue;
                    }
                    if (result.Dropped > 0) logger.LogWarning("{Count} blocks refused: {Message}", result.Dropped, result.Message);
                    state.Synced(result);
                }
                catch (OperationCanceledException) { break; }
                catch (Exception e)
                {
                    logger.LogWarning(e, "Sync failed; will retry.");
                    state.Synced(new SyncResult(SyncOutcome.Offline, 0, 0, e.Message));
                }
            }

            // Last attempt on shutdown, briefly.
            if (state.Device is { } last)
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                try { await engine.SyncOnceAsync(last, timeout.Token); } catch { /* stays queued for next start */ }
            }
        }
    }
}

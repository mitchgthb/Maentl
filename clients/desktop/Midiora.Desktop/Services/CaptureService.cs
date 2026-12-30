using DTO;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Win32;
using Midiora.Desktop.Core;
using Midiora.Desktop.Core.Capture;
using Midiora.Desktop.Core.Documents;
using Midiora.Desktop.Core.Sync;
using Midiora.Desktop.Platform;

namespace Midiora.Desktop.Services
{
    /// <summary>
    /// The capture loop: one sample per second, turned into work blocks. When a block starts, the
    /// document behind the window is looked up and its first pages scanned (in the background);
    /// when it ends, it is cleaned and queued. Nothing is captured while paused, locked or unpaired.
    /// </summary>
    public sealed class CaptureService(
        IOptions<CaptureOptions> options,
        AgentState state,
        LocalStore store,
        ForegroundSampler sampler,
        DocumentScanner scanner,
        BrowserPdfs browserPdfs,
        ILogger<CaptureService> logger) : BackgroundService
    {
        private static readonly TimeSpan ScanTimeout = TimeSpan.FromSeconds(10);
        private readonly Dictionary<WorkBlock, Task> _scans = [];

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            var segmenter = new ActivitySegmenter(options.Value, browserPdfs.Find, app => AppNames.IsOn(store.ExcludedApps, app));
            SystemEvents.SessionSwitch += OnSessionSwitch;
            try
            {
                using var timer = new PeriodicTimer(options.Value.PollInterval);
                WorkBlock? watched = null;
                while (await timer.WaitForNextTickAsync(stoppingToken))
                {
                    try
                    {
                        if (!state.ShouldCapture || state.IsPaused)
                        {
                            await FinishAsync(segmenter.Flush(DateTime.UtcNow));
                            watched = null;
                            continue;
                        }

                        var closed = segmenter.Add(sampler.Sample());
                        if (segmenter.Current is { } current && !ReferenceEquals(current, watched))
                        {
                            watched = current;
                            _scans[current] = ScanAsync(current, stoppingToken);
                        }
                        await FinishAsync(closed);
                    }
                    catch (Exception e) when (e is not OperationCanceledException)
                    {
                        logger.LogWarning("Capture sample failed ({Kind}); continuing.", e.GetType().Name); // not the text: it can hold a path
                    }
                }
            }
            catch (OperationCanceledException) { }
            finally
            {
                SystemEvents.SessionSwitch -= OnSessionSwitch;
                try { await FinishAsync(segmenter.Flush(DateTime.UtcNow)); } // shutdown: keep the last block
                catch (Exception e) { logger.LogWarning("The last block was not kept ({Kind}).", e.GetType().Name); }
            }
        }

        private Task ScanAsync(WorkBlock block, CancellationToken stoppingToken) => Task.Run(() =>
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
            timeout.CancelAfter(ScanTimeout);
            try
            {
                var scan = block.DocumentPath is { } known ? scanner.ScanFile(known, timeout.Token) : scanner.Scan(block.Title, timeout.Token);
                block.DocumentPath = scan.Path;
                block.AddSignals(scan.Signals);
            }
            catch (OperationCanceledException) { /* slow or huge document: name and path only */ }
            catch (Exception e)
            {
                logger.LogDebug("Document scan failed ({Kind}).", e.GetType().Name);
            }
        }, CancellationToken.None);

        private async Task FinishAsync(WorkBlock? block)
        {
            // Blocks too short to keep still had a scan; forget those.
            foreach (var done in _scans.Keys.Where(b => b != block && b.EndedAt < DateTime.UtcNow.AddMinutes(-1)).ToList())
                _scans.Remove(done);
            if (block is null) return;

            if (_scans.Remove(block, out var scan))
                await Task.WhenAny(scan, Task.Delay(TimeSpan.FromSeconds(3))); // usually long done

            var device = state.Device;
            if (device is null) return;
            store.Enqueue(ActivitySegmenter.ToRequest(block, device.DeviceId));
            state.Captured();
        }

        private void OnSessionSwitch(object? sender, SessionSwitchEventArgs e)
        {
            if (e.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.ConsoleDisconnect or SessionSwitchReason.RemoteDisconnect)
                state.SessionLocked(true);
            else if (e.Reason is SessionSwitchReason.SessionUnlock or SessionSwitchReason.ConsoleConnect or SessionSwitchReason.RemoteConnect)
                state.SessionLocked(false);
        }
    }
}

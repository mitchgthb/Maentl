using DTO;

namespace Midiora.Desktop.Core.Sync
{
    public enum SyncOutcome { NothingToSend, Sent, Offline, Revoked }

    /// <param name="Session">What the server says about this device, with a pause set in the web app. Null when it could not be asked.</param>
    public sealed record SyncResult(SyncOutcome Outcome, int Sent, int Dropped, string? Message = null, DeviceSessionResponse? Session = null);

    /// <summary>
    /// Sends queued activity in batches. Network trouble keeps everything queued for the next
    /// round; a batch the server refuses is retried one item at a time so one bad block cannot
    /// block the rest (the refused one is dropped and reported).
    /// </summary>
    public sealed class SyncEngine(MidioraApiClient api, LocalStore store)
    {
        public const int BatchSize = 200;

        public async Task<SyncResult> SyncOnceAsync(DeviceCredential device, CancellationToken ct)
        {
            int sent = 0, dropped = 0;
            string? lastProblem = null;
            DeviceSessionResponse? session = null;
            try
            {
                session = await api.GetSessionAsync(device, ct);
                if (session.ExcludedApps is { } apps) store.Exclude(apps); // before anything is sent
                if (session.ReadDocuments is { } read) store.SetReadsDocuments(read);
                while (!ct.IsCancellationRequested)
                {
                    var batch = store.PeekPending(BatchSize);
                    if (batch.Count == 0) break;
                    try
                    {
                        await api.SendAsync(device, batch, ct);
                        store.Complete(batch, sent: true);
                        sent += batch.Count;
                    }
                    catch (BatchRejectedException) when (batch.Count > 1)
                    {
                        foreach (var item in batch)
                        {
                            try
                            {
                                await api.SendAsync(device, [item], ct);
                                store.Complete([item], sent: true);
                                sent++;
                            }
                            catch (BatchRejectedException e)
                            {
                                store.Complete([item], sent: false);
                                dropped++;
                                lastProblem = e.Message;
                            }
                        }
                    }
                    catch (BatchRejectedException e)
                    {
                        store.Complete(batch, sent: false);
                        dropped += batch.Count;
                        lastProblem = e.Message;
                    }
                }
            }
            catch (DeviceRevokedException e)
            {
                return new SyncResult(SyncOutcome.Revoked, sent, dropped, e.Message);
            }
            // Refused before anything was sent (BatchRejected): nothing is wrong with what waits.
            catch (Exception e) when (e is HttpRequestException or BatchRejectedException or TaskCanceledException && !ct.IsCancellationRequested)
            {
                return new SyncResult(SyncOutcome.Offline, sent, dropped, e.Message, session);
            }

            return new SyncResult(sent + dropped == 0 ? SyncOutcome.NothingToSend : SyncOutcome.Sent, sent, dropped, lastProblem, session);
        }
    }
}

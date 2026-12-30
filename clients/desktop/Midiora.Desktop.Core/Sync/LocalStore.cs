using System.Text.Json;
using DTO;

namespace Midiora.Desktop.Core.Sync
{
    /// <summary>Encrypts data at rest for the current Windows user (DPAPI); a fake in tests.</summary>
    public interface IDataProtector
    {
        byte[] Protect(byte[] data);
        byte[] Unprotect(byte[] data);
    }

    /// <summary>
    /// The device's local data, encrypted on disk: the pairing credential, activity waiting to be
    /// sent, and what was sent today (for "See my data"). Survives restarts and offline periods.
    /// </summary>
    public sealed class LocalStore(string folder, IDataProtector protector)
    {
        public const int MaxPending = 20_000; // about a month of blocks; oldest dropped beyond that

        private sealed class QueueFile
        {
            public List<ActivityRequest> Pending { get; set; } = [];
            public List<ActivityRequest> Sent { get; set; } = [];
        }

        private readonly Lock _gate = new();
        private QueueFile? _queue;
        private List<string>? _excludedApps;

        private string QueuePath => Path.Combine(folder, "queue.bin");
        private string CredentialPath => Path.Combine(folder, "device.bin");
        private string FirmPath => Path.Combine(folder, "firm.bin");

        // ----- credential -----

        public DeviceCredential? LoadCredential() => Read<DeviceCredential>(CredentialPath);

        public void SaveCredential(DeviceCredential credential) => Write(CredentialPath, credential);

        public void DeleteCredential()
        {
            if (File.Exists(CredentialPath)) File.Delete(CredentialPath);
        }

        // ----- the firm's programs that are never recorded -----

        /// <summary>As last heard from the server; kept, so that it also holds after a restart without network.</summary>
        public IReadOnlyList<string> ExcludedApps { get { lock (_gate) return _excludedApps ??= Read<List<string>>(FirmPath) ?? []; } }

        /// <summary>Remembers the list and removes what waits of these programs, so it never leaves this computer.</summary>
        public void Exclude(IReadOnlyList<string> apps)
        {
            lock (_gate)
            {
                if (!apps.SequenceEqual(ExcludedApps))
                {
                    Write(FirmPath, apps);
                    _excludedApps = [.. apps];
                }
                if (Queue.Pending.RemoveAll(p => AppNames.IsOn(apps, p.App)) > 0) SaveQueue();
            }
        }

        // ----- queue -----

        public int PendingCount { get { lock (_gate) return Queue.Pending.Count; } }

        public void Enqueue(ActivityRequest activity)
        {
            lock (_gate)
            {
                Queue.Pending.Add(activity);
                if (Queue.Pending.Count > MaxPending) Queue.Pending.RemoveRange(0, Queue.Pending.Count - MaxPending);
                SaveQueue();
            }
        }

        public IReadOnlyList<ActivityRequest> PeekPending(int count)
        {
            lock (_gate) return Queue.Pending.Take(count).ToList();
        }

        /// <summary>Moves these items from pending to today's sent list (or drops them when rejected).</summary>
        public void Complete(IEnumerable<ActivityRequest> items, bool sent)
        {
            lock (_gate)
            {
                var hashes = items.Select(i => i.ContentHash).ToHashSet();
                var done = Queue.Pending.Where(p => hashes.Contains(p.ContentHash)).ToList();
                Queue.Pending.RemoveAll(p => hashes.Contains(p.ContentHash));
                if (sent) Queue.Sent.AddRange(done);
                var since = DateTime.UtcNow.Date;
                Queue.Sent.RemoveAll(s => s.StartedAt < since);
                SaveQueue();
            }
        }

        /// <summary>The user removes a block before it is sent ("See my data").</summary>
        public bool RemovePending(string contentHash)
        {
            lock (_gate)
            {
                var removed = Queue.Pending.RemoveAll(p => p.ContentHash == contentHash) > 0;
                if (removed) SaveQueue();
                return removed;
            }
        }

        public (IReadOnlyList<ActivityRequest> Pending, IReadOnlyList<ActivityRequest> SentToday) Snapshot()
        {
            lock (_gate)
            {
                var since = DateTime.UtcNow.Date;
                return (Queue.Pending.ToList(), Queue.Sent.Where(s => s.StartedAt >= since).ToList());
            }
        }

        /// <summary>Unpairing removes everything this device kept.</summary>
        public void Clear()
        {
            lock (_gate)
            {
                _queue = new QueueFile();
                if (File.Exists(QueuePath)) File.Delete(QueuePath);
                _excludedApps = [];
                if (File.Exists(FirmPath)) File.Delete(FirmPath);
                DeleteCredential();
            }
        }

        private QueueFile Queue => _queue ??= Read<QueueFile>(QueuePath) ?? new QueueFile();

        private void SaveQueue() => Write(QueuePath, Queue);

        private T? Read<T>(string path) where T : class
        {
            try
            {
                if (!File.Exists(path)) return null;
                return JsonSerializer.Deserialize<T>(protector.Unprotect(File.ReadAllBytes(path)), MidioraApiClient.Json);
            }
            catch (Exception e) when (e is JsonException or System.Security.Cryptography.CryptographicException or IOException)
            {
                return null; // another user's file or damaged: start clean rather than crash
            }
        }

        private void Write<T>(string path, T value)
        {
            Directory.CreateDirectory(folder);
            var temp = path + ".tmp";
            File.WriteAllBytes(temp, protector.Protect(JsonSerializer.SerializeToUtf8Bytes(value, MidioraApiClient.Json)));
            File.Move(temp, path, overwrite: true); // never a half-written file
        }
    }
}

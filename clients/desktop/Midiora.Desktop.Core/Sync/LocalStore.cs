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

    /// <param name="Web">Set in the web app, for all the user's devices.</param>
    public sealed record PauseState(bool Indefinitely = false, DateTimeOffset? Until = null, bool Web = false, DateTimeOffset? WebUntil = null);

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

        private sealed record DocumentRule(bool Read);
        private DocumentRule? _documents;

        private string QueuePath => Path.Combine(folder, "queue.bin");
        private string CredentialPath => Path.Combine(folder, "device.bin");
        private string FirmPath => Path.Combine(folder, "firm.bin");
        private string DocumentsPath => Path.Combine(folder, "documents.bin");
        private string PausePath => Path.Combine(folder, "pause.bin");

        /// <summary>Unpaired: nothing is written any more, also not by a round of sending or a block that was still under way.</summary>
        private bool _closed;

        // ----- credential -----

        /// <summary>Null when there is none, or not a whole one: the address is checked again, as it is opened in the browser too.</summary>
        public DeviceCredential? LoadCredential()
        {
            if (Read<DeviceCredential>(CredentialPath) is not { Server: { IsAbsoluteUri: true } server, Secret.Length: > 0, UserEmail: not null, DeviceName: not null } device) return null;
            try { return device with { Server = MidioraApiClient.ValidateServer(server.AbsoluteUri) }; }
            catch (ArgumentException) { return null; }
        }

        public void SaveCredential(DeviceCredential credential)
        {
            lock (_gate)
            {
                _closed = false;
                Write(CredentialPath, credential);
            }
        }

        // ----- a pause, so that a restart does not end it -----

        public PauseState LoadPause() => Read<PauseState>(PausePath) ?? new PauseState();

        public void SavePause(PauseState pause) { lock (_gate) Write(PausePath, pause); }

        // ----- the firm's programs that are never recorded -----

        /// <summary>As last heard from the server; kept, so that it also holds after a restart without network.</summary>
        public IReadOnlyList<string> ExcludedApps { get { lock (_gate) return _excludedApps ??= Usable(Read<List<string>>(FirmPath) ?? []); } }

        /// <summary>Remembers the list and removes what waits of these programs, so it never leaves this computer.</summary>
        public void Exclude(IReadOnlyList<string> fromServer)
        {
            var apps = Usable(fromServer);
            lock (_gate)
            {
                if (_closed) return;
                if (!apps.SequenceEqual(ExcludedApps))
                {
                    Write(FirmPath, apps);
                    _excludedApps = [.. apps];
                }
                if (Queue.Pending.RemoveAll(p => AppNames.IsOn(apps, p.App)) > 0) SaveQueue();
            }
        }

        /// <summary>What can be a list of the firm, whoever sent it: at most as many names as the server allows, each on one line.</summary>
        private static List<string> Usable(IReadOnlyList<string> apps) =>
            apps.Where(a => a is { Length: > 0 and <= 200 } && !a.Any(char.IsControl)).Take(AppNames.Max).ToList();

        // ----- whether the firm lets documents be read -----

        /// <summary>
        /// As last heard from the server; kept, so that it also holds after a restart without network. False until the
        /// server said so, and when the file is damaged: nothing is read before it is known that it may be.
        /// </summary>
        public bool ReadsDocuments { get { lock (_gate) return !_closed && (_documents ??= Read<DocumentRule>(DocumentsPath) ?? new(false)).Read; } }

        public void SetReadsDocuments(bool read)
        {
            lock (_gate)
            {
                if (_closed || read == ReadsDocuments) return;
                _documents = new(read); // first: it holds from now, also when the file cannot be written
                Write(DocumentsPath, _documents);
            }
        }

        // ----- queue -----

        public int PendingCount { get { lock (_gate) return Queue.Pending.Count; } }

        public void Enqueue(ActivityRequest activity)
        {
            lock (_gate)
            {
                if (_closed) return;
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

        /// <summary>Unpairing removes everything this device kept, also a file that was half written.</summary>
        public void Clear()
        {
            lock (_gate)
            {
                _closed = true;
                _queue = new QueueFile();
                _excludedApps = [];
                _documents = null;
                Exception? problem = null;
                foreach (var path in new[] { CredentialPath, QueuePath, FirmPath, DocumentsPath, PausePath }.SelectMany(p => new[] { p, p + ".tmp" }))
                    try { WhenFree(() => { if (File.Exists(path)) File.Delete(path); return true; }); }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { problem = e; } // the others still go
                if (problem is not null) throw new IOException("Not everything could be removed from this computer.", problem);
            }
        }

        private QueueFile Queue
        {
            get
            {
                if (_queue is not null) return _queue;
                var file = Read<QueueFile>(QueuePath) ?? new QueueFile();
                return _queue = new QueueFile { Pending = [.. (file.Pending ?? []).Where(a => a is not null)], Sent = [.. (file.Sent ?? []).Where(a => a is not null)] };
            }
        }

        private void SaveQueue() => Write(QueuePath, Queue);

        private T? Read<T>(string path) where T : class
        {
            try
            {
                if (!File.Exists(path)) return null;
                return JsonSerializer.Deserialize<T>(protector.Unprotect(WhenFree(() => File.ReadAllBytes(path))), MidioraApiClient.Json);
            }
            catch (Exception e) when (e is JsonException or System.Security.Cryptography.CryptographicException or IOException
                or UnauthorizedAccessException or NotSupportedException)
            {
                return null; // another user's file or damaged: start clean rather than crash
            }
        }

        /// <summary>A virus scanner or a backup can hold a file for a moment. That is not a damaged file, so wait for it: at most a second.</summary>
        private static T WhenFree<T>(Func<T> action)
        {
            for (var attempt = 0; ; attempt++)
                try { return action(); }
                catch (Exception e) when (attempt < 20 && (e is IOException or UnauthorizedAccessException)) { Thread.Sleep(50); }
        }

        private void Write<T>(string path, T value)
        {
            if (_closed) return;
            Directory.CreateDirectory(folder);
            var temp = path + ".tmp";
            var data = protector.Protect(JsonSerializer.SerializeToUtf8Bytes(value, MidioraApiClient.Json));
            WhenFree(() => { File.WriteAllBytes(temp, data); File.Move(temp, path, overwrite: true); return true; }); // never a half-written file
        }
    }
}

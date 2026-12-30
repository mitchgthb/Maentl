using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Enums;
using Maentl.SQL.Model;
using DTO;

namespace BL.Suggestions
{
    /// <summary>What the rules engine knows about a client.</summary>
    public sealed record ClientFacts(
        Guid Id,
        string Number,
        string Name,
        string? Kvk,
        string? Vat,
        IReadOnlyList<string> Domains,
        IReadOnlyList<string> FolderPatterns,
        IReadOnlyList<string> ContactEmails);

    /// <summary>An open dossier the rules engine can pick.</summary>
    public sealed record DossierFacts(Guid Id, Guid ClientId, Guid ServiceTypeId, string ServiceTypeName, int TaxYear, DateOnly? Deadline);

    /// <summary>One rule that fired: which client, how sure, and the reason in plain words.</summary>
    public sealed record Evidence(Guid ClientId, double Confidence, string Reason);

    /// <summary>The client an activity belongs to, or none.</summary>
    public sealed record Attribution(Guid? ClientId, double Confidence, IReadOnlyList<string> Reasons)
    {
        public static readonly Attribution None = new(null, 0, []);
    }

    /// <summary>
    /// The rules engine: finds the client behind an activity from the signals the device found
    /// (client number, KvK, VAT, contact, domain, name) and from the title and address. Each rule
    /// has a fixed confidence; rules that agree make it surer, a second client that matches about as
    /// well makes it less sure. Every suggestion says why, so the user can judge it.
    /// </summary>
    public sealed partial class AttributionRules
    {
        public const double ClientNumber = 0.95, Kvk = 0.9, Vat = 0.9, Contact = 0.85, Folder = 0.85,
            Domain = 0.75, Name = 0.7, NumberInTitle = 0.6, NameInTitle = 0.6;

        /// <summary>Within this distance, a second client counts as an equally good match.</summary>
        public const double AmbiguityMargin = 0.05;

        private readonly IReadOnlyList<ClientFacts> _clients;
        private readonly Dictionary<string, List<ClientFacts>> _byNumber, _byKvk, _byVat, _byContact, _byDomain, _byName;
        private readonly ILookup<Guid, DossierFacts> _dossiers;
        private readonly LearnedMatches _learned;
        private readonly HashSet<Guid> _clientIds;

        /// <param name="learned">What this user booked before; nothing when left out.</param>
        public AttributionRules(IEnumerable<ClientFacts> clients, IEnumerable<DossierFacts> openDossiers, LearnedMatches? learned = null)
        {
            _clients = clients.ToList();
            _clientIds = _clients.Select(c => c.Id).ToHashSet();
            _learned = learned ?? LearnedMatches.None;
            _byNumber = Index(c => [c.Number]);
            _byKvk = Index(c => c.Kvk is null ? [] : [c.Kvk]);
            _byVat = Index(c => c.Vat is null ? [] : [c.Vat]);
            _byContact = Index(c => c.ContactEmails);
            _byDomain = Index(c => c.Domains);
            _byName = Index(c => [NormalizeName(c.Name)]);
            _dossiers = openDossiers.ToLookup(d => d.ClientId);
        }

        public string ClientName(Guid id) => _clients.First(c => c.Id == id).Name;

        public Attribution Attribute(ActivityEvent activity)
        {
            var evidence = new List<Evidence>();
            void Add(IEnumerable<ClientFacts> matches, double confidence, string reason) =>
                evidence.AddRange(matches.Select(c => new Evidence(c.Id, confidence, reason)));

            var (contact, web, place) = activity.Source switch
            {
                ActivitySource.Calendar => ("Meeting with", "Meeting with", "title"),
                ActivitySource.Mail => ("Mail to", "Mail to", "subject"),
                _ => ("Contact", "Domain", "title"),
            };
            foreach (var signal in activity.Signals)
            {
                var parts = signal.Split(':', 2);
                if (parts.Length != 2) continue;
                var value = parts[1].Trim();
                switch (parts[0])
                {
                    case "client": Add(Find(_byNumber, value), ClientNumber, $"Client number {value} in the file or folder"); break;
                    case "kvk": Add(Find(_byKvk, value), Kvk, $"KvK number {value}"); break;
                    case "vat": Add(Find(_byVat, value), Vat, $"VAT number {value}"); break;
                    case "email": Add(Find(_byContact, value), Contact, $"{contact} {value}"); break;
                    case "domain": Add(Find(_byDomain, value), Domain, $"{web} {value}"); break;
                    case "name": Add(Find(_byName, NormalizeName(value)), Name, $"Name \"{value}\" in the file or folder"); break;
                }
            }

            // The address: folder patterns in a path, client domains in a web address.
            if (!string.IsNullOrWhiteSpace(activity.Reference))
            {
                var segments = activity.Reference.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries);
                foreach (var c in _clients)
                    foreach (var pattern in c.FolderPatterns)
                        if (pattern.Length >= 3 && segments.Any(s => s.StartsWith(pattern, StringComparison.OrdinalIgnoreCase)))
                            evidence.Add(new Evidence(c.Id, Folder, $"Folder \"{pattern}\""));

                if (Host(activity.Reference) is { } host)
                    foreach (var (domain, matches) in _byDomain)
                        if (host == domain || host.EndsWith("." + domain, StringComparison.Ordinal))
                            Add(matches, Domain, $"Web address on {domain}");
            }

            // The title: client numbers and names as whole words.
            if (!string.IsNullOrWhiteSpace(activity.Title))
            {
                var words = Words(activity.Title);
                var title = " " + NormalizeName(activity.Title) + " ";
                foreach (var c in _clients)
                {
                    if (c.Number.Length >= 4 && words.Contains(c.Number.ToLowerInvariant()))
                        evidence.Add(new Evidence(c.Id, NumberInTitle, $"Client number {c.Number} in the {place}"));
                    var name = NormalizeName(c.Name);
                    if (name.Length >= 5 && title.Contains(" " + name + " ", StringComparison.Ordinal))
                        evidence.Add(new Evidence(c.Id, NameInTitle, $"Name \"{c.Name}\" in the {place}"));
                }
            }

            // What the user booked this title or address to before (only for clients that are still active).
            foreach (var (clientId, confidence, count) in _learned.For(activity))
                if (_clientIds.Contains(clientId))
                    evidence.Add(new Evidence(clientId, confidence, $"{LearnedMatches.Reason}{ClientName(clientId)} before ({count}x)"));

            return Decide(evidence);
        }

        /// <summary>
        /// The signals in a list of e-mail addresses: contacts and domains of the firm's clients. Any other
        /// address says nothing about a client and is left out, so it is not stored.
        /// </summary>
        public IEnumerable<string> SignalsOf(IEnumerable<string> addresses)
        {
            var signals = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var address in addresses.Select(a => a.Trim().ToLowerInvariant()))
            {
                if (address.Length is 0 or > 120) continue;
                if (_byContact.ContainsKey(address)) signals.Add("email:" + address);
                var host = address[(address.LastIndexOf('@') + 1)..];
                foreach (var domain in _byDomain.Keys)
                    if (domain.Length <= 120 && (host.Equals(domain, StringComparison.OrdinalIgnoreCase) || host.EndsWith("." + domain, StringComparison.OrdinalIgnoreCase)))
                        signals.Add("domain:" + domain.ToLowerInvariant());
            }
            return signals;
        }

        /// <summary>
        /// The dossier for time on a client: the only open one, else the one whose year and service
        /// appear in the titles and addresses, else the one with the nearest deadline.
        /// Returns the dossier and how sure the pick is (1 = certain).
        /// </summary>
        public (DossierFacts? Dossier, double Certainty, string? Reason) PickDossier(Guid clientId, IEnumerable<ActivityEvent> evidence)
        {
            var open = _dossiers[clientId].ToList();
            if (open.Count == 0) return (null, 1, "no open dossier for this client");
            if (open.Count == 1) return (open[0], 1, null);

            var text = string.Join(" ", evidence.SelectMany(a => new[] { a.Title, a.Reference }).Where(t => t is not null));
            var words = Words(text);
            int Score(DossierFacts d) =>
                (words.Contains(d.TaxYear.ToString(CultureInfo.InvariantCulture)) ? 1 : 0)
                + (Words(d.ServiceTypeName).Any(w => w.Length >= 2 && words.Contains(w)) ? 1 : 0);

            var scored = open.Select(d => (Dossier: d, Score: Score(d))).OrderByDescending(x => x.Score).ToList();
            if (scored[0].Score > 0 && scored[0].Score > scored[1].Score)
                return (scored[0].Dossier, 1, null);

            var nearest = open.OrderBy(d => d.Deadline ?? DateOnly.MaxValue).ThenByDescending(d => d.TaxYear).First();
            return (nearest, 0.85, "several open dossiers: the one with the nearest deadline");
        }

        internal static Attribution Decide(IReadOnlyCollection<Evidence> evidence)
        {
            if (evidence.Count == 0) return Attribution.None;

            // Independent rules for the same client add up: 1 - (1-a)(1-b)...
            var perClient = evidence
                .GroupBy(e => e.ClientId)
                .Select(g =>
                {
                    var distinct = g.GroupBy(e => e.Reason).Select(r => r.Max(e => e.Confidence)).ToList();
                    var confidence = Math.Min(0.99, 1 - distinct.Aggregate(1.0, (left, c) => left * (1 - c)));
                    var reasons = g.OrderByDescending(e => e.Confidence).Select(e => e.Reason).Distinct().Take(3).ToList();
                    return (ClientId: g.Key, Confidence: confidence, Reasons: reasons);
                })
                .OrderByDescending(x => x.Confidence)
                .ToList();

            var best = perClient[0];
            if (perClient.Count > 1 && perClient[1].Confidence >= best.Confidence - AmbiguityMargin)
            {
                // Two clients fit about as well: suggest the first, but say so and halve the confidence.
                return new Attribution(best.ClientId, Math.Round(best.Confidence / 2, 2),
                    [.. best.Reasons, "another client matches as well"]);
            }
            return new Attribution(best.ClientId, Math.Round(best.Confidence, 2), best.Reasons);
        }

        /// <summary>"Jansen B.V." and "jansen bv" both become "jansen".</summary>
        internal static string NormalizeName(string name)
        {
            var normalized = name.Normalize(NormalizationForm.FormD);
            var letters = new StringBuilder(normalized.Length);
            foreach (var ch in normalized)
            {
                if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark) continue;
                letters.Append(char.IsLetterOrDigit(ch) ? char.ToLowerInvariant(ch) : ' ');
            }
            var words = letters.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
            // Legal forms say nothing about which client it is ("B.V." became "b v" above).
            var text = " " + string.Join(' ', words) + " ";
            foreach (var form in LegalForms) text = text.Replace(" " + form + " ", " ", StringComparison.Ordinal);
            return text.Trim();
        }

        private static readonly string[] LegalForms = ["b v", "n v", "bv", "nv", "vof", "v o f", "cv", "c v"];

        private static HashSet<string> Words(string text) =>
            WordRegex().Matches(text.ToLowerInvariant()).Select(m => m.Value).ToHashSet();

        private static string? Host(string reference) =>
            Uri.TryCreate(reference, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https"
                ? (uri.Host.StartsWith("www.", StringComparison.Ordinal) ? uri.Host[4..] : uri.Host).ToLowerInvariant()
                : null;

        private Dictionary<string, List<ClientFacts>> Index(Func<ClientFacts, IEnumerable<string>> keys)
        {
            var index = new Dictionary<string, List<ClientFacts>>(StringComparer.OrdinalIgnoreCase);
            foreach (var c in _clients)
                foreach (var key in keys(c).Where(k => !string.IsNullOrWhiteSpace(k)).Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    if (!index.TryGetValue(key.Trim(), out var list)) index[key.Trim()] = list = [];
                    list.Add(c);
                }
            return index;
        }

        private static IEnumerable<ClientFacts> Find(Dictionary<string, List<ClientFacts>> index, string key) =>
            key.Length > 0 && index.TryGetValue(key, out var list) ? list : [];

        [GeneratedRegex(@"[\p{L}\p{N}]+", RegexOptions.CultureInvariant, RegexTimeout.Milliseconds)]
        private static partial Regex WordRegex();
    }
}

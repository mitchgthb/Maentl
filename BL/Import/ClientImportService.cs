using System.ComponentModel.DataAnnotations;
using System.Text.RegularExpressions;
using BL.Clients;
using DTO;
using Maentl.SQL.Model;
using Maentl.SQL.Repository;
using Microsoft.EntityFrameworkCore;

namespace BL.Import
{
    public interface IClientImportService
    {
        /// <summary>Reads the file and creates or updates clients by client number. With dryRun nothing is saved.</summary>
        Task<ClientImportResult> ImportAsync(Stream content, string fileName, bool dryRun);
    }

    /// <summary>
    /// Imports a firm's client list exported from its practice software or Excel: client
    /// numbers, names, KvK/VAT numbers, email domains and contacts. Several rows with the
    /// same client number add several contacts. BSN columns are refused, never stored.
    /// </summary>
    public sealed partial class ClientImportService(MaentlDbContext db) : IClientImportService
    {
        private enum Field { ClientNumber, Name, Kvk, Vat, Domains, Folders, ContactName, ContactEmail, ContactPhone, Bsn }

        // Header aliases (Dutch and English), compared without spaces, dashes, dots and underscores.
        private static readonly Dictionary<string, Field> HeaderAliases = new(StringComparer.OrdinalIgnoreCase)
        {
            ["klantnummer"] = Field.ClientNumber, ["klantnr"] = Field.ClientNumber, ["relatienummer"] = Field.ClientNumber,
            ["relatienr"] = Field.ClientNumber, ["debiteurnummer"] = Field.ClientNumber, ["debiteurnr"] = Field.ClientNumber,
            ["clientnumber"] = Field.ClientNumber, ["clientno"] = Field.ClientNumber, ["customernumber"] = Field.ClientNumber,
            ["nummer"] = Field.ClientNumber, ["number"] = Field.ClientNumber, ["code"] = Field.ClientNumber,

            ["naam"] = Field.Name, ["klantnaam"] = Field.Name, ["bedrijfsnaam"] = Field.Name, ["relatienaam"] = Field.Name,
            ["name"] = Field.Name, ["clientname"] = Field.Name, ["companyname"] = Field.Name, ["company"] = Field.Name,

            ["kvk"] = Field.Kvk, ["kvknummer"] = Field.Kvk, ["kvknr"] = Field.Kvk, ["kvknumber"] = Field.Kvk,
            ["chamberofcommerce"] = Field.Kvk, ["cocnumber"] = Field.Kvk,

            ["btw"] = Field.Vat, ["btwnummer"] = Field.Vat, ["btwnr"] = Field.Vat, ["btwid"] = Field.Vat,
            ["btwidentificatienummer"] = Field.Vat, ["vat"] = Field.Vat, ["vatnumber"] = Field.Vat, ["vatid"] = Field.Vat,

            ["domein"] = Field.Domains, ["domeinen"] = Field.Domains, ["emaildomein"] = Field.Domains, ["emaildomeinen"] = Field.Domains,
            ["domain"] = Field.Domains, ["domains"] = Field.Domains, ["emaildomain"] = Field.Domains, ["emaildomains"] = Field.Domains,
            ["website"] = Field.Domains, ["internetadres"] = Field.Domains,

            ["map"] = Field.Folders, ["mappen"] = Field.Folders, ["folder"] = Field.Folders, ["folders"] = Field.Folders,

            ["contactpersoon"] = Field.ContactName, ["contact"] = Field.ContactName, ["contactnaam"] = Field.ContactName,
            ["contactname"] = Field.ContactName,
            ["email"] = Field.ContactEmail, ["emailadres"] = Field.ContactEmail, ["contactemail"] = Field.ContactEmail,
            ["telefoon"] = Field.ContactPhone, ["telefoonnummer"] = Field.ContactPhone, ["tel"] = Field.ContactPhone,
            ["phone"] = Field.ContactPhone, ["contactphone"] = Field.ContactPhone, ["mobiel"] = Field.ContactPhone,

            ["bsn"] = Field.Bsn, ["burgerservicenummer"] = Field.Bsn, ["sofinummer"] = Field.Bsn, ["sofinr"] = Field.Bsn,
        };

        [GeneratedRegex(Patterns.ClientNumber, RegexOptions.None, RegexTimeout.Milliseconds)]
        private static partial Regex ClientNumberRegex();

        [GeneratedRegex(Patterns.Phone, RegexOptions.None, RegexTimeout.Milliseconds)]
        private static partial Regex PhoneRegex();

        // The same shapes the API accepts for a client typed in by hand.
        [GeneratedRegex(TextPatterns.Line, RegexOptions.None, RegexTimeout.Milliseconds)]
        private static partial Regex LineRegex();

        private static bool IsName(string text) =>
            text.Length <= 200 && LineRegex().IsMatch(text) && !text.Any(NoHiddenCharactersAttribute.IsHidden);

        [GeneratedRegex(TextPatterns.Email, RegexOptions.None, RegexTimeout.Milliseconds)]
        private static partial Regex EmailRegex();

        [GeneratedRegex(TextPatterns.FolderPattern, RegexOptions.None, RegexTimeout.Milliseconds)]
        private static partial Regex FolderRegex();

        /// <summary>More than fifty domains or folder names of any usual length.</summary>
        private const int MaxUsedCell = 5_000;
        /// <summary>Domains or folder names in one cell; a client keeps at most fifty.</summary>
        private const int MaxParts = 100;
        /// <summary>The same as a client typed in by hand.</summary>
        private const int MaxContacts = 50;
        private const int MaxMessages = 20;

        /// <summary>A value from the file as it is quoted in a message.</summary>
        private static string Short(string value) => value.Length > 100 ? value[..100] + "…" : value;

        private sealed class Draft
        {
            public required int FirstRow;
            public required string ClientNumber;
            public string? Name, Kvk, Vat;
            public readonly List<string> Domains = [];
            public readonly List<string> Folders = [];
            public readonly List<(string Name, string? Email, string? Phone)> Contacts = [];
            public readonly List<string> Messages = [];
            public bool HasError;

            public void Tell(string message)
            {
                if (Messages.Count < MaxMessages) Messages.Add(message);
                else if (Messages.Count == MaxMessages) Messages.Add("There is more to say about this client; the rest is left out.");
            }
        }

        public async Task<ClientImportResult> ImportAsync(Stream content, string fileName, bool dryRun)
        {
            var table = TableReader.Read(content, fileName);
            var warnings = new List<string>();
            var columns = MapColumns(table.Headers, warnings);

            if (!columns.ContainsKey(Field.ClientNumber) || !columns.ContainsKey(Field.Name))
                throw DomainException.Invalid("The file needs at least a client number column (klantnummer) and a name column (naam).");

            var errors = new List<ImportRowResult>();
            var drafts = BuildDrafts(table, columns, errors);

            var numbers = drafts.Keys.ToList();
            var existing = await db.Clients.Include(c => c.Contacts)
                .Where(c => numbers.Contains(c.ClientNumber))
                .ToDictionaryAsync(c => c.ClientNumber);

            var results = new List<ImportRowResult>(errors);
            int created = 0, updated = 0;
            foreach (var draft in drafts.Values)
            {
                if (draft.HasError)
                {
                    results.Add(new ImportRowResult(draft.FirstRow, draft.ClientNumber, ImportRowStatus.Error, draft.Messages));
                    continue;
                }

                if (existing.TryGetValue(draft.ClientNumber, out var client))
                {
                    Merge(client, draft);
                    updated++;
                    results.Add(new ImportRowResult(draft.FirstRow, draft.ClientNumber, ImportRowStatus.Updated, draft.Messages));
                }
                else
                {
                    client = new Client { ClientNumber = draft.ClientNumber, Name = draft.Name! };
                    Merge(client, draft);
                    db.Clients.Add(client);
                    created++;
                    results.Add(new ImportRowResult(draft.FirstRow, draft.ClientNumber, ImportRowStatus.Created, draft.Messages));
                }
            }

            if (!dryRun) await db.SaveChangesAsync();
            else db.ChangeTracker.Clear();

            var errorCount = results.Count(r => r.Status == ImportRowStatus.Error);
            return new ClientImportResult(dryRun, created, updated, errorCount, warnings, results.OrderBy(r => r.Row).ToList());
        }

        private static Dictionary<Field, int> MapColumns(IReadOnlyList<string> headers, List<string> warnings)
        {
            var columns = new Dictionary<Field, int>();
            for (var i = 0; i < headers.Count; i++)
            {
                var key = new string(headers[i].Where(char.IsLetterOrDigit).ToArray());
                if (key.Length == 0) continue;
                if (!HeaderAliases.TryGetValue(key, out var field))
                {
                    warnings.Add($"Column \"{headers[i]}\" is not used.");
                    continue;
                }
                if (field == Field.Bsn)
                {
                    warnings.Add($"Column \"{headers[i]}\" looks like a BSN column and was ignored. Midiora never stores BSNs.");
                    continue;
                }
                if (!columns.TryAdd(field, i))
                    warnings.Add($"Column \"{headers[i]}\" is a second {field} column and was ignored.");
            }
            return columns;
        }

        private static Dictionary<string, Draft> BuildDrafts(Table table, Dictionary<Field, int> columns, List<ImportRowResult> errors)
        {
            var drafts = new Dictionary<string, Draft>(StringComparer.OrdinalIgnoreCase);
            string Cell(IReadOnlyList<string> row, Field f) => columns.TryGetValue(f, out var i) ? row[i] : string.Empty;

            for (var r = 0; r < table.Rows.Count; r++)
            {
                var row = table.Rows[r];
                var rowNumber = r + 2; // 1-based, after the header row
                var number = Cell(row, Field.ClientNumber);

                if (!ClientNumberRegex().IsMatch(number))
                {
                    errors.Add(new ImportRowResult(rowNumber, Short(number), ImportRowStatus.Error,
                        [string.IsNullOrEmpty(number) ? "Client number is missing." : $"Client number \"{Short(number)}\" contains characters that are not allowed."]));
                    continue;
                }

                if (!drafts.TryGetValue(number, out var draft))
                    drafts[number] = draft = new Draft { FirstRow = rowNumber, ClientNumber = number };

                // One long cell can stand in every row of a small workbook: then the work, and the answer, would be thousands of times the file.
                if (columns.Values.Any(i => row[i].Length > MaxUsedCell))
                {
                    draft.HasError = true;
                    draft.Tell($"Row {rowNumber} has a cell of more than {MaxUsedCell:N0} characters; the row was not imported.");
                    continue;
                }

                // Refuse anything that looks like a BSN in any used cell.
                if (columns.Values.Any(i => ClientRules.LooksLikeBsn(row[i]) && i != columns.GetValueOrDefault(Field.Kvk, -1)))
                {
                    draft.HasError = true;
                    draft.Tell($"Row {rowNumber} contains what looks like a BSN; the row was not imported.");
                    continue;
                }

                var name = Cell(row, Field.Name);
                if (draft.Name is null)
                {
                    if (string.IsNullOrWhiteSpace(name) || !IsName(name))
                    {
                        draft.HasError = true;
                        draft.Tell("Name is missing, longer than 200 characters or contains characters that are not allowed.");
                    }
                    draft.Name = name;
                }

                var kvk = Cell(row, Field.Kvk);
                if (!string.IsNullOrWhiteSpace(kvk))
                {
                    draft.Kvk = ClientRules.NormalizeKvk(kvk);
                    if (draft.Kvk is null) draft.Tell($"KvK number \"{Short(kvk)}\" is not 8 digits and was skipped.");
                }

                var vat = Cell(row, Field.Vat);
                if (!string.IsNullOrWhiteSpace(vat))
                {
                    draft.Vat = ClientRules.NormalizeVat(vat);
                    if (draft.Vat is null) draft.Tell($"VAT number \"{Short(vat)}\" is not a Dutch VAT number (NL123456789B01) and was skipped.");
                }

                var (domains, domainProblems) = ClientRules.CleanDomains(SplitList(Cell(row, Field.Domains)));
                if (draft.Domains.Count < MaxParts) draft.Domains.AddRange(domains.Except(draft.Domains)); // often the same on every row
                foreach (var problem in domainProblems.Take(MaxMessages)) draft.Tell(Short(problem));

                foreach (var folder in SplitNames(Cell(row, Field.Folders)))
                {
                    if (draft.Folders.Count >= MaxParts) break;
                    if (draft.Folders.Contains(folder)) continue;
                    if (FolderRegex().IsMatch(folder)) draft.Folders.Add(folder);
                    else draft.Tell($"Folder \"{Short(folder)}\" is not a folder name of 3 to 100 characters and was skipped.");
                }

                var contactName = Cell(row, Field.ContactName);
                var contactEmail = Cell(row, Field.ContactEmail);
                var contactPhone = Cell(row, Field.ContactPhone);
                if (!string.IsNullOrWhiteSpace(contactEmail) && (contactEmail.Length > 256 || !EmailRegex().IsMatch(contactEmail)))
                {
                    draft.Tell($"Email \"{Short(contactEmail)}\" is not valid and was skipped.");
                    contactEmail = string.Empty;
                }
                if (!string.IsNullOrWhiteSpace(contactPhone) && !PhoneRegex().IsMatch(contactPhone))
                {
                    draft.Tell($"Phone \"{Short(contactPhone)}\" is not valid and was skipped.");
                    contactPhone = string.Empty;
                }
                if (!string.IsNullOrWhiteSpace(contactName) && !IsName(contactName))
                {
                    draft.Tell("A contact name was too long or contained characters that are not allowed and was skipped.");
                    contactName = string.Empty;
                }
                if ((!string.IsNullOrWhiteSpace(contactName) || !string.IsNullOrWhiteSpace(contactEmail)) && draft.Contacts.Count >= MaxContacts)
                    draft.Tell($"Row {rowNumber}: a client has at most {MaxContacts} contacts; this one was skipped.");
                else if (!string.IsNullOrWhiteSpace(contactName) || !string.IsNullOrWhiteSpace(contactEmail))
                {
                    draft.Contacts.Add((
                        string.IsNullOrWhiteSpace(contactName) ? contactEmail : contactName,
                        string.IsNullOrWhiteSpace(contactEmail) ? null : contactEmail.ToLowerInvariant(),
                        string.IsNullOrWhiteSpace(contactPhone) ? null : contactPhone));

                    // A contact's company address also identifies the client (not free-mail).
                    var domain = ClientRules.NormalizeDomain(contactEmail);
                    if (domain is not null && !ClientRules.IsFreeMail(domain)) draft.Domains.Add(domain);
                }
            }
            return drafts;
        }

        // Fills empty fields and adds new domains, folders and contacts; never deletes what the firm already has.
        private static void Merge(Client client, Draft draft)
        {
            if (!string.IsNullOrWhiteSpace(draft.Name)) client.Name = draft.Name.Trim();
            if (draft.Kvk is not null) client.KvkNumber = draft.Kvk;
            if (draft.Vat is not null) client.VatNumber = draft.Vat;
            client.EmailDomains = client.EmailDomains.Union(draft.Domains).Distinct().Take(50).ToList();
            client.FolderPatterns = client.FolderPatterns.Union(draft.Folders).Distinct().Take(50).ToList();

            foreach (var (name, email, phone) in draft.Contacts)
            {
                var match = client.Contacts.FirstOrDefault(c =>
                    (email is not null && string.Equals(c.Email, email, StringComparison.OrdinalIgnoreCase))
                    || string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));
                if (match is null)
                {
                    client.Contacts.Add(new ClientContact { Name = name.Length > 200 ? name[..200] : name, Email = email, Phone = phone });
                }
                else
                {
                    match.Email ??= email;
                    match.Phone ??= phone;
                }
            }
        }

        private static IEnumerable<string> SplitList(string value) =>
            value.Split([',', ';', '|', ' ', '\n'], MaxParts + 1, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Take(MaxParts);

        /// <summary>Like SplitList, but a space stays inside a name: "1001 Jansen; 1001-Jansen" is two folder names.</summary>
        private static IEnumerable<string> SplitNames(string value) =>
            value.Split([',', ';', '|', (char)10], MaxParts + 1, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Take(MaxParts);
    }
}

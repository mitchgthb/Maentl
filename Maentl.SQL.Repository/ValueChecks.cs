using Maentl.SQL.Model;
using Microsoft.EntityFrameworkCore;

namespace Maentl.SQL.Repository
{
    /// <summary>
    /// What a value must look like, checked by PostgreSQL itself. The API checks the same at the door
    /// (DTO/Validation.cs) with readable messages; these constraints hold when the API has a bug, an
    /// import skips a check, or someone writes to the database directly.
    /// The shapes are the API's own patterns: DatabaseRulesTests fails when the two differ.
    /// </summary>
    public static class ValueChecks
    {
        public const string ClientNumber = @"^[A-Za-z0-9][A-Za-z0-9._/-]{0,49}$";
        public const string Kvk = @"^[0-9]{8}$";
        public const string Vat = @"^NL[0-9]{9}B[0-9]{2}$";
        public const string Phone = @"^[+0-9 ()-]{6,30}$";
        public const string Domain = @"^(?=.{4,253}$)([a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?\.)+[a-z]{2,63}$";
        public const string Email = @"^[A-Za-z0-9._%+'-]{1,64}@([A-Za-z0-9]([A-Za-z0-9-]{0,61}[A-Za-z0-9])?\.)+[A-Za-z]{2,63}$";
        public const string App = @"^[^\s\u0001-\u001F\u007F\\/:*?""<>|,;]([^\u0001-\u001F\u007F\\/:*?""<>|,;]{0,98}[^\s\u0001-\u001F\u007F\\/:*?""<>|,;])?$";
        private const string Sha256 = "^[0-9a-f]{64}$";
        private const string Signal = @"^(client|kvk|vat|domain|email|name|dossier):[^\s\u0001-\u001F\u007F][^\u0001-\u001F\u007F]{0,119}$";
        private const string Folder = @"^[^\u0001-\u001F\u007F\\/:*?""<>|]{3,100}$";

        // Escapes for PostgreSQL's regex engine; no such characters in this file. NUL cannot be stored at all.
        private const string Control = @"[\u0001-\u001F\u007F]";
        private const string ControlExceptLines = @"[\u0001-\u0008\u000B\u000C\u000E-\u001F\u007F]";
        private const string Hidden = @"[\u200B-\u200F\u202A-\u202E\u2060-\u2069\uFEFF]";

        private static string Text(string pattern) => "'" + pattern.Replace("'", "''") + "'";
        private static string Like(string column, string pattern) => $"\"{column}\" ~ {Text(pattern)}";
        private static string Each(string column, string pattern, int max) =>
            $"cardinality(\"{column}\") <= {max} AND app_all_match(\"{column}\", {Text(pattern)})";
        private static string Enum<T>(string column) where T : struct, System.Enum =>
            $"\"{column}\" IN ({string.Join(", ", System.Enum.GetValues<T>().Select(v => Convert.ToInt32(v)))})";
        private static string Line(string column) => $"\"{column}\" !~ {Text(Control)}";
        /// <summary>A name people read: not empty, one line, nothing invisible in it.</summary>
        private static string Name(string column) =>
            $"btrim(\"{column}\") <> '' AND {Line(column)} AND \"{column}\" !~ {Text(Hidden)}";
        private static string Lines(string column) =>
            $"\"{column}\" !~ {Text(ControlExceptLines)} AND \"{column}\" !~ {Text(Hidden)}";
        private static string Date(string column) => $"\"{column}\" BETWEEN DATE '2000-01-01' AND DATE '2100-12-31'";

        public static void Apply(ModelBuilder model)
        {
            void Table<T>(params (string Name, string Sql)[] checks) where T : class => model.Entity<T>(e =>
            {
                var table = e.Metadata.GetTableName()!;
                e.ToTable(t =>
                {
                    foreach (var (name, sql) in checks) t.HasCheckConstraint($"CK_{table}_{name}", sql);
                });
            });

            // A check passes on NULL, so optional columns need nothing extra.
            Table<Tenant>(
                ("Name", Name("Name")),
                ("BrowserDomains", Each("BrowserDomains", Domain, BrowserDefaults.MaxDomains)),
                ("ExcludedApps", Each("ExcludedApps", App, 100)));

            Table<AppUser>(
                ("Roles", "cardinality(\"Roles\") BETWEEN 1 AND 5"),
                ("RolesKnown", $"\"Roles\" <@ ARRAY[{string.Join(", ", System.Enum.GetValues<Enums.UserRole>().Select(v => (int)v))}]"),
                ("Email", $"\"Email\" IS NOT NULL AND {Like("Email", Email)}"),
                ("DisplayName", Name("DisplayName")));

            Table<Client>(
                ("Name", Name("Name")),
                ("ClientNumber", Like("ClientNumber", ClientNumber)),
                ("KvkNumber", Like("KvkNumber", Kvk)),
                ("VatNumber", Like("VatNumber", Vat)),
                ("EmailDomains", Each("EmailDomains", Domain, 50)),
                ("FolderPatterns", Each("FolderPatterns", Folder, 50)));

            Table<ClientContact>(
                ("Name", Name("Name")),
                ("Email", Like("Email", Email)),
                ("Phone", Like("Phone", Phone)));

            Table<ServiceType>(
                ("Name", Name("Name")),
                ("ChargeBasis", Enum<Enums.ChargeBasis>("ChargeBasis")));

            Table<ServicePrice>(
                ("ValidFrom", Date("ValidFrom")),
                ("StandardMinutes", "\"StandardMinutes\" BETWEEN 1 AND 10000"),
                ("HourlyRate", "\"HourlyRate\" BETWEEN 0 AND 10000"),
                ("FixedFee", "\"FixedFee\" BETWEEN 0 AND 1000000"));

            Table<Dossier>(
                ("TaxYear", "\"TaxYear\" BETWEEN 2000 AND 2100"),
                ("Deadline", Date("Deadline")),
                ("ChargeBasis", Enum<Enums.ChargeBasis>("ChargeBasis")),
                ("Status", Enum<Enums.DossierStatus>("Status")),
                ("Notes", Lines("Notes")));

            Table<ActivityEvent>(
                ("Source", Enum<Enums.ActivitySource>("Source")),
                // One second of room: the database rounds both times to microseconds.
                ("EndedAt", "\"EndedAt\" >= \"StartedAt\" AND \"EndedAt\" - \"StartedAt\" <= INTERVAL '24 hours 1 second'"),
                ("ContentHash", Like("ContentHash", Sha256)),
                ("Text", $"({Line("App")}) AND ({Line("Title")}) AND ({Line("Reference")})"),
                ("Signals", Each("Signals", Signal, 20)));

            Table<Suggestion>(
                ("EndedAt", "\"EndedAt\" >= \"StartedAt\""),
                ("Minutes", "\"Minutes\" BETWEEN 1 AND 1500"), // a day of 25 hours when the clock goes back
                ("Confidence", "\"Confidence\" BETWEEN 0 AND 1"),
                // An upper limit on amounts as well: PostgreSQL counts NaN as larger than every number.
                ("SuggestedCharge", "\"SuggestedCharge\" BETWEEN 0 AND 9999999999.99"),
                ("Status", Enum<Enums.SuggestionStatus>("Status")));

            Table<CapturePause>(
                ("EndsAt", "\"EndsAt\" >= \"StartedAt\""));

            // Not empty, and not the directory of personal accounts.
            Table<MicrosoftDirectory>(
                ("DirectoryId", "\"DirectoryId\" NOT IN ('00000000-0000-0000-0000-000000000000', '9188040d-6c67-4c5b-b112-36a304b66dad')"));

            // Every value ASP.NET Data Protection encrypts starts with these characters: a readable token does not fit.
            Table<MicrosoftConnection>(
                ("AccountName", Name("AccountName")),
                ("Tokens", $"char_length(\"Tokens\") <= 200000 AND {Like("Tokens", "^CfDJ8[A-Za-z0-9_-]+$")}"));

            Table<ForgottenAppointment>(
                ("KeyHash", Like("KeyHash", Sha256)));

            Table<AttributionMemory>(
                ("KeyHash", Like("KeyHash", Sha256)),
                ("Count", "\"Count\" >= 1"));

            Table<TimeEntry>(
                ("ActualMinutes", "\"ActualMinutes\" BETWEEN 1 AND 1440"),
                ("WorkDate", Date("WorkDate")),
                ("ChargeBasis", Enum<Enums.ChargeBasis>("ChargeBasis")),
                ("Status", Enum<Enums.TimeEntryStatus>("Status")),
                ("ChargedAmount", "\"ChargedAmount\" BETWEEN 0 AND 9999999999.99 AND (\"IsBillable\" OR \"ChargedAmount\" IS NULL)"),
                ("Description", Lines("Description")),
                // The status and who did it belong together. Who may approve or return whose time, the owner's
                // own included, is in the row policy time_update: it knows the roles, the teams and the firm's setting.
                ("Confirmed", "(\"Status\" IN (0, 4)) = (\"ConfirmedAt\" IS NULL)"),
                ("Approved", "(\"Status\" IN (2, 3)) = (\"ApprovedByUserId\" IS NOT NULL) AND (\"Status\" IN (2, 3)) = (\"ApprovedAt\" IS NOT NULL)"),
                ("ReturnNote", $"btrim(\"ReturnNote\") <> '' AND {Lines("ReturnNote")}"),
                ("Returned", "num_nonnulls(\"ReturnNote\", \"ReturnedByUserId\", \"ReturnedAt\") = CASE WHEN \"ReturnedAt\" IS NULL THEN 0 ELSE 3 END AND (\"Status\" <> 4 OR \"ReturnedAt\" IS NOT NULL)"),
                ("Exported", "(\"Status\" = 3) = (\"ExportId\" IS NOT NULL)"));

            const string counts = "\"Unchanged\", \"TimeChanged\", \"DossierMissing\", \"DossierChanged\", \"ClientMissing\", \"ClientChanged\", \"Split\", \"NotWork\", \"SuggestedMinutes\", \"BookedMinutes\", \"CorrectedMinutes\", \"NoClientMinutes\", \"Open\", \"Days\", \"DaysFinished\"";
            Table<ReportWeek>(
                ("Monday", $"{Date("Monday")} AND EXTRACT(ISODOW FROM \"Monday\") = 1"),
                ("Source", Enum<Enums.ReportSource>("Source")),
                ("Counts", $"LEAST({counts}) >= 0 AND \"DaysFinished\" <= \"Days\""),
                // Numbers about a few people are numbers about a person.
                ("People", $"\"People\" >= {PilotReportLimits.MinPeople} OR (\"People\" = 0 AND \"Source\" = 0 AND GREATEST({counts}) = 0)"));

            Table<FeeUse>(
                ("Minutes", "\"Minutes\" BETWEEN 1 AND 1440"));

            Table<Device>(
                ("Name", Name("Name")),
                ("Kind", Enum<Enums.DeviceKind>("Kind")),
                ("SecretHash", Like("SecretHash", Sha256)));

            Table<DeviceEnrolmentCode>(("CodeHash", Like("CodeHash", Sha256)));
            Table<Team>(("Name", Name("Name")));
            Table<UserSession>(("ExpiresAt", "\"ExpiresAt\" > \"CreatedAt\" AND \"ExpiresAt\" <= \"CreatedAt\" + INTERVAL '12 hours 1 minute'"));
            Table<Microsoft.AspNetCore.Identity.IdentityUserPasskey<Guid>>(
                ("CredentialId", "octet_length(\"CredentialId\") BETWEEN 1 AND 1023"),
                ("Name", "char_length(\"Data\" ->> 'Name') BETWEEN 1 AND 100"));
            Table<AuditEvent>(
                ("Action", "\"Action\" IN ('Created', 'Updated', 'Deleted')"),
                ("Seq", "\"Seq\" >= 1"),
                ("Hash", Like("Hash", Sha256)));
        }
    }
}

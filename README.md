# Midiora (Maentl)

Automated time capture and billing suggestions for Dutch tax firms.
ASP.NET Core 10 API + PostgreSQL, React 19 SPA.

## Run locally

### Everything in Docker, web app with Vite

```powershell
Copy-Item .env.example .env   # then fill in the passwords in .env
docker compose up --build
```

```powershell
cd Maentl.SPA; npm ci; npm run dev
```

Open http://localhost:5173. The dev server forwards `/api`, `/bff`, `/connect` and `/hubs` to the API on
http://localhost:8080, so the browser only ever talks to one origin.

The demo users exist only on your own computer: a build for a server does not hold the code that makes them
(`DevTools` in `Maentl/Maentl.WebApi.csproj`; `ProductionBuildTests` and GitHub check it).

Demo users (created when `DEMO_USER_PASSWORD` is set in `.env`, all with that password):

| User | Firm | Role |
| --- | --- | --- |
| alice@firm-a.example | Demo Firm A | Consultant |
| bob@firm-a.example | Demo Firm A | Manager, leads team "Tax A" with Alice in it |
| sam@firm-a.example | Demo Firm A | Assistant |
| paula@firm-a.example | Demo Firm A | Partner |
| adam@firm-a.example | Demo Firm A | Firm admin |
| petra@firm-a.example | Demo Firm A | Partner and firm admin |
| carol@firm-b.example | Demo Firm B | Firm admin |

The first sign-in asks you to set up an authenticator app; MFA is mandatory.

If you change `.env` passwords after the database was created, recreate it: `docker compose down -v`.

### API from your IDE, database in Docker

```powershell
docker compose up -d db
dotnet user-secrets set "ConnectionStrings:DefaultConnection" "Host=localhost;Port=5432;Database=maentl;Username=maentl_app;Password=<APP_DB_PASSWORD>" --project Maentl
dotnet user-secrets set "ConnectionStrings:MigrationConnection" "Host=localhost;Port=5432;Database=maentl;Username=maentl;Password=<POSTGRES_PASSWORD>" --project Maentl
dotnet user-secrets set "Seed:DemoPassword" "<DEMO_USER_PASSWORD>" --project Maentl
dotnet run --project Maentl
```

### A demo

`.\scripts\demo.ps1 start` runs a separate copy with one made-up firm and a week of work, here or on a server: see
[demo/README.md](demo/README.md), with a script to show it in 5 minutes.

## Security model (summary)

- **Sign-in**: ASP.NET Core Identity (PBKDF2 password hashing) with mandatory TOTP MFA; each code works once (`SingleUseAuthenticatorProvider`). A password-only session can only reach the MFA setup endpoints.
  On the **Security** page people can add passkeys (WebAuthn, built into ASP.NET Core Identity) and then
  sign in without password or code. Passkeys work only on the configured site and always with the
  device's own check (fingerprint, face or PIN). The authenticator app stays on as the way back in.
- **Guessing** (`GuessLimit`): 5 wrong passwords per person and place, 30 per person from everywhere, 5 wrong
  codes per person, then 15 minutes of waiting. Tries count before they are looked at, so many at once do
  not slip through. A stranger's wrong passwords do not lock the person out elsewhere, and a passkey always
  works. The counters are in memory, per API instance. Every refused sign-in gives the same answer after
  checking one password, so neither text nor time shows who has an account. Per connection (an IPv4 address,
  or an IPv6 /56) there are 300 sign-in requests (a password and a code are two) and 300 device tokens a minute (`RateLimits:AuthPerMinute`,
  `RateLimits:DevicesPerMinute`); that needs the right `Proxy:TrustedNetworks`.
- **Passwords**: at least 12 characters and not easy to guess (`EasyPasswords`): common words, own names,
  years, rows of keys and repeats hardly count. Nothing is looked up outside the server.
- **Tokens**: only paired devices get one (15 minutes, only for sending activity). A session or password
  cannot be turned into a token; there is no authorize endpoint and there are no refresh tokens.
- **Names**: two people in a firm cannot have the same name (capitals and extra spaces aside; deactivated people count), because lists,
  teams and the export show only the name. Another firm's people do not count and are never mentioned.
- **Invitations**: a firm admin invites someone on the **People** page and passes the link on (there is no
  e-mail yet). It works once, for 3 days; a newer invitation, the first password or a deactivation ends it,
  and the key sits after the `#`, so it reaches no log. Someone who already has a password cannot be
  invited again: together with an MFA reset that would let an admin sign in as a colleague. A forgotten
  password therefore has no self-service way back yet.
- **Step-up**: changing users, teams or firm settings, revoking a colleague's device and adding or
  removing a passkey need a second factor from the last 5 minutes (`[RequireStepUp]`,
  `Maentl/Auth/StepUp.cs`). Signing in counts. Otherwise the API answers 403 with code
  `step_up_required`, and the web app asks for a code or passkey and sends the request again. The time is in
  the cookie, so a copy of the cookie taken earlier does not get it. Your own device you revoke at once.
- **Web session**: one `__Host-maentl` cookie, HttpOnly, Secure, SameSite=Strict, 30 min idle,
  12 h absolute. No tokens in the browser. State-changing requests must send `X-CSRF: 1`.
  Each session is a row in `UserSessions`; signing out deletes it, which also ends a copied cookie,
  tokens that came from the session and its live connections.
- **Desktop app / extension**: paired with a one-time code (see Devices below). Each device has its
  own secret, stored only as a hash, and exchanges it for 15-minute access tokens that can only send
  activity. Revoking a device or deactivating its user stops it at its next request.
- **Tenant isolation**: every business table has `TenantId`; EF Core query filters add it to every
  query, and PostgreSQL row-level security enforces it again underneath. The API connects as the
  restricted role `maentl_app`, which cannot bypass RLS or change the schema.
- **Personal rows**: activity, suggestions, pauses, the Microsoft 365 connection and what the inbox learned open only for their owner, also in
  the database: row-level security compares `UserId` with the signed-in user (`app.user_id`). Nothing is
  exempt; the retention job works as each person in turn. Time entries: your own, plus others' confirmed
  time if you lead them or are a partner. You change only your own drafts and returned entries. What anyone does to
  someone else's entry is approve it, return it with a note or, as a partner, export it; never change it. The database function `app_time_people()` repeats the rules of
  `TimeScope.cs`; `DatabaseRulesTests` fails when the two differ.
- **Taking access away**: every request checks the session's security stamp in the database
  (`Maentl/Auth/SessionGuard.cs`). A role change, deactivation or new MFA key ends that person's browser
  sessions and live connections at once. After a role change they sign in again.
- **Two requests at the same moment** (`BL/NamedLock.cs`): work that first looks and then changes takes a named lock
  in the database, so the second request waits and looks again. Changes to a firm's people go one after another, and
  whether the caller is still an admin is checked once it is their turn: two admins who remove each other cannot leave
  the firm without one. One person has one open pairing code.
- **Cross-firm links**: foreign keys include `TenantId` (`(TenantId, Id)`), so even the database owner
  cannot attach firm A's time to firm B's dossier.
- **Authorization**: an endpoint without a rule of its own is closed. Code checks a permission, never
  a role; roles are bundles of permissions (`BL/Access/RolePermissions.cs`) and a person can hold
  several. Employees do their own work; assistants also edit clients and dossiers; managers also see
  and approve the confirmed time of the teams they lead; partners also set services and rates, see
  the whole firm's confirmed time and export it. Firm admins manage users, devices
  and settings and read the audit log, but see nobody's time unless they also hold a work role (the
  audit log hides what is in a time entry from them). Permissions are read from the database on every
  request, so a role change or deactivation counts at once. Nobody changes their own roles.
  Activity, suggestions and drafts are visible only to their owner.
  `PermissionMatrixTests` tries every endpoint as every role; a new endpoint must be added there.
- **Teams and approval** (`BL/Access/TimeScope.cs`): firm admins make teams and pick the leads
  (the **Teams** page), but cannot change a team they are in themselves. Approval goes up a
  level and never to yourself: a lead approves the members, a partner approves leads, other partners
  and people nobody leads. A manager without a team sees nobody's time.
- **Returns, totals and export**: an approver returns entries with a note; the owner corrects or confirms
  them again, and sees who returned, approved or exported their time. **Team week** and **Firm overview**
  hold totals of confirmed time only, so a draft and an empty day look the same. **Export** (partners,
  step-up, 10 an hour) sends approved time as CSV straight to the browser, marks it so the next file
  does not hold it again, and is in the audit log. The server keeps no copy.
- **Integrity**: amounts are always worked out on the server. Confirmed time cannot be changed or
  deleted (only returned to its owner first), and `AuditEvents` is append-only. Both rules are enforced by database triggers, not only by
  the API. The API's database role may only read and add audit events, in the name of the signed-in user.
- **Audit chain**: the database numbers each audit event per firm and stores a SHA-256 over the event and
  the hash before it, so a changed or removed event breaks the chain. Once a day `AuditAnchorWorker`
  checks every firm and writes the last number and hash to a file outside the database
  (`Audit:AnchorFile`); a log that was shortened or rewritten as a whole no longer fits it. A broken log
  is logged as critical. Firm admins can check their own log: `GET /api/audit/verification`, also shown on the **Audit log** page. Exports (CSV, step-up) are in the log themselves.
- **Input at the door**: every field accepts only its expected shape, enforced on the API's request
  types and query parameters (`DTO/Validation.cs`). Examples: a tax year is 2000–2100, a KvK number
  is 8 digits, money has at most 2 decimals, enum values travel as names only, and date ranges are in
  order and at most 400 days. Names and notes refuse control characters and invisible
  text-direction marks. The web app mirrors the rules while you type (`src/lib/inputRules.ts`) and
  shows readable messages. Oversized sign-in input fails like a wrong password, before it reaches
  the password hasher. The CSV import applies the same shapes. A list in a request type needs
  `[NoNullItems]`, as JSON may hold `null` in it; `DeserialisationTests` checks that.
  Fields a request type does not have are ignored; `ServerAttackTests` checks that no request can set
  what the server decides (firm, owner, status, amounts).
- **Ids of others**: `ServerAttackTests` calls every address that holds an id with those of another firm and of a
  colleague, and fails when a new address with an id is not on its list.
- **Data never chooses the type**: JSON is read into fixed types. `DeserialisationTests` fails when code uses a
  reader that takes a type name from the data (such as `BinaryFormatter` or `TypeNameHandling`).
- **Values in the database** (`Maentl.SQL.Repository/ValueChecks.cs`): PostgreSQL checks the same shapes
  again (minutes, amounts, dates, KvK and VAT numbers, names, statuses), so a bug or an import cannot
  store nonsense. A changed pattern in `DTO/Contracts.cs` needs the same change there, with a migration.
- **SQL injection**: values reach the database only as parameters. `RawSqlTests` fails the build when
  application code runs a string as SQL.

## Domain

| Concept | What it is |
| --- | --- |
| Client | Client number, name, KvK, VAT, mail domains, folder patterns, contacts |
| Service | Catalogue item with a charge basis and one or more prices |
| Service price | Standard time, hourly rate and standard fee from a date on. Work is charged at the price of its work date |
| Charge basis | Hourly, Standard, At least standard, Standard + extra time or Included, see [Charging](#charging) |
| Internal category | A service marked internal (training, office work, sales, management): never billed, never on a dossier |
| Dossier | One client + service + tax year, with deadline and status |
| Activity event | Raw signal from the desktop app, extension, mail or calendar (personal), with identifiers found on the device |
| Device | A paired desktop app or browser extension of one user; revocable |
| Suggestion | Proposed time and charge built from activity; the user accepts or rejects it, nothing is submitted automatically |
| Time entry | Draft → Confirmed → Approved by a team lead or partner → Exported. From Confirmed it can be Returned with a note: the owner corrects it or confirms it again |
| Audit event | Who changed what, with before and after values |

### Crafted input: regex time limits and file sizes

C# checks every array access, so input cannot overflow a buffer. What crafted input can still do is keep a
thread busy or fill memory. Two rules guard against that, and tests fail when new code breaks them:

- **Every regular expression is a `[GeneratedRegex]` with `RegexTimeout.Milliseconds`** (`DTO/Validation.cs`).
  Text made to make a pattern backtrack ends in a timeout (a 400 from the API) instead of a hung thread.
  `new Regex(...)` and the static `Regex.IsMatch(...)` style are not used outside tests; `InputLimitsTests`
  (backend) and `DocumentReaderTests` (tray app) find any regex without the limit. Libraries get a one-second
  default at startup. The web app and extension run their patterns in the browser, which has no time limit:
  keep patterns simple there (no nested repetition such as `(a+)+`) and check the length first.
- **Every reader of files from outside caps what it keeps**, whatever the file says about itself: the upload
  size, unpacked size per part, rows, columns, characters per cell (Excel's own 32,767) and text in total.
  Text is read in small pieces, so one enormous value is refused or cut off before it is held whole. XML from
  outside is opened with `DTO/SafeXml.cs` only. Messages quote at most 100 characters of a file. A new file
  format gets the same treatment, a test with a small file that unpacks to something huge, and a place in
  `DamagedFileTests`.
- **The tray app reads documents in a second process of its own** (`DocumentProcess.cs`: `Midiora.exe
  --read-document`), with at most 10 seconds and 512 MB. A PDF can overflow the stack, which no program can
  catch; now it ends only that process. One document at a time, each file version at most once.

`DamagedFileTests` (backend and tray app) feed thousands of damaged files to every reader, the same ones at each
run. For a longer hunt with new files, set `MAENTL_FUZZ_MINUTES` and `MAENTL_FUZZ_KEEP` (a folder for what it finds).

### Client import

Assistants, managers and partners can import clients from CSV (`;` or `,`, UTF-8 or Latin-1) or Excel `.xlsx` on the
Clients page. The template is at `/api/clients/import/template`. One row per contact; rows with
the same client number are merged. The file is always checked first (dry run) and the result is shown
per row before anything is saved. The import adds and updates; it never deletes. BSN columns are ignored,
and rows that contain a BSN are refused.

### Devices and capture

1. In the web app, **Devices → Pair a device** shows a one-time code (8 characters, no 0/O or 1/I,
   valid 10 minutes).
2. The desktop app or extension sends it to `POST /api/devices/enrol` and receives `tenantId`,
   `deviceId` and `deviceSecret` once. It keeps them in protected storage (Windows DPAPI, extension
   storage).
3. It gets access tokens from `POST /connect/token` with
   `grant_type=urn:midiora:params:oauth:grant-type:device_credential`, `client_id` (`maentl-desktop`
   or `maentl-extension`) and the three values. A token has only the `ingest` scope.
4. With the token it calls `POST /api/ingest/activities` and `GET /api/ingest/session`. Every other
   endpoint refuses device tokens.

Rules on what a device may send:
- A desktop device sends Desktop, Call or Manual activity; an extension sends Browser activity only.
- Document and mail text is read only on the device. What is sent is metadata (app, title, path, times)
  plus `signals`: identifiers found locally, as `kind:value` (`client`, `kvk`, `vat`, `domain`,
  `email`, `name`, `dossier`).
- BSNs never get in: a signal containing one is refused, and BSN-like numbers in titles and paths are
  replaced with `[bsn]` (the clients strip them first; the server is the second line).
- Firm admins see and revoke every device of the firm; users see and revoke their own.

### Security headers and request smuggling

`Maentl/Infrastructure/HttpHardening.cs`; tests over raw sockets in `HttpHardeningTests.cs`.

- **One server for page and API.** The container image contains the built web app and the API serves it
  (`http://localhost:8080` locally). Both get the same headers, and there is no second server that could
  read a request differently. `npm run dev` on port 5173 is for development only and has no CSP.
- **Headers** on every response, errors included: a CSP without any inline or foreign code and with
  Trusted Types, no framing, no-sniff, no referrer, `no-store` unless a file says otherwise, and HSTS
  outside development. An inline script or style, or a call to another host, does not work: keep it that way.
- **Ambiguous requests** get a 400 and the connection is closed: two body lengths, a `Content-Length` that
  is not only digits, any `Transfer-Encoding` but `chunked`, lines ending in a bare LF, a body on GET or
  DELETE, an upgrade anywhere but the live updates. Each is a warning in the log: our clients never do this.
- **Other websites** (`Maentl/Infrastructure/SiteOrigins.cs`): none may use the API. `Cors:AllowedOrigins` is only for
  exceptions, as whole addresses; with `*`, `null` or a wildcard in it the server does not start. The live updates open
  only for our own page, because CORS does not apply to a WebSocket and the session cookie does travel along from another
  subdomain. This needs the `Host` header as the browser sent it, so a proxy must pass that on.
- **In a real browser**: `BrowserAttackTests` opens every page with text that is code in the fields, misleading addresses
  and spoiled answers. New pages are found by themselves; add new text fields to `FillAsync`.
- **Required outside development:** `AllowedHosts` (the web app's host name, no wildcard).
- **Behind a proxy or WAF:** set `Proxy:TrustedNetworks` (for example `10.1.2.0/28`) to that proxy only;
  without it `X-Forwarded-*` is ignored. Choose one that refuses ambiguous requests itself, does not turn
  HTTP/2 into HTTP/1.1 without checking lengths and header characters, and allows upgrades only on `/hubs`.

### Retention of raw activity

Raw captured activity is deleted automatically once it is older than the firm's retention period:
60 days by default, 7 to 365 days, set by a firm admin under **Firm settings → General**
(`PUT /api/firm/settings`; everyone can read it with `GET`). The database refuses values outside
that range.

- `RetentionWorker` runs 5 minutes after start and then every 24 hours (`Retention:FirstRunDelay`,
  `Retention:Interval`). It works as each firm in turn, so row-level security applies.
- It deletes activity older than the period, and suggestions from that time unless a time entry was
  made from them; those are kept without their links to the deleted activity.
- Confirmed time entries are business records and are never deleted by it.
- Each run that deletes something writes the counts (never the content) to the audit log, as
  `system:retention`. Changing the period is audited too.
- Ingest does not store activity that is already past the period (a device that was offline a long
  time); the batch result counts it as `expired`.

### A new firm

Whoever runs the server makes a firm, with a command on that server. No endpoint does it (`Maentl/Commands/FirmCommands.cs`):

```powershell
docker compose exec api dotnet Maentl.WebApi.dll new-firm --name "Firm name" --admin-email name@firm.nl --admin-name "First Last"
```

From the code it is `dotnet run --project Maentl -- new-firm ...`. It needs the settings of the web server, does its work and stops.

- It shows an invitation link for the first admin: works once, for 3 days, not stored. Pass it on over a channel only they read.
- `--partner` also makes this admin a partner, for a firm of one person: nobody can give themselves a role later.
- Lost or too late: `invite-again --admin-email name@firm.nl`. Only while nobody in that firm has set a password; after that the
  firm invites its own people, so whoever runs the server has no way in through this command.
- The link starts with the first of `Passkeys:Origins`, or else `https://` and `Passkeys:ServerDomain`.
- The firm starts empty, with the standard retention and business sites. The admin invites people under Firm settings; a partner
  adds services and rates. The firm's own audit log shows that `system:operator` made it.

### Setting up and the first day

- **Set up your firm** (`/setup`, for firm admins and partners) lists the steps in order, with a button to the page of each step or
  who does it instead. It is in the sidebar with the number of steps to go, until the firm has a partner, a service, a client, a
  dossier and one connected device. After that the page still works at its address.
- **Your first day** is a card above the inbox of everyone who does client work. It goes away once they have connected a device (or
  have captured activity) and confirmed time. **Hide** is remembered in that browser only.

Nothing is stored about the steps: `BL/Firms/SetupService.cs` works them out from the data, so a step cannot be ticked while it is
not done. `GET /api/setup/firm` gives totals and yes or no, never who; only a firm admin also gets how many invitations are unused.
`GET /api/setup/me` is about the caller only. The steps and their texts are in `Maentl.SPA/src/lib/setup.ts`.

### A firm with one partner

A partner's time is approved by another partner. With only one active partner nobody can, so a firm admin
can turn on **Firm settings → General → The only partner may approve their own time** (off by default, needs a fresh
second factor). It works only while that partner is the only active one, in `TimeScope.cs` and in the
database alike. Each use is in the audit log as "Partner approved their own time".

### My data and privacy

The **My data and privacy** page (My account, and a link in the inbox; everyone; `/api/my-data`) is always about the signed-in user, never about someone else:

- **Pause** for 15 minutes, an hour or until resumed, on all devices at once (`CapturePauses`). The tray
  app and the extension ask once a minute and stop. The server also cuts away whatever falls inside a
  pause, whenever it arrives, and counts it as `paused`. A pause is a personal row: it is in no
  audit log and nobody else can see it. It is deleted with the activity of that time. A pause set in the
  web app is resumed there; a pause set on a device covers that device only.
- **Delete** one captured block, or a whole day (`DELETE /api/activities?from&to`). Open suggestions made
  from it go too, and the day is worked out again from what is left. Booked time stays, without its
  link to the deleted activity.
- **Clear what the inbox learned** (`DELETE /api/my-data/learned`): all of the user's `AttributionMemories` at once. Open
  suggestions that came from them are worked out again without them; booked time and suggestions the user split stay.
  Like deleting activity it is in no audit log. The inbox learns again from the next booking.
- **Who sees my time**: who leads the user and which partners see confirmed time (from `TimeScope`), and
  who approved, returned or exported it (from the audit log). Looking is not recorded, and the page says so.

### Timesheet inbox (suggestions)

The **Inbox** page turns a day's captured activity into suggested time. Opening a day (or **Refresh**)
calls `POST /api/suggestions/build?day=…`; nothing is booked until the user confirms.

1. **Timeline** (`BL/Suggestions/Timeline.cs`): the sources are merged into one timeline without
   overlaps. The most specific source wins: a call or meeting over the screen, the extension's page
   over the tray app's "Chrome is in front". Mail is not on the timeline. Days are Dutch days
   (Europe/Amsterdam).
2. **Rules** (`Attribution.cs`): each stretch gets a client from the signals and the title or address,
   with a fixed confidence per rule: client number 0.95, KvK/VAT 0.9, contact or client folder 0.85,
   domain 0.75, name 0.7, client number or name in the title 0.6. Rules that agree add up; a second
   client that fits as well halves the confidence. The dossier is the client's only open one, else the
   one whose year and service are in the titles, else the nearest deadline.
   **Learned** (`Learning.cs`): when the user books a suggestion to a dossier, the inbox remembers the
   title (without the app name) and address (without query string) of what they spent 2+ minutes on,
   for that user and client, as SHA-256 hashes only (`AttributionMemories`, tenant RLS). Next time the
   same document or page counts as evidence: booked once 0.65, twice 0.75, three times or more 0.8,
   with the reason "You booked this to … before". The last word counts: moving a draft (or a returned entry) to
   another client replaces what it taught, and deleting a draft takes it back, as long as the captured activity
   is still there. A key booked to several clients (under 75% for one)
   says nothing, so generic portal pages cancel out. Memories unused for a year are deleted by the
   retention job, and the user can clear them all at once (My data and privacy).
3. **Planner** (`SuggestionPlanner.cs`): one suggestion per stretch of work for one client (breaks up
   to 5 minutes joined, never counted); a glance elsewhere under 2 minutes stays with the client.
   Business-site browsing (pages the extension recorded in detail) of up to 15 minutes between work
   for the same client goes to that client as a guess (0.45, "Business site between work for …"); a
   suggestion with such a guess in it scores at most 0.7, so it is never confirmed in bulk. Work
   without a client is suggested too, so the user can book it. The amount shown is what
   accepting it would charge; with the basis Standard none is shown, as that fee belongs to the task.

Per suggestion the user can **Confirm** (final time entry at once), **Save as draft**, change the
dossier or internal category and the minutes, **Split** off minutes into a second suggestion, or mark it
**Not work**. Rebuilding a day replaces only open suggestions that no longer fit; accepted, rejected
and split ones stay, and their time is not suggested again. Deleting a draft puts its suggestion back.
Suggestions are personal like activity: managers see confirmed time only.

**My accuracy** (`/my-accuracy`, `Accuracy.cs`) shows someone how good their own suggestions were: what they
corrected when booking, and, with a file of their own notes (date, from, to, client), which time went to the
wrong client, to no client, or was missed. It compares the original suggestions, not the corrected ones. The
notes are read in memory for that one request and never stored. Nobody else, partners included, can ask for it.

**Pilot report** (`/reports/pilot`, `PilotReport.cs`) shows partners how suggestions ended in the whole firm, per
week and per source. Off until a firm admin switches it on (Firm settings → General); only whole weeks after that count, and
switching it off deletes them. Rules that keep it anonymous, all tested:

- Nothing about fewer than 5 people who decided on suggestions; the `ReportWeeks` table refuses such a row itself.
- A source used by fewer than 5 people goes into "other", with another source if needed, so subtracting finds nobody.
- The nightly job counts a week once, 10 days after its Monday, and never again: a changed number would show what one
  person did in between. It works as each person in turn, like retention, and runs before it. Activity must be kept
  for at least 14 days.

**"This is wrong"** is a button on a suggestion for the pilot. It is **off** unless switched on, and off means gone: no
button, and the server has no such address. On: set `WRONG_SUGGESTION_BUTTON=true` in `.env` and run `docker compose up -d api`
(without Docker: `Features__WrongSuggestion=true` and `Features__WrongSuggestionFile`, the file for the counts). Off: `false`,
and the same command. The person picks a reason from a list and sees what is sent. Kept is one number per reason and source
for the whole server, in a file (`/data/wrong-suggestions.json`), never who, which firm, when or about what, and nothing in the
database. One suggestion counts once a day, at most 100 a day per person (kept in memory, so for one API instance).

To take it out for good, remove `Maentl/Features/WrongSuggestions.cs`, `Maentl.SPA/src/components/WrongSuggestion.tsx`,
`WrongSuggestionTests.cs` and the counts file on the server, and then every line this still finds (a handful of single lines).
There is no migration and no API client to redo:

```powershell
git grep -n -i -E "wrong_?suggestion|Maentl\.Features|string\[\] Features|features: string"
```

The inbox is **live**: after a device sends activity, the API tells that user's open browser tabs which
days changed (SignalR, `/hubs/work`, message `activityChanged` with only the days, never content), and
the inbox rebuilds the day on screen after 5 quiet seconds. Messages go to a per-user group, never the
whole firm. The hub needs a full browser session (MFA); device tokens and unfinished sign-ins are
refused, and a connection closes when the session it was opened with expires. A suggestion becomes at most
one time entry (unique index), and changes to one user's inbox are serialised with an advisory lock.

### Microsoft 365

A firm's own Microsoft 365 can be connected for calendar and sent mail details (`BL/Microsoft365`,
`Maentl/Auth/MicrosoftIdentity.cs`, with Microsoft's library MSAL). `Maentl/Auth/MicrosoftGraph.cs` holds the only two
requests to Microsoft Graph, `BL/Microsoft365/MicrosoftDay.cs` decides what is stored of the answer.

1. A **firm admin** switches it on under Firm settings → Microsoft 365, for one directory (tenant) id: the firm's own (step-up).
2. The **firm's IT** opens the approval link once. Microsoft's default no longer lets people approve calendar or mail
   access themselves. Approving gives Midiora no token.
3. **Each person** connects their own account on My data and privacy, or doesn't. A stolen token opens one person's data.

- **Permissions**: `Calendars.ReadBasic` and `Mail.ReadBasic`, delegated. A token that can do less *or more* is refused.
- **Sign-in**: only at the firm's own directory, never `common`. Authorization code with PKCE; Midiora proves itself with a
  certificate, not a secret. The code comes back after the `#`, so it reaches no log, and counts only in the browser of
  the person who started, within 10 minutes, once.
- **Tokens** are encrypted per person with the keys of `DataProtection:Certificate`; the database refuses a value that is not
  encrypted. They are never in the audit log or in an answer of the API.
- **Withdrawing**: every connection hangs on the firm's row in `MicrosoftDirectories`. Switching off deletes that row, and
  the database deletes all connections with it. Someone who disconnects, is deactivated or only configures the firm from now
  on loses theirs at once too. Microsoft offers no way for an app to end its own token there; the firm's IT can remove Midiora
  under Enterprise applications.
- **Calendar**: read when someone opens a day in their own inbox, never by a background job, and at most once per half minute.
  Counted: finished appointments they organised or accepted. Private ones are left out by Microsoft (filter) and again by
  us. Stored: time, title, and only those addresses that belong to a client. One without other people is stored only when it
  names a client. Deleting one leaves a hash (`ForgottenAppointments`), so it does not come back. When Microsoft is away
  the inbox still works and says what may be missing.
- **Sent mail**: read together with the calendar, only from Sent Items. Stored: subject, time and client addresses, and only of
  messages that are recognisably for a client; Microsoft does not show which mail is marked private. `MailTime` gives a message
  the measured Outlook time from shortly before its draft until it was sent, and no time when nothing was measured. A
  message that was filed in a folder later stays; a deleted one does not come back.
- Firm admins do not see on the settings page who connected. The audit log does show it.

Register Midiora once at Microsoft (Entra admin center, App registrations):

- Supported accounts: any organizational directory (multitenant). Platform **Web**, with redirect addresses
  `https://<web app>/microsoft365` and `https://<web app>/microsoft365/approved`
  (locally `http://localhost:8080/...`).
- API permissions: Microsoft Graph, delegated, `Calendars.ReadBasic` and `Mail.ReadBasic`. Remove `User.Read`.
- Certificates & secrets: upload the `.crt`; no client secret. Make it like the one below, with its own name.

Then set `Microsoft365:ClientId`, `Microsoft365:RedirectUri` (the first address) and
`Microsoft365:Certificate:Path/Password`. Without a `ClientId` the feature is off; with a wrong setting the API does not
start. In Docker: put `microsoft365.pfx` in `certs/` and fill in `.env`.

## Charging

`Charge` in `BL/Work/TimeServices.cs` is the only place that works out an amount; a client or device never sends one.

| Basis | Amount |
| --- | --- |
| Hourly | actual minutes × hourly rate |
| Standard | the standard fee |
| At least standard | the standard fee, or actual minutes × hourly rate when that is more |
| Standard + extra time | the standard fee, plus the hourly rate for every minute above the standard minutes |
| Included | €0: a fixed price covers it |

- Without a standard fee, the standard minutes at the hourly rate are used.
- Minutes are never rounded or changed; the amount is rounded to the cent, half a cent up.
- **The standard fee counts for every time entry, or once per dossier** (`FeeOncePerDossier`, per service). Once: the
  first entry that is confirmed carries the fee, whoever made it. Extra time is counted over all the work together,
  so several sittings add up to what one long one would cost. Per dossier *and* service; a dossier covers a year, so
  a return per quarter needs the fee for every entry.
- **`FeeUses`** (`BL/Work/DossierFees.cs`) holds what confirmed entries used of a fee. People cannot see each other's
  time, so this table says that the fee was charged and for how many minutes, not by whom. Confirming takes a lock per
  dossier. When the entry with the fee is returned and then changed or deleted, the next entry that is confirmed gets
  the fee; amounts that were already confirmed stay.
- **Prices start on a date** (`ServicePrices`). Work is charged at the price of its work date. A date in the past is
  allowed and a date that already has a price corrects it; only a planned price can be taken back.
- **Confirming fixes the amount.** Drafts follow a price change until then. A returned entry that is confirmed
  again unchanged keeps its amount; one that is edited becomes a draft again.
- A price must have what its charge basis needs, for the service and for its open dossiers.

## Desktop tray app (Windows)

`clients/desktop` holds the tray app that captures desktop work:

| Project | What it is |
| --- | --- |
| `Midiora.Desktop.Core` | Segmenting, redaction, signal extraction, document reading, API client, encrypted queue. No Windows code; tested on any OS. |
| `Midiora.Desktop` | The tray app (.NET 10, WinForms): foreground window and idle time, DPAPI storage, menu, pairing and "See my data". |
| `Midiora.Desktop.Tests` | Unit tests for the core. |

Run it against the local stack:

```powershell
dotnet run --project clients/desktop/Midiora.Desktop
```

The tray icon asks for a pairing code: in the web app open **Devices → Pair a device** and type the
code. The address defaults to `http://localhost:8080` (plain HTTP is only accepted for this machine).

What it captures, once per second, with no hooks:
- the foreground app and window title, and idle time (2 minutes without input ends a block);
- for a **browser** only the app and the time, never the title: that is the page title, of any site, and
  the tray app cannot see the address. Page titles come only from the browser extension, which follows
  the firm's business sites. Browsers are known from `DTO/Browsers.cs`, plus the ones registered with
  Windows and `Capture:BrowserApps`. The server drops browser titles from a tray app too, for the
  browsers in `DTO/Browsers.cs`. One exception (`BrowserPdfs.cs`): when the title holds the name of a PDF
  in Windows' list of recently opened files, that file is recorded by its name and path, as in a PDF
  reader. Never for private windows or for files in the download and temporary folders (browsers list
  downloads by themselves). It needs Windows' recent files to be on and the file name in the title;
- the document behind the window, found through Windows' recent-files shortcuts (no COM, no hooks);
- identifiers in the document's first pages (default 2, `Capture:DocumentPages` 1–3, 0 for none): client number and
  name from folder names, labelled KvK numbers, VAT numbers, e-mail addresses and domains. The text
  itself is dropped right after; only these signals are sent.

What it never does: record keystrokes, screenshots or document text; record titles of private/incognito
windows; send BSNs (replaced with `[bsn]` before anything is stored); run while paused, locked or unpaired.

**Reading documents, on or off.** A firm admin can switch it off for the whole firm (Firm settings → General, `ReadDocuments`, on
by default, in the audit log); everyone sees on My devices which it is. Off: no document is opened, and what was found in one
before is no longer used. Its name and path still count. The tray app hears it at every sync and keeps it for when there is no
network. Until it has heard that reading is allowed, just after pairing for example, it reads nothing. The server cannot check
this: it sees identifiers, not where they were found. What was already found in a document before the switch stays on its block.

**Don't record a window** (tray menu, `PrivateWindows.cs`): a list of the windows used last; a ticked one is not recorded, not even the
time, and neither are its dialogs. Until the user takes the tick off, the window closes or Midiora stops: after a restart of
Midiora it must be ticked again. It counts from then on; earlier blocks can be removed in "See my data". The list is in
memory only, and nobody else can see it. It is about the tray app: in a ticked browser window the browser extension still records (the app says
so), and mail sent from a ticked Outlook window is still fetched when Microsoft 365 is connected. For a browser, a
private (incognito) window with a tick leaves nothing.

**Programs the firm never records.** A firm admin lists them under Firm settings → General, by process name (`signal` for
Signal.exe; `DTO/AppNames.cs` makes one spelling of it). Everyone sees the list on My devices. Nothing about them is kept, not
even the time:

- the tray app hears the list at every sync, once a minute, keeps it encrypted for when there is no network, starts no block for
  these programs, and removes what still waits before it sends anything;
- the server drops them as well (`excluded` in the answer), for an older tray app;
- it counts from then on: what was recorded before stays until it is deleted as usual;
- a browser cannot be on the list, because the extension would still record it: there the business sites decide.

`Capture:ExcludedApps` in `appsettings.json` adds programs for one computer. Apps from the Microsoft Store sit in a frame of
Windows (`ApplicationFrameHost`); the tray app takes the name of the program inside it.

Local data lives in `%LOCALAPPDATA%\Midiora` (installed: in the app's own folder, `%LOCALAPPDATA%\Packages\…\LocalState`), encrypted with DPAPI for the Windows user: the device
credential, activity waiting to be sent (kept while offline), the firm's list of programs, whether documents may be read, and a pause, which
so also holds after a restart. "See my data" shows today's blocks exactly as sent, and lets the user remove
blocks before they are sent. Unpairing, or the firm revoking the device, removes everything, and so does pairing.

Settings come only from `appsettings.json` next to the program, not from the command line or environment variables.
Waiting activity is removed only when Midiora itself refuses it with a reason; after any other answer it waits.
Windows' event log gets the app's own warnings, never a title, path or text of an error: keep it that way.

### Installer

`scripts/installer.ps1` makes one `.msix` file in `artifacts/installer`, with .NET inside, so a computer needs nothing else
(Windows 10 version 2004 or later, 64-bit). It installs for one user, needs no administrator once it is signed, and starts with Windows
from the first time it is opened; that is switched off in Windows' own settings. Uninstalling removes the local data too.

| For | Command | Updates |
| --- | --- | --- |
| Microsoft Store, which signs it | `-ServerAddress … -Name … -Publisher … -PublisherName …`, from Partner Center | by the Store |
| Own website, with a certificate (Certum) | `-ServerAddress … -Thumbprint … -UpdateAddress https://…` | Windows looks in that folder of the site |
| Trying it out (Windows 11, as administrator) | `-ServerAddress http://localhost:8090 -Unsigned` | none |

- The server address is filled in for the pairing window. Outside the test version only `https://` is accepted.
- Raise `<Version>` in `Midiora.Desktop.csproj` for every version that goes out.
- Changing `-Name` or the certificate's name makes it another app for Windows: people then install and pair again.
- GitHub makes an unsigned one at every push, to show that it still works. No certificate is kept there.

## Browser extension (Chrome, Edge, Firefox)

`clients/extension` is the browser extension: TypeScript, Manifest V3, no runtime dependencies. One
source is built twice: `dist/chrome` (Chrome and Edge) and `dist/firefox`.

```powershell
cd clients/extension; npm ci; npm test; npm run build
npm run test:browser   # the built extension in the installed Chrome, Edge and Firefox, about 1.5 minutes
```

Load it for testing:
- **Chrome / Edge:** `chrome://extensions` (or `edge://extensions`) → Developer mode → **Load unpacked** →
  `clients/extension/dist/chrome`.
- **Firefox:** `about:debugging` → This Firefox → **Load Temporary Add-on** →
  `clients/extension/dist/firefox/manifest.json` (removed again when Firefox closes).

Click the Midiora icon, type the address (`http://localhost:8080` locally) and a code from
**Devices → Pair a device**. The browser asks to allow that one address; the extension has no other
host access.

What it records, only while a browser window has focus and the user is active (2 minutes idle stops it):
- on the firm's **business sites** (Firm settings → General, set by a firm admin; each covers its subdomains):
  page title and address without query string or fragment, plus identifiers in the title (labelled
  KvK, VAT, e-mail addresses and domains);
- on every other site: only "Other browsing", without title or address;
- never: private/incognito windows (the extension is not allowed there), page content, keystrokes,
  screenshots, cookies, form data, history. There are no content scripts.

Permissions: `tabs` (title and address of the tab in front), `idle`, `storage`, `alarms`, and the one
Midiora host chosen when pairing. The popup shows the status, pause, the last five blocks of today and every block
not yet sent, which can be removed there; the whole day is under My data in the web app. Unpairing, or the firm revoking the browser, deletes everything stored.
Only Midiora's own "revoked" counts: any other answer, from a proxy or hotel network, leaves everything waiting.

Publishing (Phase 2): Chrome Web Store, Edge Add-ons and Firefox Add-ons (set the Gecko ID in
`scripts/build.mjs` first). Firm IT can force-install it through browser policy.

## Where a page goes in the web app

The sidebar holds daily work only: inbox, my time, clients, dossiers, approvals. Setting up a new firm is there until it is done.
Everything else is a tab in a section, listed with its permissions in `Maentl.SPA/src/lib/pages.ts`:

- **My account** (`/account`, the name at the top right): profile, security, devices, my data, accuracy.
- **Reports** (`/reports`): firm overview, team week, pilot report, export.
- **Firm settings** (`/settings`, bottom of the sidebar): general, people, teams, devices, services, Microsoft 365, audit log.

A new setting or report is a new tab: one line in `pages.ts` and one route. Moved a page? Add its old address to `moved`.
Tabs only decide what is shown; the API checks every permission itself.

A list that can get long uses `useShowMore` with `<ShowMore>` under it: the first 25 rows, then a button. Anything that
acts on "all" rows acts on the visible ones only, or names the total first.

## API contract and web client

The API's OpenAPI document is generated at build time, and the web app's typed client is generated
from it with [Orval](https://orval.dev): TanStack Query hooks plus Zod schemas with the server's
validation rules. Both are committed; never edit `src/api/generated` by hand.

```powershell
cd Maentl.SPA; npm run api:generate   # builds the API with -p:GenerateOpenApi=true, then runs Orval
```

After changing a controller or a DTO, run it and commit the changes in `Maentl.SPA/openapi` and
`Maentl.SPA/src/api/generated`. CI regenerates both and fails if they differ.

## Secrets

No secret is ever committed. Locally: user-secrets or `.env` (both git-ignored).
In containers and hosting: environment variables. CI scans every push for leaked secrets.
Outside Development the API needs real signing and encryption certificates for OpenIddict
(`OpenIddict:SigningCertificate:Path/Password`, `OpenIddict:EncryptionCertificate:Path/Password`).

### Encrypted keys and the database connection

Outside development the API does not start without these two:

- **`DataProtection:Certificate:Path/Password`**: a `.pfx` with an RSA key that encrypts the server's own keys
  in the table `DataProtectionKeys` (`Maentl/Auth/KeyProtection.cs`). Those keys protect the session cookie,
  invitations and the authenticator secrets, which are encrypted per person (`ProtectedSecretsUserStore`). A copy of
  the database alone opens none of them. It also does not start when that table holds a readable key.
- **`SSL Mode=VerifyFull`** in the connection string (`Maentl.SQL.Repository/DatabaseTls.cs`), plus
  `Root Certificate=<file>` when the database host signs with its own authority. `dotnet ef` asks the same for
  any host but `localhost`. Set the database server to refuse connections without TLS as well.

Make the certificate once per environment, on a trusted machine:

```powershell
openssl req -x509 -newkey rsa:3072 -keyout keys.key -out keys.crt -days 3650 -subj "/CN=midiora-keys"
openssl pkcs12 -export -inkey keys.key -in keys.crt -out keys.pfx
```

**Keep a copy of this file and its password, apart from the database backups.** Without it a restored database
still holds all data and passwords, but everyone signs in again and authenticator apps stop working; recovery codes and
passkeys still do. To replace it, set the new one and list the old one under
`DataProtection:PreviousCertificates:0:Path/Password`; keep the old one there, since it still opens older keys.

Locally the certificate is optional. Without it the keys are readable in your own database, so use made-up data only.

## Backups

A backup needs three things. Keep the last two apart from the first:

1. the database: `db/backup.sh file.dump`. The file holds everybody's data, so only on encrypted storage;
2. the certificate of the server's keys and its password (see above);
3. the file with anchors of the audit log (`Audit:AnchorFile`), the newest one, not the one from the day of the backup.

`backup.sh` needs a database user that may read past row-level security (superuser or `BYPASSRLS`). The ordinary owner of a
database at a host may not: `pg_dump` then stops with an error.

**Putting a backup back**, in this order:

1. Stop the API.
2. Make a new, empty database with the same name of the owner, and run `APP_DB_PASSWORD=... db/restore.sh file.dump`. It
   puts back everything or nothing, and checks the rights. **Do not use plain `pg_restore`**: the API can get the right
   to change the audit log that way.
3. Run `dotnet Maentl.WebApi.dll after-restore`, also when the host put the backup back. It ends every session, pairing code and
   Microsoft 365 connection from the backup, and checks and notes the restore in each firm's audit log. When it says
   `AUDIT LOG WAS CHANGED`, find out why first.
4. Start the API, and tell people what is lost. What they ended after the backup is back: deleted activity, pauses, revoked
   devices, deactivated people. That has to be done again.

`.\scripts\restore-test.ps1` practises all of this on a separate copy with made-up people, and compares every row, right and rule.

## Many users at once

The API opens at most 20 connections with the database (`Database:MaxConnections`, `DatabasePool`); other requests wait for their turn.
All API instances together, and the backup, must stay under `max_connections` of the database (100 as standard). When no connection comes
free in time, people get "too busy, try again in a minute" (503).

`.\scripts\load-test.ps1` lets 200 made-up people in two firms work at the same time on a separate copy, as big as a small
rented server (2 processors each for Midiora and the database, 1 GB for Midiora).

## Checks (also run in CI)

The backend tests come in three levels, with one script. It takes the passwords from `.env` and needs the database:

| Command | What it runs | When |
|---|---|---|
| `.\scripts\test.ps1 -Also SignInTests` | Quick, about 1.5 minutes: who may do what, firms kept apart, the database's rules, input and code rules, plus the test classes you name | While working: name the tests of what you change |
| `.\scripts\test.ps1 browser` | About 13 minutes: a working day of every role in a real browser, the browser and connection tests, the web app and the extension | After changes to the web app, signing in, headers or other server settings |
| `.\scripts\test.ps1 all` | Everything, more than 15 minutes | After all vulnerability rounds and before a release. GitHub does this at every push |

`.\scripts\scan.ps1` attacks separate copies of Midiora with the scanner ZAP, about 15 minutes. It needs Docker and 6 GB of
memory; run it before a release. Each finding of high or medium risk needs a look: the scanner also gives false alarms
(the known ones are in the security test report).

This only works when a red run on GitHub is looked at before the next piece of work starts.

The same checks by hand:

```powershell
dotnet restore Maentl.sln -p:ContinuousIntegrationBuild=true   # locked restore
dotnet build Maentl.sln
# The browser tests open the built web app in the installed Chrome or Edge; without either they are skipped:
npm --prefix Maentl.SPA ci; npm --prefix Maentl.SPA run build
# Integration tests need a PostgreSQL owner connection (they create and drop their own database and role):
$env:MAENTL_TEST_PG = "Host=localhost;Port=5432;Database=postgres;Username=maentl;Password=<POSTGRES_PASSWORD>"
dotnet test --solution Maentl.sln
dotnet tool restore; dotnet ef migrations has-pending-model-changes --project Maentl.SQL.Repository --startup-project Maentl
cd Maentl.SPA; npm ci; npm run cooldown; npm audit --audit-level=high; npm run lint; npm run build
npm run api:generate; git diff --exit-code -- openapi src/api/generated   # contract is current
cd ../clients/extension; npm ci; npm run cooldown; npm audit --audit-level=high; npm run typecheck; npm test; npm run test:browser; npm run build
```

## Dependency updates: 7-day cooldown

A new package version is only used once it has been public for 7 days; most malicious releases
are found and pulled within that time. Dependabot proposes updates with that delay, and for npm,
CI checks every package in both lockfiles (`npm run cooldown`, `scripts/npm-cooldown.mjs`).

The exception is a fix for a **high or critical** vulnerability: that goes in at once.
1. Pin the fixed version (an `overrides` entry if it is an indirect package) and run `npm install`.
2. Add it to `scripts/cooldown-exceptions.json` with the GitHub advisory (`GHSA-...`) and a reason.

CI looks the advisory up in GitHub's advisory database and accepts the exception only if it is
high or critical, for that package, and fixed by that version. Once the version is 7 days old,
CI notes that the entry can be removed.

To pick versions that are already past the cooldown: `npm install --before=<date 7 days ago>`.

## Database migrations

```powershell
dotnet tool restore
dotnet ef migrations add <Name> --project Maentl.SQL.Repository --startup-project Maentl
```

New tenant tables: implement `ITenantOwned` (inherit `TenantEntityBase`) and add the table name to
`MaentlDbContext.TenantTables` plus a row-level security policy in the migration.
A table with someone's personal data also goes in `PersonalTables`, with an `owner_only` policy.

Outside Development the API also needs `Passkeys:ServerDomain` (host name of the web app) and
`Audit:AnchorFile` (on storage that only allows adding, not managed by whoever manages the database); it
does not start without them. After wiping a local database, delete the anchor file too
(`docker compose down -v` does both), or the check reports the new log as changed.

In Development the API applies migrations on startup. Other environments run them as a separate step, before the new version
starts: `dotnet Maentl.WebApi.dll migrate`. It needs `ConnectionStrings:MigrationConnection` (the owner of the database, also with
`SSL Mode=VerifyFull`). Give that setting to this command only, never to the web server.

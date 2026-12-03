# TaxFlow (Maentl)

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

Demo users (created when `DEMO_USER_PASSWORD` is set in `.env`, all with that password):

| User | Firm | Role |
| --- | --- | --- |
| alice@firm-a.example | Demo Firm A | Consultant |
| bob@firm-a.example | Demo Firm A | Manager |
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

## Security model (summary)

- **Sign-in**: ASP.NET Core Identity (PBKDF2 password hashing, lockout after 5 failures, rate limits)
  with mandatory TOTP MFA. A password-only session can only reach the MFA setup endpoints.
- **Web session**: one `__Host-maentl` cookie, HttpOnly, Secure, SameSite=Strict, 30 min idle,
  12 h absolute. No tokens in the browser. State-changing requests must send `X-CSRF: 1`.
- **Desktop app / extension**: OpenIddict authorization code + PKCE, 15-minute access tokens,
  rotating refresh tokens that stop working when the user is deactivated or changes password.
- **Tenant isolation**: every business table has `TenantId`; EF Core query filters add it to every
  query, and PostgreSQL row-level security enforces it again underneath. The API connects as the
  restricted role `maentl_app`, which cannot bypass RLS or change the schema.
- **Cross-firm links**: foreign keys include `TenantId` (`(TenantId, Id)`), so even the database owner
  cannot attach firm A's time to firm B's dossier.
- **Authorization**: deny by default (signed in + MFA + tenant). Managers (Manager, Partner, Admin)
  manage clients, services and dossiers and approve time; firm admins manage users and read the audit
  log. Activity, suggestions and own time are visible only to their owner.
- **Integrity**: amounts are always worked out on the server. Confirmed time cannot be changed or
  deleted, and `AuditEvents` is append-only. Both rules are enforced by database triggers, not only by
  the API.

## Domain

| Concept | What it is |
| --- | --- |
| Client | Client number, name, KvK, VAT, mail domains, folder patterns, contacts |
| Service | Catalogue item with standard time and hourly rate or fixed fee (charge basis Standard or Hourly) |
| Dossier | One client + service + tax year, with deadline and status |
| Activity event | Raw signal from the desktop app, extension, mail or calendar (personal) |
| Suggestion | Proposed time and charge built from activity; the user accepts or rejects it, nothing is submitted automatically |
| Time entry | Draft → Confirmed (final) → Approved by a manager → Exported |
| Audit event | Who changed what, with before and after values |

### Client import

Managers can import clients from CSV (`;` or `,`, UTF-8 or Latin-1) or Excel `.xlsx` on the
Clients page. The template is at `/api/clients/import/template`. One row per contact; rows with
the same client number are merged. The file is always checked first (dry run) and the result is shown
per row before anything is saved. The import adds and updates; it never deletes. BSN columns are ignored,
and rows that contain a BSN are refused.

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

## Checks (also run in CI)

```powershell
dotnet restore Maentl.sln -p:ContinuousIntegrationBuild=true   # locked restore
dotnet build Maentl.sln
# Integration tests need a PostgreSQL owner connection (they create and drop their own database and role):
$env:MAENTL_TEST_PG = "Host=localhost;Port=5432;Database=postgres;Username=maentl;Password=<POSTGRES_PASSWORD>"
dotnet test --solution Maentl.sln
dotnet tool restore; dotnet ef migrations has-pending-model-changes --project Maentl.SQL.Repository --startup-project Maentl
cd Maentl.SPA; npm ci; npm audit --audit-level=high; npm run lint; npm run build
npm run api:generate; git diff --exit-code -- openapi src/api/generated   # contract is current
```

## Database migrations

```powershell
dotnet tool restore
dotnet ef migrations add <Name> --project Maentl.SQL.Repository --startup-project Maentl
```

New tenant tables: implement `ITenantOwned` (inherit `TenantEntityBase`) and add the table name to
`MaentlDbContext.TenantTables` plus a row-level security policy in the migration.

In Development the API applies migrations on startup. Other environments run them as a separate deployment step.

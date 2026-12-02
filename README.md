# TaxFlow (Maentl)

Automated time capture and billing suggestions for Dutch tax firms.
ASP.NET Core 10 API + PostgreSQL, React 19 SPA.

## Run locally

### Everything in Docker

```powershell
Copy-Item .env.example .env   # then set POSTGRES_PASSWORD in .env
docker compose up --build
```

API: http://localhost:8080 (OpenAPI document at `/openapi/v1.json`).

### API from your IDE, database in Docker

```powershell
docker compose up -d db
dotnet user-secrets set "ConnectionStrings:DefaultConnection" "Host=localhost;Port=5432;Database=maentl;Username=maentl;Password=<from .env>" --project Maentl
dotnet run --project Maentl
```

### SPA

```powershell
cd Maentl.SPA
npm ci
npm run dev
```

## Secrets

No secret is ever committed. Locally: user-secrets or `.env` (both git-ignored).
In containers and hosting: environment variables. CI scans every push for leaked secrets.

## Checks (also run in CI)

```powershell
dotnet restore Maentl.sln -p:ContinuousIntegrationBuild=true   # locked restore
dotnet build Maentl.sln
dotnet test --solution Maentl.sln
dotnet tool restore; dotnet ef migrations has-pending-model-changes --project Maentl.SQL.Repository --startup-project Maentl
cd Maentl.SPA; npm ci; npm audit --audit-level=high; npm run lint; npm run build
```

## Database migrations

```powershell
dotnet tool restore
dotnet ef migrations add <Name> --project Maentl.SQL.Repository --startup-project Maentl
```

In Development the API applies migrations on startup. Other environments run them as a separate deployment step.

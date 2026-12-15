# Development

Running the whole package with `start.bat` is in the [README](../../README.md#develop-locally).

## Server alone

```bash
dotnet run --project Server/Api/Api.csproj     # http://localhost:5078/swagger
```

`Server/Api/appsettings.Development.json` points at the broker `localhost:9092`, Keycloak on
`localhost:9345` and PostgreSQL on `localhost:5815` (the port the local compose override publishes). Set
`KEYCLOAK_CLIENT_SECRET` to the secret of `app-excel-importer`; the endpoints need a bearer token issued
for it.

## Client alone

```bash
cd Client
cp .env.example .env
npm ci
npm run dev        # http://localhost:3001/excelimport
```

`StandaloneApp.tsx` supplies router, OIDC login and a stand-in host bar. It logs in with its own Keycloak
client `app-excel-importer-client`, which needs an audience mapper for `app-excel-importer`; create it
once as described in
[own Keycloak client](https://github.com/gaeco-ekkodale/gaeco/blob/main/docs/developer/keycloak/own-keycloak-client.md).
Set `test_with_auth` in `StandaloneApp.tsx` to `false` to run against a server without login.

## Migrations

The migrations are in `Server/Infrastructure/Migrations` and applied when the server starts. From the
repository root:

```bash
dotnet ef migrations add <Name> --project Server/Infrastructure --startup-project Server/Api
dotnet ef migrations has-pending-model-changes --project Server/Infrastructure --startup-project Server/Api
```

## Tests

| Where | Run | Content |
| --- | --- | --- |
| `Server/Api.Tests` | `dotnet test` | the import pipeline, the projections and the endpoints on PostgreSQL 18, the producer on Kafka (Testcontainers: Docker must run) |
| `Client/src/**/*.test.ts` | `npm test` | the batch logic (`batch.ts`), Node's test runner |
| `Server/Api.Benchmarks` | by hand | memory and duration of a large import, see [memory](06-memory.md) |

The demo seed `_docker/demo/seed.py` (`start.bat demo`) imports `Demo_Raumliste.xlsx`, a fictitious
portfolio of two buildings with addresses, floors and spaces (IBPDI 2.0), with `Demo_Raumliste.mapping`
into the use case `Demo`, after giving the group `Admin` Write on what the mapping fills. A second run
changes nothing.

## Troubleshooting

- **"No guideline has been consumed yet" / "No ontology has been consumed yet"** (409): the importer has
  not read a guideline header or an ontology yet. A guideline arrives as one event per classification, so
  after a large one (IFC) it takes a moment until all classifications resolve.
- **The server keeps retrying the producer**: its Keycloak client does not exist yet. It is created once
  the labelled containers run against the PlatformConfig Server; the server retries every 10 s.
- **"The app is not assigned to this use case"** (403): assign the use case to the app in Platform
  Config.

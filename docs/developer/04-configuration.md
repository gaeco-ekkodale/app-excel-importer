# Configuration

Package variables (`_docker/.env.schema.yaml`; the AppOrchestrator asks for them, `.env.example` has
local defaults):

| Variable | Meaning |
| --- | --- |
| `KAFKA_ADDRESS`, `KEYCLOAK_URL`, `KEYCLOAK_SERVER_HOSTNAME`, `KEYCLOAK_REALM` | the platform: broker and Keycloak inside the Docker network, the issuer of the user tokens |
| `KEYCLOAK_CLIENT_SECRET` | secret of `app-excel-importer`, generated; the platform creates the client with it (label `app.client.secret`) |
| `EXCELIMPORT_POSTGRES_PASSWORD` | database password |
| `DOMAIN` | domain of the environment; the client calls the server at `excelimport.api.DOMAIN` |
| `MOUNT_ROUTE` | route of the menu entry (default `excelimport`) |
| `OTLP_ENDPOINT` | OpenTelemetry collector for traces and metrics |
| `IMAGE_BASE_PATH`, `EXCELIMPORT_SERVER_TAG`, `EXCELIMPORT_CLIENT_TAG` | images |

Server settings (environment, `__` for nesting), validated at startup (`ValidateOnStart`), so a missing
value fails the start instead of the first request:

| Key | Meaning |
| --- | --- |
| `KEYCLOAK_CLIENT_ID`, `KEYCLOAK_CLIENT_SECRET` | the client `app-excel-importer`: Kafka login (OAUTHBEARER, scope `kafka`) and the audience every token must name |
| `Kafka__Address`, `Kafka__TokenEndpoint` | broker and token endpoint of the Kafka login |
| `Keycloak__ServerUrl`, `Keycloak__Realm` | where the tokens are validated |
| `Postgres__Host`, `__Port`, `__Database`, `__User`, `__Password` | PostgreSQL of the app |
| `OpenTelemetry__OtlpEndpoint` | OTLP export |

Consumer groups, the transactional id, the topics, timeouts and message sizes are constants in code.
Logs go to the console and to a rolling file `./logs/log-.txt`. Uploads are limited to 128 MB, a mapping
document to 8 MB.

Client variables (`Client/env.d.ts`): `VITE_API_URL` (the server) and `VITE_MOUNT_PATH` (the route) are
replaced at container start; `VITE_KEYCLOAK_AUTHORITY` and `VITE_KEYCLOAK_CLIENT_ID` are used by the
standalone app only.

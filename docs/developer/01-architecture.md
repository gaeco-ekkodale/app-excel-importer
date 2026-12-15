# Architecture

The Excel Importer is one gaeco app with the identity `app-excel-importer`: a .NET server with its own
PostgreSQL and a React micro-frontend (module `./App`) in the PluginHost. The server reads guidelines,
ontologies, use cases and access rights from Kafka into its database, and writes each imported
spreadsheet as one snapshot batch into its inbox. How an app reads and writes the graph in general:
[writing an app](https://github.com/gaeco-ekkodale/gaeco/tree/main/docs/developer/modules).

```text
Client (PluginHost) ──REST──► excel-importer-server ──► inbox ekkodale.gaeco.graph.inbox.app-excel-importer ──► Event Router
                                  │       ▲
                     PostgreSQL ◄─┘       └── guidelines, ontologies, use cases, access rights (projection packages)
```

## Parts

| Project | Content |
| --- | --- |
| `Server/Api` | FastEndpoints endpoints (`Endpoints`), the import pipeline (`Services`), the producer (`Messaging`), options, progress hub, `Program.cs` |
| `Server/Domain` | entities of the import state |
| `Server/Infrastructure` | `ExcelImporterDbContext` with the projection tables, migrations |
| `Server/Api.Tests` | unit tests, tests on PostgreSQL 18 and Kafka (Testcontainers) |
| `Server/Api.Benchmarks` | opt-in memory benchmark of a large import ([memory](06-memory.md)) |
| `Client` | React, Vite, Module Federation, Material UI, Tailwind; the import page (`features/Import`), its batch logic in `batch.ts` without React |

## Import pipeline

An upload (`UploadSpreadsheetEndpoint` via `SpreadsheetImporter`):

1. **Pre-checks**: both files present, the app assigned to the use case, at least one guideline and one
   ontology consumed (otherwise 409).
2. **`ExcelProcessingService`** reads the worksheet (`OpenXmlReader`, element by element) into rows
   keyed by column header; row 1 holds the headers.
3. **`MappingFileService`** parses the mapping document (`Guideline.Model.Mapping`, max. 8 MB). A mapping
   names its target by the guideline's domain identifier and version and by classification and
   property identifiers; of several guidelines with the same domain identifier and version the most
   recently updated one is used.
4. **`ImportProcessingService`**: `GuidelineSource` loads a `GuidelineResolver` from the guideline
   projection once per import; the relations of the mapped classifications and their superclasses come
   from the ontology projection in one query; `RelationRules` picks one predicate and direction per pair
   of classifications. Every row is merged into the `CollapsedImport` as soon as it is read (distinct
   nodes, the last row winning, relations by position) and dropped.
5. **`ImportDeliveryService`** compares the file with what the spreadsheet last sent (a stream from the
   database), lets `ImportIdentityService` assign the ids of new nodes, records the batch, sends it via
   `GraphEventProducer` and then stores it as what the spreadsheet last sent.
6. **`MemoryTrim`**: two seconds later, one compacting collection gives the memory back to the system.

### Relations from the ontology

A predicate that lists the classification of one node among its subjects (`rdfs:domain`) and that of the
other among its objects (`rdfs:range`) connects them; a predicate declared for a superclass applies to
its subclasses. Two nodes get at most one relation, in one direction: of the predicates that would
connect them either way, the one naming their classes most closely (fewest subclass steps), then the
narrowest (fewest class pairs), then the first by IRI. A node is never connected to itself.

Where the same predicate connects two classes both ways equally (`aggregates` lists buildings and
storeys among its subjects and objects), the rows decide once all are read: the class whose every node
is related to one node of the other, while some node of the other has several, is the part, and the
whole is the subject (`CollapsedImport.OrientWholes`). Where the rows show no such side, those relations
are left out and reported (`RelationDirectionUnclear`).

## Client

The client is built once with placeholders for its `VITE_*` variables (`ENV_SCHEMA` in `env.d.ts`);
`_docker/docker-entrypoint.sh` replaces them at container start, so one image serves every environment.
`App` takes the token from the host; `StandaloneApp` supplies router, OIDC login and a stand-in host bar
for local work. `useBatch` sends the checks and the imports one after the other; the progress snackbar
(`src/features/progress/`) follows the server's progress hub. Colours come from the host
(`--app-color-*`).

# Interfaces

## REST API

JWT bearer with audience `app-excel-importer`; Swagger at `/swagger`.

| Method | Route | What |
| --- | --- | --- |
| GET | `api/usecases` | use cases the app is assigned to and the caller may write in (`id`, `name`, `description`) |
| GET | `api/usecases/assigned` | `{count}`: assigned use cases, whatever the caller's rights |
| GET | `api/import?useCaseId=` | the spreadsheets of a use case with their latest batch |
| POST | `api/import/upload` | new spreadsheet: Excel file, mapping, use case → `ImportSummary` |
| PUT | `api/import/{id}` | replace; mapping and worksheet optional (kept ones apply), `keepMissing` |
| POST | `api/import/check` | runs an import up to delivery and reports what it would change, without sending |
| GET | `api/import/{id}/removal` | what removing the spreadsheet would withdraw |
| DELETE | `api/import/{id}` | removes the spreadsheet with an empty batch |
| GET | `api/import/batches/{batchId}` | one batch with its status and reasons |

The check answers per mapping the identifying column, the columns found, the instances and the rows
without id; the unusable parts (`MappingIssue`: `ClassificationNotFound`, `NoPropertyResolved`,
`NoIdentifierColumn`, `IdentifierColumnMissing`, `PropertyNotFound`, `PropertyNotAssigned`,
`ColumnMissing`, `RelationDirectionUnclear`) with the closest column for a missing one; the nodes and
relations added, updated, unchanged and removed (the first 50 removed by classification and source ID);
the worksheets and the mapping applied.

`/hubs/progress` (SignalR, anonymous) sends `ProgressChanged` on connect and at most every 500 ms with
one entry per stream: `guidelines`, `ontologies`, `accessRights`, `useCases` (read position, rebuild)
and `imports` (events acknowledged of the import being sent, `retrying` while the broker is
unreachable).

## Batches

Every upload, replace and removal is one **snapshot batch** on the inbox
`ekkodale.gaeco.graph.inbox.app-excel-importer` (`Gaeco.Graph.Contracts`), in one Kafka transaction with
the fixed `transactional.id` `app-excel-importer.import`:

| Event | Fields | Sent for |
| --- | --- | --- |
| `NodeUpserted` | `NodeId`, `Classification`, `Values` (an empty cell is left out, so the spreadsheet withdraws its value) | every node of the file |
| `RelationUpserted` | `Subject`, `Predicate`, `Object` | every relation of the file |
| `BatchCompleted` | `Mode: Snapshot` | last; alone, it removes the spreadsheet |

Every event carries `UseCaseId`, `Source` (the import source id), `BatchId` (new per attempt) and
`Actor` (the token's `sub`); never `BasedOn` or `Status`. Headers from `GraphHeaders.Create`
(`ce_source` `app-excel-importer`), PascalCase body from `GraphJson`, key `GraphKeys.ForInbox` (the
import source id). The producer never creates the inbox (`allow.auto.create.topics=false`); the
PlatformConfig Server does.

The Event Router replaces everything the spreadsheet sent before with the batch, or rejects it as a
whole. The importer gets no answer: applied batches, rejections and conflicts show in the Event Router
plugin.

Sending: `GraphEventProducerStart` initializes the producer at startup (which aborts a transaction a
crashed instance left open) and retries every 10 s while that fails. A batch is `sending` while its
transaction is open and `sent` once committed; a failure or a cancelled request aborts it (`failed`). A
retriable commit error is retried up to five times; a commit neither confirmed nor aborted makes the
batch `unknown`, replaces the producer and records nothing of the file, with a reason that says to import
again. The events are made while they are sent, at most 5,000 in flight. A transaction may stay open 15
minutes (`transaction.timeout.ms`); the benchmark sends 58,000 to 91,000 events a second.

## Reads

| Topic | Package (consumer group) | Use |
| --- | --- | --- |
| `ekkodale.gaeco.core-guideline.public.guidelines` | `Gaeco.Guideline.Projection` (`app-excel-importer.guideline`) | guidelines, classifications, classification properties (`IGuidelineQueries`) |
| `ekkodale.gaeco.core-ontology.public.ontologies` | `Gaeco.Ontology.Projection` (`app-excel-importer.ontology`) | relations between classes (`IOntologyCatalog`) |
| `ekkodale.gaeco.core-use-case.public.usecases` | `Gaeco.UseCase.Projection` (`app-excel-importer.usecase`) | use cases (`IUseCaseCatalog`) |
| `ekkodale.gaeco.core-access.public.classificationrights`, `…usergroups` | `Gaeco.Access.Projection` (`app-excel-importer.access`) | rights of the user groups |

The packages keep their read positions in the database, written with the projection changes, and
rebuild from the topic when the topic id or offset does not match. Guideline events do not touch what a
spreadsheet sent. When a use case is deleted, `UseCaseDeletedCleanup` forgets its import sources, what
they sent and their batches, in the transaction that applies the deletion; node identities stay. The
importer sends no events for it.

## Use case assignment and rights

- **Assignment**: an administrator assigns use cases to the app in Platform Config, which lets
  `User:app-excel-importer` read their state topics `ekkodale.gaeco.graph.public.<useCaseId>.current`.
  `IAssignedUseCases` takes the assigned use cases from the broker metadata, asked only when a request
  needs it and kept for 5 s. Writing into a use case the app is not assigned to answers 403 before
  anything is read or sent, 503 when the broker does not answer.
- **Rights**: the importer checks the caller's rights with `Gaeco.Access.Projection` and the `groups`
  claim. `IImportRights` gives the properties one of the caller's groups may `Write` in the use case. Use
  cases without any are not listed and answer 403; a column the caller may not write is left out and
  reported (`NoWriteRight`, `NoWriteRightOnClassification`).
- **Authentication**: the PluginHost passes the user's token for the plugin; the server accepts it only
  when its `aud` names `app-excel-importer` (`KEYCLOAK_CLIENT_ID`).

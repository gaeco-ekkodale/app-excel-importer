# Memory

The importer loads as little as it can into memory. This page describes what an import holds, the
runtime settings of the container, and the benchmark that measures both.

## What an import holds

A large spreadsheet (48,000 rows giving 57,700 nodes and 173,000 relations, so 230,700 events) passes
through these steps:

1. **Reading** (`ExcelProcessingService`): the worksheet and the shared strings are read element by
   element with `OpenXmlReader`; no part and no row is loaded as a DOM. Only the shared string table is
   held, as an array.
2. **Mapping** (`ImportProcessingService`): every row is merged into the `CollapsedImport` as soon as it
   is read, and dropped. The import holds each distinct node once, its values as pairs, and the
   relations as positions of their nodes. This structure lives from reading to storing; for the file
   above it takes about 55 MB.
3. **Comparing** (`ImportDeliveryService`, `ImportBatchService`): what the spreadsheet last sent is read
   from `sent_nodes` and `sent_relations` as a stream. The comparison keeps counts, the first 50 removed
   nodes and the GUIDs of the nodes the file has again. GUIDs of new nodes are looked up and created
   5,000 at a time (`ImportIdentityService`).
4. **Sending** (`GraphEventProducer`): the events are made while they are sent. At most 5,000 are in
   flight; librdkafka's local queue is limited to 10,000 messages and 64 MiB. The rows `keepMissing`
   sends again are read from the database once more.
5. **Storing** (`ImportBatchService`): what was sent is written 5,000 rows per statement.
6. **Afterwards** (`MemoryTrim`): two seconds after an import or a check, one compacting collection
   (`GCCollectionMode.Aggressive`) gives the freed memory back to the system; an idle importer allocates
   too little to trigger another full collection by itself.

The projections are not held in memory either: an import reads the guideline and ontology rules it needs
once per request.

## Runtime settings

Set in `Server/Api/Dockerfile` and `Server/Api/Dockerfile_Pipe`:

| Setting | Value | Why |
| --- | --- | --- |
| `DOTNET_gcServer` | `0` | Workstation GC: one heap instead of one per core. An import is one request; server GC adds no throughput but keeps a multiple of the memory. Also set in the project file (`ServerGarbageCollection`). |
| `DOTNET_GCConserveMemory` | `5` | The GC compacts the oldest generation sooner when it fragments. |
| `DOTNET_GCHeapHardLimit` | `0x40000000` (1 GiB) | A safety net, several times what the import above needs at its peak: a runaway fails its request instead of pressing the host. Raise it for much larger files. |
| `MALLOC_ARENA_MAX` | `2` | glibc keeps two malloc arenas instead of up to eight per core for the native threads (librdkafka, Npgsql). |

## Benchmark

`Server/Api.Benchmarks` imports a generated workbook through the same code the upload endpoint runs
(`SpreadsheetImporter`), against a PostgreSQL and a Kafka of your own, and prints the time and memory of
each step: reading and mapping (until `deliver`), comparing and assigning GUIDs (until `send`), sending
and committing (until `committed`) and storing (until `done`). It creates its own inbox and sends as the
client `app-excelbench`. It is not part of the tests.

```bash
# Test containers (any PostgreSQL 18 and Kafka will do)
docker network create xlbench
docker run -d --name xlbench-pg --network xlbench -e POSTGRES_PASSWORD=bench -p 55432:5432 postgres:18
docker run -d --name xlbench-kafka --network xlbench -p 39092:39092 \
  -e KAFKA_NODE_ID=1 -e KAFKA_PROCESS_ROLES=broker,controller \
  -e KAFKA_LISTENERS=PLAINTEXT://:9092,EXTERNAL://:39092,CONTROLLER://:9093 \
  -e KAFKA_ADVERTISED_LISTENERS=PLAINTEXT://xlbench-kafka:9092,EXTERNAL://localhost:39092 \
  -e KAFKA_LISTENER_SECURITY_PROTOCOL_MAP=PLAINTEXT:PLAINTEXT,EXTERNAL:PLAINTEXT,CONTROLLER:PLAINTEXT \
  -e KAFKA_CONTROLLER_LISTENER_NAMES=CONTROLLER -e KAFKA_INTER_BROKER_LISTENER_NAME=PLAINTEXT \
  -e KAFKA_CONTROLLER_QUORUM_VOTERS=1@localhost:9093 -e KAFKA_OFFSETS_TOPIC_REPLICATION_FACTOR=1 \
  -e KAFKA_TRANSACTION_STATE_LOG_REPLICATION_FACTOR=1 -e KAFKA_TRANSACTION_STATE_LOG_MIN_ISR=1 \
  apache/kafka:4.4.0

dotnet build Server/Api.Benchmarks -c Release
BENCH=Server/Api.Benchmarks/bin/Release/net10.0/Gaeco.ExcelImporter.Api.Benchmarks.dll

# The workbook, in a process of its own so that writing it is not measured
dotnet $BENCH generate --dir ./bench --rows 48000

# Three imports into a fresh database: new, replace, replace with keepMissing; then 30 s idle
dotnet $BENCH run --dir ./bench --postgres "Host=localhost;Port=55432;Username=postgres;Password=bench;Database=bench" \
  --kafka localhost:39092 --runs new,replace,keep --idle 30
```

`--gcdump <dir>` takes a heap dump with `dotnet-gcdump` when the file is read and halfway through
sending; `dotnet-gcdump report <file>` breaks it down by type. The dumps force collections, so take them
in a run of their own.

On Windows the resident set is the working set; for the numbers of the container, run the build in a
Linux container with the runtime settings above, for example in the importer's own image:

```bash
docker run --rm --network xlbench -v "$PWD/Server/Api.Benchmarks/bin/Release/net10.0:/bench:ro" -v "$PWD/bench:/data" \
  -e DOTNET_GCConserveMemory=5 -e DOTNET_GCHeapHardLimit=0x40000000 -e MALLOC_ARENA_MAX=2 \
  --entrypoint dotnet <importer image> /bench/Gaeco.ExcelImporter.Api.Benchmarks.dll run --dir /data \
  --postgres "Host=xlbench-pg;Port=5432;Username=postgres;Password=bench;Database=bench" --kafka xlbench-kafka:9092
```

### Measured

48,000 rows, 57,706 nodes, 172,992 relations, 230,698 events; Linux container, 14 cores, the benchmark
process (no web host, no consumers):

| | new / replace / keepMissing |
| --- | --- |
| Peak managed heap | 122 / 124 / 112 MB |
| Peak resident set | 278 / 283 / 291 MB |
| Heap after reading and mapping | 55-60 MB |
| Allocated per import | 2.3-2.5 GB |
| 30 s after the imports: heap / resident set | 12 / 183 MB |

Sending as one Kafka transaction (Kafka 4.4.0 in Docker): 58,000-91,000 events/s from the first event to
the commit, the 230,698 events in 2.5-4 s. Durations depend on the load of the machine; compare runs
one after the other. The whole service, idle in its container, holds about 170 MB resident; about 40 MB of
it is the double mapping of JIT code (W^X), which is left on.

# Excel Importer for developers

The Excel Importer is one gaeco app with the identity `app-excel-importer`: a .NET server with its own
PostgreSQL and a React micro-frontend in the PluginHost. It writes each imported spreadsheet as one
snapshot batch into its inbox.

1. [Architecture](01-architecture.md): parts, the import pipeline, relations from the ontology, client
2. [Interfaces](02-interfaces.md): REST API, progress hub, batches on the inbox, topics read, assignment and rights
3. [Data model](03-data-model.md): import sources, node identities, the database tables
4. [Configuration](04-configuration.md): package variables, server settings, client variables
5. [Development](05-development.md): server and client alone, migrations, tests, troubleshooting
6. [Memory](06-memory.md): what an import holds in memory, runtime settings, the benchmark

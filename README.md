<div align="center">
  <img src="https://raw.githubusercontent.com/gaeco-ekkodale/.github/main/assets/gaeco_logo_horizontal_color.png" width="200" alt="gaeco logo">

  # app-excel-importer

  <em>Brings spreadsheet data into the platform - an Excel file and a mapping document become nodes and relations of a use case.</em>

  [![License](https://img.shields.io/badge/license-fair--code-blue.svg)](LICENSE.md)
  [![Version](https://img.shields.io/github/v/release/gaeco-ekkodale/app-excel-importer)](../../releases)

  [gaeco-ekkodale Organization](https://github.com/gaeco-ekkodale) · [All Repos](https://github.com/orgs/gaeco-ekkodale/repositories)
</div>

---

gaeco (Graphs for Architecture, Engineering, Construction, Operations) is an event-driven microservice platform for BIM data management. It translates external building-industry standards (IFC, IBPDI, Brick Schema, ASHRAE 223 and others) into a shared, versioned classification and relationship model (Guideline + Ontology) and exposes consistent, graph-based building data (Instance) across use cases and departments — without forcing every consumer onto one rigid schema. Built for organizations managing building/portfolio data across disconnected departmental systems (construction, facilities management, leasing, accounting) that need automatic, reliable data propagation instead of manual, error-prone hand-offs.

> This project is licensed under the [Source Available](LICENSE.md). Source code is viewable and usable; commercial use is restricted.

---

## What it does

Much of a portfolio's data lives in spreadsheets. The Excel Importer takes a spreadsheet (`.xlsx`)
together with a mapping document for one use case: the mapping says which column identifies a record,
which guideline classification it becomes and which column fills which property. Every row becomes
nodes, and the ontology decides how the nodes of a row are related. Every upload sends the whole file as
one snapshot batch to the app's inbox; the Event Router replaces what the spreadsheet sent before with
it. Every node gets a stable id, so a re-import updates the same nodes.

## How it runs

The Excel Importer is an app of the gaeco platform. Start the platform first
([quick start](https://github.com/gaeco-ekkodale/gaeco)); the AppOrchestrator installs the package in
`_docker/` and the app appears as **Excel Import** in the menu. An administrator assigns it use cases in
Platform Config.

## Develop locally

Requirements: Docker, .NET 10 SDK, Node 26, a running local gaeco platform with the PlatformConfig
Server in local mode, and a NuGet source with the `Gaeco.*` and `Guideline.Model.Mapping` packages.

1. Copy `_docker/nuget.config.example` to `_docker/nuget.config` (build secret of the server image).
2. Run `start.bat` in the repository root:

   | Command | What it does |
   | --- | --- |
   | `start.bat 1 [channel]` | starts the app from images |
   | `start.bat 2` | builds the images from local source and starts the app |
   | `start.bat 3` | builds the images, starts nothing |
   | `start.bat nobuild` | mode 1 with the tags in `_docker/.env` |
   | `start.bat demo` | imports `_docker/demo/Demo_Raumliste.xlsx` with its mapping into the use case `Demo` (after the core demo seed) |

   `start.bat demo` takes the stack's values from the `.env` of the gaeco repository and the helper
   `gaeco_demo` from its `demodata/lib`: set `GAECO_EXT_DIR` to the gaeco repository (default `../gaeco`,
   then `../gaeco-ext`).

   The channel picks the images of mode 1: `1` latest-dev, `2` latest-test, `3` latest, `4` the tags in
   `_docker/.env`. Modes 1 and 2 offer a clean start, which deletes the app's data. A missing
   `_docker/.env` is created from `.env.example`.

| Service | Local address |
| --- | --- |
| App in the PluginHost | http://localhost:5000/excelimport |
| Server (`excel-importer-server`) | http://localhost:5241, Swagger `/swagger` |
| Client remote (`excel-importer-client`) | http://localhost:3001 |
| PostgreSQL (`excel-importer-postgres`) | localhost:5815 |

Tests: `dotnet test` in the repository root (needs Docker for Testcontainers); in `Client/`:
`npm test`, `npm run lint`, `npm run build`.

## Documentation

- [docs/user/](docs/user/README.md): importing, updating and removing spreadsheets
- [docs/developer/](docs/developer/README.md): [architecture](docs/developer/01-architecture.md),
  [interfaces](docs/developer/02-interfaces.md), [data model](docs/developer/03-data-model.md),
  [configuration](docs/developer/04-configuration.md), [development](docs/developer/05-development.md),
  [memory](docs/developer/06-memory.md)
- Platform: [user guide](https://github.com/gaeco-ekkodale/gaeco/tree/main/docs/user),
  [writing an app](https://github.com/gaeco-ekkodale/gaeco/tree/main/docs/developer/modules)

## License

[Source Available](LICENSE.md). Security: [SECURITY.md](SECURITY.md).

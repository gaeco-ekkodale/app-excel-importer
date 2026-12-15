// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

// The memory and duration of a realistic import, through the same code the upload endpoint runs:
//
//   generate --dir <dir> [--rows 48000]
//       writes bench-<rows>.xlsx and bench.mapping (in its own process, so it is not measured)
//   run --dir <dir> --postgres <connection string> --kafka <host:port> [--rows 48000]
//       [--runs new,replace,keep] [--gcdump <dir>] [--idle 30]
//       imports the file once per run into a fresh database and prints time and memory per step
//
// See docs/developer/06-memory.md.

using System.Globalization;
using Confluent.Kafka;
using Confluent.Kafka.Admin;
using Gaeco.ExcelImporter.Api.Benchmarks;
using Gaeco.ExcelImporter.Api.Endpoints.Import;
using Gaeco.ExcelImporter.Api.Messaging;
using Gaeco.ExcelImporter.Api.Options;
using Gaeco.ExcelImporter.Api.Services;
using Gaeco.ExcelImporter.Api.Services.Interfaces;
using Gaeco.ExcelImporter.Domain.Models;
using Gaeco.ExcelImporter.Infrastructure;
using Gaeco.Graph.Contracts;
using Gaeco.Ontology.Projection;
using Gaeco.Ontology.Projection.Testing;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

var options = Arguments(args.Skip(1));
string Option(string name, string? fallback = null) =>
    options.TryGetValue(name, out var value) ? value : fallback ?? throw new ArgumentException($"--{name} is required.");

var directory = Option("dir");
var rows = int.Parse(Option("rows", "48000"), CultureInfo.InvariantCulture);
var excelPath = Path.Combine(directory, $"bench-{rows}.xlsx");
var mappingPath = Path.Combine(directory, "bench.mapping");

if (args.FirstOrDefault() == "generate")
{
    Directory.CreateDirectory(directory);
    WorkbookGenerator.Write(excelPath, rows);
    File.WriteAllText(mappingPath, BenchModel.MappingDocument());
    Console.WriteLine($"{excelPath}: {new FileInfo(excelPath).Length / 1024} KiB");
    return;
}

using var memory = new Memory { GcDumpDirectory = options.GetValueOrDefault("gcdump") };

var services = new ServiceCollection();
services.AddLogging(logging => logging.AddSimpleConsole(console => console.SingleLine = true).SetMinimumLevel(LogLevel.Warning));
services.AddDbContext<ExcelImporterDbContext>(builder => builder.UseNpgsql(Option("postgres")));
services.AddOntologyProjection<ExcelImporterDbContext>(o =>
{
    // The consumer is never started: the ontology is applied below.
    o.ConsumerGroup = "bench";
    o.BootstrapServers = Option("kafka");
});

services.AddScoped<IExcelProcessingService, ExcelProcessingService>();
services.AddScoped<IMappingFileService, MappingFileService>();
services.AddScoped<IGraphProcessingService, GraphProcessingService>();
services.AddScoped<IMetadataProcessingService, MetadataProcessingService>();
services.AddScoped<IImportProcessingService, ImportProcessingService>();
services.AddScoped<IGuidelineSource, BenchGuidelineSource>();
services.AddScoped<SpreadsheetImporter>();
services.AddSingleton<MemoryTrim>();
services.AddScoped<IImportIdentityService, ImportIdentityService>();
services.AddScoped<IImportBatchService, ImportBatchService>();
services.AddScoped<ImportDeliveryService>();
services.AddScoped<IImportDeliveryService>(provider =>
    new ProbedDelivery(provider.GetRequiredService<ImportDeliveryService>(), memory));
services.AddSingleton<GraphEventSendProgressTracker>();
// The benchmark's own app and inbox, created here as the PlatformConfig Server would; the broker needs no login.
const string BenchClient = "app-excelbench";
var producerConfig = GraphEventProducer.ConfigFor(new KafkaOptions { Address = Option("kafka") });
producerConfig.TransactionalId = $"{BenchClient}.{GraphEventProducer.TransactionalIdPurpose}";
await CreateInboxAsync(Option("kafka"), GraphTopics.Inbox(BenchClient));
services.AddSingleton(provider => new GraphEventProducer(
    producerConfig,
    BenchClient,
    provider.GetRequiredService<ILogger<GraphEventProducer>>(),
    provider.GetRequiredService<GraphEventSendProgressTracker>()));
services.AddSingleton(provider => new ProbedProducer(provider.GetRequiredService<GraphEventProducer>(), memory));
services.AddSingleton<IGraphEventProducer>(provider => provider.GetRequiredService<ProbedProducer>());

await using var provider = services.BuildServiceProvider();

await using (var scope = provider.CreateAsyncScope())
{
    var db = scope.ServiceProvider.GetRequiredService<ExcelImporterDbContext>();
    await db.Database.EnsureDeletedAsync();
    await db.Database.MigrateAsync();
    await scope.ServiceProvider.GetRequiredService<IOntologyProjector>().ApplyAsync(BenchModel.Ontology());
}

// Warms up the code paths and the connections with a small file, so the first run measures the import.
var warmUpPath = Path.Combine(directory, "bench-warmup.xlsx");
if (!File.Exists(warmUpPath))
    WorkbookGenerator.Write(warmUpPath, 50);
await ImportAsync("warmup", warmUpPath, null, keepMissing: false);

GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
GC.WaitForPendingFinalizers();
Console.WriteLine($"ready: heap {Memory.Mb(GC.GetTotalMemory(false))}, rss {Memory.Mb(Memory.Rss())}");

var sourceId = (Guid?)null;
foreach (var run in Option("runs", "new,replace,keep").Split(','))
{
    memory.Run = run;
    sourceId = await ImportAsync(run, excelPath, run == "new" ? null : sourceId, keepMissing: run == "keep");
}

var idle = int.Parse(Option("idle", "30"), CultureInfo.InvariantCulture);
await Task.Delay(TimeSpan.FromSeconds(idle));
Console.WriteLine($"after {idle} s idle: heap {Memory.Mb(GC.GetTotalMemory(false))}, rss {Memory.Mb(Memory.Rss())}, " +
                  $"committed {Memory.Mb(GC.GetGCMemoryInfo().TotalCommittedBytes)}");
GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
await Task.Delay(TimeSpan.FromSeconds(2));
Console.WriteLine($"after a full GC: heap {Memory.Mb(GC.GetTotalMemory(false))}, rss {Memory.Mb(Memory.Rss())}, " +
                  $"committed {Memory.Mb(GC.GetGCMemoryInfo().TotalCommittedBytes)}");
return;

async Task<Guid> ImportAsync(string run, string path, Guid? existing, bool keepMissing)
{
    await using var scope = provider.CreateAsyncScope();
    var scoped = scope.ServiceProvider;
    var db = scoped.GetRequiredService<ExcelImporterDbContext>();
    var producer = scoped.GetRequiredService<ProbedProducer>();

    var source = existing is { } id
        ? await db.ImportSources.FirstAsync(candidate => candidate.Id == id)
        : new ImportSource
        {
            Id = Guid.NewGuid(),
            UseCaseId = Guid.Parse("b3e7c0de-0000-4000-8000-000000000001"),
            FileName = Path.GetFileName(path),
            MappingFileName = "bench.mapping",
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
        };

    var sentBefore = producer.Sent;
    producer.SentInRun = 0;
    producer.Expected = run == "warmup" ? 0 : 230_000;
    var gen0 = GC.CollectionCount(0);
    var gen2 = GC.CollectionCount(2);
    var allocated = GC.GetTotalAllocatedBytes();
    memory.Reset();

    IResult result;
    await using (var excel = File.OpenRead(path))
    await using (var mapping = File.OpenRead(mappingPath))
    {
        result = await scoped.GetRequiredService<SpreadsheetImporter>().ImportAsync(
            source,
            new FormFile(excel, 0, excel.Length, "excelFile", Path.GetFileName(path)),
            existing is null ? new FormFile(mapping, 0, mapping.Length, "mappingFile", "bench.mapping") : null,
            isNewSource: existing is null,
            new ImportActor("bench"),
            CancellationToken.None,
            keepMissing);
    }

    memory.Step("done");
    var total = memory.Elapsed;
    var events = producer.Sent - sentBefore;
    if (result is not IStatusCodeHttpResult { StatusCode: 200 or null })
        throw new InvalidOperationException($"The {run} import failed: {(result as IStatusCodeHttpResult)?.StatusCode}");

    if (run == "warmup")
        return source.Id;

    var steps = memory.Steps;
    var send = steps.FirstOrDefault(step => step.Step == "send").At;
    var committed = steps.FirstOrDefault(step => step.Step == "committed").At;
    Console.WriteLine();
    Console.WriteLine($"== {run}: {total.TotalSeconds:0.0} s, {events} events, " +
                      $"{events / Math.Max(0.001, (committed - send).TotalSeconds):0} events/s sending and committing");
    Console.WriteLine($"   peak heap {Memory.Mb(memory.PeakHeap)}, peak rss {Memory.Mb(memory.PeakRss)} (in step {memory.PeakStep}), " +
                      $"allocated {Memory.Mb(GC.GetTotalAllocatedBytes() - allocated)}, " +
                      $"gen0 {GC.CollectionCount(0) - gen0}, gen2 {GC.CollectionCount(2) - gen2}");
    foreach (var (step, at, heap, rss) in steps)
        Console.WriteLine($"   {at.TotalSeconds,6:0.00} s  {step,-10} heap {Memory.Mb(heap),8}  rss {Memory.Mb(rss),8}");

    return source.Id;
}

static Dictionary<string, string> Arguments(IEnumerable<string> args)
{
    var parsed = new Dictionary<string, string>(StringComparer.Ordinal);
    string? name = null;
    foreach (var arg in args)
    {
        if (arg.StartsWith("--", StringComparison.Ordinal))
            name = arg[2..];
        else if (name is not null)
        {
            parsed[name] = arg;
            name = null;
        }
    }
    return parsed;
}

static async Task CreateInboxAsync(string address, string topic)
{
    using var admin = new AdminClientBuilder(new AdminClientConfig { BootstrapServers = address }).Build();
    try
    {
        await admin.CreateTopicsAsync([new TopicSpecification
        {
            Name = topic,
            NumPartitions = GraphTopics.Partitions,
            ReplicationFactor = 1,
            Configs = GraphTopics.InboxConfigs.ToDictionary(),
        }]);
    }
    catch (CreateTopicsException exception) when (exception.Results.All(result => result.Error.Code == ErrorCode.TopicAlreadyExists))
    {
    }
}

// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.ExcelImporter.Api.Endpoints;
using Gaeco.ExcelImporter.Api.Endpoints.Import;
using Gaeco.ExcelImporter.Api.Extensions.ServiceExtensions;
using Gaeco.ExcelImporter.Api.Hubs;
using Gaeco.ExcelImporter.Api.Messaging;
using Gaeco.ExcelImporter.Api.Options;
using Gaeco.ExcelImporter.Api.Services;
using Gaeco.ExcelImporter.Api.Services.Interfaces;
using Gaeco.ExcelImporter.Infrastructure;
using Gaeco.ExcelImporter.Api.Telemetry;
using FastEndpoints;
using FastEndpoints.Swagger;
using Gaeco.Access.Projection;
using Gaeco.Guideline.Projection;
using Gaeco.Ontology.Projection;
using Gaeco.UseCase.Projection;
using Microsoft.EntityFrameworkCore;
using System.Reflection;

var builder = WebApplication.CreateBuilder(args);
ConfigurationManager configuration = builder.Configuration;

var telOpts = configuration.GetSection("OpenTelemetry").Get<TelemetryOptions>()
    ?? throw new InvalidOperationException("OpenTelemetry configuration is missing");
builder.AddMonitoring(telOpts, Assembly.GetExecutingAssembly());

builder.Services.AddFastEndpoints();
// The OpenAPI document and Swagger UI, served in Development at /swagger and
// /swagger/v1/swagger.json as before. Every endpoint requires a bearer token, so Swagger offers a
// field to paste one into (a Keycloak access token of the gaeco realm).
builder.Services.SwaggerDocument(options =>
{
    options.ShortSchemaNames = true;
    // The endpoints carry their tags themselves (Upload, UseCases), as the controllers did.
    options.AutoTagPathSegmentIndex = 0;
    options.DocumentSettings = settings =>
    {
        settings.DocumentName = "v1";
        settings.Title = "Gaeco.ExcelImporter.Api";
        settings.Version = "v1";
        // The upload endpoints read their multipart form by hand; this documents it.
        settings.OperationProcessors.Add(new MultipartFormOperationProcessor());
    };
});

// CORS: the client is a microfrontend served from its own origin (and, when embedded, from the
// host's), so the API has to answer cross-origin requests. Any origin is allowed because the
// endpoints are guarded by the bearer token validated below rather than by the browser's origin
// check - a cross-origin request without a valid token is rejected like any other.
builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowAllOrigins", policy => policy
        .AllowAnyOrigin()
        .AllowAnyMethod()
        .AllowAnyHeader());
});

// Keycloak: the realm whose bearer tokens guard the API and the client they must be issued for
// (KEYCLOAK_CLIENT_ID). Validated on start so a missing one fails the deployment instead of every request.
builder.Services.AddOptions<KeycloakOptions>()
    .Bind(configuration.GetSection(KeycloakOptions.SectionName))
    .Configure(options => options.ClientId = configuration[KafkaOptions.ClientIdVariable])
    .ValidateDataAnnotations()
    .ValidateOnStart();
builder.Services.AddKeycloakAuthentication(builder.Environment);

// Kafka: the broker address and the login, shared by the producer and the four projections. The login
// is the client KEYCLOAK_CLIENT_ID with KEYCLOAK_CLIENT_SECRET; without them the service does not start.
// Everything else is fixed in code.
builder.Services.AddOptions<KafkaOptions>()
    .Bind(configuration.GetSection(KafkaOptions.SectionName))
    .Configure(options => options.WithClient(configuration))
    .ValidateDataAnnotations()
    .ValidateOnStart();

// The producer of the import batches: a singleton, as a Kafka producer is meant to be shared. It is
// initialized when the host starts, ahead of the projections' readers, so that a transaction a
// crashed importer left open is aborted at once.
builder.Services.AddSingleton<IGraphEventProducer, GraphEventProducer>();
builder.Services.AddHostedService<GraphEventProducerStart>();

// PostgreSQL: the projections of the guideline, ontology, use case and access topics, their read
// positions and what the spreadsheets sent.
AddValidatedOptions<PostgresOptions>(PostgresOptions.SectionName);
builder.Services.AddPostgres();

// Guideline, ontology and use case projections (Gaeco.Guideline.Projection,
// Gaeco.Ontology.Projection, Gaeco.UseCase.Projection): their hosted consumers keep all guidelines,
// the classes and relations of all ontologies and all use cases in this service's database, read
// through IGuidelineQueries, IOntologyCatalog and IUseCaseCatalog. The packages read no
// configuration, so they get the broker address and the login of KafkaOptions here.
var kafkaOptions = configuration.GetSection(KafkaOptions.SectionName).Get<KafkaOptions>()?.WithClient(configuration);
builder.Services.AddGuidelineProjection<ExcelImporterDbContext>(o =>
{
    o.ConsumerGroup = kafkaOptions?.ConsumerGroup("guideline");
    o.BootstrapServers = kafkaOptions?.Address;
    o.ConfigureKafka = kafkaOptions is null ? null : kafkaOptions.ApplyLogin;
});
builder.Services.AddOntologyProjection<ExcelImporterDbContext>(o =>
{
    o.ConsumerGroup = kafkaOptions?.ConsumerGroup("ontology");
    o.BootstrapServers = kafkaOptions?.Address;
    o.ConfigureKafka = kafkaOptions is null ? null : kafkaOptions.ApplyLogin;
});
builder.Services.AddUseCaseProjection<ExcelImporterDbContext>(o =>
{
    o.ConsumerGroup = kafkaOptions?.ConsumerGroup("usecase");
    o.BootstrapServers = kafkaOptions?.Address;
    o.ConfigureKafka = kafkaOptions is null ? null : kafkaOptions.ApplyLogin;
});
// A deleted use case takes this service's own data of it along.
builder.Services.AddUseCaseProjectionHandler<UseCaseDeletedCleanup>();

// Access projection (Gaeco.Access.Projection): the rights of every user group per use case,
// classification and property, which decide what a caller may import.
builder.Services.AddAccessProjection<ExcelImporterDbContext>(o =>
{
    o.ConsumerGroup = kafkaOptions?.ConsumerGroup("access");
    o.BootstrapServers = kafkaOptions?.Address;
    o.ConfigureKafka = kafkaOptions is null ? null : kafkaOptions.ApplyLogin;
});
builder.Services.AddScoped<IImportRights, ImportRights>();
// The use cases the app is assigned to: the state topics its Kafka login may read.
builder.Services.AddSingleton<IAssignedUseCases, AssignedUseCases>();

// Register all services
builder.Services.AddScoped<IExcelProcessingService, ExcelProcessingService>();
builder.Services.AddScoped<IMappingFileService, MappingFileService>();
builder.Services.AddScoped<IGraphProcessingService, GraphProcessingService>();
builder.Services.AddScoped<IMetadataProcessingService, MetadataProcessingService>();
builder.Services.AddScoped<IImportProcessingService, ImportProcessingService>();
builder.Services.AddScoped<IGuidelineSource, GuidelineSource>();
builder.Services.AddScoped<SpreadsheetImporter>();
// Keeps imports out of deleted use cases; the sweep forgets what was left of them anyway.
builder.Services.AddScoped<UseCaseGuard>();
builder.Services.AddHostedService<DeletedUseCaseSweep>();
builder.Services.AddSingleton<MemoryTrim>();

// The services around the producer are scoped, because they write through the request's DbContext.
builder.Services.AddScoped<IImportIdentityService, ImportIdentityService>();
builder.Services.AddScoped<IImportBatchService, ImportBatchService>();
builder.Services.AddScoped<IImportDeliveryService, ImportDeliveryService>();

// Progress: tells the clients how far the projections are behind and how far the graph events of
// an import have gone out, so that they can show it while the user waits.
builder.Services.AddSingleton<GraphEventSendProgressTracker>();
builder.Services.AddSingleton<IGraphEventSendProgress>(services =>
    services.GetRequiredService<GraphEventSendProgressTracker>());
builder.Services.AddSignalR();
builder.Services.AddSingleton<ConsumptionProgress>();
builder.Services.AddHostedService<ProgressBroadcastWorker>();

var app = builder.Build();

// Migrate before the first request or consumed message is handled.
using (var scope = app.Services.CreateScope())
{
    await scope.ServiceProvider.GetRequiredService<ExcelImporterDbContext>().Database.MigrateAsync();
}

// Configure the HTTP request pipeline.
// Before the HTTPS redirection, so a preflight request is answered here instead of being redirected.
app.UseCors("AllowAllOrigins");

// Before the authorization middleware, whose fallback policy would otherwise also demand a token
// for the OpenAPI document and the Swagger UI.
if (app.Environment.IsDevelopment())
{
    // The document path Swashbuckle served, which client generators are pointed at.
    app.UseSwaggerGen(config => config.Path = "/swagger/{documentName}/swagger.json");
}

app.UseHttpsRedirection();

app.UseAuthentication();
app.UseAuthorization();

// Errors FastEndpoints produces itself (binding, validation) are answered as RFC 7807 problem
// details, like the [ApiController] filter did.
app.UseFastEndpoints(config => config.Errors.UseProblemDetails());

// Unauthenticated by design, see ProgressHub.
app.MapHub<ProgressHub>("/hubs/progress").AllowAnonymous();

await app.RunAsync();

// Binds a configuration section to an options type and fails startup, rather than the first
// request, when its data annotations are not satisfied.
void AddValidatedOptions<TOptions>(string sectionName) where TOptions : class
    => builder.Services.AddOptions<TOptions>()
        .Bind(configuration.GetSection(sectionName))
        .ValidateDataAnnotations()
        .ValidateOnStart();

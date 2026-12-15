// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.ExcelImporter.Infrastructure;
using Gaeco.Guideline.Contracts;
using Gaeco.Guideline.Projection;
using Gaeco.Guideline.Projection.Testing;
using Gaeco.Ontology.Contracts;
using Gaeco.Ontology.Projection;
using Gaeco.Ontology.Projection.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Gaeco.ExcelImporter.Api.Tests.TestData;

/// <summary>
/// The service's DbContext on a PostgreSQL database of its own (<see cref="TestPostgres"/>) with the
/// guideline and ontology projections registered as in <c>Program.cs</c>, seeded with
/// <see cref="IGuidelineProjector"/> and <see cref="IOntologyProjector"/> instead of Kafka.
/// </summary>
public sealed class ProjectionDatabase : IAsyncDisposable
{
    // Built once: the class hierarchy without any ontology.
    private static readonly Lazy<Task<OntologyClassHierarchy>> EmptyHierarchy = new(() => HierarchyOfAsync([]));

    private readonly string _connectionString;
    private readonly ServiceProvider _services;

    private ProjectionDatabase(string connectionString, ServiceProvider services)
    {
        _connectionString = connectionString;
        _services = services;
    }

    /// <summary>Creates the database with the service's schema.</summary>
    /// <param name="configure">Registers further services, e.g. the import services under test.</param>
    public static async Task<ProjectionDatabase> CreateAsync(Action<IServiceCollection>? configure = null)
    {
        var connectionString = await TestPostgres.CreateDatabaseAsync();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContext<ExcelImporterDbContext>(o => o.UseNpgsql(connectionString));
        // Never connected to: no host runs the projections' consumers here.
        services.AddGuidelineProjection<ExcelImporterDbContext>(o =>
        {
            o.ConsumerGroup = "excel-importer-tests";
            o.BootstrapServers = "unused:9092";
        });
        services.AddGuidelineProjector<ExcelImporterDbContext>();
        services.AddOntologyProjection<ExcelImporterDbContext>(o =>
        {
            o.ConsumerGroup = "excel-importer-tests";
            o.BootstrapServers = "unused:9092";
        });
        services.AddOntologyProjector<ExcelImporterDbContext>();

        configure?.Invoke(services);

        var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        return new ProjectionDatabase(connectionString, provider);
    }

    /// <summary>
    /// Applies the events one after the other, each in a scope of its own, as the consumers do.
    /// </summary>
    /// <param name="events">Events of the <c>Gaeco.Guideline.Contracts</c> or <c>Gaeco.Ontology.Contracts</c> contract.</param>
    public async Task ApplyAsync(params object[] events)
    {
        foreach (var projectionEvent in events)
        {
            await using var scope = _services.CreateAsyncScope();
            var services = scope.ServiceProvider;

            switch (projectionEvent)
            {
                case GuidelineEvent guidelineEvent:
                    await services.GetRequiredService<IGuidelineProjector>().ApplyAsync(guidelineEvent, TestContext.Current.CancellationToken);
                    break;
                case OntologyEvent ontologyEvent:
                    await services.GetRequiredService<IOntologyProjector>().ApplyAsync(ontologyEvent, TestContext.Current.CancellationToken);
                    break;
                default:
                    throw new ArgumentException($"{projectionEvent.GetType()} is no guideline or ontology event.", nameof(events));
            }
        }
    }

    /// <summary>
    /// The class hierarchy of the given ontology events, for a substituted catalog to return: its
    /// constructor is internal to the projection package.
    /// </summary>
    /// <param name="events">Events of the <c>Gaeco.Ontology.Contracts</c> contract; none for an empty hierarchy.</param>
    public static Task<OntologyClassHierarchy> HierarchyAsync(params object[] events) =>
        events.Length == 0 ? EmptyHierarchy.Value : HierarchyOfAsync(events);

    private static async Task<OntologyClassHierarchy> HierarchyOfAsync(object[] events)
    {
        await using var database = await CreateAsync();
        await database.ApplyAsync(events);
        return await database.ReadAsync(catalog => catalog.GetClassHierarchyAsync(TestContext.Current.CancellationToken));
    }

    /// <summary>Runs <paramref name="read"/> on the ontology catalog of a new scope, as one request does.</summary>
    /// <param name="read">The read.</param>
    public Task<T> ReadAsync<T>(Func<IOntologyCatalog, Task<T>> read) =>
        InScopeAsync(services => read(services.GetRequiredService<IOntologyCatalog>()));

    /// <summary>Creates the scopes of the database's services, as a hosted service gets them.</summary>
    public IServiceScopeFactory ScopeFactory => _services.GetRequiredService<IServiceScopeFactory>();

    /// <summary>Runs <paramref name="action"/> with the services of a new scope: DbContext, catalogs, logging.</summary>
    /// <param name="action">The action.</param>
    public async Task<T> InScopeAsync<T>(Func<IServiceProvider, Task<T>> action)
    {
        await using var scope = _services.CreateAsyncScope();
        return await action(scope.ServiceProvider);
    }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        await _services.DisposeAsync();
        await TestPostgres.DropDatabaseAsync(_connectionString);
    }
}

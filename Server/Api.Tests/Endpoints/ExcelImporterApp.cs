// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.ExcelImporter.Api.Messaging;
using Gaeco.ExcelImporter.Api.Options;
using Gaeco.ExcelImporter.Api.Services;
using Gaeco.ExcelImporter.Api.Services.Interfaces;
using Gaeco.ExcelImporter.Api.Tests.TestData;
using Gaeco.ExcelImporter.Infrastructure;
using FastEndpoints.Testing;
using Gaeco.Guideline.Projection;
using Gaeco.Ontology.Projection;
using Gaeco.UseCase.Projection;
using Gaeco.UseCase.Projection.Testing;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using Gaeco.Access.Projection;
using NSubstitute;
using NSubstitute.ClearExtensions;
using System.Security.Claims;
using System.Text.Encodings.Web;

namespace Gaeco.ExcelImporter.Api.Tests.Endpoints;

/// <summary>
/// The real application, started against the PostgreSQL 18 container of the test run
/// (<see cref="TestPostgres"/>) so its migrations and queries run for real. What lies outside the HTTP contract is replaced: the Kafka consumers are not started,
/// and the import pipeline, the guideline source and the ontology catalog behind the endpoints are
/// substitutes the tests arrange.
/// </summary>
/// <remarks>
/// Runs in the Development environment, as the deployments do, which also serves the OpenAPI
/// document. Needs a Docker engine for the container.
/// </remarks>
public sealed class ExcelImporterApp : AppFixture<Program>
{
    // Resolved rather than held: the WebApplicationFactory is cached across the fixture instances of
    // all test classes, so only the substitutes registered with it are the ones the app uses.
    public IGuidelineSource GuidelineSource => Services.GetRequiredService<IGuidelineSource>();
    public IOntologyCatalog OntologyCatalog => Services.GetRequiredService<IOntologyCatalog>();
    public IExcelProcessingService ExcelService => Services.GetRequiredService<IExcelProcessingService>();
    public IMappingFileService MappingFileService => Services.GetRequiredService<IMappingFileService>();
    public IImportProcessingService ImportService => Services.GetRequiredService<IImportProcessingService>();
    public IImportDeliveryService DeliveryService => Services.GetRequiredService<IImportDeliveryService>();
    public TestImportRights Rights => (TestImportRights)Services.GetRequiredService<IImportRights>();
    public TestAssignedUseCases Assigned => (TestAssignedUseCases)Services.GetRequiredService<IAssignedUseCases>();

    /// <summary>A client carrying a token of <see cref="TestAuthHandler.UserName"/>.</summary>
    public HttpClient Authenticated { get; private set; } = default!;

    protected override async ValueTask PreSetupAsync()
    {
        // Environment variables rather than host settings: Program reads part of its configuration
        // before the host is built, which is before WebApplicationFactory would apply its settings.
        var connection = new NpgsqlConnectionStringBuilder(await TestPostgres.ConnectionStringAsync());
        Environment.SetEnvironmentVariable("Postgres__Host", connection.Host);
        Environment.SetEnvironmentVariable("Postgres__Port", connection.Port.ToString());
        Environment.SetEnvironmentVariable("Postgres__Database", connection.Database);
        Environment.SetEnvironmentVariable("Postgres__User", connection.Username);
        Environment.SetEnvironmentVariable("Postgres__Password", connection.Password);
        // The Kafka login is validated on start, although no client connects (see ConfigureServices).
        Environment.SetEnvironmentVariable(KafkaOptions.ClientSecretVariable, "test");
    }

    protected override void ConfigureApp(IWebHostBuilder a)
        => a.UseEnvironment(Environments.Development);

    protected override void ConfigureServices(IServiceCollection s)
    {
        // No broker in the tests: neither the consumers nor the producer may start.
        foreach (var consumer in s.Where(descriptor => descriptor.ServiceType == typeof(IHostedService)
                     && descriptor.ImplementationType is { } type
                     && (type.Assembly == typeof(IGuidelineQueries).Assembly
                         || type.Assembly == typeof(IOntologyCatalog).Assembly
                         || type.Assembly == typeof(IUseCaseCatalog).Assembly
                         || type.Assembly == typeof(IAccessCatalog).Assembly))
                     .ToList())
        {
            s.Remove(consumer);
        }

        s.RemoveAll<IGraphEventProducer>();
        s.AddSingleton(Substitute.For<IGraphEventProducer>());

        // The tests apply use case events themselves.
        s.AddUseCaseProjector<ExcelImporterDbContext>();

        Replace<IGuidelineSource>(s);
        Replace<IOntologyCatalog>(s);
        Replace<IExcelProcessingService>(s);
        Replace<IMappingFileService>(s);
        Replace<IImportProcessingService>(s);
        Replace<IImportDeliveryService>(s);

        // The access rights are tested on their own; here every caller may import everything,
        // unless a test says otherwise.
        s.RemoveAll<IImportRights>();
        s.AddSingleton<IImportRights, TestImportRights>();

        // No broker to ask: the app is assigned to every use case but those a test names.
        s.RemoveAll<IAssignedUseCases>();
        s.AddSingleton<IAssignedUseCases, TestAssignedUseCases>();

        // A stand-in for the Keycloak bearer tokens, made the default scheme so the endpoints'
        // authorization runs against it exactly as it runs against the JWT handler.
        s.AddAuthentication(TestAuthHandler.SchemeName)
            .AddScheme<AuthenticationSchemeOptions, TestAuthHandler>(TestAuthHandler.SchemeName, _ => { });
    }

    protected override ValueTask SetupAsync()
    {
        Authenticated = CreateClient(client => client.DefaultRequestHeaders.Authorization =
            new System.Net.Http.Headers.AuthenticationHeaderValue(TestAuthHandler.SchemeName, TestAuthHandler.UserName));
        return ValueTask.CompletedTask;
    }

    /// <summary>Clears what the previous test arranged on the substitutes.</summary>
    public void ResetSubstitutes()
    {
        GuidelineSource.ClearSubstitute();
        OntologyCatalog.ClearSubstitute();
        ExcelService.ClearSubstitute();
        MappingFileService.ClearSubstitute();
        ImportService.ClearSubstitute();
        DeliveryService.ClearSubstitute();
        Rights.Permission = ImportPermission.Everything;
        Assigned.Unassigned = new HashSet<Guid>();
    }

    private static void Replace<TService>(IServiceCollection services) where TService : class
    {
        services.RemoveAll<TService>();
        services.AddSingleton(Substitute.For<TService>());
    }
}

/// <summary>
/// Authenticates a request carrying <c>Authorization: Test &lt;name&gt;</c> as that user, and leaves
/// every other request anonymous.
/// </summary>
public sealed class TestAuthHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "Test";
    public const string UserName = "planner";
    public const string Sub = "4f1c2b7e-sub-of-planner";
    public static readonly string[] Groups = ["/Planners", "/Planners/North"];

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var header = Request.Headers.Authorization.ToString();

        if (!header.StartsWith(SchemeName + " ", StringComparison.Ordinal))
            return Task.FromResult(AuthenticateResult.NoResult());

        var identity = new ClaimsIdentity(
            [
                new Claim(ClaimTypes.Name, header[(SchemeName.Length + 1)..]),
                new Claim("sub", Sub),
                .. Groups.Select(group => new Claim("groups", group)),
            ],
            SchemeName);
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName)));
    }
}

/// <summary>Permits every caller what a test sets, everything unless it sets something else.</summary>
public sealed class TestImportRights : IImportRights
{
    public ImportPermission Permission { get; set; } = ImportPermission.Everything;

    public Task<ImportPermission> InUseCaseAsync(System.Security.Claims.ClaimsPrincipal user, Guid useCaseId, CancellationToken cancellationToken = default) =>
        Task.FromResult(Permission);

    public Task<IReadOnlySet<Guid>> ImportableAsync(System.Security.Claims.ClaimsPrincipal user, IReadOnlyCollection<Guid> useCaseIds, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlySet<Guid>>(Permission.MayImport ? useCaseIds.ToHashSet() : new HashSet<Guid>());
}

/// <summary>
/// The app is assigned to every use case but those a test names, so that tests running in parallel
/// with other use cases are not affected.
/// </summary>
public sealed class TestAssignedUseCases : IAssignedUseCases
{
    /// <summary>The use cases the app is not assigned to.</summary>
    public IReadOnlySet<Guid> Unassigned { get; set; } = new HashSet<Guid>();

    public Task<IReadOnlySet<Guid>> GetAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlySet<Guid>>(new AllBut(Unassigned));

    private sealed class AllBut(IReadOnlySet<Guid> unassigned) : IReadOnlySet<Guid>
    {
        public int Count => int.MaxValue;
        public bool Contains(Guid item) => !unassigned.Contains(item);
        public bool IsProperSubsetOf(IEnumerable<Guid> other) => throw new NotSupportedException();
        public bool IsProperSupersetOf(IEnumerable<Guid> other) => throw new NotSupportedException();
        public bool IsSubsetOf(IEnumerable<Guid> other) => throw new NotSupportedException();
        public bool IsSupersetOf(IEnumerable<Guid> other) => throw new NotSupportedException();
        public bool Overlaps(IEnumerable<Guid> other) => throw new NotSupportedException();
        public bool SetEquals(IEnumerable<Guid> other) => throw new NotSupportedException();
        public IEnumerator<Guid> GetEnumerator() => throw new NotSupportedException();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }
}

// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

namespace Gaeco.ExcelImporter.Infrastructure;

using Gaeco.ExcelImporter.Domain.Models;
using Gaeco.Access.Projection;
using Gaeco.Guideline.Projection;
using Gaeco.Ontology.Projection;
using Gaeco.UseCase.Projection;
using Microsoft.EntityFrameworkCore;

/// <summary>
/// The importer's local projections of the guideline, ontology and use case topics and its own
/// record of what it has delivered.
/// </summary>
/// <remarks>
/// Two kinds of table live here and they are worth telling apart. The projections (the guideline*,
/// ontology* and usecase* tables, with their read positions) are copies of what other services own,
/// and may be dropped and rebuilt from their topics at any time. The import sources, node
/// identities, what each spreadsheet last sent and the batches are this service's own state, owned by
/// nobody else and recoverable from nowhere else - losing the identities means the next import
/// creates a second set of nodes.
/// </remarks>
public class ExcelImporterDbContext(DbContextOptions<ExcelImporterDbContext> options) : DbContext(options)
{
    /// <summary>The spreadsheets that feed use cases.</summary>
    public DbSet<ImportSource> ImportSources => Set<ImportSource>();

    /// <summary>The GUID of every node the spreadsheets name.</summary>
    public DbSet<NodeIdentity> NodeIdentities => Set<NodeIdentity>();

    /// <summary>The nodes and values each spreadsheet last sent.</summary>
    public DbSet<SentNode> SentNodes => Set<SentNode>();

    /// <summary>The relations each spreadsheet last sent.</summary>
    public DbSet<SentRelation> SentRelations => Set<SentRelation>();

    /// <summary>The batches sent to the event router.</summary>
    public DbSet<ImportBatch> ImportBatches => Set<ImportBatch>();

    /// <inheritdoc />
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // The guideline, ontology and use case projections (Gaeco.Guideline.Projection,
        // Gaeco.Ontology.Projection, Gaeco.UseCase.Projection): the guideline*, ontology* and
        // usecase* tables, filled by the packages' consumers, which keep their read positions in
        // tables of their own.
        modelBuilder.ApplyGuidelineProjection(tablePrefix: "guideline_");
        modelBuilder.ApplyOntologyProjection(tablePrefix: "ontology_");
        modelBuilder.ApplyUseCaseProjection(tablePrefix: "usecase_");

        // The access projection (Gaeco.Access.Projection): the user groups and their rights per use
        // case, classification and property, which decide what a caller may import.
        modelBuilder.ApplyAccessProjection(tablePrefix: "access_");

        // Below: this service's own state. These keys are assigned here, but still never generated
        // by the database - a GUID picked in code is what the produced events carry, so it has to
        // exist before the row is written.
        modelBuilder.Entity<ImportSource>(entity =>
        {
            entity.ToTable("import_sources");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.HasIndex(e => e.UseCaseId);
        });

        modelBuilder.Entity<NodeIdentity>(entity =>
        {
            entity.ToTable("node_identities");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).ValueGeneratedNever();

            // The source identity, importer wide. Unique so a second row for the same spreadsheet
            // line fails loudly instead of quietly minting a second GUID for the same building.
            entity.HasIndex(e => new { e.ClassificationIdentifier, e.SourceId }).IsUnique();
        });

        // What a spreadsheet last sent goes with it.
        modelBuilder.Entity<SentNode>(entity =>
        {
            entity.ToTable("sent_nodes");
            entity.HasKey(e => new { e.ImportSourceId, e.NodeId });
            entity.HasOne<ImportSource>().WithMany()
                .HasForeignKey(e => e.ImportSourceId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<SentRelation>(entity =>
        {
            entity.ToTable("sent_relations");
            entity.HasKey(e => new { e.ImportSourceId, e.SubjectNodeId, e.PropertyUri, e.ObjectNodeId });
            entity.HasOne<ImportSource>().WithMany()
                .HasForeignKey(e => e.ImportSourceId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ImportBatch>(entity =>
        {
            entity.ToTable("import_batches");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.HasIndex(e => new { e.ImportSourceId, e.Status });
            entity.HasIndex(e => e.UseCaseId);
        });
    }
}

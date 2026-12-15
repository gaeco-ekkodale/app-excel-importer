// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

namespace Gaeco.ExcelImporter.Api.Benchmarks;

using System.Text.Json;
using Gaeco.ExcelImporter.Api.Services;
using Gaeco.Ontology.Contracts;

/// <summary>
/// The guideline, ontology and mapping document the generated workbook is imported with.
/// </summary>
internal static class BenchModel
{
    public const string GuidelineId = "bench-guideline";
    public const string GuidelineVersion = "1.0";
    private const string Ns = "https://bench.gaeco.example/ontology/";

    public const string Site = Ns + "Site";
    public const string Building = Ns + "Building";
    public const string Storey = Ns + "Storey";
    public const string Space = Ns + "Space";

    public sealed record Column(string Header, string Classification)
    {
        public string Property => $"{Classification}/{Header}";
    }

    /// <summary>The columns of the workbook; the first of each classification identifies it.</summary>
    public static readonly IReadOnlyList<Column> Columns =
    [
        new("SiteId", Site), new("SiteName", Site), new("SiteCity", Site),
        new("BuildingId", Building), new("BuildingName", Building), new("BuildingYear", Building),
        new("BuildingArea", Building), new("BuildingStreet", Building),
        new("StoreyId", Storey), new("StoreyName", Storey), new("StoreyElevation", Storey),
        new("StoreyHeight", Storey), new("StoreyUse", Storey),
        new("SpaceId", Space), new("SpaceName", Space), new("SpaceNumber", Space), new("SpaceArea", Space),
        new("SpaceVolume", Space), new("SpaceUse", Space), new("SpaceHeight", Space), new("SpacePerimeter", Space),
        new("SpaceFloorFinish", Space), new("SpaceCeilingFinish", Space), new("SpaceWallFinish", Space),
        new("SpaceOccupancy", Space), new("SpaceComment", Space), new("SpaceGlobalId", Space),
    ];

    private static readonly string[] Classifications = [Site, Building, Storey, Space];

    /// <summary>The relations between the classifications, one predicate per direction and pair.</summary>
    public static OntologyUpserted Ontology() => new()
    {
        OntologyId = new Guid("00000000-0000-0000-0000-00000000be01"),
        Name = "Bench",
        Relations =
        [
            Relation(Space, "isInStorey", Storey),
            Relation(Storey, "hasSpace", Space),
            Relation(Space, "isInBuilding", Building),
            Relation(Storey, "isInBuilding", Building),
            Relation(Building, "hasStorey", Storey),
            Relation(Storey, "isOnSite", Site),
            Relation(Building, "isOnSite", Site),
            Relation(Site, "hasBuilding", Building),
        ],
    };

    private static OntologyRelationContent Relation(string subject, string predicate, string target) =>
        new() { Subjects = [subject], PredicateUri = Ns + predicate + "/" + subject[Ns.Length..], Objects = [target] };

    /// <summary>A resolver over the one guideline, whose classification properties are named like the columns.</summary>
    public static GuidelineResolver Resolver() => new(
        new Dictionary<(string, string), IReadOnlyDictionary<string, IReadOnlyDictionary<string, string?>>>
        {
            [(GuidelineId, GuidelineVersion)] = Classifications.ToDictionary(
                classification => classification,
                classification => (IReadOnlyDictionary<string, string?>)Columns
                    .Where(column => column.Classification == classification)
                    .ToDictionary(column => column.Property, column => (string?)column.Property, StringComparer.Ordinal),
                StringComparer.Ordinal),
        });

    /// <summary>The mapping document, in the format the client saves.</summary>
    public static string MappingDocument()
    {
        using var stream = new MemoryStream();
        using (var json = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
        {
            json.WriteStartObject();
            json.WriteString("Identifier", "bench_mapping");
            json.WriteString("Name", "Bench");
            json.WriteString("Version", "1");
            json.WriteStartArray("Mappings");

            foreach (var classification in Classifications)
            {
                var columns = Columns.Where(column => column.Classification == classification).ToList();
                json.WriteStartObject();
                json.WriteString("ID", Guid.NewGuid());
                json.WriteNumber("SourceApplication", 13);
                json.WriteStartObject("ClassificationMap");
                json.WriteString("ID", Guid.NewGuid());
                json.WriteString("SourceClassificationName", classification[Ns.Length..]);
                json.WriteString("TargetGuidelineId", GuidelineId);
                json.WriteString("TargetGuidelineVersion", GuidelineVersion);
                json.WriteString("TargetClassificationIdentifier", classification);
                json.WriteString("SourceIdentifierParameter", columns[0].Header);
                json.WriteEndObject();
                json.WriteStartArray("ParameterMappings");
                foreach (var column in columns)
                {
                    json.WriteStartObject();
                    json.WriteString("ID", Guid.NewGuid());
                    json.WriteString("SourceParameter", column.Header);
                    json.WriteString("TargetPropertyIdentifier", column.Property);
                    json.WriteNumber("Direction", 0);
                    json.WriteEndObject();
                }
                json.WriteEndArray();
                json.WriteEndObject();
            }

            json.WriteEndArray();
            json.WriteEndObject();
        }

        return System.Text.Encoding.UTF8.GetString(stream.ToArray());
    }
}

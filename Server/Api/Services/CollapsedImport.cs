// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

namespace Gaeco.ExcelImporter.Api.Services;

using System.Runtime.InteropServices;
using Gaeco.ExcelImporter.Api.Models;
using Gaeco.ExcelImporter.Api.Models.GraphData;

/// <summary>
/// A relation between two nodes of a <see cref="CollapsedImport"/>, by their position in it.
/// </summary>
/// <param name="Subject">The position of the node the relation starts at.</param>
/// <param name="PropertyUri">The ontology object property expressing the relation.</param>
/// <param name="Object">The position of the node the relation points at.</param>
public readonly record struct ImportRelation(int Subject, string PropertyUri, int Object);

/// <summary>
/// One distinct node of an import: its identity in spreadsheet terms, its values and, once known,
/// its GUID.
/// </summary>
public sealed class ImportNode
{
    // The values as a list of pairs rather than a dictionary: a node has a few dozen at most, and
    // the pairs take a third of a dictionary's memory.
    private (string Property, string Value)[] _values;
    private int _count;

    internal ImportNode(SourceNodeKey key, int capacity)
    {
        Key = key;
        _values = capacity == 0 ? [] : new (string, string)[capacity];
    }

    /// <summary>The classification and the value of its identifying column.</summary>
    public SourceNodeKey Key { get; }

    /// <summary>The GUID the node is sent under; empty until the delivery assigns it.</summary>
    public Guid NodeId { get; set; }

    /// <summary>Whether the spreadsheet sent the node last time.</summary>
    public bool SentBefore { get; set; }

    /// <summary>How many values the node has.</summary>
    public int ValueCount => _count;

    /// <summary>The values, in the order they were first given.</summary>
    public ReadOnlySpan<(string Property, string Value)> Values => _values.AsSpan(0, _count);

    /// <summary>The value of a property, if the node has one.</summary>
    public bool TryGetValue(string property, out string value)
    {
        foreach (var (candidate, candidateValue) in Values)
        {
            if (string.Equals(candidate, property, StringComparison.Ordinal))
            {
                value = candidateValue;
                return true;
            }
        }

        value = string.Empty;
        return false;
    }

    /// <summary>Sets a value; a property given before keeps its place.</summary>
    public void Set(string property, string value)
    {
        for (var index = 0; index < _count; index++)
        {
            if (string.Equals(_values[index].Property, property, StringComparison.Ordinal))
            {
                _values[index].Value = value;
                return;
            }
        }

        if (_count == _values.Length)
            Array.Resize(ref _values, Math.Max(4, _count * 2));
        _values[_count++] = (property, value);
    }

    /// <summary>The values as a new dictionary, e.g. for an event.</summary>
    public Dictionary<string, string?> ToDictionary()
    {
        var values = new Dictionary<string, string?>(_count, StringComparer.Ordinal);
        foreach (var (property, value) in Values)
            values[property] = value;
        return values;
    }

    /// <summary>Whether the node has exactly these values.</summary>
    public bool HasValues(IReadOnlyDictionary<string, string> values)
    {
        if (values.Count != _count)
            return false;

        foreach (var (property, value) in Values)
        {
            if (!values.TryGetValue(property, out var other) || !string.Equals(value, other, StringComparison.Ordinal))
                return false;
        }

        return true;
    }
}

/// <summary>
/// The distinct nodes and relations a whole import asserts, merged from its rows as they are read.
/// </summary>
/// <remarks>
/// Rows repeat things. The portfolio named in every row of a spreadsheet is one building
/// portfolio, not one per row, and sending it once per row would write the same value into the
/// history thousands of times. Values are merged with the last row winning, which is what
/// sending them one after another would have amounted to anyway - only now it is visible here
/// rather than being an accident of processing order at the far end.
/// <para/>
/// This is the one thing an import holds in memory from reading the file to storing what it sent,
/// so it is kept compact: a relation names its nodes by position, and the rows are merged in as
/// they are read rather than kept.
/// </remarks>
public sealed class CollapsedImport
{
    private readonly Dictionary<SourceNodeKey, int> _positions = [];
    private readonly List<ImportNode> _nodes = [];
    private readonly HashSet<ImportRelation> _relations = [];

    /// <summary>Every node, in the order the rows first name them.</summary>
    public IReadOnlyList<ImportNode> Nodes => _nodes;

    /// <summary>Every relation, in the order the rows first name them.</summary>
    public IReadOnlyCollection<ImportRelation> Relations => _relations;

    /// <summary>How many rows gave at least one node.</summary>
    public int RowCount { get; private set; }

    /// <summary>The position of a node, if the import has it.</summary>
    public bool TryGetPosition(SourceNodeKey key, out int position) => _positions.TryGetValue(key, out position);

    /// <summary>Whether the import has the relation.</summary>
    public bool Contains(ImportRelation relation) => _relations.Contains(relation);

    /// <summary>The nodes counted per classification.</summary>
    public Dictionary<string, int> CountByClassification()
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var node in _nodes)
            CollectionsMarshal.GetValueRefOrAddDefault(counts, node.Key.ClassificationIdentifier, out _)++;
        return counts;
    }

    /// <summary>
    /// Merges <paramref name="models"/> in the order given.
    /// </summary>
    /// <param name="models">One model per spreadsheet row, nodes identified by their source values.</param>
    public static CollapsedImport From(IEnumerable<GraphDataModel> models)
    {
        ArgumentNullException.ThrowIfNull(models);

        var import = new CollapsedImport();
        foreach (var model in models)
            import.Add(model.Nodes, model.Relations);
        return import;
    }

    /// <summary>Merges the nodes and relations of one row.</summary>
    public void Add(IReadOnlyList<Node> nodes, IReadOnlyList<NodeRelation> relations)
    {
        ArgumentNullException.ThrowIfNull(nodes);
        ArgumentNullException.ThrowIfNull(relations);

        if (nodes.Count == 0)
            return;

        RowCount++;

        foreach (var node in nodes)
        {
            var key = new SourceNodeKey(node.ClassificationIdentifier, node.Id);
            ref var position = ref CollectionsMarshal.GetValueRefOrAddDefault(_positions, key, out var exists);
            if (!exists)
            {
                position = _nodes.Count;
                _nodes.Add(new ImportNode(key, node.Properties.Count));
            }

            var merged = _nodes[position];
            foreach (var (identifier, value) in node.Properties)
                merged.Set(identifier, value);
        }

        foreach (var relation in relations)
        {
            _relations.Add(new ImportRelation(
                _positions[new SourceNodeKey(relation.Subject.ClassificationIdentifier, relation.Subject.Id)],
                relation.PropertyUri,
                _positions[new SourceNodeKey(relation.Object.ClassificationIdentifier, relation.Object.Id)]));
        }
    }

    /// <summary>
    /// Turns the relations of the <see cref="RelationRules.Undirected"/> pairs so the whole is the
    /// subject, once every row is in; leaves out those of a pair whose whole the rows do not tell.
    /// </summary>
    /// <remarks>
    /// A part has one whole, a whole may have several parts. The classification whose every node
    /// relates to one node of the other, while some node of the other relates to several, is the
    /// part. Where every node relates to one only, or nodes on both sides to several, neither is.
    /// </remarks>
    /// <param name="rules">The rules the relations were generated with.</param>
    /// <returns>The pairs whose relations were left out, ordered ordinally.</returns>
    public IReadOnlyList<UnorientedRelations> OrientWholes(RelationRules rules)
    {
        ArgumentNullException.ThrowIfNull(rules);

        if (rules.Undirected.Count == 0)
            return [];

        var byPair = new Dictionary<(string First, string Second), List<ImportRelation>>();
        foreach (var relation in _relations)
        {
            var pair = (_nodes[relation.Subject].Key.ClassificationIdentifier, _nodes[relation.Object].Key.ClassificationIdentifier);
            if (rules.IsUndirected(pair.Item1, pair.Item2))
                (CollectionsMarshal.GetValueRefOrAddDefault(byPair, pair, out _) ??= []).Add(relation);
        }

        var turned = new HashSet<ImportRelation>();
        var leftOut = new HashSet<ImportRelation>();
        var unoriented = new List<UnorientedRelations>();

        foreach (var ((first, second), relations) in byPair
                     .OrderBy(entry => entry.Key.First, StringComparer.Ordinal)
                     .ThenBy(entry => entry.Key.Second, StringComparer.Ordinal))
        {
            var mostSecondsPerFirst = MostPartners(relations, relation => relation.Subject);
            var mostFirstsPerSecond = MostPartners(relations, relation => relation.Object);

            if (mostSecondsPerFirst > 1 && mostFirstsPerSecond == 1)
                continue;

            if (mostFirstsPerSecond > 1 && mostSecondsPerFirst == 1)
            {
                turned.UnionWith(relations);
                continue;
            }

            leftOut.UnionWith(relations);
            unoriented.Add(new UnorientedRelations(
                first, relations[0].PropertyUri, second, relations.Count, mostSecondsPerFirst > 1));
        }

        if (turned.Count == 0 && leftOut.Count == 0)
            return unoriented;

        // Rebuilt rather than edited in place, so the relations keep the order the rows name them.
        var inOrder = _relations.ToList();
        _relations.Clear();
        foreach (var relation in inOrder)
        {
            if (leftOut.Contains(relation))
                continue;

            _relations.Add(turned.Contains(relation)
                ? new ImportRelation(relation.Object, relation.PropertyUri, relation.Subject)
                : relation);
        }

        return unoriented;
    }

    /// <summary>The most relations of the pair one node of an end takes part in.</summary>
    private static int MostPartners(List<ImportRelation> relations, Func<ImportRelation, int> end)
    {
        var partners = new Dictionary<int, int>();
        var most = 0;
        foreach (var relation in relations)
            most = Math.Max(most, ++CollectionsMarshal.GetValueRefOrAddDefault(partners, end(relation), out _));
        return most;
    }
}

/// <summary>
/// The relations of an import between two classifications whose whole neither the ontologies nor
/// the rows tell, left out of the import.
/// </summary>
/// <param name="First">The classification first in ordinal order.</param>
/// <param name="PropertyUri">The ontology object property the relations would have had.</param>
/// <param name="Second">The other classification.</param>
/// <param name="Count">How many relations were left out.</param>
/// <param name="Several">
/// Whether nodes on both sides relate to several of the other; otherwise every node relates to one.
/// </param>
public sealed record UnorientedRelations(string First, string PropertyUri, string Second, int Count, bool Several);

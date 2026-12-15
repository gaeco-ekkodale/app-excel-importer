// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

namespace Gaeco.ExcelImporter.Api.Models;

using Gaeco.Ontology.Projection;

/// <summary>
/// The relation the ontologies give each pair of classifications of one import, indexed by the
/// subject's classification. Built once per import and read for every row.
/// </summary>
/// <remarks>
/// A relation applies to a pair of classifications when it lists them, or superclasses of them, as
/// subject and object. Of the relations that apply to a pair, in either direction, one is kept: the
/// one naming the classes most closely (the fewest subclass steps up to its subject and its object),
/// then the narrowest (the fewest pairs of classes it allows), then the first by IRI. A relation
/// declared for the classes themselves thus wins over a generic one they inherit, and a relation
/// that names the classes more closely one way round than the other fixes the direction.
/// <para/>
/// Where the same relation applies both ways equally, e.g. <c>aggregates</c> listing buildings and
/// storeys among its subjects and its objects, the ontologies do not say which is the whole. Such a
/// pair is listed in <see cref="Undirected"/>, and its rule starts at the classification first in
/// ordinal order until the import has decided the direction from its rows.
/// </remarks>
public sealed class RelationRules
{
    /// <summary>No rules at all.</summary>
    public static readonly RelationRules Empty = new(new Dictionary<string, IReadOnlyList<RelationRule>>(), []);

    private readonly Dictionary<string, IReadOnlyList<RelationRule>> _bySubject;
    private readonly HashSet<(string First, string Second)> _undirected;

    private RelationRules(Dictionary<string, IReadOnlyList<RelationRule>> bySubject, IReadOnlyList<UndirectedRelation> undirected)
    {
        _bySubject = bySubject;
        Undirected = undirected;
        _undirected = undirected.Select(relation => (relation.First, relation.Second)).ToHashSet();
    }

    /// <summary>The pairs of classifications whose relation applies both ways equally, ordered ordinally.</summary>
    public IReadOnlyList<UndirectedRelation> Undirected { get; }

    /// <summary>
    /// The rules between the <paramref name="classifications"/> of an import. Each relation of the
    /// projection competes on its own, so a predicate declared by several ontologies is as close
    /// and as narrow as its best declaration.
    /// </summary>
    /// <param name="relations">
    /// The relations of the ontology projection that concern the classifications or their superclasses.
    /// </param>
    /// <param name="classifications">The classification identifiers of the import.</param>
    /// <param name="superClassesOf">
    /// The transitive superclasses of a class, as <see cref="OntologyClassHierarchy.GetSuperClasses"/>
    /// gives them. Without it, classifications match exactly.
    /// </param>
    public static RelationRules Build(
        IEnumerable<OntologyRelation> relations,
        IReadOnlySet<string> classifications,
        Func<string, IReadOnlyList<string>>? superClassesOf = null)
    {
        ArgumentNullException.ThrowIfNull(relations);
        ArgumentNullException.ThrowIfNull(classifications);

        var declared = relations
            .Select(relation => (
                relation.PropertyUri,
                Subjects: relation.Subjects.ToHashSet(StringComparer.Ordinal),
                Objects: relation.Objects.ToHashSet(StringComparer.Ordinal)))
            .ToList();
        var ordered = classifications.Order(StringComparer.Ordinal).ToList();
        var lineages = ordered.Select(classification => Lineage(classification, superClassesOf)).ToList();

        // How far up its lineage each classification is listed by each relation, as subject and as
        // object; -1 where it is not. Worked out once rather than for every pair.
        var subjectSteps = new int[declared.Count, ordered.Count];
        var objectSteps = new int[declared.Count, ordered.Count];
        for (var relation = 0; relation < declared.Count; relation++)
        {
            for (var classification = 0; classification < ordered.Count; classification++)
            {
                subjectSteps[relation, classification] = StepsUp(lineages[classification], declared[relation].Subjects);
                objectSteps[relation, classification] = StepsUp(lineages[classification], declared[relation].Objects);
            }
        }

        // The best relation from each classification to each, or null where none applies.
        var best = new Candidate?[ordered.Count, ordered.Count];
        for (var subject = 0; subject < ordered.Count; subject++)
        {
            for (var target = 0; target < ordered.Count; target++)
            {
                for (var relation = 0; relation < declared.Count; relation++)
                {
                    var fromSubject = subjectSteps[relation, subject];
                    var fromObject = objectSteps[relation, target];
                    if (fromSubject < 0 || fromObject < 0)
                        continue;

                    var candidate = new Candidate(
                        fromSubject + fromObject,
                        (long)declared[relation].Subjects.Count * declared[relation].Objects.Count,
                        declared[relation].PropertyUri);
                    if (best[subject, target] is not { } current || candidate.CompareTo(current) < 0)
                        best[subject, target] = candidate;
                }
            }
        }

        var bySubject = new Dictionary<string, SortedDictionary<string, SortedSet<string>>>(StringComparer.Ordinal);
        var undirected = new List<UndirectedRelation>();

        for (var first = 0; first < ordered.Count; first++)
        {
            // Nodes of one classification: a row relates the others to the first.
            if (best[first, first] is { } itself)
                Add(first, itself.Predicate, first);

            for (var second = first + 1; second < ordered.Count; second++)
            {
                var forward = best[first, second];
                var backward = best[second, first];
                if (forward is null && backward is null)
                    continue;

                // Equal only for the same predicate, as close and as narrow both ways.
                var order = forward is null ? 1 : backward is null ? -1 : forward.Value.CompareTo(backward.Value);
                if (order > 0)
                {
                    Add(second, backward!.Value.Predicate, first);
                    continue;
                }

                Add(first, forward!.Value.Predicate, second);
                if (order == 0)
                    undirected.Add(new UndirectedRelation(ordered[first], forward.Value.Predicate, ordered[second]));
            }
        }

        return new RelationRules(
            bySubject.ToDictionary(
                entry => entry.Key,
                entry => (IReadOnlyList<RelationRule>)entry.Value
                    .Select(predicate => new RelationRule(predicate.Key, predicate.Value.ToList()))
                    .ToList(),
                StringComparer.Ordinal),
            undirected);

        void Add(int subject, string predicate, int target)
        {
            if (!bySubject.TryGetValue(ordered[subject], out var rules))
                bySubject[ordered[subject]] = rules = new SortedDictionary<string, SortedSet<string>>(StringComparer.Ordinal);
            if (!rules.TryGetValue(predicate, out var targets))
                rules[predicate] = targets = new SortedSet<string>(StringComparer.Ordinal);
            targets.Add(ordered[target]);
        }
    }

    /// <summary>The rules with <paramref name="subjectClassification"/> as subject, ordered by predicate.</summary>
    /// <param name="subjectClassification">The classification identifier of the subject node.</param>
    public IReadOnlyList<RelationRule> StartingAt(string subjectClassification) =>
        _bySubject.TryGetValue(subjectClassification, out var rules) ? rules : [];

    /// <summary>
    /// Whether the rule from <paramref name="subjectClassification"/> to <paramref name="objectClassification"/>
    /// is one of <see cref="Undirected"/>, whose direction the import decides.
    /// </summary>
    /// <param name="subjectClassification">The classification identifier of the subject node.</param>
    /// <param name="objectClassification">The classification identifier of the object node.</param>
    public bool IsUndirected(string subjectClassification, string objectClassification) =>
        _undirected.Contains((subjectClassification, objectClassification));

    /// <summary>
    /// A classification and its superclasses, each with how far up it is: the longest chain of
    /// subclass steps from the classification to it.
    /// </summary>
    /// <remarks>
    /// Not the position in the list of superclasses, which orders the parents of a class with several
    /// by name. Two parents are equally near; a class that is a parent and also a parent's parent is
    /// farther than that parent; classes in a cycle are as near as each other.
    /// </remarks>
    private static Dictionary<string, int> Lineage(
        string classification, Func<string, IReadOnlyList<string>>? superClassesOf)
    {
        var lineage = new Dictionary<string, int>(StringComparer.Ordinal) { [classification] = 0 };
        var superClasses = superClassesOf?.Invoke(classification) ?? [];
        if (superClasses.Count == 0)
            return lineage;

        // Every class of the lineage with its own superclasses, to tell which lies below which.
        var above = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal)
        {
            [classification] = superClasses.ToHashSet(StringComparer.Ordinal),
        };
        foreach (var superClass in superClasses)
            above.TryAdd(superClass, superClassesOf!(superClass).ToHashSet(StringComparer.Ordinal));

        foreach (var superClass in superClasses)
            StepsTo(superClass);

        return lineage;

        int StepsTo(string target)
        {
            if (lineage.TryGetValue(target, out var known))
                return known;

            // Recorded before the walk down, so a hierarchy that is not transitive cannot recurse forever.
            lineage[target] = 0;

            var steps = 0;
            foreach (var (lower, superClassesOfLower) in above)
            {
                // Below the target, unless the two lie above each other in a cycle.
                if (lower != target && superClassesOfLower.Contains(target) && !above[target].Contains(lower))
                    steps = Math.Max(steps, StepsTo(lower) + 1);
            }

            return lineage[target] = steps;
        }
    }

    /// <summary>How far up its lineage a class is listed, or -1 when neither it nor a superclass is.</summary>
    private static int StepsUp(Dictionary<string, int> lineage, HashSet<string> listed)
    {
        var fewest = -1;
        foreach (var (listedClass, steps) in lineage)
        {
            if ((fewest < 0 || steps < fewest) && listed.Contains(listedClass))
                fewest = steps;
        }
        return fewest;
    }

    /// <summary>A relation that applies to a pair, ranked by steps, then by the class pairs it allows, then by IRI.</summary>
    private readonly record struct Candidate(int Steps, long Breadth, string Predicate) : IComparable<Candidate>
    {
        public int CompareTo(Candidate other)
        {
            var order = Steps.CompareTo(other.Steps);
            if (order == 0)
                order = Breadth.CompareTo(other.Breadth);
            return order != 0 ? order : string.CompareOrdinal(Predicate, other.Predicate);
        }
    }
}

/// <summary>
/// One predicate a subject classification may use, and the classifications it may point at.
/// </summary>
/// <param name="Predicate">The IRI of the ontology predicate.</param>
/// <param name="Objects">The object classifications, ordered ordinally.</param>
public sealed record RelationRule(string Predicate, IReadOnlyList<string> Objects);

/// <summary>
/// A predicate that applies between two classifications both ways equally, so the ontologies do not
/// tell which of them is the whole.
/// </summary>
/// <param name="First">The classification first in ordinal order; its rule starts here until the import decides.</param>
/// <param name="Predicate">The IRI of the ontology predicate.</param>
/// <param name="Second">The other classification.</param>
public sealed record UndirectedRelation(string First, string Predicate, string Second);

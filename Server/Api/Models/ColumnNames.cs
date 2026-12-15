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

/// <summary>
/// Finds the column a mapping most likely meant when the file does not have the one it names: a
/// typo, another spelling of an umlaut, spaces for underscores.
/// </summary>
public static class ColumnNames
{
    /// <summary>
    /// The column of <paramref name="columns"/> most like <paramref name="wanted"/>, compared without
    /// case, spaces, underscores and hyphens; or <c>null</c> when none is close.
    /// </summary>
    /// <remarks>
    /// Close means at most a quarter of the characters differ, and at least two may: enough for a
    /// typo or a changed word ending, not so much that any short column matches any other.
    /// </remarks>
    public static string? Closest(string wanted, IEnumerable<string> columns)
    {
        var target = Normalize(wanted);
        if (target.Length == 0)
            return null;

        string? best = null;
        var bestDistance = int.MaxValue;

        foreach (var column in columns)
        {
            var candidate = Normalize(column);
            if (candidate.Length == 0)
                continue;

            var distance = Distance(target, candidate);
            if (distance < bestDistance)
            {
                best = column;
                bestDistance = distance;
            }
        }

        var allowed = Math.Max(2, target.Length / 4);
        return bestDistance <= allowed ? best : null;
    }

    private static string Normalize(string column) =>
        new([.. column.ToLowerInvariant()
            .Replace("ä", "ae").Replace("ö", "oe").Replace("ü", "ue").Replace("ß", "ss")
            .Where(character => character is not (' ' or '_' or '-'))]);

    /// <summary>The edit distance between two strings, with two rows of the table.</summary>
    private static int Distance(string a, string b)
    {
        var previous = new int[b.Length + 1];
        var current = new int[b.Length + 1];

        for (var j = 0; j <= b.Length; j++)
            previous[j] = j;

        for (var i = 1; i <= a.Length; i++)
        {
            current[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                var substitution = previous[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1);
                current[j] = Math.Min(Math.Min(previous[j] + 1, current[j - 1] + 1), substitution);
            }

            (previous, current) = (current, previous);
        }

        return previous[b.Length];
    }
}

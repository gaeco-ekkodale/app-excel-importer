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

using Gaeco.ExcelImporter.Api.Hubs;
using Gaeco.ExcelImporter.Api.Messaging;
using Gaeco.Access.Projection;
using Gaeco.Guideline.Projection;
using Gaeco.Ontology.Projection;
using Gaeco.UseCase.Projection;

/// <summary>The progress of every event stream the service consumes or sends.</summary>
public sealed class ConsumptionProgress(
    IGuidelineProjectionProgress guidelines,
    IOntologyProjectionProgress ontologies,
    IAccessProjectionProgress accessRights,
    IUseCaseProjectionProgress useCases,
    IGraphEventSendProgress imports)
{
    /// <summary>
    /// Raised after a stream changed, on the thread that changed it: a handler returns at once and does
    /// not throw.
    /// </summary>
    public event EventHandler? Changed
    {
        add
        {
            guidelines.Changed += value;
            ontologies.Changed += value;
            accessRights.Changed += value;
            useCases.Changed += value;
            imports.Changed += value;
        }
        remove
        {
            guidelines.Changed -= value;
            ontologies.Changed -= value;
            accessRights.Changed -= value;
            useCases.Changed -= value;
            imports.Changed -= value;
        }
    }

    /// <summary>The current state of each stream.</summary>
    public IReadOnlyList<ConsumptionProgressDto> Snapshot()
    {
        var guideline = guidelines.Current;
        var ontology = ontologies.Current;
        var access = accessRights.Current;
        var useCase = useCases.Current;
        var import = imports.Current;
        return
        [
            Reading("guidelines", guideline.Pending, guideline.Topics.Values.Sum(t => t.Position), guideline.Rebuilding),
            Reading("ontologies", ontology.Pending, ontology.Topics.Values.Sum(t => t.Position), ontology.Rebuilding),
            Reading("accessRights", access.Pending, access.Topics.Values.Sum(t => t.Position), access.Rebuilding),
            Reading("useCases", useCase.Pending, useCase.Topics.Values.Sum(t => t.Position), useCase.Rebuilding),
            new("imports", import.Pending, import.Sent, import.ImportSourceId?.ToString(), import.Retrying),
        ];
    }

    /// <summary>
    /// A projection that rebuilds in place: what is pending, its saved read positions summed over its
    /// topics as <see cref="ConsumptionProgressDto.Applied"/>, which changes whenever it applied something, and
    /// whether it reads its topic again.
    /// </summary>
    private static ConsumptionProgressDto Reading(string source, long pending, long position, bool rebuilding) =>
        new(source, pending, Applied: position, SubjectId: null, Retrying: false, Rereading: rebuilding);
}

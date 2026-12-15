// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

namespace Gaeco.ExcelImporter.Api.Endpoints;

using Confluent.Kafka;
using Gaeco.ExcelImporter.Api.Endpoints.Import;
using Gaeco.ExcelImporter.Api.Services;
using Microsoft.AspNetCore.Http;

/// <summary>
/// What the endpoints answer about the app's assignment to a use case (<see cref="IAssignedUseCases"/>).
/// </summary>
internal static class UseCaseAssignment
{
    /// <summary>
    /// The use cases the app is assigned to, or the answer when the broker could not be asked (503).
    /// </summary>
    public static async Task<(IReadOnlySet<Guid>? Assigned, IResult? Problem)> GetAsync(
        IAssignedUseCases assigned, ILogger logger, CancellationToken cancellationToken)
    {
        try
        {
            return (await assigned.GetAsync(cancellationToken), null);
        }
        catch (KafkaException exception)
        {
            logger.LogWarning(exception, "Could not ask Kafka which use cases the app is assigned to.");
            return (null, BrokerUnavailable());
        }
    }

    /// <summary>
    /// The answer refusing <paramref name="useCaseId"/> because the app is not assigned to it (403), or
    /// because the broker could not be asked (503); null if the app is assigned to it.
    /// </summary>
    public static async Task<IResult?> RefusalAsync(
        IAssignedUseCases assigned, Guid useCaseId, ILogger logger, CancellationToken cancellationToken)
    {
        var (assignedIds, problem) = await GetAsync(assigned, logger, cancellationToken);
        if (problem is not null)
            return problem;
        if (assignedIds!.Contains(useCaseId))
            return null;

        logger.LogInformation("Refused use case {UseCaseId}: the app is not assigned to it.", useCaseId);
        return NotAssigned();
    }

    /// <summary>403: the event router would reject what the app sends for the use case.</summary>
    public static IResult NotAssigned() =>
        SpreadsheetImporter.Message(StatusCodes.Status403Forbidden,
            "The app is not assigned to this use case. An administrator assigns use cases to the app in PlatformConfig.");

    /// <summary>503: the broker did not answer which use cases the app is assigned to.</summary>
    public static IResult BrokerUnavailable() =>
        SpreadsheetImporter.Message(StatusCodes.Status503ServiceUnavailable,
            "Kafka did not answer which use cases the app is assigned to; try again.");
}

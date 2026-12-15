// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

namespace Gaeco.ExcelImporter.Api.Hubs;

/// <summary>
/// How far the service is with one stream of events, as sent over the progress hub.
/// </summary>
/// <param name="Source">The stream: <c>guidelines</c>, <c>ontologies</c> or <c>useCases</c> consumed, <c>imports</c> sent.</param>
/// <param name="Pending">Events not applied or not sent yet; 0 when caught up.</param>
/// <param name="Applied">
/// For <c>imports</c>, events sent since the producer was last idle, the size of the last batch once
/// idle. For the projections, the read position saved with the data (the next offset in the topic,
/// 0 while nothing is saved): it changes whenever the projection applied something.
/// </param>
/// <param name="SubjectId">For <c>imports</c>, the import source being sent or sent last, or <c>null</c>. Always <c>null</c> for the projections.</param>
/// <param name="Retrying">For <c>imports</c>, true while the broker cannot be reached. Always false for the projections.</param>
/// <param name="Rereading">True while a projection rebuilds from its topic. Always false for <c>imports</c>.</param>
public sealed record ConsumptionProgressDto(
    string Source, long Pending, long Applied, string? SubjectId, bool Retrying, bool Rereading = false);

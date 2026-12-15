// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

namespace Gaeco.ExcelImporter.Api.Messaging;

/// <summary>
/// Initializes the <see cref="IGraphEventProducer"/> when the service starts, before the first import
/// and without waiting for anything else. That aborts a transaction a crashed importer left open,
/// which would otherwise hold back every <c>read_committed</c> reader of the inbox until the broker
/// times it out.
/// </summary>
/// <remarks>
/// A failure, e.g. while the client is still missing in Keycloak, is retried every
/// <see cref="RetryDelay"/> until the producer is initialized; a batch meanwhile initializes it as well.
/// </remarks>
public sealed class GraphEventProducerStart(IGraphEventProducer producer, ILogger<GraphEventProducerStart> logger) : BackgroundService
{
    /// <summary>The wait after a failed initialization.</summary>
    public TimeSpan RetryDelay { get; init; } = TimeSpan.FromSeconds(10);

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (true)
        {
            try
            {
                await producer.InitializeAsync(stoppingToken);
                return;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                logger.LogWarning(exception, "Initializing the graph event producer failed; trying again in {Delay}.", RetryDelay);
            }

            try
            {
                await Task.Delay(RetryDelay, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }
}

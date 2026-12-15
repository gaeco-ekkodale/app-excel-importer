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
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace Gaeco.ExcelImporter.Api.Tests.Messaging;

public class GraphEventProducerStartTests
{
    [Fact]
    public async Task FailedInitialization_IsRetriedUntilItSucceeds()
    {
        // The client is missing in Keycloak for the first two attempts.
        var producer = Substitute.For<IGraphEventProducer>();
        var initialized = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var attempts = 0;
        producer.InitializeAsync(Arg.Any<CancellationToken>()).Returns(_ =>
        {
            if (Interlocked.Increment(ref attempts) <= 2)
                return Task.FromException(new InvalidOperationException("token endpoint: invalid_client"));
            initialized.TrySetResult();
            return Task.CompletedTask;
        });

        var start = new GraphEventProducerStart(producer, NullLogger<GraphEventProducerStart>.Instance)
        {
            RetryDelay = TimeSpan.FromMilliseconds(20),
        };
        await start.StartAsync(TestContext.Current.CancellationToken);
        var completed = await Task.WhenAny(initialized.Task, Task.Delay(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
        await start.StopAsync(CancellationToken.None);

        Assert.Same(initialized.Task, completed);
        Assert.Equal(3, attempts);
    }
}

// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.ExcelImporter.Api.Services;
using Gaeco.Graph.Contracts;

namespace Gaeco.ExcelImporter.Api.Tests.Services;

/// <summary>
/// The assigned use cases are the state topics among the topics the broker shows the app.
/// </summary>
public class AssignedUseCasesTests
{
    [Fact]
    public void Of_TakesTheUseCasesOfTheStateTopics_AndIgnoresEveryOtherTopic()
    {
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();

        var useCases = AssignedUseCases.Of(
        [
            GraphTopics.Current(first),
            GraphTopics.Inbox("app-excel-importer"),
            GraphTopics.Current(second),
            "ekkodale.gaeco.core-use-case.public.usecases",
            "ekkodale.gaeco.graph.public.not-a-guid.current",
        ]);

        Assert.Equal(2, useCases.Count);
        Assert.Contains(first, useCases);
        Assert.Contains(second, useCases);
    }
}

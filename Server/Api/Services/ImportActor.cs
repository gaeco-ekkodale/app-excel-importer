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

using System.Security.Claims;

/// <summary>
/// The user a batch is attributed to, as its <c>Actor</c> carries it.
/// </summary>
/// <param name="Sub">The <c>sub</c> of the token.</param>
public sealed record ImportActor(string? Sub)
{
    /// <summary>Nobody known, e.g. a call without a token.</summary>
    public static ImportActor None { get; } = new((string?)null);

    /// <summary>The actor of the caller.</summary>
    /// <remarks>
    /// The bearer handler maps <c>sub</c> to the name identifier claim, so both are looked at.
    /// </remarks>
    public static ImportActor From(ClaimsPrincipal user)
    {
        ArgumentNullException.ThrowIfNull(user);
        return new ImportActor(user.FindFirst("sub")?.Value ?? user.FindFirst(ClaimTypes.NameIdentifier)?.Value);
    }
}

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
/// A batch whose commit was requested, but neither its commit nor its abort was confirmed: it may be
/// on the inbox or not. Sending the same snapshot again settles it either way.
/// </summary>
/// <param name="message">What happened.</param>
/// <param name="sent">The events sent before the commit, without <c>BatchCompleted</c>.</param>
/// <param name="innerException">The error of the commit or of the abort.</param>
public sealed class BatchOutcomeUnknownException(string message, int sent, Exception innerException)
    : Exception(message, innerException)
{
    /// <summary>The events sent before the commit, without <c>BatchCompleted</c>.</summary>
    public int Sent { get; } = sent;
}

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
/// An event whose body is larger than <see cref="Gaeco.Graph.Contracts.GraphJson.MaxMessageBytes"/>: the event
/// router would refuse its whole batch, so the batch is aborted before it is sent.
/// </summary>
/// <param name="message">Which event, and how large it is.</param>
public sealed class EventTooLargeException(string message) : Exception(message);

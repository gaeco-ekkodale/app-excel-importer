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

/// <summary>
/// Gives the memory of a large import back to the system once it is over.
/// </summary>
/// <remarks>
/// An import leaves a heap of a hundred megabytes and more behind, almost all of it garbage. An
/// idle importer allocates too little for the garbage collector ever to collect the oldest
/// generation again, so without this the container would keep that memory for hours. One
/// compacting collection that decommits what it frees, shortly after the request, costs a pause
/// of a few milliseconds per import.
/// </remarks>
public sealed class MemoryTrim(ILogger<MemoryTrim> logger)
{
    /// <summary>How long after the request the collection runs: by then its response is out and its objects are dropped.</summary>
    internal static readonly TimeSpan Delay = TimeSpan.FromSeconds(2);

    private int _scheduled;

    /// <summary>Schedules one collection after a large request; requests meanwhile share it.</summary>
    public void AfterLargeRequest()
    {
        if (Interlocked.Exchange(ref _scheduled, 1) == 1)
            return;

        _ = Task.Run(async () =>
        {
            await Task.Delay(Delay);
            Interlocked.Exchange(ref _scheduled, 0);

            var before = GC.GetTotalMemory(false);
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            logger.LogDebug("Trimmed the heap after a large request from {Before} to {After} bytes.",
                before, GC.GetTotalMemory(false));
        });
    }
}

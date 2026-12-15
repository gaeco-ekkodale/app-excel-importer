// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

namespace Gaeco.ExcelImporter.Api.Benchmarks;

using Gaeco.ExcelImporter.Api.Messaging;
using Gaeco.ExcelImporter.Api.Services;
using Gaeco.ExcelImporter.Api.Services.Interfaces;
using Gaeco.ExcelImporter.Domain.Models;
using Gaeco.Graph.Contracts;
using global::Guideline.Model.Mapping.Model;

/// <summary>The one guideline of the benchmark; the projection is not what is measured.</summary>
internal sealed class BenchGuidelineSource : IGuidelineSource
{
    public Task<bool> HasGuidelinesAsync(CancellationToken cancellationToken = default) => Task.FromResult(true);

    public Task<IGuidelineResolver> CreateResolverAsync(IMappingDocument mappingDocument, CancellationToken cancellationToken = default) =>
        Task.FromResult<IGuidelineResolver>(BenchModel.Resolver());
}

/// <summary>Marks the start of the delivery: the file is read and collapsed by then.</summary>
internal sealed class ProbedDelivery(ImportDeliveryService inner, Memory memory) : IImportDeliveryService
{
    public Task<ImportDeliveryResult> DeliverAsync(
        Guid useCaseId, Guid importSourceId, string fileName, CollapsedImport import, ImportActor? actor = null,
        bool keepMissing = false, Func<string, string, bool>? mayWrite = null, CancellationToken cancellationToken = default)
    {
        memory.Step("deliver");
        memory.Dump("read");
        return inner.DeliverAsync(useCaseId, importSourceId, fileName, import, actor, keepMissing, mayWrite, cancellationToken);
    }

    public Task<DeliveryPreview> PreviewAsync(
        Guid useCaseId, Guid? importSourceId, CollapsedImport import, Func<string, string, bool>? mayWrite = null,
        CancellationToken cancellationToken = default) =>
        inner.PreviewAsync(useCaseId, importSourceId, import, mayWrite, cancellationToken);

    public Task<WithdrawalResult> WithdrawAllAsync(
        Guid useCaseId, Guid importSourceId, string fileName, ImportActor? actor = null, CancellationToken cancellationToken = default) =>
        inner.WithdrawAllAsync(useCaseId, importSourceId, fileName, actor, cancellationToken);

    public Task<RemovalPreview> PreviewWithdrawAllAsync(Guid useCaseId, Guid importSourceId, CancellationToken cancellationToken = default) =>
        inner.PreviewWithdrawAllAsync(useCaseId, importSourceId, cancellationToken);
}

/// <summary>Marks the first event of a batch and its commit, and counts the events sent.</summary>
internal sealed class ProbedProducer(GraphEventProducer inner, Memory memory) : IGraphEventProducer
{
    public int Sent { get; private set; }

    /// <summary>The events sent in the current run.</summary>
    public int SentInRun { get; set; }

    /// <summary>The events of the run, for taking a dump halfway through.</summary>
    public int Expected { get; set; }

    public Task InitializeAsync(CancellationToken cancellationToken = default) => inner.InitializeAsync(cancellationToken);

    public async Task<int> SendBatchAsync(
        IAsyncEnumerable<InboxEvent> events, BatchCompleted completed, GraphEventSend? send = null, CancellationToken cancellationToken = default)
    {
        var sent = await inner.SendBatchAsync(Probe(events), completed, send, cancellationToken);
        memory.Step("committed");
        return sent;
    }

    private async IAsyncEnumerable<InboxEvent> Probe(IAsyncEnumerable<InboxEvent> events)
    {
        await foreach (var inboxEvent in events)
        {
            if (SentInRun == 0)
                memory.Step("send");
            Sent++;
            SentInRun++;
            if (Expected > 0 && SentInRun == Expected / 2)
                memory.Dump("sending");
            yield return inboxEvent;
        }
    }
}

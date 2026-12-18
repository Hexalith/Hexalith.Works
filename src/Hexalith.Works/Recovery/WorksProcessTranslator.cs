using System.Diagnostics;
using System.Runtime.ExceptionServices;

using System.Text.Json;

using Hexalith.EventStore.Client.Processes;
using Hexalith.EventStore.Client.Gateway;
using Hexalith.EventStore.Contracts.Effects;
using Hexalith.EventStore.Contracts.Events;
using Hexalith.EventStore.Contracts.Processes;
using Hexalith.EventStore.Contracts.Streams;
using Hexalith.Works.Contracts.Commands;
using Hexalith.Works.Contracts.Events;
using Hexalith.Works.Contracts.ValueObjects;
using Hexalith.Works.Reactor;
using Hexalith.Works.Runtime;

using Microsoft.Extensions.Logging;

namespace Hexalith.Works.Recovery;

/// <summary>Acquires authoritative read-only relationship context around the pure Works Reactor translations.</summary>
internal sealed partial class WorksProcessTranslator(WorksSourceStreamReader streams, ILogger<WorksProcessTranslator>? logger = null) : IProcessTranslator
{
    private readonly WorksSourceStreamReader _streams = streams ?? throw new ArgumentNullException(nameof(streams));

    private static long _nextObservation;

    /// <inheritdoc/>
    public async ValueTask<IReadOnlyList<ProcessEffect>> TranslateAsync(ProcessSource source, StreamReadEvent streamEvent,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(streamEvent);
        long observation = Interlocked.Increment(ref _nextObservation);
        string type = (streamEvent.EventTypeName is { Length: <= 512 } name ? name : string.Empty).Split(',')[0].Split('.').Last();
        string kind = type is nameof(WorkItemCancelled) or nameof(WorkItemExpired) or nameof(WorkItemCompleted) or nameof(WorkItemRescheduled)
            or nameof(WorkItemSuspended) ? type : "other";
        long began = Stopwatch.GetTimestamp();
        TryObserve(() => TranslationStarted(logger!, observation, kind));
        try
        {
            var result = await TranslateCoreAsync(source, streamEvent, cancellationToken).ConfigureAwait(false);
            TryObserve(() => TranslationCompleted(logger!, observation, kind, Stopwatch.GetElapsedTime(began).TotalMilliseconds, "completed", result.Count));
            return result;
        }
        catch (Exception exception)
        {
            TryObserve(() => TranslationCompleted(logger!, observation, kind, Stopwatch.GetElapsedTime(began).TotalMilliseconds,
                exception is OperationCanceledException ? "cancelled" : "failed", null));
            throw;
        }
    }

    private void TryObserve(Action write)
    {
        try { if (logger?.IsEnabled(LogLevel.Debug) == true) write(); }
        catch (Exception exception) when (exception is not OutOfMemoryException) { }
    }

    [LoggerMessage(290101, LogLevel.Debug, "Works process translation {Observation} started; kind={Kind}.")]
    private static partial void TranslationStarted(ILogger logger, long observation, string kind);

    [LoggerMessage(290102, LogLevel.Debug, "Works process translation {Observation} completed; kind={Kind}, milliseconds={Milliseconds}, outcome={Outcome}, effects={Effects}.")]
    private static partial void TranslationCompleted(ILogger logger, long observation, string kind, double milliseconds, string outcome, int? effects);

    private async ValueTask<IReadOnlyList<ProcessEffect>> TranslateCoreAsync(ProcessSource source, StreamReadEvent streamEvent,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(streamEvent);
        source.Validate();
        if (source.Domain is not ("work" or "work-tree") || streamEvent.MetadataVersion != 1 || streamEvent.PayloadVersion is not (null or 1)
            || !string.Equals(streamEvent.SerializationFormat, "json", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Works process evidence has invalid scope or encoding.");
        IEventPayload payload = WorksRecoveryEventDecoder.Decode(streamEvent.EventTypeName, streamEvent.Payload);
        if ((payload is IWorkTreeEvent) != (source.Domain == "work-tree")
            || !WorksEventIdentity.Matches(payload, source.Tenant, source.Aggregate))
            throw new InvalidOperationException("Works process payload differs from its source identity.");
        WorksExpiryEvidence.Validate(payload, source.Tenant, source.Aggregate);
        bool treeEffect = payload is IWorkTreeEvent or ChildAdmitted or WorkItemCreated { Authorization: not null };
        if (!treeEffect && payload is not (WorkItemCancelled or WorkItemExpired or WorkItemCompleted or WorkItemRescheduled or WorkItemSuspended)) return [];
        // Only a child await can be satisfied before it is committed; other suspensions need no relationship context.
        if (payload is WorkItemSuspended { AwaitConditions: var awaited }
            && !awaited.Any(static condition => condition?.Kind == AwaitConditionKind.ChildCompleted)) return [];

        IReadOnlyList<WorksCommittedEvent> history = await _streams.ReadAsync(source.Tenant, source.Aggregate, cancellationToken, source.Domain).ConfigureAwait(false);
        WorksCommittedEvent committed = history.SingleOrDefault(fact => fact.Envelope.SequenceNumber == streamEvent.SequenceNumber)
            ?? throw new InvalidOperationException("The process event is absent from its committed source stream.");
        if (committed.Envelope.MessageId != streamEvent.MessageId
            || committed.Envelope.EventTypeName != streamEvent.EventTypeName
            || !committed.Envelope.Payload.AsSpan().SequenceEqual(streamEvent.Payload))
            throw new InvalidOperationException("Process event semantics differ from the committed source.");

        if (treeEffect) return TranslateTree(committed);
        if (payload is WorkItemRescheduled) return [];

        if (payload is WorkItemCompleted completed)
            return await ChildResumeAsync(source, streamEvent, completed, history, cancellationToken).ConfigureAwait(false);

        if (payload is WorkItemSuspended suspended)
            return await SuspensionChildResumeAsync(source, streamEvent, suspended, history, cancellationToken).ConfigureAwait(false);

        ChildSpawned[] children = [.. history.Where(fact => fact.Envelope.SequenceNumber < streamEvent.SequenceNumber)
            .Select(fact => fact.Payload).OfType<ChildSpawned>()
            .DistinctBy(child => child.ChildWorkItemId.Value).OrderBy(child => child.ChildWorkItemId.Value, StringComparer.Ordinal)];
        var descendants = new List<CascadeDescendant>();
        // Eight independent child histories share the existing SDK sixteen-read admission limit and caller deadline.
        // Only one fixed-size batch is retained, and sorted validation preserves failure precedence.
        foreach (ChildSpawned[] batch in children.Chunk(8))
        {
            var contexts = batch.Select(child => ReadChildAsync(child, cancellationToken)).ToArray();
            try
            {
                for (int index = 0; index < batch.Length; index++)
                {
                    var context = await contexts[index].ConfigureAwait(false);
                    cancellationToken.ThrowIfCancellationRequested();
                    ChildSpawned child = batch[index];
                    context.Failure?.Throw();
                    IReadOnlyList<WorksCommittedEvent> related = context.Facts!;
                    WorkItemCreated? creation = related.Select(fact => fact.Payload).OfType<WorkItemCreated>().SingleOrDefault();
                    if (creation is null) throw new ProcessEvidenceUnavailableException();
                    if (creation.Parent is null || creation.Parent.TenantId.Value != source.Tenant
                        || creation.Parent.WorkItemId.Value != source.Aggregate)
                        throw new InvalidOperationException("Works cascade relationship evidence is inconsistent.");
                    // Current terminal state cannot remove a planned effect after a target commit.
                    // Every direct target keeps its immutable intent and receipt-backed replay.
                    descendants.Add(new CascadeDescendant(child.TenantId, child.ChildWorkItemId, IsTerminal: false));
                }
            }
            finally
            {
                // A known evidence failure must not cancel healthy read-only siblings: that artificial
                // failure burst can open the shared Dapr invocation circuit. Observe this bounded batch
                // as it finishes under each reader's existing context deadline or caller cancellation.
                // No late result reaches validation/effects; the SDK retains provider slots until termination.
                _ = Task.WhenAll(contexts).ContinueWith(static completed => { _ = completed.Exception; },
                    CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
                cancellationToken.ThrowIfCancellationRequested();
            }
        }

        return payload switch
        {
            WorkItemCancelled cancelled => [.. TerminalCascadeTranslator.ToCascadeCommands(cancelled, descendants)
                .Select(command => Effect(EffectKindCatalog.CascadeCancel, command.WorkItemId.Value, nameof(CancelWorkItem), command))],
            WorkItemExpired expired => [.. TerminalCascadeTranslator.ToCascadeCommands(expired, descendants)
                .Select(command => Effect(EffectKindCatalog.CascadeExpire, command.WorkItemId.Value, nameof(ExpireWorkItem), command))],
            _ => [],
        };

        async Task<(IReadOnlyList<WorksCommittedEvent>? Facts, ExceptionDispatchInfo? Failure)> ReadChildAsync(ChildSpawned child, CancellationToken batchToken)
        {
            try
            {
                return (await _streams.ReadAsync(source.Tenant, child.ChildWorkItemId.Value, batchToken).ConfigureAwait(false), null);
            }
            catch (EventStoreGatewayException exception) when (exception.StatusCode == 404
                && (exception.Code == StreamReplayReasonCodes.MissingStream || exception.ReasonCode == StreamReplayReasonCodes.MissingStream))
            {
                // SpawnChild can precede the separate child creation; this is retryable evidence loss.
                return (null, ExceptionDispatchInfo.Capture(new ProcessEvidenceUnavailableException(exception)));
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                return (null, ExceptionDispatchInfo.Capture(exception));
            }
        }
    }

    private async Task<IReadOnlyList<ProcessEffect>> ChildResumeAsync(ProcessSource source, StreamReadEvent envelope,
        WorkItemCompleted completed, IReadOnlyList<WorksCommittedEvent> history, CancellationToken cancellationToken)
    {
        ParentWorkItemReference? parent = history.Select(fact => fact.Payload).OfType<WorkItemCreated>().SingleOrDefault()?.Parent;
        if (parent is null) return [];
        if (parent.TenantId.Value != source.Tenant)
            throw new InvalidOperationException("Works child-completion parent is outside the source tenant.");
        IReadOnlyList<WorksCommittedEvent> related = await _streams.ReadAsync(source.Tenant, parent.WorkItemId.Value, cancellationToken).ConfigureAwait(false);
        if (!related.Select(fact => fact.Payload).OfType<ChildSpawned>().Any(child => child.ChildWorkItemId == completed.WorkItemId))
            throw new InvalidOperationException("Works child-completion parent has no matching child relationship.");
        IReadOnlyList<AwaitCondition> conditions = [];
        foreach (WorksCommittedEvent fact in related)
        {
            switch (fact.Payload)
            {
                case WorkItemSuspended suspended: conditions = suspended.AwaitConditions; break;
                case WorkItemResumed or WorkItemCancelled or WorkItemExpired or WorkItemCompleted or WorkItemRejected:
                    conditions = []; break;
            }
        }

        return [.. ChildCompletionResumeTranslator.ToResumeCommands(completed,
            [new AwaitingParent(parent.TenantId, parent.WorkItemId, conditions)])
            .Select(command => Effect(EffectKindCatalog.ChildCompletionResume, command.WorkItemId.Value, nameof(ResumeWorkItem), command))];
    }

    /// <summary>
    /// Reconciles a child completion that was checkpointed before its parent suspended on it. A completion translated
    /// while the parent was not waiting has no effect, so the parent's own suspension resumes it when one awaited,
    /// reciprocally related child has already completed. Later acts on the parent own its state instead.
    /// </summary>
    private async Task<IReadOnlyList<ProcessEffect>> SuspensionChildResumeAsync(ProcessSource source, StreamReadEvent envelope,
        WorkItemSuspended suspended, IReadOnlyList<WorksCommittedEvent> history, CancellationToken cancellationToken)
    {
        if (history.Any(fact => fact.Envelope.SequenceNumber > envelope.SequenceNumber
                && fact.Payload is WorkItemSuspended or WorkItemResumed or WorkItemCancelled or WorkItemExpired or WorkItemCompleted or WorkItemRejected))
            return [];
        var spawned = new HashSet<string>(history.Where(fact => fact.Envelope.SequenceNumber < envelope.SequenceNumber)
            .Select(fact => fact.Payload).OfType<ChildSpawned>().Select(child => child.ChildWorkItemId.Value), StringComparer.Ordinal);
        // Awaited children in condition order, once each; a null or non-child condition has no relationship context.
        WorkItemId[] awaitedChildren = [.. suspended.AwaitConditions
            .Where(static condition => condition?.Kind == AwaitConditionKind.ChildCompleted && condition.ChildWorkItemId is not null)
            .Select(static condition => condition!.ChildWorkItemId!).DistinctBy(static child => child.Value)];
        foreach (WorkItemId child in awaitedChildren)
        {
            // Without the parent's reciprocal ChildSpawned this path does not resume; the child-side path owns that refusal.
            if (!spawned.Contains(child.Value)) continue;
            IReadOnlyList<WorksCommittedEvent> related;
            try
            {
                related = await _streams.ReadAsync(source.Tenant, child.Value, cancellationToken).ConfigureAwait(false);
            }
            catch (EventStoreGatewayException exception) when (exception.StatusCode == 404
                && (exception.Code == StreamReplayReasonCodes.MissingStream || exception.ReasonCode == StreamReplayReasonCodes.MissingStream))
            {
                // An uncreated child has not completed; its own completion will find this suspension.
                continue;
            }

            // A rejected creation or a child claiming another parent cannot complete this wait. This reconciliation
            // does not quarantine the parent's source over it: the cascade and child-completion paths keep their refusals.
            if (related.Select(fact => fact.Payload).OfType<WorkItemCreated>().SingleOrDefault() is not { Parent: { } claimed }
                || claimed.TenantId.Value != source.Tenant || claimed.WorkItemId.Value != source.Aggregate) continue;
            if (related.Select(fact => fact.Payload).OfType<WorkItemCompleted>().FirstOrDefault() is not { } completed) continue;

            // One effect per source event: the first completed awaited child resumes the parent.
            return [.. ChildCompletionResumeTranslator.ToResumeCommands(completed,
                    [new AwaitingParent(suspended.TenantId, suspended.WorkItemId, suspended.AwaitConditions)])
                .Take(1)
                .Select(command => Effect(EffectKindCatalog.ChildCompletionResume, command.WorkItemId.Value, nameof(ResumeWorkItem), command))];
        }

        return [];
    }

    // This method is reached only after the SDK stream reader has verified the source bytes,
    // message and occurrence against contiguous committed history, including the complete Registry fold.
    internal static IReadOnlyList<ProcessEffect> TranslateTree(WorksCommittedEvent fact)
    {
        long occurrence = fact.Envelope.SequenceNumber;
        return fact.Payload switch
        {
            ChildRequested request => [Tree("work", request.Request.Parent.Value, new AdmitChild(request.RequestId, request.Request))],
            ChildAdmitted admitted => [Tree("work-tree", "registry", new ReserveWorkTreeEdge(admitted.Admission, occurrence))],
            EdgeReserved reserved => [Tree("work-tree", "registry", new AuthorizeChildCreation(reserved.Admission, occurrence))],
            ChildCreateAuthorized authorized => [Create(authorized.Authorization)],
            WorkItemCreated { Authorization: { } proof } created when proof.Matches(created)
                => [Tree("work-tree", "registry", new AttachWorkTreeEdge(proof, occurrence))],
            EdgeAttached attached => [Bookkeeping(attached.Authorization)],
            EdgeRefused => [],
            _ => throw new InvalidOperationException("Unsupported work-tree effect source."),
        };

        static ProcessEffect Tree<T>(string domain, string target, T command)
            => new(EffectKindCatalog.Registry, domain, target, EffectKindCatalog.PrimaryTargetOrdinal,
                typeof(T).Name, JsonSerializer.SerializeToUtf8Bytes(command));

        static ProcessEffect Create(ChildAuthorization authorization)
        {
            ChildRequest request = authorization.Admission.Request;
            return Tree("work", request.Child.Value, new CreateWorkItem(request.TenantId, request.Child,
                request.Obligation.Description, authorization.Admission.InitialEffort(), request.Schedule,
                new ParentWorkItemReference(request.TenantId, request.Parent), request.ExecutorBinding,
                request.ConversationCorrelationId) { Authorization = authorization });
        }

        static ProcessEffect Bookkeeping(ChildAuthorization authorization)
        {
            ChildRequest request = authorization.Admission.Request;
            return Tree("work", request.Parent.Value, new SpawnChild(request.TenantId, request.Parent,
                request.Child, request.Obligation.Description, authorization.Admission.InitialEffort(), request.Schedule,
                request.ExecutorBinding, request.ConversationCorrelationId, request.SuspendParentUntilChildCompletes)
                { Authorization = authorization });
        }
    }

    private static ProcessEffect Effect<TCommand>(string kind, string target, string type, TCommand command)
        => new(kind, "work", target, EffectKindCatalog.PrimaryTargetOrdinal, type, JsonSerializer.SerializeToUtf8Bytes(command));
}

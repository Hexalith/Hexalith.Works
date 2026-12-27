using Hexalith.EventStore.Client.Processes;
using Hexalith.EventStore.Contracts.Identity;
using Hexalith.EventStore.Contracts.Streams;
using Hexalith.EventStore.DomainService;
using Hexalith.Works.Contracts.Commands;
using Hexalith.Works.Contracts.Events;
using Hexalith.Works.Contracts.State;
using Hexalith.Works.Contracts.ValueObjects;
using Hexalith.Works.Recovery;
using Hexalith.Works.Runtime;

namespace Hexalith.Works.IntegrationTests;

/// <summary>Payload-free evidence for comparing a settled two-parent race across retries and restart.</summary>
/// <param name="Tenant">Synthetic tenant shared by all four streams.</param>
/// <param name="Child">Contested work item.</param>
/// <param name="Winner">Parent with the sole attached edge.</param>
/// <param name="Loser">Parent whose request was refused.</param>
/// <param name="ReservationId">Stable creation authorization.</param>
/// <param name="FencingToken">Registry fence.</param>
/// <param name="RegistryHead">Last committed Registry envelope.</param>
/// <param name="ChildHead">Last committed child envelope.</param>
/// <param name="WinnerHead">Last committed winning parent envelope.</param>
/// <param name="LoserHead">Last committed losing parent envelope.</param>
internal sealed record WorkTreeRaceEvidence(string Tenant, string Child, string Winner, string Loser,
    string ReservationId, long FencingToken, long RegistryHead, long ChildHead, long WinnerHead, long LoserHead)
{
    /// <summary>Gets the ordered envelope positions and known event names, without Raw Acts.</summary>
    private static string Describe(IEnumerable<WorksCommittedEvent> history)
        => string.Join(",", history.Select(fact => $"{fact.Envelope.SequenceNumber}/{fact.Payload.GetType().Name}"));

    /// <summary>Gets the ordered Registry event positions and names.</summary>
    public required string RegistryEvents { get; init; }
    /// <summary>Gets the ordered Child event positions and names.</summary>
    public required string ChildEvents { get; init; }
    /// <summary>Gets the ordered Winner event positions and names.</summary>
    public required string WinnerEvents { get; init; }
    /// <summary>Gets the ordered Loser event positions and names.</summary>
    public required string LoserEvents { get; init; }

    /// <summary>Validates an admission at the barrier before either parent can reserve.</summary>
    internal static ChildAdmission ReadAdmission(IReadOnlyList<StreamReadEvent> history, RequestChild input)
    {
        var admitted = history.Single(e => e.EventTypeName.Split('.').Last() == nameof(ChildAdmitted));
        Require(admitted == history[^1] && admitted.MetadataVersion == 1 && admitted.PayloadVersion is null or 1
            && string.Equals(admitted.SerializationFormat, "json", StringComparison.OrdinalIgnoreCase));
        var fact = (ChildAdmitted)WorksRecoveryEventDecoder.Decode(admitted.EventTypeName, admitted.Payload);
        Require(fact.Admission.RequestId == input.RequestId && fact.Admission.Request == input.Request
            && WorksEventIdentity.Matches(fact, input.Request.TenantId.Value, input.Request.Parent.Value));
        return fact.Admission;
    }

    /// <summary>Checks only a matched conflict was appended, preserving the original admitted request and wait.</summary>
    internal static void VerifyConflict(IReadOnlyList<StreamReadEvent> before, IReadOnlyList<StreamReadEvent> after,
        IReadOnlyList<StreamReadEvent> treeBefore, IReadOnlyList<StreamReadEvent> tree, RequestChild winner, RequestChild changed)
    {
        static void Prefix(IReadOnlyList<StreamReadEvent> prior, IReadOnlyList<StreamReadEvent> current)
        {
            Require(current.Count == prior.Count + 1);
            for (int i = 0; i < prior.Count; i++)
                Require(prior[i].SequenceNumber == current[i].SequenceNumber && prior[i].EventTypeName == current[i].EventTypeName
                    && prior[i].Payload.AsSpan().SequenceEqual(current[i].Payload));
        }

        Prefix(before, after);
        Prefix(treeBefore, tree);
        var registry = new WorkTreeState();
        foreach (var item in tree)
            registry.Replay((IWorkTreeEvent)WorksRecoveryEventDecoder.Decode(item.EventTypeName, item.Payload));
        var state = ReplayParent([.. before.Select(item => new WorksCommittedEvent(item,
            WorksRecoveryEventDecoder.Decode(item.EventTypeName, item.Payload)))], winner).State;
        var conflict = (ChildRequestConflicted)WorksRecoveryEventDecoder.Decode(after[^1].EventTypeName, after[^1].Payload);
        state.Apply(conflict);
        var refused = registry.Refusals.Single(e => e.Reason == "conflict");
        Require(refused.RequestId == winner.RequestId && refused.Parent == winner.Request.Parent
            && refused.OriginalDigest == ChildAdmission.ComputeDigest(winner.RequestId, winner.Request, null)
            && refused.RequestDigest == ChildAdmission.ComputeDigest(changed.RequestId, changed.Request, null)
            && conflict.RequestId == winner.RequestId && conflict.OriginalDigest == refused.OriginalDigest
            && conflict.ConflictingDigest == refused.RequestDigest && state.ChildConflicts.Count == 1
            && state.Admissions.Single() == registry.Attached.Single().Value.Authorization.Admission
            && state.SpawnedChildWorkItemIds.Single() == winner.Request.Child && state.Status == WorkItemStatus.Suspended
            && state.AwaitConditions.Single() == new AwaitCondition(winner.Request.Child));
    }

    /// <summary>Every process must have consumed the observed head without a retained effect or failure.</summary>
    internal async Task VerifyDrainAsync(ProcessCheckpointStore checkpoints, CancellationToken token)
    {
        await CheckAsync("work-tree", WorkTreeState.Registry, RegistryHead).ConfigureAwait(false);
        await CheckAsync("work", Child, ChildHead).ConfigureAwait(false);
        await CheckAsync("work", Winner, WinnerHead).ConfigureAwait(false);
        await CheckAsync("work", Loser, LoserHead).ConfigureAwait(false);

        async Task CheckAsync(string domain, string id, long head)
        {
            var state = await checkpoints.GetAsync(new ProcessSource(Tenant, domain, id), token).ConfigureAwait(false);
            Require(state.Checkpoint == head && state.Status == ProcessSourceStatus.Active
                && state.PendingPlan is null && state.FailureSequence is null && state.ReasonCode is null);
        }
    }

    /// <summary>Replays the two parents independently and checks their assertions against a fresh Registry fold.</summary>
    internal static async Task<WorkTreeRaceEvidence> ReadAsync(HttpClient client, RequestChild first,
        RequestChild second, CancellationToken cancellationToken)
    {
        ChildRequest request = first.Request;
        Require(request.TenantId == second.Request.TenantId && request.Child == second.Request.Child
            && request.Parent != second.Request.Parent && request.SuspendParentUntilChildCompletes
            && second.Request.SuspendParentUntilChildCompletes);
        string tenant = request.TenantId.Value;
        string child = request.Child.Value;
        var left = await ReadAsync("work", request.Parent.Value).ConfigureAwait(false);
        var right = await ReadAsync("work", second.Request.Parent.Value).ConfigureAwait(false);
        var creation = await ReadAsync("work", child).ConfigureAwait(false);
        var tree = await ReadAsync("work-tree", WorkTreeState.Registry).ConfigureAwait(false);
        var parentA = ReplayParent(left, first);
        var parentB = ReplayParent(right, second);

        var registry = new WorkTreeState();
        foreach (WorksCommittedEvent fact in tree)
            registry.Replay((IWorkTreeEvent)fact.Payload);
        Require(registry.Requests.Count == 2 && registry.Reservations.Count == 1
            && registry.Creating.Count == 0 && registry.Attached.Count == 1);
        EdgeAttached attached = registry.Attached[child];
        ChildAuthorization proof = attached.Authorization;
        bool firstWon = proof.Admission.Request.Parent == request.Parent;
        var winner = firstWon ? parentA : parentB;
        var loser = firstWon ? parentB : parentA;
        ChildAdmission lost = loser.State.Admissions.Single();
        EdgeRefused refusal = registry.Refusals.Single();
        Require(registry.Requests.Any(e => e.Request == lost.Request && e.RequestId == lost.RequestId)
            && refusal.Reason == "owner" && refusal.Parent == lost.Request.Parent && refusal.Child == request.Child
            && refusal.RequestId == lost.RequestId && refusal.RequestDigest == ChildAdmission.ComputeDigest(lost.RequestId, lost.Request, null));
        Require(creation.Single() is { Payload: WorkItemCreated created } && proof.Matches(created)
            && created.Obligation == proof.Admission.Request.Obligation && created.InitialEffort is null
            && created.Schedule == proof.Admission.Request.Schedule && created.ExecutorBinding == proof.Admission.Request.ExecutorBinding
            && created.ConversationCorrelationId == proof.Admission.Request.ConversationCorrelationId
            && attached.ChildCreationSequence == creation.Single().Envelope.SequenceNumber);
        Require(winner.State.Admissions.Single() == proof.Admission
            && registry.Reservations[child].ParentAdmissionSequence == winner.Position
            && winner.Spawn?.Authorization == proof && winner.Spawn.Obligation == proof.Admission.Request.Obligation
            && winner.Spawn.InitialEffort is null && winner.Spawn.Schedule == proof.Admission.Request.Schedule
            && winner.Spawn.ExecutorBinding == proof.Admission.Request.ExecutorBinding
            && winner.Spawn.ConversationCorrelationId == proof.Admission.Request.ConversationCorrelationId
            && winner.Spawn.SuspendParentUntilChildCompletes && winner.State.Status == WorkItemStatus.Suspended
            && winner.State.SpawnedChildWorkItemIds.Single() == request.Child
            && winner.State.AwaitConditions.Single() == new AwaitCondition(request.Child));
        Require(loser.Spawn is null && loser.State.Status == WorkItemStatus.InProgress
            && loser.State.SpawnedChildWorkItemIds.Count == 0 && loser.State.AwaitConditions.Count == 0);
        return new(tenant, child, proof.Admission.Request.Parent.Value, lost.Request.Parent.Value,
            proof.ReservationId, proof.FencingToken, tree[^1].Envelope.SequenceNumber, creation[^1].Envelope.SequenceNumber,
            (firstWon ? left : right)[^1].Envelope.SequenceNumber, (firstWon ? right : left)[^1].Envelope.SequenceNumber)
        {
            RegistryEvents = Describe(tree),
            ChildEvents = Describe(creation),
            WinnerEvents = Describe(firstWon ? left : right),
            LoserEvents = Describe(firstWon ? right : left),
        };

        async Task<List<WorksCommittedEvent>> ReadAsync(string domain, string id)
        {
            var target = new AggregateIdentity(tenant, domain, id);
            var (head, events) = await WorksAppHostSmokeHarness.ReadStreamAsync(client, target, cancellationToken, pageSize: 2)
                .ConfigureAwait(false);
            Require(head > 0);
            List<WorksCommittedEvent> facts = [];
            foreach (var envelope in events)
            {
                Require(envelope.MetadataVersion == 1 && envelope.PayloadVersion is null or 1
                    && string.Equals(envelope.SerializationFormat, "json", StringComparison.OrdinalIgnoreCase));
                var payload = WorksRecoveryEventDecoder.Decode(envelope.EventTypeName, envelope.Payload);
                Require((payload is IWorkTreeEvent) == (domain == "work-tree") && WorksEventIdentity.Matches(payload, tenant, id));
                facts.Add(new(envelope, payload));
            }
            return facts;
        }
    }

    private static (WorkItemState State, long Position, ChildSpawned? Spawn) ReplayParent(
        List<WorksCommittedEvent> history, RequestChild input)
    {
        var state = new WorkItemState();
        ChildSpawned? spawn = null;
        long position = 0;
        foreach (var fact in history)
        {
            switch (fact.Payload)
            {
                case WorkItemCreated { Parent: null } created when state.Sequence == 0: state.Apply(created); break;
                case WorkItemAssigned assigned: state.Apply(assigned); break;
                case WorkItemQueued queued: state.Apply(queued); break;
                case WorkItemClaimed claimed: state.Apply(claimed); break;
                case ReEstimated estimate: state.Apply(estimate); break;
                case ChildAdmitted admitted when state.Status == WorkItemStatus.InProgress && position == 0:
                    Require(admitted.Admission.Request == input.Request && admitted.Admission.RequestId == input.RequestId);
                    state.Apply(admitted);
                    position = fact.Envelope.SequenceNumber;
                    break;
                case ChildSpawned child when position > 0 && spawn is null:
                    state.Apply(child);
                    spawn = child;
                    break;
                case WorkItemSuspended suspended when spawn is not null && state.AwaitConditions.Count == 0:
                    state.Apply(suspended);
                    break;
                default: throw new InvalidOperationException("Unexpected parent history in the race.");
            }
        }
        Require(position > 0);
        return (state, position, spawn);
    }

    private static void Require(bool valid)
    {
        if (!valid) throw new InvalidOperationException("The four streams do not prove a single matching attachment.");
    }
}

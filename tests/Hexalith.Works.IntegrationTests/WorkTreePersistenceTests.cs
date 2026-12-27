using System.Text.Json;

using Hexalith.EventStore.Client.Gateway;
using Hexalith.EventStore.Client.Processes;
using Hexalith.EventStore.Contracts.Commands;
using Hexalith.EventStore.Contracts.Events;
using Hexalith.EventStore.Contracts.Identity;
using Hexalith.EventStore.Contracts.Projections;
using Hexalith.EventStore.Contracts.Results;
using Hexalith.EventStore.Contracts.Streams;
using Hexalith.EventStore.Server.Events;
using Hexalith.EventStore.Testing.Fakes;
using Hexalith.Works.Contracts.Commands;
using Hexalith.Works.Contracts.Events;
using Hexalith.Works.Contracts.Events.Rejections;
using Hexalith.Works.Contracts.State;
using Hexalith.Works.Contracts.ValueObjects;
using Hexalith.Works.Recovery;
using Hexalith.Works.Runtime;
using Hexalith.Works.Server.Aggregates;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using NSubstitute;
using Shouldly;

namespace Hexalith.Works.IntegrationTests;

/// <summary>Exercises the SDK event writer and reader on isolated actor state. Signed actor admission needs Platform.</summary>
public sealed class WorkTreePersistenceTests
{
    private readonly InMemoryStateManager _store = new();
    private static readonly TenantId _tenant = WorkItemV1Catalog.Tenant;
    private static readonly WorkItemId _parent = WorkItemV1Catalog.Item;
    private static readonly WorkItemId _registry = WorkItemV1Catalog.Registry;
    private static readonly Unit _point = new("point");

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task OriginalFieldsSurviveReestimateFreshTransportAndConflict(bool estimated, bool inherit)
    {
        var request = WorkItemV1Catalog.Request with
        {
            Estimated = estimated ? 12.5m : null,
            Unit = estimated ? new Unit("hour") : null,
            SuspendParentUntilChildCompletes = !estimated,
        };
        Unit? expectedUnit = estimated ? new Unit("hour") : inherit ? _point : null;
        WorkItemEffort? expectedEffort = estimated ? new(12.5m, new Unit("hour")) : null;
        var create = new CreateWorkItem(_tenant, _parent, "parent", inherit ? new WorkItemEffort(3, _point) : null);
        await CommitAsync(_parent, create, WorkItemAggregate.Handle(create, null));
        var assign = new AssignWorkItem(_tenant, _parent, WorkItemV1Catalog.Binding);
        await CommitAsync(_parent, assign, WorkItemAggregate.Handle(assign, await ParentAsync()));
        var claim = new ClaimWorkItem(_tenant, _parent, WorkItemV1Catalog.Binding);
        await CommitAsync(_parent, claim, WorkItemAggregate.Handle(claim, await ParentAsync()));

        var input = new RequestChild("stable", request);
        await RequestAsync(input);
        var admit = await TranslateAsync<AdmitChild>(_registry, 1);
        await CommitAsync(_parent, admit, WorkItemAggregate.Admit(admit, await ParentAsync()));
        var estimate = new ReEstimate(_tenant, _parent, 9, _point);
        await CommitAsync(_parent, estimate, WorkItemAggregate.Handle(estimate, await ParentAsync()));
        var parent = await ParentAsync();
        parent.InitialEffort.ShouldBe(new WorkItemEffort(9, _point));
        var admission = parent.Admissions.Single();
        admission.Request.ShouldBe(request);
        admission.ResolvedUnit.ShouldBe(expectedUnit);
        WorkItemAggregate.Admit(admit, parent).IsNoOp.ShouldBeTrue();
        await RequestAsync(input);
        var reserve = await TranslateAsync<ReserveWorkTreeEdge>(_parent, 4);
        reserve.ParentAdmissionSequence.ShouldBe(4);
        await CommitAsync(_registry, reserve, WorkTreeAggregate.Reserve(reserve, await TreeAsync(), 1));
        var reserved = (await TreeAsync()).Reservations.Single().Value;
        reserved.Admission.Request.ShouldBe(request);
        reserved.Admission.ResolvedUnit.ShouldBe(expectedUnit);
        var authorize = await TranslateAsync<AuthorizeChildCreation>(_registry, 2);
        await CommitAsync(_registry, authorize, WorkTreeAggregate.Authorize(authorize, await TreeAsync()));
        var child = await TranslateAsync<CreateWorkItem>(_registry, 3);
        await CommitAsync(request.Child, child, WorkItemAggregate.CreateAuthorized(child, null));
        var created = (await ReadAsync(request.Child)).Single().Payload.ShouldBeOfType<WorkItemCreated>();
        created.Obligation.ShouldBe(request.Obligation);
        created.InitialEffort.ShouldBe(expectedEffort);
        created.Schedule.ShouldBe(request.Schedule);
        created.ExecutorBinding.ShouldBe(request.ExecutorBinding);
        created.ConversationCorrelationId.ShouldBe(request.ConversationCorrelationId);
        created.Parent.ShouldBe(new ParentWorkItemReference(_tenant, _parent));
        var childState = new WorkItemState();
        childState.Apply(created);
        childState.CapturedUnit.ShouldBe(expectedUnit);
        var attach = await TranslateAsync<AttachWorkTreeEdge>(request.Child, 1);
        await CommitAsync(_registry, attach, WorkTreeAggregate.Attach(attach, await TreeAsync()));
        var spawn = await TranslateAsync<SpawnChild>(_registry, 4);
        Should.Throw<InvalidOperationException>(() => WorkItemAggregate.Bookkeep(spawn with { Schedule = null }, parent));
        Should.Throw<InvalidOperationException>(() => WorkItemAggregate.Bookkeep(spawn with { ProposedParentDepth = 2 }, parent));
        (await ReadAsync(_parent)).Count.ShouldBe(5);
        await CommitAsync(_parent, spawn, WorkItemAggregate.Bookkeep(spawn, await ParentAsync()));
        var spawned = (await ReadAsync(_parent)).Select(e => e.Payload).OfType<ChildSpawned>().Single();
        spawned.Obligation.ShouldBe(request.Obligation);
        spawned.InitialEffort.ShouldBe(expectedEffort);
        spawned.Schedule.ShouldBe(request.Schedule);
        spawned.ExecutorBinding.ShouldBe(request.ExecutorBinding);
        spawned.ConversationCorrelationId.ShouldBe(request.ConversationCorrelationId);
        spawned.SuspendParentUntilChildCompletes.ShouldBe(!estimated);
        spawned.Authorization.ShouldBe(created.Authorization);

        var changed = input with { Request = request with { Schedule = null } };
        await RequestAsync(changed);
        var conflict = await TranslateAsync<RecordChildConflict>(_registry, 5);
        await CommitAsync(_parent, conflict, WorkItemAggregate.RecordConflict(conflict, await ParentAsync()));
        await RequestAsync(changed);
        await RequestAsync(input);
        parent = await ParentAsync();
        WorkItemAggregate.RecordConflict(conflict, parent).IsNoOp.ShouldBeTrue();
        parent.ChildConflicts.Single().OriginalDigest.ShouldBe(ChildAdmission.ComputeDigest("stable", request, null));
        parent.ChildConflicts.Single().ConflictingDigest.ShouldBe(ChildAdmission.ComputeDigest("stable", changed.Request, null));
        parent.Admissions.Single().ShouldBe(admission);
        parent.SpawnedChildWorkItemIds.Single().ShouldBe(request.Child);
        parent.AwaitConditions.Count.ShouldBe(estimated ? 0 : 1);
        if (!estimated) parent.AwaitConditions.Single().ShouldBe(new AwaitCondition(request.Child));
        var tree = await TreeAsync();
        tree.Attached.Single().Value.Authorization.ShouldBe(created.Authorization);
        tree.Reservations.Count.ShouldBe(1);
        tree.Sequence.ShouldBe(5);
    }

    [Fact]
    public async Task PaddedBoundaryDrainsThroughBookkeepingAndFreshPair()
    {
        var request = WorkItemV1Catalog.Request with { Unit = _point, Estimated = 5, SuspendParentUntilChildCompletes = false };
        ChildRequest Padded(int count) => request with { Obligation = new(new string(' ', count) + "é<", request.Obligation.Reference) };
        var admission = new ChildAdmission("key", Padded(0), _point, ChildAdmission.ComputeDigest("key", Padded(0), _point));
        var proof = new ChildAuthorization(admission, admission.Digest, long.MaxValue);
        var creation = RegistryEffectEvidence.Translate(new ChildCreateAuthorized("registry", 3, _tenant, _registry, proof), 3).Single();
        var bookkeeping = RegistryEffectEvidence.Translate(new EdgeAttached("registry", 4, _tenant, _registry, proof, 1), 4).Single();
        int remaining = 262144 - Math.Max(creation.CommandPayload.Length + creation.CommandType.Length,
            bookkeeping.CommandPayload.Length + bookkeeping.CommandType.Length);
        var accepted = Padded(remaining / 2);
        await RequestAsync(new("big", Padded(remaining / 2 + 1)));
        (await TreeAsync()).Refusals.Single().Reason.ShouldBe("size");
        (await TreeAsync()).Requests.ShouldBeEmpty();
        var create = new CreateWorkItem(_tenant, _parent, "parent");
        await CommitAsync(_parent, create, WorkItemAggregate.Handle(create, null));
        await RequestAsync(new("key", accepted));
        var admit = await TranslateAsync<AdmitChild>(_registry, 2);
        await CommitAsync(_parent, admit, WorkItemAggregate.Admit(admit, await ParentAsync()));
        var reserve = await TranslateAsync<ReserveWorkTreeEdge>(_parent, 2);
        await CommitAsync(_registry, reserve, WorkTreeAggregate.Reserve(reserve, await TreeAsync(), 1));
        var authorize = await TranslateAsync<AuthorizeChildCreation>(_registry, 3);
        await CommitAsync(_registry, authorize, WorkTreeAggregate.Authorize(authorize, await TreeAsync()));
        var child = await TranslateAsync<CreateWorkItem>(_registry, 4);
        await CommitAsync(request.Child, child, WorkItemAggregate.CreateAuthorized(child, null));
        var attach = await TranslateAsync<AttachWorkTreeEdge>(request.Child, 1);
        await CommitAsync(_registry, attach, WorkTreeAggregate.Attach(attach, await TreeAsync()));
        var spawn = await TranslateAsync<SpawnChild>(_registry, 5);
        await CommitAsync(_parent, spawn, WorkItemAggregate.Bookkeep(spawn, await ParentAsync()));
        (await ReadAsync(request.Child)).Single().Payload.ShouldBeOfType<WorkItemCreated>().Obligation.ShouldBe(accepted.Obligation);
        (await ReadAsync(_parent)).Last().Payload.ShouldBeOfType<ChildSpawned>().Obligation.ShouldBe(accepted.Obligation);
        await RequestAsync(new("longer-fresh-pair-key", accepted));
        (await TreeAsync()).Sequence.ShouldBe(5);
    }

    [Fact]
    public async Task MissingParentRefusalPrecedesValidRequest()
    {
        var request = WorkItemV1Catalog.Request with { SuspendParentUntilChildCompletes = false };
        var absent = new WorkItemId("absent");
        await RequestAsync(new("first", request with { Parent = absent }));
        await RequestAsync(new("second", request));
        var first = await TranslateAsync<AdmitChild>(_registry, 1);
        await CommitAsync(absent, first, WorkItemAggregate.Admit(first, new()));
        (await ReadAsync(absent)).Single().Payload.ShouldBeOfType<WorkItemTransitionRejected>().FromStatus.ShouldBe(WorkItemStatus.Unknown);
        var create = new CreateWorkItem(_tenant, _parent, "parent");
        await CommitAsync(_parent, create, WorkItemAggregate.Handle(create, null));
        var second = await TranslateAsync<AdmitChild>(_registry, 2);
        await CommitAsync(_parent, second, WorkItemAggregate.Admit(second, await ParentAsync()));
        var reserve = await TranslateAsync<ReserveWorkTreeEdge>(_parent, 2);
        await CommitAsync(_registry, reserve, WorkTreeAggregate.Reserve(reserve, await TreeAsync(), 1));
        (await TreeAsync()).Reservations.Single().Value.Admission.RequestId.ShouldBe("second");
    }

    [Fact]
    public async Task RegistryReplaysIncreasingFencesAndRefusesShapeAndQuota()
    {
        var input = WorkItemV1Catalog.Request with { SuspendParentUntilChildCompletes = false };
        await RequestAsync(new("self", input with { Child = input.Parent }));
        (await TreeAsync()).Refusals.Single().Reason.ShouldBe("inadmissible");
        await DecideAsync("missing", input, null, 32, "quota");
        var first = (await DecideAsync("one", input, 2, 32, null)).ShouldNotBeNull();
        var next = input with { Parent = input.Child, Child = new("next") };
        await DecideAsync("cycle", next with { Child = input.Parent }, 2, 32, "cycle");
        await DecideAsync("depth", next, 2, 2, "depth");
        await DecideAsync("second", input with { Parent = new("other") }, 2, 32, "owner");
        var second = (await DecideAsync("two", next, 2, 32, null)).ShouldNotBeNull();
        second.FencingToken.ShouldBeGreaterThan(first.FencingToken);
        second.ReservationId.ShouldNotBe(first.ReservationId);
        await DecideAsync("full", input with { Child = new("overflow") }, 2, 32, "quota");
        await RequestAsync(new("one", input));
        await RequestAsync(new("two", next));
        var tree = await TreeAsync();
        tree.Creating.Count.ShouldBe(2);
        tree.LastFence.ShouldBe(second.FencingToken);
        tree.Reservations.Count.ShouldBe(2);
        var other = new TenantId("tenant-beta");
        var foreign = new RequestChild("one", input with { TenantId = other });
        Should.Throw<InvalidOperationException>(() => WorkTreeAggregate.Request(foreign, tree));
        await RequestAsync(foreign);
        var foreignTree = await TreeAsync(other);
        var admission = new ChildAdmission("one", foreign.Request, null, ChildAdmission.ComputeDigest("one", foreign.Request, null));
        var reserve = new ReserveWorkTreeEdge(admission, 2);
        await CommitAsync(_registry, reserve, WorkTreeAggregate.Reserve(reserve, foreignTree, 1), other);
        (await TreeAsync(other)).Reservations.Single().Value.TenantId.ShouldBe(other);
        (await TreeAsync()).Sequence.ShouldBe(tree.Sequence);
    }

    [Fact]
    public async Task AttachmentRequiresCommittedOccurrenceAndIdenticalCreationBytes()
    {
        var request = WorkItemV1Catalog.Request with { SuspendParentUntilChildCompletes = false };
        await DecideAsync("stable", request, 1, 32, null);
        var create = await TranslateAsync<CreateWorkItem>(_registry, 3);
        await CommitAsync(request.Child, create, WorkItemAggregate.CreateAuthorized(create, null));
        var actual = (await ReadAsync(request.Child)).Single();
        var source = new ProcessSource(_tenant.Value, "work", request.Child.Value);
        var gateway = Substitute.For<IEventStoreGatewayClient>();
        gateway.ReadWorkloadStreamAsync(Arg.Any<StreamReadRequest>(), Arg.Any<CancellationToken>()).Returns(
            new StreamReadPage(_tenant.Value, "work", request.Child.Value, [actual.Envelope],
                new StreamReadMetadata(0, null, 1, 1, 1, false, null)));
        var translator = new WorksProcessTranslator(new WorksSourceStreamReader(gateway, Options.Create(new WorksRecoveryOptions())));
        var token = TestContext.Current.CancellationToken;
        foreach (var uncommitted in new[] {
            actual.Envelope with { SequenceNumber = 2 },
            actual.Envelope with { MessageId = "other" },
            actual.Envelope with { Payload = [.. actual.Envelope.Payload, (byte)' '] },
        })
            await Should.ThrowAsync<InvalidOperationException>(() => translator.TranslateAsync(source, uncommitted, token).AsTask());
        (await TreeAsync()).Attached.ShouldBeEmpty();
        (await TreeAsync()).Sequence.ShouldBe(3);
        (await translator.TranslateAsync(source, actual.Envelope, token)).Single().CommandType.ShouldBe(nameof(AttachWorkTreeEdge));
    }

    [Theory]
    [InlineData("tenant")]
    [InlineData("parent")]
    [InlineData("child")]
    [InlineData("reservation")]
    [InlineData("fence")]
    [InlineData("digest")]
    public async Task ChangedTupleCannotCreateOrAttach(string field)
    {
        var request = WorkItemV1Catalog.Request with { SuspendParentUntilChildCompletes = false };
        var original = (await DecideAsync("stable", request, 1, 32, null)).ShouldNotBeNull();
        var altered = field switch
        {
            "tenant" => request with { TenantId = new("tenant-other") },
            "parent" => request with { Parent = new("other-parent") },
            "child" => request with { Child = new("other-child") },
            _ => request,
        };
        var admission = original.Admission with
        {
            Request = altered,
            Digest = field == "digest" ? WorkItemV1Catalog.ChangedDigest : ChildAdmission.ComputeDigest("stable", altered, null),
        };
        var changed = original with
        {
            Admission = admission,
            ReservationId = field == "reservation" ? WorkItemV1Catalog.ChangedDigest : original.ReservationId,
            FencingToken = field == "fence" ? original.FencingToken + 1 : original.FencingToken,
        };
        var adapter = new RegistryChildCreationEvidenceAdapter();
        var stored = await ReadAsync(_registry);
        ProjectionEventDto[] history = [.. stored.Select(e => new ProjectionEventDto(e.Envelope.EventTypeName,
            e.Envelope.Payload, "json", e.Envelope.SequenceNumber, e.Envelope.Timestamp, e.Envelope.CorrelationId!))];
        var creating = (adapter.FoldCreating(history, request.Child.Value) ?? throw new InvalidOperationException()).Creation;
        var create = await TranslateAsync<CreateWorkItem>(_registry, 3);
        adapter.ReadCommand(JsonSerializer.SerializeToUtf8Bytes(create)).ShouldBe(creating);
        var invalid = create with { TenantId = altered.TenantId, WorkItemId = altered.Child,
            Parent = new(altered.TenantId, altered.Parent), Authorization = changed };
        adapter.ReadCommand(JsonSerializer.SerializeToUtf8Bytes(invalid)).ShouldNotBe(creating);
        adapter.ReadCommand(JsonSerializer.SerializeToUtf8Bytes(create with { ProposedParentAncestors = [new(_tenant, request.Child)] })).ShouldBeNull();
        var tree = await TreeAsync();
        Should.Throw<InvalidOperationException>(() => WorkTreeAggregate.Attach(new(changed, 1), tree));
        Should.Throw<InvalidOperationException>(() => WorkTreeAggregate.Attach(new(original, 0), tree));
        (await ReadAsync(request.Child)).ShouldBeEmpty();
        (await ReadAsync(altered.Child, altered.TenantId)).ShouldBeEmpty();
        (await ReadAsync(_registry)).Count.ShouldBe(3);
        (await TreeAsync()).Attached.ShouldBeEmpty();
    }

    private async Task<ChildAuthorization?> DecideAsync(string key, ChildRequest request, int? quota, int depth, string? reason)
    {
        await RequestAsync(new(key, request)).ConfigureAwait(false);
        var tree = await TreeAsync().ConfigureAwait(false);
        var admission = new ChildAdmission(key, request, null, ChildAdmission.ComputeDigest(key, request, null));
        var reserve = new ReserveWorkTreeEdge(admission, 2);
        await CommitAsync(_registry, reserve, WorkTreeAggregate.Reserve(reserve, tree, quota, depth)).ConfigureAwait(false);
        tree = await TreeAsync().ConfigureAwait(false);
        if (reason is not null)
        {
            tree.Refusals.Single(e => e.RequestId == key).Reason.ShouldBe(reason);
            tree.Reservations.Values.Any(e => e.Admission.RequestId == key).ShouldBeFalse();
            return null;
        }
        var authorize = await TranslateAsync<AuthorizeChildCreation>(_registry, (await ReadAsync(_registry).ConfigureAwait(false)).Count).ConfigureAwait(false);
        await CommitAsync(_registry, authorize, WorkTreeAggregate.Authorize(authorize, tree)).ConfigureAwait(false);
        tree = await TreeAsync().ConfigureAwait(false);
        WorkTreeAggregate.Authorize(authorize, tree).IsNoOp.ShouldBeTrue();
        return tree.Creating[request.Child.Value].Authorization;
    }

    private async Task RequestAsync(RequestChild command)
    {
        var tree = await TreeAsync(command.Request.TenantId).ConfigureAwait(false);
        var result = WorkTreeAggregate.Request(command, tree);
        if (!result.IsNoOp) await CommitAsync(_registry, command, result, command.Request.TenantId).ConfigureAwait(false);
    }

    private async Task CommitAsync(WorkItemId item, object command, DomainResult result, TenantId? tenant = null)
    {
        var token = TestContext.Current.CancellationToken;
        string scope = (tenant ?? _tenant).Value;
        string domain = item == _registry ? "work-tree" : "work";
        string id = ByteAether.Ulid.Ulid.New().ToString();
        var envelope = new CommandEnvelope(id, scope, domain, item.Value, command.GetType().Name,
            JsonSerializer.SerializeToUtf8Bytes(command, command.GetType()), id, null, "synthetic", null);
        var writer = new EventPersister(_store, NullLogger<EventPersister>.Instance, new NoOpEventPayloadProtectionService());
        await writer.PersistEventsAsync(new AggregateIdentity(scope, domain, item.Value), domain, envelope, result, "v1", token).ConfigureAwait(false);
        await _store.SaveStateAsync(token).ConfigureAwait(false);
    }

    private async Task<IReadOnlyList<WorksCommittedEvent>> ReadAsync(WorkItemId item, TenantId? tenant = null)
    {
        var token = TestContext.Current.CancellationToken;
        string scope = (tenant ?? _tenant).Value;
        string domain = item == _registry ? "work-tree" : "work";
        var reader = new EventStreamReader(_store, NullLogger<EventStreamReader>.Instance);
        var stream = await reader.RehydrateAsync(new AggregateIdentity(scope, domain, item.Value), null, token).ConfigureAwait(false);
        if (stream is null) return [];
        StreamReadEvent[] events = [.. stream.Events.Select(e => new StreamReadEvent(e.SequenceNumber, e.EventTypeName,
            e.Payload, e.SerializationFormat, e.MetadataVersion, e.MessageId, e.CorrelationId, e.CausationId, e.Timestamp, e.UserId)
            { PayloadVersion = e.PayloadVersion, GlobalPosition = e.GlobalPosition })];
        var page = new StreamReadPage(scope, domain, item.Value, events,
            new StreamReadMetadata(0, null, stream.CurrentSequence, stream.CurrentSequence, events.Length, false, null));
        var gateway = Substitute.For<IEventStoreGatewayClient>();
        gateway.ReadWorkloadStreamAsync(Arg.Is<StreamReadRequest>(r => r.Tenant == scope && r.Domain == domain
            && r.AggregateId == item.Value && r.FromSequence == 0), Arg.Any<CancellationToken>()).Returns(page);
        return await new WorksSourceStreamReader(gateway, Options.Create(new WorksRecoveryOptions())).ReadAsync(scope, item.Value, token, domain).ConfigureAwait(false);
    }

    private async Task<T> TranslateAsync<T>(WorkItemId source, int position) where T : class
    {
        var occurrence = (await ReadAsync(source).ConfigureAwait(false))[position - 1];
        var effect = WorksProcessTranslator.TranslateTree(occurrence).ShouldHaveSingleItem();
        effect.CommandType.ShouldBe(typeof(T).Name);
        return JsonSerializer.Deserialize<T>(effect.CommandPayload).ShouldNotBeNull();
    }

    private async Task<WorkTreeState> TreeAsync(TenantId? tenant = null)
    {
        var state = new WorkTreeState();
        foreach (var fact in await ReadAsync(_registry, tenant).ConfigureAwait(false)) state.Replay((IWorkTreeEvent)fact.Payload);
        return state;
    }

    private async Task<WorkItemState> ParentAsync()
    {
        var state = new WorkItemState();
        foreach (var fact in await ReadAsync(_parent).ConfigureAwait(false))
        {
            switch (fact.Payload)
            {
                case WorkItemCreated e: state.Apply(e); break;
                case WorkItemAssigned e: state.Apply(e); break;
                case WorkItemClaimed e: state.Apply(e); break;
                case ChildAdmitted e: state.Apply(e); break;
                case ChildRequestConflicted e: state.Apply(e); break;
                case ChildSpawned e: state.Apply(e); break;
                case WorkItemSuspended e: state.Apply(e); break;
                case ReEstimated e: state.Apply(e); break;
                default: throw new InvalidOperationException("Unexpected parent event.");
            }
        }
        return state;
    }
}

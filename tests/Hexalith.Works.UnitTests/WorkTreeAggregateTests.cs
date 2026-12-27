using Hexalith.EventStore.Contracts.Results;
using Hexalith.Works.Contracts.Commands;
using Hexalith.Works.Contracts.Events;
using Hexalith.Works.Contracts.State;
using Hexalith.Works.Contracts.ValueObjects;
using Hexalith.Works.Server.Aggregates;

using Shouldly;

namespace Hexalith.Works.UnitTests;

/// <summary>Domain decisions and independent replay. Distributed delivery needs the separate Platform proof.</summary>
public sealed class WorkTreeAggregateTests
{
    private static readonly TenantId _tenant = new("tenant-a");
    private static readonly Unit _unit = new("hour");
    private static readonly ExecutorBinding _binding = new(new("party"), Channel.Mcp, AuthorityLevel.Coordinate);

    /// <summary>Arbitration uses Registry order, independent of the order of the parent admissions.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OneAdmissionWinsAndOnlyItsMatchingAttachmentInstallsAWait(bool reverse)
    {
        var registry = new WorkTreeState();
        var history = new List<IWorkTreeEvent>();
        T Record<T>(DomainResult result) where T : class, IWorkTreeEvent
        {
            var fact = result.Events.ShouldHaveSingleItem().ShouldBeOfType<T>();
            history.Add(fact);
            registry.Replay(fact);
            return fact;
        }

        var requests = new[] { Request("a", "child"), Request("b", "child") };
        var parents = requests.Select(Parent).ToArray();
        ChildAdmission[] admissions = new ChildAdmission[2];
        for (int i = 0; i < parents.Length; i++)
        {
            ChildRequest input = requests[i];
            Record<ChildRequested>(WorkTreeAggregate.Request(new RequestChild("same-id", input), registry));
            var admitted = WorkItemAggregate.Admit(new("same-id", input), parents[i]).Events.ShouldHaveSingleItem().ShouldBeOfType<ChildAdmitted>();
            parents[i].Apply(admitted);
            admissions[i] = admitted.Admission;
        }

        int winner = reverse ? 1 : 0;
        int loser = 1 - winner;
        ChildRequest request = requests[winner];
        ChildAdmission admission = admissions[winner];
        var reserve = new ReserveWorkTreeEdge(admission, 7);
        Record<EdgeReserved>(WorkTreeAggregate.Reserve(reserve, registry, 20));
        Record<EdgeRefused>(WorkTreeAggregate.Reserve(new(admissions[loser], 9), registry, 20)).Reason.ShouldBe("owner");
        registry.Attached.ShouldBeEmpty();
        var proof = Record<ChildCreateAuthorized>(WorkTreeAggregate.Authorize(new(admission, 3), registry)).Authorization;
        var create = new CreateWorkItem(_tenant, request.Child, request.Obligation.Description,
            Parent: new(_tenant, request.Parent), Schedule: request.Schedule, ExecutorBinding: request.ExecutorBinding,
            ConversationCorrelationId: request.ConversationCorrelationId) { Authorization = proof };
        WorkItemCreated created = WorkItemAggregate.CreateAuthorized(create, null).Events.ShouldHaveSingleItem().ShouldBeOfType<WorkItemCreated>();
        proof.Matches(created).ShouldBeTrue();
        created.InitialEffort.ShouldBeNull();
        created.Authorization!.Admission.ResolvedUnit.ShouldBe(_unit);

        var attach = new AttachWorkTreeEdge(proof, 1);
        foreach (ChildAuthorization altered in new[] { proof with { ReservationId = "other" },
            proof with { FencingToken = 2 }, proof with { Admission = admissions[loser] },
            proof with { Admission = admission with { Digest = "corrupt" } } })
        {
            Should.Throw<InvalidOperationException>(() => WorkTreeAggregate.Attach(attach with { Authorization = altered }, registry));
            registry.Attached.ShouldBeEmpty();
        }
        Record<EdgeAttached>(WorkTreeAggregate.Attach(attach, registry));
        var spawn = new SpawnChild(_tenant, request.Parent, request.Child, request.Obligation.Description,
            Schedule: request.Schedule, ExecutorBinding: request.ExecutorBinding,
            ConversationCorrelationId: request.ConversationCorrelationId, SuspendParentUntilChildCompletes: true)
            { Authorization = proof };
        WorkItemState parent = parents[winner];
        Should.Throw<InvalidOperationException>(() => WorkItemAggregate.Bookkeep(spawn with { Schedule = null }, parent));
        var result = WorkItemAggregate.Bookkeep(spawn, parent);
        result.Events.Count.ShouldBe(2);
        parent.Apply(result.Events[0].ShouldBeOfType<ChildSpawned>());
        parent.Apply(result.Events[1].ShouldBeOfType<WorkItemSuspended>());
        parent.AwaitConditions.ShouldHaveSingleItem().ShouldBe(new AwaitCondition(request.Child));
        parents[loser].AwaitConditions.ShouldBeEmpty();
        parents[loser].SpawnedChildWorkItemIds.ShouldBeEmpty();
        WorkItemAggregate.Bookkeep(spawn, parent).IsNoOp.ShouldBeTrue();
        WorkTreeAggregate.Attach(attach, registry).IsNoOp.ShouldBeTrue();
        WorkTreeAggregate.Reserve(reserve, registry, 20).IsNoOp.ShouldBeTrue();
        WorkTreeAggregate.Request(new("fresh", request), registry).IsNoOp.ShouldBeTrue();
        foreach (ChildRequest input in requests) WorkTreeAggregate.Request(new("same-id", input), registry).IsNoOp.ShouldBeTrue();
        var replay = new WorkTreeState();
        foreach (IWorkTreeEvent fact in history) replay.Replay(fact);
        replay.Attached.ShouldHaveSingleItem().Value.Authorization.ShouldBe(proof);
        replay.Creating.ShouldBeEmpty();
        replay.Refusals.ShouldHaveSingleItem().Parent.ShouldBe(requests[loser].Parent);

        // A refused key is still bound, even if its next payload names an identical attached pair.
        var invalid = new RequestChild("refused", request with { Child = request.Parent });
        Record<EdgeRefused>(WorkTreeAggregate.Request(invalid, registry)).Reason.ShouldBe("inadmissible");
        WorkTreeAggregate.Request(invalid, registry).IsNoOp.ShouldBeTrue();
        Record<EdgeRefused>(WorkTreeAggregate.Request(new("refused", request), registry)).Reason.ShouldBe("conflict");
    }

    /// <summary>Exact retries retain a previously absent unit even after parent re-estimation.</summary>
    [Fact]
    public void RequestIdentityIsIndependentOfLaterParentEffort()
    {
        var state = new WorkTreeState();
        ChildRequest input = Request("parent", "child");
        WorkItemState parent = Parent(input, estimated: false);
        var command = new RequestChild("key", input);
        state.Replay(WorkTreeAggregate.Request(command, state).Events.Single().ShouldBeOfType<ChildRequested>());
        var admitted = WorkItemAggregate.Admit(new("key", input), parent).Events.Single().ShouldBeOfType<ChildAdmitted>();
        parent.Apply(admitted);
        parent.Apply(new ReEstimated("parent", 4, _tenant, input.Parent, 2, _unit));
        WorkItemAggregate.Admit(new("key", input), parent).IsNoOp.ShouldBeTrue();
        parent.Admissions.Single().ResolvedUnit.ShouldBeNull();
        foreach (var altered in new[] { input with { Unit = _unit }, input with { Estimated = 4 },
            input with { Obligation = new("changed") }, input with { SuspendParentUntilChildCompletes = false },
            input with { ExecutorBinding = null }, input with { ConversationCorrelationId = null },
            input with { Schedule = null }, input with { Child = new("different-child") } })
        {
            var changed = command with { Request = altered };
            EdgeRefused refusal = WorkTreeAggregate.Request(changed, state).Events.Single().ShouldBeOfType<EdgeRefused>();
            refusal.Reason.ShouldBe("conflict");
            state.Apply(refusal);
            WorkTreeAggregate.Request(changed, state).IsNoOp.ShouldBeTrue();
        }
    }

    /// <summary>Outstanding edges participate in quota, cycle, ancestry and subtree depth checks.</summary>
    [Fact]
    public void ShapeUsesTheEntireTenantFold()
    {
        var registry = new WorkTreeState();
        for (int index = 1; index < 32; index++)
        {
            ChildRequest input = Request("item-" + index, "item-" + (index + 1));
            registry.Replay(WorkTreeAggregate.Request(new("key", input), registry).Events.Single().ShouldBeOfType<ChildRequested>());
            var admission = new ChildAdmission("key", input, null, ChildAdmission.ComputeDigest("key", input, null));
            registry.Replay(WorkTreeAggregate.Reserve(new(admission, 4), registry, 100).Events.Single().ShouldBeOfType<EdgeReserved>());
        }
        registry.Refusal(Request("item-32", "item-33"), 100).ShouldBe("depth");
        registry.Refusal(Request("above-root", "item-1"), 100).ShouldBe("depth");
        registry.Refusal(Request("item-32", "item-1"), 100).ShouldBe("cycle");
        registry.Refusal(Request("item-1", "item-1"), 100).ShouldBe("inadmissible");
        registry.Refusal(Request("item-1", "other"), null).ShouldBe("quota");
        registry.Refusal(Request("item-1", "other"), 31).ShouldBe("quota");
        registry.Refusal(Request("item-1", "other"), 32).ShouldBeNull();
        ChildRequest foreign = Request("other-parent", "item-2") with { TenantId = new("tenant-b") };
        registry.Refusal(foreign, 100).ShouldBe("inadmissible");
        new WorkTreeState().Refusal(foreign, 100).ShouldBeNull();
    }

    [Fact]
    public void MissingParentRefusesAndDoesNotBlockLaterAdmission()
    {
        ChildRequest input = Request("absent", "child");
        var refusal = WorkItemAggregate.Admit(new("key", input), new());
        refusal.Events.ShouldHaveSingleItem().ShouldBeOfType<Contracts.Events.Rejections.WorkItemTransitionRejected>()
            .FromStatus.ShouldBe(WorkItemStatus.Unknown);
        var valid = Request("valid", "other");
        Should.Throw<InvalidOperationException>(() => WorkItemAggregate.Admit(new("key", input), Parent(valid)));
        WorkItemAggregate.Admit(new("next", valid), Parent(valid)).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public void OversizeBookkeepingCannotEnterTheRegistry()
    {
        var input = Request("parent", "child") with { Obligation = new(new string(' ', 140 * 1024) + "x") };
        var registry = new WorkTreeState();
        var result = WorkTreeAggregate.Request(new("large", input), registry);
        var refusal = result.Events.Single().ShouldBeOfType<EdgeRefused>();
        refusal.Reason.ShouldBe("size");
        registry.Apply(refusal);
        registry.Requests.ShouldBeEmpty();
        WorkTreeAggregate.Request(new("small", Request("parent", "other")), registry).Events.Single().ShouldBeOfType<ChildRequested>();
    }

    [Fact]
    public void UndeliverableKeyIsDeniedBeforeAnyDisposition()
    {
        var tree = new WorkTreeState();
        string key = new('<', 45000);
        foreach (var child in new[] { "one", "two" })
            Should.Throw<UnauthorizedAccessException>(() => WorkTreeAggregate.Request(new(key, Request("parent", child)), tree));
        tree.Sequence.ShouldBe(0);
        WorkTreeAggregate.Request(new("key", Request("parent", "two")), tree).Events.Single().ShouldBeOfType<ChildRequested>();
    }

    [Fact]
    public void ExactCommandBudgetIncludesEscapingPaddingTypeAndProof()
    {
        var input = Request("parent", "child") with { Unit = _unit, Estimated = 4.25m };
        ChildRequest Padded(int count) => input with { Obligation = new(new string(' ', count) + "é<") };
        // Size the actual Create and Spawn translations independently of the preflight.
        int Size(ChildRequest request)
        {
            var admission = new ChildAdmission("key", request, _unit, ChildAdmission.ComputeDigest("key", request, _unit));
            var proof = new ChildAuthorization(admission, new string('A', 52), long.MaxValue);
            var create = RegistryEffectEvidence.Translate(new ChildCreateAuthorized("registry", 3, _tenant, new("registry"), proof), 3).Single();
            var spawn = RegistryEffectEvidence.Translate(new EdgeAttached("registry", 4, _tenant, new("registry"), proof, 1), 4).Single();
            return Math.Max(create.CommandPayload.Length + nameof(CreateWorkItem).Length,
                spawn.CommandPayload.Length + nameof(SpawnChild).Length);
        }
        int padding = (256 * 1024 - Size(Padded(0))) / 2;
        Size(Padded(padding)).ShouldBeInRange(262143, 262144);
        Size(Padded(padding + 1)).ShouldBeGreaterThan(262144);
        var registry = new WorkTreeState();
        var refused = WorkTreeAggregate.Request(new("key", Padded(padding + 1)), registry).Events.Single().ShouldBeOfType<EdgeRefused>();
        refused.Reason.ShouldBe("size");
        registry.Apply(refused);
        var accepted = WorkTreeAggregate.Request(new("new", Padded(padding)), registry).Events.Single().ShouldBeOfType<ChildRequested>();
        accepted.Request.Obligation.Description.ShouldBe(new string(' ', padding) + "é<");
    }

    [Fact]
    public void ChangedInputProducesOneParentOccurrence()
    {
        var input = Request("parent", "child");
        var registry = new WorkTreeState();
        registry.Apply(WorkTreeAggregate.Request(new("stable", input), registry).Events.Single().ShouldBeOfType<ChildRequested>());
        var changed = new RequestChild("stable", input with { Schedule = null });
        var conflict = WorkTreeAggregate.Request(changed, registry).Events.Single().ShouldBeOfType<EdgeRefused>();
        registry.Apply(conflict);
        RegistryEffectEvidence.Translate(conflict, 2).ShouldHaveSingleItem().TargetAggregate.ShouldBe("parent");
        WorkTreeAggregate.Request(changed, registry).IsNoOp.ShouldBeTrue();
    }

    private static ChildRequest Request(string parent, string child) => new(_tenant, new(parent), new(child),
        new("  child  ", new("expectation")), Schedule: new(Priority.High), ExecutorBinding: _binding,
        ConversationCorrelationId: new("conversation"), SuspendParentUntilChildCompletes: true);

    private static WorkItemState Parent(ChildRequest request) => Parent(request, true);

    private static WorkItemState Parent(ChildRequest request, bool estimated)
    {
        var state = new WorkItemState();
        state.Apply(new WorkItemCreated(request.Parent.Value, 1, _tenant, request.Parent, new("parent"),
            estimated ? new WorkItemEffort(10, _unit) : null));
        state.Apply(new WorkItemClaimed(request.Parent.Value, 2, _tenant, request.Parent, _binding));
        return state;
    }
}

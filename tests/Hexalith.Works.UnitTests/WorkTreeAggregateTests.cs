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

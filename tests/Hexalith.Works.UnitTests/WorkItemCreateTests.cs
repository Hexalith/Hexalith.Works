using System.Text.Json;

using Hexalith.EventStore.Contracts.Events;
using Hexalith.EventStore.Contracts.Identity;
using Hexalith.EventStore.Contracts.Reminders;
using Hexalith.EventStore.Contracts.Results;
using Hexalith.Works.Contracts.Commands;
using Hexalith.Works.Contracts.Events;
using Hexalith.Works.Contracts.Events.Rejections;
using Hexalith.Works.Contracts.State;
using Hexalith.Works.Contracts.ValueObjects;
using Hexalith.Works.Server.Aggregates;
using Hexalith.Works.Testing;
using Shouldly;

namespace Hexalith.Works.UnitTests;

public sealed class WorkItemCreateTests
{
    [Fact]
    public void CreateWorkItem_with_no_prior_state_produces_created_event_and_replayable_state()
    {
        CreateWorkItem command = CreateCommand();

        var result = WorkItemAggregate.Handle(command, null);

        result.IsSuccess.ShouldBeTrue();
        result.Events.Count.ShouldBe(1);
        WorkItemCreated created = result.Events.Single().ShouldBeOfType<WorkItemCreated>();
        created.AggregateId.ShouldBe(command.WorkItemId.Value);
        created.Sequence.ShouldBe(1);
        created.TenantId.ShouldBe(command.TenantId);
        created.WorkItemId.ShouldBe(command.WorkItemId);
        created.Obligation.Description.ShouldBe("Prepare the first tenant-scoped work item");

        var state = new WorkItemState();
        state.Apply(created);

        state.Status.ShouldBe(WorkItemStatus.Created);
        AggregateIdentity identity = state.AggregateIdentity.ShouldNotBeNull();
        identity.ToString().ShouldBe("tenant-alpha:work:work-001");
        identity.ShouldBe(new AggregateIdentity("tenant-alpha", "work", "work-001"));
    }

    [Fact]
    public void CreateWorkItem_uses_edge_supplied_work_item_id_without_generating_another_identity()
    {
        CreateWorkItem command = CreateCommand(workItemId: new WorkItemId("work-edge-042"));

        WorkItemCreated created = WorkItemAggregate.Handle(command, null)
            .Events
            .Single()
            .ShouldBeOfType<WorkItemCreated>();

        created.AggregateId.ShouldBe("work-edge-042");
        created.WorkItemId.ShouldBe(command.WorkItemId);

        var state = new WorkItemState();
        state.Apply(created);

        state.WorkItemId.ShouldBe(command.WorkItemId);
        state.AggregateIdentity.ShouldNotBeNull().ShouldBe(new AggregateIdentity("tenant-alpha", "work", "work-edge-042"));
    }

    [Fact]
    public void CreateWorkItem_with_optional_coordination_facts_preserves_only_supplied_references()
    {
        TenantId tenantId = new("tenant-alpha");
        var effort = new WorkItemEffort(8, new Unit("hour"));
        var schedule = new WorkItemSchedule(Priority.High, new DateOnly(2026, 7, 15));
        var parent = new ParentWorkItemReference(tenantId, new WorkItemId("parent-001"));
        var executor = new ExecutorBinding(new PartyId("party-123"), Channel.Mcp, AuthorityLevel.Administer);
        var conversation = new ConversationCorrelationId("conversation-456");
        CreateWorkItem command = CreateCommand(
            tenantId: tenantId,
            initialEffort: effort,
            schedule: schedule,
            parent: parent,
            executorBinding: executor,
            conversationCorrelationId: conversation);

        WorkItemCreated created = WorkItemAggregate.Handle(command, null)
            .Events
            .Single()
            .ShouldBeOfType<WorkItemCreated>();

        created.InitialEffort.ShouldBe(effort);
        created.Schedule.ShouldBe(schedule);
        created.Parent.ShouldBe(parent);
        created.Parent.ShouldNotBeNull().TenantId.ShouldBe(tenantId);
        created.ExecutorBinding.ShouldBe(executor);
        created.ExecutorBinding.ShouldNotBeNull().PartyId.ShouldBe(new PartyId("party-123"));
        created.ExecutorBinding.ShouldNotBeNull().Channel.ShouldBe(Channel.Mcp);
        created.ConversationCorrelationId.ShouldBe(conversation);

        var state = new WorkItemState();
        state.Apply(created);

        state.InitialEffort.ShouldBe(effort);
        state.Remaining.ShouldBe(8);
        state.Schedule.ShouldBe(schedule);
        state.Parent.ShouldBe(parent);
        state.Parent.ShouldNotBeNull().TenantId.ShouldBe(tenantId);
        state.ExecutorBinding.ShouldBe(executor);
        state.ExecutorBinding.ShouldNotBeNull().PartyId.ShouldBe(new PartyId("party-123"));
        state.ExecutorBinding.ShouldNotBeNull().Channel.ShouldBe(Channel.Mcp);
        state.ConversationCorrelationId.ShouldBe(conversation);
    }

    [Fact]
    public void CreateWorkItem_without_conversation_correlation_id_remains_valid()
    {
        WorkItemCreated created = WorkItemAggregate.Handle(CreateCommand(conversationCorrelationId: null), null)
            .Events
            .Single()
            .ShouldBeOfType<WorkItemCreated>();

        var state = new WorkItemState();
        state.Apply(created);

        created.ConversationCorrelationId.ShouldBeNull();
        state.ConversationCorrelationId.ShouldBeNull();
        state.Status.ShouldBe(WorkItemStatus.Created);
    }

    [Fact]
    public void CreateWorkItem_with_cross_tenant_parent_reference_returns_rejection()
    {
        CreateWorkItem command = CreateCommand(
            tenantId: new TenantId("tenant-alpha"),
            parent: new ParentWorkItemReference(new TenantId("tenant-beta"), new WorkItemId("parent-001")));

        var result = WorkItemAggregate.Handle(command, null);

        result.IsRejection.ShouldBeTrue();
        result.IsSuccess.ShouldBeFalse();
        result.Events.Count.ShouldBe(1);
        WorkItemCannotReferenceParentFromAnotherTenant rejection = result.Events
            .Single()
            .ShouldBeOfType<WorkItemCannotReferenceParentFromAnotherTenant>();

        rejection.TenantId.ShouldBe(command.TenantId);
        rejection.WorkItemId.ShouldBe(command.WorkItemId);
        rejection.Parent.ShouldBe(command.Parent);

        var state = new WorkItemState();
        state.Apply(rejection);

        state.Status.ShouldBe(WorkItemStatus.Unknown);
        state.AggregateIdentity.ShouldBeNull();
    }

    [Fact]
    public void CreateWorkItem_with_self_parent_reference_returns_cycle_rejection_without_mutating_state()
    {
        WorkItemId workItemId = new("work-001");
        CreateWorkItem command = CreateCommand(
            workItemId: workItemId,
            parent: new ParentWorkItemReference(new TenantId("tenant-alpha"), workItemId));

        var result = WorkItemAggregate.Handle(command, null);

        result.IsRejection.ShouldBeTrue();
        result.IsSuccess.ShouldBeFalse();
        result.Events.Count.ShouldBe(1);
        WorkItemTreeCycleRejected rejection = result.Events.Single().ShouldBeOfType<WorkItemTreeCycleRejected>();
        rejection.TenantId.ShouldBe(command.TenantId);
        rejection.WorkItemId.ShouldBe(command.WorkItemId);
        rejection.CycleWorkItemId.ShouldBe(command.WorkItemId);

        var state = new WorkItemState();
        state.Apply(rejection);

        state.Sequence.ShouldBe(0);
        state.Status.ShouldBe(WorkItemStatus.Unknown);
        state.AggregateIdentity.ShouldBeNull();
    }

    [Fact]
    public void CreateWorkItem_with_existing_different_parent_returns_transition_rejection_and_leaves_state_unchanged()
    {
        // The create status guard runs before the tree guard: an item that already carries a parent is
        // by definition an established item (Created or later), so a re-create with a different parent
        // is stopped as an illegal transition — the second-parent tree rejection now belongs to the
        // SpawnChild/attachment path, where an existing item can legitimately be re-attached.
        TenantId tenantId = new("tenant-alpha");
        var existingParent = new ParentWorkItemReference(tenantId, new WorkItemId("parent-001"));
        var proposedParent = new ParentWorkItemReference(tenantId, new WorkItemId("parent-002"));
        var state = new WorkItemState();
        state.Apply(new WorkItemCreated(
            "work-001",
            7,
            tenantId,
            new WorkItemId("work-001"),
            new Obligation("Existing work item"),
            Parent: existingParent));
        CreateWorkItem command = CreateCommand(
            tenantId: tenantId,
            workItemId: new WorkItemId("work-001"),
            parent: proposedParent);

        var result = WorkItemAggregate.Handle(command, state);

        result.IsRejection.ShouldBeTrue();
        result.IsSuccess.ShouldBeFalse();
        result.Events.Count.ShouldBe(1);
        WorkItemTransitionRejected rejection = result.Events
            .Single()
            .ShouldBeOfType<WorkItemTransitionRejected>();
        rejection.FromStatus.ShouldBe(WorkItemStatus.Created);
        rejection.AttemptedAct.ShouldBe(nameof(CreateWorkItem));

        state.Apply(rejection);

        state.Sequence.ShouldBe(7);
        state.Parent.ShouldBe(existingParent);
        state.Status.ShouldBe(WorkItemStatus.Created);
    }

    [Fact]
    public void Duplicate_create_against_an_existing_created_item_is_rejected_and_does_not_reset_the_lifecycle()
    {
        TenantId tenantId = new("tenant-alpha");
        WorkItemId workItemId = new("work-001");
        WorkItemState state = WorkItemStateBuilder.InStatus(WorkItemStatus.Created, tenantId, workItemId);
        long sequenceBefore = state.Sequence;

        var result = WorkItemAggregate.Handle(CreateCommand(tenantId: tenantId, workItemId: workItemId), state);

        result.IsRejection.ShouldBeTrue();
        result.IsSuccess.ShouldBeFalse();
        result.Events.Count.ShouldBe(1);
        WorkItemTransitionRejected rejection = result.Events.Single().ShouldBeOfType<WorkItemTransitionRejected>();
        rejection.TenantId.ShouldBe(tenantId);
        rejection.WorkItemId.ShouldBe(workItemId);
        rejection.FromStatus.ShouldBe(WorkItemStatus.Created);
        rejection.AttemptedAct.ShouldBe(nameof(CreateWorkItem));

        state.Apply(rejection);

        state.Sequence.ShouldBe(sequenceBefore);
        state.Status.ShouldBe(WorkItemStatus.Created);
    }

    [Fact]
    public void Create_retry_against_a_completed_item_is_rejected_and_cannot_unterminal_the_closed_item()
    {
        TenantId tenantId = new("tenant-alpha");
        WorkItemId workItemId = new("work-001");
        WorkItemState state = WorkItemStateBuilder.InStatus(WorkItemStatus.Completed, tenantId, workItemId);
        long sequenceBefore = state.Sequence;

        var result = WorkItemAggregate.Handle(CreateCommand(tenantId: tenantId, workItemId: workItemId), state);

        result.IsRejection.ShouldBeTrue();
        result.IsSuccess.ShouldBeFalse();
        result.Events.Count.ShouldBe(1);
        WorkItemTransitionRejected rejection = result.Events.Single().ShouldBeOfType<WorkItemTransitionRejected>();
        rejection.FromStatus.ShouldBe(WorkItemStatus.Completed);
        rejection.AttemptedAct.ShouldBe(nameof(CreateWorkItem));

        state.Apply(rejection);

        // The terminal status survives the retry: no WorkItemCreated was re-emitted and no sequence burned.
        state.Sequence.ShouldBe(sequenceBefore);
        state.Status.ShouldBe(WorkItemStatus.Completed);
    }

    [Fact]
    public void Create_under_a_depth_limit_parent_returns_tree_depth_exceeded_from_caller_fed_facts()
    {
        // Mirrors the guard-test boundary: a parent already resting at the 32-deep cap makes the child
        // land on depth 33 — the caller-fed facts (not a hardcoded root depth) must reach the guard.
        CreateWorkItem command = CreateCommand(
            parent: new ParentWorkItemReference(new TenantId("tenant-alpha"), new WorkItemId("parent-001")),
            proposedParentDepth: 32,
            maxDepth: 32);

        var result = WorkItemAggregate.Handle(command, null);

        result.IsRejection.ShouldBeTrue();
        result.IsSuccess.ShouldBeFalse();
        result.Events.Count.ShouldBe(1);
        WorkItemTreeDepthExceeded rejection = result.Events.Single().ShouldBeOfType<WorkItemTreeDepthExceeded>();
        rejection.MaxDepth.ShouldBe(32);
        rejection.ResultingDepth.ShouldBe(33);
    }

    [Fact]
    public void Create_whose_proposed_parent_ancestors_contain_its_own_id_returns_cycle_rejection()
    {
        TenantId tenantId = new("tenant-alpha");
        WorkItemId workItemId = new("work-001");
        CreateWorkItem command = CreateCommand(
            workItemId: workItemId,
            parent: new ParentWorkItemReference(tenantId, new WorkItemId("parent-001")),
            proposedParentAncestors: [new ParentWorkItemReference(tenantId, workItemId)]);

        var result = WorkItemAggregate.Handle(command, null);

        result.IsRejection.ShouldBeTrue();
        result.IsSuccess.ShouldBeFalse();
        result.Events.Count.ShouldBe(1);
        WorkItemTreeCycleRejected rejection = result.Events.Single().ShouldBeOfType<WorkItemTreeCycleRejected>();
        rejection.WorkItemId.ShouldBe(workItemId);
        rejection.CycleWorkItemId.ShouldBe(workItemId);
    }

    [Fact]
    public void WorkItemCreated_replay_preserves_foreign_parent_tenant_as_foreign_reference()
    {
        TenantId workTenant = new("tenant-alpha");
        var foreignParent = new ParentWorkItemReference(new TenantId("tenant-beta"), new WorkItemId("parent-001"));
        var created = new WorkItemCreated(
            "work-001",
            1,
            workTenant,
            new WorkItemId("work-001"),
            new Obligation("Replay a reference-only work item"),
            Parent: foreignParent);

        var state = new WorkItemState();
        state.Apply(created);

        state.TenantId.ShouldBe(workTenant);
        state.Parent.ShouldBe(foreignParent);
        state.Parent.ShouldNotBeNull().TenantId.ShouldBe(new TenantId("tenant-beta"));
        state.Parent.TenantId.ShouldNotBe(state.TenantId);
        state.AggregateIdentity.ShouldNotBeNull().ShouldBe(new AggregateIdentity("tenant-alpha", "work", "work-001"));
    }

    [Fact]
    public void CreateWorkItem_accepts_same_tenant_parent_supplied_with_different_casing()
    {
        // Both tenant ids normalize (lowercase) through AggregateIdentity, so a casing-divergent but
        // equivalent parent tenant must be treated as same-tenant and not rejected.
        CreateWorkItem command = CreateCommand(
            tenantId: new TenantId("tenant-alpha"),
            parent: new ParentWorkItemReference(new TenantId("Tenant-Alpha"), new WorkItemId("parent-001")));

        var result = WorkItemAggregate.Handle(command, null);

        result.IsSuccess.ShouldBeTrue();
        result.Events.Single().ShouldBeOfType<WorkItemCreated>();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    public void CreateWorkItem_missing_obligation_takes_precedence_over_cross_tenant_parent(string? obligation)
    {
        CreateWorkItem command = CreateCommand(
            obligation: obligation,
            tenantId: new TenantId("tenant-alpha"),
            parent: new ParentWorkItemReference(new TenantId("tenant-beta"), new WorkItemId("parent-001")));

        DomainResult result = WorkItemAggregate.Handle(command, null);

        result.IsRejection.ShouldBeTrue();
        WorkItemCannotBeCreatedWithoutObligation rejection = result.Events.ShouldHaveSingleItem()
            .ShouldBeOfType<WorkItemCannotBeCreatedWithoutObligation>();
        rejection.TenantId.ShouldBe(command.TenantId);
        rejection.WorkItemId.ShouldBe(command.WorkItemId);
    }

    [Fact]
    public void CreateWorkItem_with_mixed_optional_references_replays_each_field_exactly()
    {
        TenantId tenantId = new("tenant-alpha");
        var parent = new ParentWorkItemReference(tenantId, new WorkItemId("parent-001"));
        var conversation = new ConversationCorrelationId("conversation-456");
        CreateWorkItem command = CreateCommand(
            tenantId: tenantId,
            initialEffort: null,
            schedule: null,
            parent: parent,
            executorBinding: null,
            conversationCorrelationId: conversation);

        WorkItemCreated created = WorkItemAggregate.Handle(command, null)
            .Events
            .Single()
            .ShouldBeOfType<WorkItemCreated>();

        var state = new WorkItemState();
        state.Apply(created);

        state.Parent.ShouldBe(parent);
        state.ConversationCorrelationId.ShouldBe(conversation);
        state.InitialEffort.ShouldBeNull();
        state.Schedule.ShouldBeNull();
        state.ExecutorBinding.ShouldBeNull();
    }

    [Fact]
    public void CreateWorkItem_without_estimate_keeps_remaining_undefined_and_status_created()
    {
        WorkItemCreated created = WorkItemAggregate.Handle(CreateCommand(initialEffort: null), null)
            .Events
            .Single()
            .ShouldBeOfType<WorkItemCreated>();

        var state = new WorkItemState();
        state.Apply(created);

        state.InitialEffort.ShouldBeNull();
        state.Remaining.ShouldBeNull();
        state.IsCompletedByRemaining.ShouldBeFalse();
        state.Status.ShouldBe(WorkItemStatus.Created);
    }

    [Fact]
    public void CreateWorkItem_stores_an_unstarted_initial_effort_verbatim()
    {
        // The accepted effort is stored exactly as supplied (no normalization step remains); an effort
        // already carrying done progress is rejected instead — see WorkItemInitialEffortRejectionTests.
        WorkItemEffort suppliedEffort = new(8m, new Unit("hour"));
        WorkItemCreated created = WorkItemAggregate.Handle(CreateCommand(initialEffort: suppliedEffort), null)
            .Events
            .Single()
            .ShouldBeOfType<WorkItemCreated>();

        created.InitialEffort.ShouldBe(suppliedEffort);
        created.InitialEffort.ShouldNotBeNull().Done.ShouldBe(0m);
        created.InitialEffort.Remaining.ShouldBe(8m);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\t\r\n")]
    public void CreateWorkItem_without_obligation_returns_rejection_only_and_does_not_mutate_state(string? obligation)
    {
        CreateWorkItem command = CreateCommand(obligation: obligation);

        var result = WorkItemAggregate.Handle(command, null);

        result.IsRejection.ShouldBeTrue();
        result.IsSuccess.ShouldBeFalse();
        result.Events.Count.ShouldBe(1);
        result.Events.Single().ShouldBeAssignableTo<IRejectionEvent>();
        WorkItemCannotBeCreatedWithoutObligation rejection = result.Events.Single().ShouldBeOfType<WorkItemCannotBeCreatedWithoutObligation>();
        rejection.TenantId.ShouldBe(command.TenantId);
        rejection.WorkItemId.ShouldBe(command.WorkItemId);

        var state = new WorkItemState();
        state.Apply(rejection);

        state.Status.ShouldBe(WorkItemStatus.Unknown);
        state.Sequence.ShouldBe(0);
        state.AggregateIdentity.ShouldBeNull();
    }

    [Fact]
    public void CreateWorkItem_with_overlong_whitespace_only_obligation_returns_missing_obligation_rejection()
    {
        string whitespaceOnly = new(' ', WorkItemObligationPolicy.MaxTrimmedLength + 1);
        CreateWorkItem command = CreateCommand(obligation: whitespaceOnly);
        var state = new WorkItemState();

        DomainResult result = WorkItemAggregate.Handle(command, state);

        result.IsRejection.ShouldBeTrue();
        WorkItemCannotBeCreatedWithoutObligation rejection = result.Events.ShouldHaveSingleItem()
            .ShouldBeOfType<WorkItemCannotBeCreatedWithoutObligation>();
        rejection.TenantId.ShouldBe(command.TenantId);
        rejection.WorkItemId.ShouldBe(command.WorkItemId);
        state.Apply(rejection);
        state.Status.ShouldBe(WorkItemStatus.Unknown);
        state.Sequence.ShouldBe(0);
        state.Obligation.ShouldBeNull();
    }

    [Theory]
    [MemberData(nameof(ValidBoundedObligations))]
    public void CreateWorkItem_accepts_bounded_obligations_verbatim_and_advances_ordinal(string obligation)
    {
        CreateWorkItem command = CreateCommand(obligation: obligation);

        DomainResult result = WorkItemAggregate.Handle(command, null);

        result.IsSuccess.ShouldBeTrue();
        WorkItemCreated created = result.Events.ShouldHaveSingleItem().ShouldBeOfType<WorkItemCreated>();
        created.Sequence.ShouldBe(1);
        created.Obligation.Description.ShouldBe(obligation);

        var state = new WorkItemState();
        state.Apply(created);

        state.Status.ShouldBe(WorkItemStatus.Created);
        state.Sequence.ShouldBe(1);
        state.Obligation.ShouldNotBeNull().Description.ShouldBe(obligation);
    }

    [Fact]
    public void CreateWorkItem_against_uncreated_state_accepts_padded_obligation_verbatim_at_sequence_1()
    {
        string padded = "  " + new string('u', WorkItemObligationPolicy.MaxTrimmedLength) + "  ";
        var uncreated = new WorkItemState();

        DomainResult result = WorkItemAggregate.Handle(CreateCommand(obligation: padded), uncreated);

        result.IsSuccess.ShouldBeTrue();
        WorkItemCreated created = result.Events.ShouldHaveSingleItem().ShouldBeOfType<WorkItemCreated>();
        created.Sequence.ShouldBe(1);
        created.Obligation.Description.ShouldBe(padded);

        uncreated.Apply(created);
        uncreated.Status.ShouldBe(WorkItemStatus.Created);
        uncreated.Sequence.ShouldBe(1);
        uncreated.Obligation.ShouldNotBeNull().Description.ShouldBe(padded);
    }

    [Theory]
    [MemberData(nameof(OverLimitObligations))]
    public void CreateWorkItem_rejects_over_limit_obligation_without_mutation_ordinal_consumption_or_echo(string obligation, string sentinel)
    {
        obligation.AsSpan().Trim().Length.ShouldBe(WorkItemObligationPolicy.MaxTrimmedLength + 1);
        CreateWorkItem command = CreateCommand(obligation: obligation);
        var state = new WorkItemState();

        DomainResult rejected = WorkItemAggregate.Handle(command, state);

        rejected.IsRejection.ShouldBeTrue();
        rejected.IsSuccess.ShouldBeFalse();
        WorkItemTransitionRejected rejection = rejected.Events.ShouldHaveSingleItem()
            .ShouldBeOfType<WorkItemTransitionRejected>();
        rejection.TenantId.ShouldBe(command.TenantId);
        rejection.WorkItemId.ShouldBe(command.WorkItemId);
        rejection.FromStatus.ShouldBe(WorkItemStatus.Unknown);
        rejection.AttemptedAct.ShouldBe(nameof(CreateWorkItem));
        JsonSerializer.Serialize(rejection).ShouldNotContain(sentinel, Case.Insensitive);

        state.Apply(rejection);
        state.Status.ShouldBe(WorkItemStatus.Unknown);
        state.Sequence.ShouldBe(0);
        state.Obligation.ShouldBeNull();

        DomainResult rejectedWithoutState = WorkItemAggregate.Handle(command, null);
        rejectedWithoutState.IsRejection.ShouldBeTrue();
        rejectedWithoutState.Events.ShouldHaveSingleItem().ShouldBe(rejection);

        // Rejections consume zero Works payload ordinals: a subsequent valid Create still gets Sequence 1.
        DomainResult accepted = WorkItemAggregate.Handle(CreateCommand(obligation: "Valid after over-limit create"), state);
        accepted.IsSuccess.ShouldBeTrue();
        accepted.Events.ShouldHaveSingleItem().ShouldBeOfType<WorkItemCreated>().Sequence.ShouldBe(1);
    }

    [Theory]
    [InlineData(WorkItemStatus.Created, null)]
    [InlineData(WorkItemStatus.Assigned, "   ")]
    [InlineData(WorkItemStatus.Queued, "")]
    [InlineData(WorkItemStatus.InProgress, null)]
    [InlineData(WorkItemStatus.Suspended, "   ")]
    [InlineData(WorkItemStatus.Completed, "")]
    [InlineData(WorkItemStatus.Cancelled, null)]
    [InlineData(WorkItemStatus.Rejected, "   ")]
    [InlineData(WorkItemStatus.Expired, "")]
    public void CreateWorkItem_ineligible_status_precedes_blank_obligation(WorkItemStatus status, string? obligation)
    {
        TenantId tenantId = new("tenant-alpha");
        WorkItemId workItemId = new("work-001");
        WorkItemState state = WorkItemStateBuilder.InStatus(status, tenantId, workItemId);
        long sequenceBefore = state.Sequence;
        Obligation? originalObligation = state.Obligation;

        DomainResult result = WorkItemAggregate.Handle(
            CreateCommand(tenantId: tenantId, workItemId: workItemId, obligation: obligation),
            state);

        result.IsRejection.ShouldBeTrue();
        WorkItemTransitionRejected rejection = result.Events.ShouldHaveSingleItem()
            .ShouldBeOfType<WorkItemTransitionRejected>();
        rejection.FromStatus.ShouldBe(status);
        rejection.AttemptedAct.ShouldBe(nameof(CreateWorkItem));
        state.Apply(rejection);
        state.Status.ShouldBe(status);
        state.Sequence.ShouldBe(sequenceBefore);
        state.Obligation.ShouldBe(originalObligation);
    }

    [Theory]
    [InlineData(WorkItemStatus.Created)]
    [InlineData(WorkItemStatus.Assigned)]
    [InlineData(WorkItemStatus.Queued)]
    [InlineData(WorkItemStatus.InProgress)]
    [InlineData(WorkItemStatus.Suspended)]
    [InlineData(WorkItemStatus.Completed)]
    [InlineData(WorkItemStatus.Cancelled)]
    [InlineData(WorkItemStatus.Rejected)]
    [InlineData(WorkItemStatus.Expired)]
    public void CreateWorkItem_ineligible_status_precedes_over_limit_obligation_without_echo(WorkItemStatus status)
    {
        TenantId tenantId = new("tenant-alpha");
        WorkItemId workItemId = new("work-001");
        WorkItemState state = WorkItemStateBuilder.InStatus(status, tenantId, workItemId);
        long sequenceBefore = state.Sequence;
        Obligation? originalObligation = state.Obligation;
        const string sentinel = "STATUS-PRECEDENCE-SECRET";
        string overLimit = sentinel + new string('x', WorkItemObligationPolicy.MaxTrimmedLength + 1 - sentinel.Length);

        DomainResult result = WorkItemAggregate.Handle(
            CreateCommand(tenantId: tenantId, workItemId: workItemId, obligation: overLimit),
            state);

        result.IsRejection.ShouldBeTrue();
        WorkItemTransitionRejected rejection = result.Events.ShouldHaveSingleItem()
            .ShouldBeOfType<WorkItemTransitionRejected>();
        rejection.FromStatus.ShouldBe(status);
        rejection.AttemptedAct.ShouldBe(nameof(CreateWorkItem));
        JsonSerializer.Serialize(rejection).ShouldNotContain(sentinel, Case.Insensitive);
        state.Apply(rejection);
        state.Status.ShouldBe(status);
        state.Sequence.ShouldBe(sequenceBefore);
        state.Obligation.ShouldBe(originalObligation);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    public void CreateWorkItem_invalid_expiry_precedes_blank_obligation(string? obligation)
    {
        WorkItemExpirySchedule invalidExpiry = new(new DateTimeOffset(2026, 10, 1, 12, 0, 0, TimeSpan.Zero), "invalid-token", 1);
        CreateWorkItem command = CreateCommand(obligation: obligation, expiry: invalidExpiry);

        var state = new WorkItemState();

        DomainResult result = WorkItemAggregate.Handle(command, state);

        result.IsRejection.ShouldBeTrue();
        WorkItemTransitionRejected rejection = result.Events.ShouldHaveSingleItem()
            .ShouldBeOfType<WorkItemTransitionRejected>();
        rejection.FromStatus.ShouldBe(WorkItemStatus.Unknown);
        rejection.AttemptedAct.ShouldBe(nameof(CreateWorkItem));
        state.Apply(rejection);
        state.Sequence.ShouldBe(0);
        state.Status.ShouldBe(WorkItemStatus.Unknown);
        state.Obligation.ShouldBeNull();
    }

    [Fact]
    public void CreateWorkItem_with_invalid_expiry_and_oversized_obligation_returns_bounded_rejection_without_echo()
    {
        WorkItemExpirySchedule invalidExpiry = new(new DateTimeOffset(2026, 10, 1, 12, 0, 0, TimeSpan.Zero), "invalid-token", 1);
        const string sentinel = "INVALID-EXPIRY-OVERSIZED-OBLIGATION-SECRET";
        string overLimit = sentinel + new string('x', WorkItemObligationPolicy.MaxTrimmedLength + 1 - sentinel.Length);

        var state = new WorkItemState();

        DomainResult result = WorkItemAggregate.Handle(CreateCommand(obligation: overLimit, expiry: invalidExpiry), state);

        result.IsRejection.ShouldBeTrue();
        WorkItemTransitionRejected rejection = result.Events.ShouldHaveSingleItem()
            .ShouldBeOfType<WorkItemTransitionRejected>();
        rejection.FromStatus.ShouldBe(WorkItemStatus.Unknown);
        rejection.AttemptedAct.ShouldBe(nameof(CreateWorkItem));
        JsonSerializer.Serialize(rejection).ShouldNotContain(sentinel, Case.Insensitive);
        state.Apply(rejection);
        state.Sequence.ShouldBe(0);
        state.Status.ShouldBe(WorkItemStatus.Unknown);
        state.Obligation.ShouldBeNull();
    }

    [Fact]
    public void CreateWorkItem_with_valid_expiry_still_enforces_obligation_policy()
    {
        CreateWorkItem command = CreateCommand(obligation: "  Valid obligation  ");
        DateTimeOffset due = new(2026, 10, 1, 12, 0, 0, TimeSpan.Zero);
        var expiry = new WorkItemExpirySchedule(due,
            ReminderIdentityCodec.ComputeScheduleToken(command.TenantId.Value, command.WorkItemId.Value, due, 1), 1);
        command = command with { Expiry = expiry };

        var state = new WorkItemState();
        WorkItemCannotBeCreatedWithoutObligation blank = WorkItemAggregate.Handle(command with { Obligation = "   " }, state)
            .Events.ShouldHaveSingleItem().ShouldBeOfType<WorkItemCannotBeCreatedWithoutObligation>();
        state.Apply(blank);
        const string sentinel = "VALID-EXPIRY-OVERLIMIT-SECRET";
        string overLimit = sentinel + new string('x', WorkItemObligationPolicy.MaxTrimmedLength + 1 - sentinel.Length);
        WorkItemTransitionRejected oversized = WorkItemAggregate.Handle(command with { Obligation = overLimit }, state)
            .Events.ShouldHaveSingleItem().ShouldBeOfType<WorkItemTransitionRejected>();
        oversized.ShouldBe(new WorkItemTransitionRejected(command.TenantId, command.WorkItemId, WorkItemStatus.Unknown, nameof(CreateWorkItem)));
        JsonSerializer.Serialize(oversized).ShouldNotContain(sentinel, Case.Insensitive);
        state.Apply(oversized);
        state.Status.ShouldBe(WorkItemStatus.Unknown);
        state.Sequence.ShouldBe(0);
        state.Expiry.ShouldBeNull();

        WorkItemCreated accepted = WorkItemAggregate.Handle(command, state)
            .Events.ShouldHaveSingleItem().ShouldBeOfType<WorkItemCreated>();
        accepted.Expiry.ShouldBe(expiry);
        accepted.Obligation.Description.ShouldBe(command.Obligation);
        accepted.Sequence.ShouldBe(1);
    }

    [Fact]
    public void CreateWorkItem_blank_obligation_precedes_initial_effort_done_validation()
    {
        CreateWorkItem command = CreateCommand(
            obligation: "   ",
            initialEffort: new WorkItemEffort(8m, new Unit("hour"), 2m));

        DomainResult result = WorkItemAggregate.Handle(command, null);

        result.IsRejection.ShouldBeTrue();
        result.Events.ShouldHaveSingleItem().ShouldBeOfType<WorkItemCannotBeCreatedWithoutObligation>();
    }

    [Fact]
    public void CreateWorkItem_over_limit_obligation_precedes_initial_effort_and_cross_tenant_parent()
    {
        const string sentinel = "LATER-PRECEDENCE-CREATE-SECRET";
        string overLimit = sentinel + new string('x', WorkItemObligationPolicy.MaxTrimmedLength + 1 - sentinel.Length);

        DomainResult vsEffort = WorkItemAggregate.Handle(
            CreateCommand(
                obligation: overLimit,
                initialEffort: new WorkItemEffort(8m, new Unit("hour"), 2m)),
            null);
        vsEffort.IsRejection.ShouldBeTrue();
        WorkItemTransitionRejected effortRejection = vsEffort.Events.ShouldHaveSingleItem()
            .ShouldBeOfType<WorkItemTransitionRejected>();
        effortRejection.FromStatus.ShouldBe(WorkItemStatus.Unknown);
        effortRejection.AttemptedAct.ShouldBe(nameof(CreateWorkItem));
        JsonSerializer.Serialize(effortRejection).ShouldNotContain(sentinel, Case.Insensitive);

        DomainResult vsParent = WorkItemAggregate.Handle(
            CreateCommand(
                obligation: overLimit,
                tenantId: new TenantId("tenant-alpha"),
                parent: new ParentWorkItemReference(new TenantId("tenant-beta"), new WorkItemId("parent-001"))),
            null);
        vsParent.IsRejection.ShouldBeTrue();
        WorkItemTransitionRejected parentRejection = vsParent.Events.ShouldHaveSingleItem()
            .ShouldBeOfType<WorkItemTransitionRejected>();
        parentRejection.FromStatus.ShouldBe(WorkItemStatus.Unknown);
        parentRejection.AttemptedAct.ShouldBe(nameof(CreateWorkItem));
        JsonSerializer.Serialize(parentRejection).ShouldNotContain(sentinel, Case.Insensitive);
    }

    public static TheoryData<string> ValidBoundedObligations()
        => new()
        {
            "a",
            "  a  ",
            new string('a', WorkItemObligationPolicy.MaxTrimmedLength),
            "  " + new string('b', WorkItemObligationPolicy.MaxTrimmedLength) + "  ",
            "\t\r\n" + new string('c', WorkItemObligationPolicy.MaxTrimmedLength) + "\r\n\t",
            "\u00A0" + new string('d', WorkItemObligationPolicy.MaxTrimmedLength),
            new string('e', WorkItemObligationPolicy.MaxTrimmedLength) + "\u3000",
            "\u00A0" + string.Concat(Enumerable.Repeat("\U0001F600", WorkItemObligationPolicy.MaxTrimmedLength / 2)) + "\u3000",
        };

    public static TheoryData<string, string> OverLimitObligations()
    {
        const string exactSentinel = "EXACT-OVERLIMIT-CREATE";
        const string paddedSentinel = "PADDED-OVERLIMIT-CREATE";
        const string crlfSentinel = "CRLF-OVERLIMIT-CREATE";
        const string surrogateSentinel = "SURROGATE-OVERLIMIT-CREATE";
        int remainingUnits = WorkItemObligationPolicy.MaxTrimmedLength + 1 - surrogateSentinel.Length;
        string unicodePadded = "\u00A0" + surrogateSentinel
            + string.Concat(Enumerable.Repeat("\U0001F600", remainingUnits / 2))
            + new string('x', remainingUnits % 2) + "\u3000";
        return new TheoryData<string, string>
        {
            { unicodePadded, surrogateSentinel },
            { exactSentinel + new string('a', WorkItemObligationPolicy.MaxTrimmedLength + 1 - exactSentinel.Length), exactSentinel },
            { "  " + paddedSentinel + new string('b', WorkItemObligationPolicy.MaxTrimmedLength + 1 - paddedSentinel.Length) + "  ", paddedSentinel },
            { "\t\r\n" + crlfSentinel + new string('c', WorkItemObligationPolicy.MaxTrimmedLength + 1 - crlfSentinel.Length) + "\r\n\t", crlfSentinel },
            { surrogateSentinel + string.Concat(Enumerable.Repeat("\U0001F600", (WorkItemObligationPolicy.MaxTrimmedLength + 1 - surrogateSentinel.Length) / 2)) + "x", surrogateSentinel },
        };
    }

    private static CreateWorkItem CreateCommand(
        TenantId? tenantId = null,
        WorkItemId? workItemId = null,
        string? obligation = "Prepare the first tenant-scoped work item",
        WorkItemEffort? initialEffort = null,
        WorkItemSchedule? schedule = null,
        ParentWorkItemReference? parent = null,
        ExecutorBinding? executorBinding = null,
        ConversationCorrelationId? conversationCorrelationId = null,
        IReadOnlyList<ParentWorkItemReference>? proposedParentAncestors = null,
        int proposedParentDepth = 1,
        int maxDepth = 32,
        WorkItemExpirySchedule? expiry = null)
        => new(
            tenantId ?? new TenantId("tenant-alpha"),
            workItemId ?? new WorkItemId("work-001"),
            obligation,
            initialEffort,
            schedule,
            parent,
            executorBinding,
            conversationCorrelationId,
            proposedParentAncestors,
            proposedParentDepth,
            maxDepth,
            expiry);
}

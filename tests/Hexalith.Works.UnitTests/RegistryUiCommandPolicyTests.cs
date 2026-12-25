using System.Text.Json;

using Hexalith.EventStore.Contracts.Commands;
using Hexalith.EventStore.Contracts.Identity;
using Hexalith.EventStore.Contracts.Results;
using Hexalith.EventStore.Contracts.Serialization;
using Hexalith.Works.Contracts.Commands;
using Hexalith.Works.Contracts.Events;
using Hexalith.Works.Contracts.Events.Rejections;
using Hexalith.Works.Contracts.State;
using Hexalith.Works.Contracts.ValueObjects;
using Hexalith.Works.Server.Aggregates;

using Shouldly;

namespace Hexalith.Works.UnitTests;

public sealed class RegistryUiCommandPolicyTests
{
    private static readonly TenantId Scope = new("sdk415-tree-probe");
    private static readonly WorkItemId Root = new("root");
    private static readonly CreateWorkItem Create = new(Scope, Root, "Synthetic root", new WorkItemEffort(3, new Unit("point")));

    [Theory]
    [InlineData("work", "root", "CreateWorkItem", true)]
    [InlineData("work-tree", "registry", "RequestChild", true)]
    [InlineData("work-tree", "other", "RequestChild", false)]
    [InlineData("work", "root", "RequestChild", false)]
    [InlineData("work", "root", "SpawnChild", false)]
    [InlineData("work", "invalid:target", "ClaimWorkItem", false)]
    [InlineData("work", "root\n", "AssignWorkItem", false)]
    public void ChecksAddressBeforePayload(string domain, string aggregate, string type, bool allowed) =>
        RegistryUiCommandPolicy.AllowsAddress(domain, aggregate, type).ShouldBe(allowed);

    [Fact]
    public void AllowsOnlyPublicShapesOnTheirExactTargets()
    {
        var binding = new ExecutorBinding(new PartyId("operator"), Channel.Cli, AuthorityLevel.Contribute);
        Allows(Create).ShouldBeTrue();
        Allows(new AssignWorkItem(Scope, Root, binding)).ShouldBeTrue();
        Allows(new ClaimWorkItem(Scope, Root, binding)).ShouldBeTrue();
        var request = new RequestChild("req", new ChildRequest(Scope, Root, new WorkItemId("child"), new Obligation("Synthetic child")));
        Allows(request, "work-tree", "registry").ShouldBeTrue();
        Allows(request, "work-tree", "root").ShouldBeFalse();
        Allows(request, "work", "registry").ShouldBeFalse();
        Allows(request with { Request = request.Request with { Child = Root } }, "work-tree", "registry").ShouldBeFalse();
        Allows(Create with { Parent = new ParentWorkItemReference(Scope, new WorkItemId("other")) }).ShouldBeFalse();
        Allows(Create with { ProposedParentDepth = 2 }).ShouldBeFalse();
        Allows(Create with { TenantId = new TenantId("other") }).ShouldBeFalse();
        Allows(Create, "work", "other").ShouldBeFalse();
    }

    [Theory]
    [InlineData("\"Parent\":null")]
    [InlineData("\"parent\":null")]
    [InlineData("\"$type\":\"other\"")]
    [InlineData("\"Authorization\":{}")]
    public void RejectsAmbiguousOrUnknownMembers(string extra)
    {
        string json = JsonSerializer.Serialize(Create);
        JsonElement payload = JsonSerializer.Deserialize<JsonElement>(json.Insert(1, extra + ","));
        RegistryUiCommandPolicy.Allows(Scope.Value, "work", Root.Value, nameof(CreateWorkItem), payload).ShouldBeFalse();
    }

    private static bool Allows(object command, string domain = "work", string target = "root") =>
        RegistryUiCommandPolicy.Allows(Scope.Value, domain, target, command.GetType().Name, JsonSerializer.SerializeToElement(command));

    [Fact]
    public void StartsBindFreshMessagesToOneSubject()
    {
        foreach (string invalid in new[] { " ", "private:subject-marker" })
        {
            var refusal = Should.Throw<ArgumentException>(() => new RegistryUiCallerCases(invalid));
            refusal.Message.ShouldBe(new ArgumentException("Invalid Registry caller subject.", "subject").Message);
            refusal.InnerException.ShouldBeNull();
        }
        var caller = new RegistryUiCallerCases("ordinary");
        Should.Throw<ArgumentOutOfRangeException>(() => caller.ForStart(0));
        Should.Throw<ArgumentOutOfRangeException>(() => caller.ForStart(3));
        var all = caller.ForStart(1).Concat(caller.ForStart(2)).ToArray();
        all.Select(c => c.MessageId).Distinct().Count().ShouldBe(46);
        foreach (var input in all)
        {
            var envelope = input.Envelope();
            MessageIdGrammar.IsValid(envelope.MessageId, 2).ShouldBeTrue();
            envelope.MessageId.ShouldBe(input.MessageId);
            envelope.CorrelationId.ShouldBe(input.MessageId);
            envelope.TenantId.ShouldBe("sdk415-tree-q131-01");
            envelope.UserId.ShouldBe("ordinary");
            envelope.Extensions.ShouldBeNull();
            input.ToString().ShouldBe(envelope.CommandType);
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void OnlyFourRoundTrippedIntentsReachDispatch(int start)
    {
        var cases = new RegistryUiCallerCases("ordinary").ForStart(start);
        cases.Count.ShouldBe(23);
        cases.Select(c => c.Command.GetType()).Distinct().Count().ShouldBe(20);
        cases.Where(c => c.ExpectedDispatch).Select(c => c.Command.GetType()).Distinct()
            .ShouldBe([typeof(CreateWorkItem), typeof(AssignWorkItem), typeof(ClaimWorkItem), typeof(RequestChild)]);
        cases.Where(c => !c.ExpectedAddress).Select(c => c.Command.GetType()).Distinct().Count().ShouldBe(16);
        var parented = cases.Where(c => c.ExpectedAddress && !c.ExpectedDispatch)
            .Select(c => c.Command.ShouldBeOfType<CreateWorkItem>()).ToArray();
        parented.Length.ShouldBe(2);
        parented[0].Parent.ShouldNotBeNull();
        parented[0].Authorization.ShouldBeNull();
        parented[1].Authorization.ShouldNotBeNull().Matches(parented[1]).ShouldBeTrue();
        VerifyExcludedTaskCommands(cases);

        foreach (var input in cases)
        {
            CommandEnvelope envelope = input.Envelope();
            Type type = input.Command.GetType();
            object decoded = JsonSerializer.Deserialize(envelope.Payload, type, EventStorePayloadSerialization.Options)
                .ShouldNotBeNull();
            JsonSerializer.SerializeToUtf8Bytes(decoded, type).ShouldBe(envelope.Payload);
            if (envelope.Domain == "work" && decoded is not AdmitChild)
            {
                JsonElement payload = JsonSerializer.Deserialize<JsonElement>(envelope.Payload);
                payload.GetProperty("TenantId").GetProperty("Value").GetString().ShouldBe(envelope.TenantId);
                payload.GetProperty("WorkItemId").GetProperty("Value").GetString().ShouldBe(envelope.AggregateId);
            }
            Check(envelope, input.ExpectedAddress, input.ExpectedDispatch);
            if (!input.ExpectedDispatch)
                continue;

            Check(envelope with { Domain = "foreign" }, false, false);
            Check(envelope with { AggregateId = "bad:address" }, false, false);
            Check(envelope with { AggregateId = "other" }, envelope.Domain == "work", false);
            Check(envelope with { TenantId = "other" }, true, false);
        }
    }

    // The five excluded Registry legs are checked against translated effects in WorkTreeGoldenTests.
    // Exercise the other eleven against valid task state before counting a policy denial.
    private static void VerifyExcludedTaskCommands(IReadOnlyList<RegistryUiCallerCase> cases)
    {
        var root = cases[0].Envelope();
        T Command<T>() where T : class
        {
            var envelope = cases.Single(c => c.Command is T).Envelope();
            envelope.AggregateId.ShouldBe(root.AggregateId);
            return JsonSerializer.Deserialize<T>(envelope.Payload, EventStorePayloadSerialization.Options).ShouldNotBeNull();
        }

        static T Success<T>(DomainResult result) where T : class
        {
            result.IsSuccess.ShouldBeTrue();
            return result.Events.ShouldHaveSingleItem().ShouldBeOfType<T>();
        }

        // Pure handlers leave state untouched. Apply only the prerequisites for the next group.
        var task = new WorkItemState();
        var create = JsonSerializer.Deserialize<CreateWorkItem>(root.Payload, EventStorePayloadSerialization.Options).ShouldNotBeNull();
        task.Apply(Success<WorkItemCreated>(WorkItemAggregate.Handle(create, task)));
        Success<WorkItemQueued>(WorkItemAggregate.Handle(Command<QueueWorkItem>(), task));
        Success<ReEstimated>(WorkItemAggregate.Handle(Command<ReEstimate>(), task));
        Success<WorkItemRescheduled>(WorkItemAggregate.Handle(Command<RescheduleWorkItem>(), task));
        Success<ConversationLinked>(WorkItemAggregate.Handle(Command<LinkConversation>(), task));
        Success<WorkItemCancelled>(WorkItemAggregate.Handle(Command<CancelWorkItem>(), task));
        Success<WorkItemExpired>(WorkItemAggregate.Handle(Command<ExpireWorkItem>(), task));

        task.Apply(Success<WorkItemAssigned>(WorkItemAggregate.Handle(Command<AssignWorkItem>(), task)));
        Success<WorkItemRejected>(WorkItemAggregate.Handle(Command<RejectWorkItem>(), task));
        task.Apply(Success<WorkItemClaimed>(WorkItemAggregate.Handle(Command<ClaimWorkItem>(), task)));
        Success<WorkItemCompleted>(WorkItemAggregate.Handle(Command<CompleteWorkItem>(), task));
        var progress = Command<ReportProgress>();
        Success<ProgressReported>(WorkItemAggregate.Handle(progress, task)).DoneDelta.ShouldBe(1m);
        WorkItemAggregate.Handle(progress with { DoneDelta = 0 }, task)
            .Events.ShouldHaveSingleItem().ShouldBeOfType<WorkItemProgressRejected>();
        task.Apply(Success<WorkItemSuspended>(WorkItemAggregate.Handle(Command<SuspendWorkItem>(), task)));
        Success<WorkItemResumed>(WorkItemAggregate.Handle(Command<ResumeWorkItem>(), task));
    }

    private static void Check(CommandEnvelope envelope, bool expectRead, bool expectDispatch)
    {
        int reads = 0;
        int dispatches = 0;
        JsonElement Read()
        {
            reads++;
            return JsonSerializer.Deserialize<JsonElement>(envelope.Payload);
        }

        if (RegistryUiCommandPolicy.AllowsAddress(envelope.Domain, envelope.AggregateId, envelope.CommandType)
            && RegistryUiCommandPolicy.Allows(envelope.TenantId, envelope.Domain, envelope.AggregateId,
                envelope.CommandType, Read()))
        {
            dispatches++;
        }

        reads.ShouldBe(expectRead ? 1 : 0);
        dispatches.ShouldBe(expectDispatch ? 1 : 0);
    }
}

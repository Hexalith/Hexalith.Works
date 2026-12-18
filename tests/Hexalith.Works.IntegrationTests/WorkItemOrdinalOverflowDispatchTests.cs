using System.Reflection;
using System.Text.Json;

using Dapr.Actors;
using Dapr.Actors.Runtime;

using Hexalith.EventStore.Client.Aggregates;
using Hexalith.EventStore.Contracts.Commands;
using Hexalith.EventStore.Contracts.Identity;
using Hexalith.EventStore.Contracts.Replay;
using Hexalith.EventStore.Contracts.Results;
using Hexalith.EventStore.Server.Actors;
using Hexalith.EventStore.Server.Commands;
using Hexalith.EventStore.Server.Configuration;
using Hexalith.EventStore.Server.Events;
using Hexalith.EventStore.Testing.Fakes;
using Hexalith.Works.Contracts.Commands;
using Hexalith.Works.Contracts.Events;
using Hexalith.Works.Contracts.State;
using Hexalith.Works.Contracts.ValueObjects;
using Hexalith.Works.Testing;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using NSubstitute;

using Shouldly;

namespace Hexalith.Works.IntegrationTests;

public sealed class WorkItemOrdinalOverflowDispatchTests
{
    private const string Domain = "work";
    private const string AggregateType = "work-item";

    private static readonly TenantId Tenant = new("tenant-alpha");
    private static readonly WorkItemId Item = new("work-001");
    private static readonly AggregateIdentity Identity = new(Tenant.Value, Domain, Item.Value);
    private static readonly ExecutorBinding Binding = WorkItemStateBuilder.DefaultBinding();
    private static readonly Unit Hour = new("hour");

    [Theory]
    [InlineData(nameof(CancelWorkItem), long.MaxValue)]
    [InlineData(nameof(ReportProgress), long.MaxValue - 1)]
    [InlineData(nameof(ReportProgress), long.MaxValue)]
    [InlineData(nameof(SpawnChild), long.MaxValue - 1)]
    [InlineData(nameof(SpawnChild), long.MaxValue)]
    public async Task DispatchSurfacesOrdinalOverflowBeforeSavingOrPublishingEvents(string commandName, long ordinal)
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        var storage = new InMemoryStateManager();
        await SeedStreamAsync(storage, ordinal, cancellationToken).ConfigureAwait(true);
        var reader = new EventStreamReader(storage, NullLogger<EventStreamReader>.Instance);
        RehydrationResult before = (await reader.RehydrateAsync(Identity, snapshot: null, cancellationToken)
            .ConfigureAwait(true)).ShouldNotBeNull();
        before.Events.Select(static e => e.SequenceNumber).ShouldBe([1L, 2L, 3L]);

        var stateManager = new ConflictInjectingActorStateManager(storage, eventBatchConflicts: 0, static _ => Task.CompletedTask);
        var publisher = new FakeEventPublisher();
        var aggregate = new WorkItemEventStoreAggregate();
        var invoker = new FakeDomainServiceInvoker();
        TargetInvocationException? processFailure = null;
        CommandEnvelope command = CommandFor(OverflowingCommand(commandName), "01ARZ3NDEKTSV4RRFFQ69G5FAW");
        invoker.SetupHandler(command.CommandType, async (envelope, currentState) =>
        {
            try
            {
                return await aggregate.ProcessAsync(envelope, currentState, cancellationToken).ConfigureAwait(false);
            }
            catch (TargetInvocationException error)
            {
                processFailure = error;
                throw;
            }
        });
        (AggregateActor actor, InMemoryCommandStatusStore statusStore, FakeDeadLetterPublisher deadLetterPublisher) =
            CreateActor(stateManager, invoker, publisher);

        CommandProcessingResult result = await actor.ProcessCommandAsync(command, cancellationToken).ConfigureAwait(true);

        invoker.Invocations.Count.ShouldBe(1);
        if (commandName == nameof(SpawnChild))
            processFailure.ShouldNotBeNull().InnerException.ShouldBeOfType<UnauthorizedAccessException>();
        else
            processFailure.ShouldNotBeNull().InnerException.ShouldBeOfType<OverflowException>()
                .Message.ShouldBe("Work item event ordinals are exhausted.");
        result.Accepted.ShouldBeFalse();
        result.EventCount.ShouldBe(0);
        result.RejectionEventType.ShouldBeNull();
        result.FailureReason.ShouldNotBeNullOrWhiteSpace();
        stateManager.EventBatchSaveAttemptCount.ShouldBe(0);
        publisher.PublishCalls.ShouldBeEmpty();

        CommandStatusRecord recordedStatus = (await statusStore.ReadStatusAsync(Tenant.Value, command.MessageId, cancellationToken)
            .ConfigureAwait(true)).ShouldNotBeNull();
        recordedStatus.Status.ShouldBe(CommandStatus.Rejected);
        recordedStatus.FailureReason.ShouldBe(result.FailureReason);
        recordedStatus.EventCount.ShouldBeNull();
        recordedStatus.RejectionEventType.ShouldBeNull();

        (AggregateIdentity deadLetterIdentity, DeadLetterMessage deadLetter) =
            deadLetterPublisher.GetDeadLetterMessages().ShouldHaveSingleItem();
        deadLetterIdentity.ShouldBe(Identity);
        deadLetter.Command.MessageId.ShouldBe(command.MessageId);
        deadLetter.CommandType.ShouldBe(command.CommandType);
        deadLetter.FailureStage.ShouldBe(nameof(CommandStatus.Processing));
        deadLetter.ExceptionType.ShouldBe(nameof(TargetInvocationException));
        deadLetter.ErrorMessage.ShouldBe(result.FailureReason);
        deadLetter.EventCountAtFailure.ShouldBeNull();

        RehydrationResult after = (await reader.RehydrateAsync(Identity, snapshot: null, cancellationToken)
            .ConfigureAwait(true)).ShouldNotBeNull();
        after.CurrentSequence.ShouldBe(before.CurrentSequence);
        after.Events.ShouldBe(before.Events);

        AggregateReconstructionResult replay = Replay(after);
        replay.Status.ShouldBe(AggregateReconstructionStatus.Succeeded);
        replay.LastAppliedSequenceNumber.ShouldBe(3);
        replay.StateJson.ShouldBe(Replay(before).StateJson);
        using JsonDocument document = JsonDocument.Parse(replay.StateJson.ShouldNotBeNull());
        document.RootElement.GetProperty("sequence").GetInt64().ShouldBe(ordinal);
        document.RootElement.GetProperty("status").GetString().ShouldBe(nameof(WorkItemStatus.InProgress));
        document.RootElement.GetProperty("remaining").GetDecimal().ShouldBe(8m);
        document.RootElement.GetProperty("spawnedChildWorkItemIds").GetArrayLength().ShouldBe(0);
        document.RootElement.GetProperty("awaitConditions").GetArrayLength().ShouldBe(0);
    }

    private static async Task SeedStreamAsync(InMemoryStateManager stateManager, long ordinal, CancellationToken cancellationToken)
    {
        var persister = new EventPersister(stateManager, NullLogger<EventPersister>.Instance, new NoOpEventPayloadProtectionService());
        var create = new CreateWorkItem(Tenant, Item, "Ordinal boundary", new WorkItemEffort(8m, Hour));
        // The last Works payload carries the synthetic ordinal while EventStore assigns normal envelope positions.
        DomainResult history = DomainResult.Success([
            new WorkItemCreated(Item.Value, 1, Tenant, Item, new Obligation(create.Obligation!), create.InitialEffort),
            new WorkItemAssigned(Item.Value, 2, Tenant, Item, Binding),
            new WorkItemClaimed(Item.Value, ordinal, Tenant, Item, Binding),
        ]);
        _ = await persister.PersistEventsAsync(
            Identity, AggregateType, CommandFor(create, "01ARZ3NDEKTSV4RRFFQ69G5FAV"), history, "v1", cancellationToken)
            .ConfigureAwait(false);
        await stateManager.SaveStateAsync(cancellationToken).ConfigureAwait(false);
    }

    private static (AggregateActor Actor, InMemoryCommandStatusStore StatusStore, FakeDeadLetterPublisher DeadLetterPublisher) CreateActor(
        IActorStateManager stateManager,
        FakeDomainServiceInvoker invoker,
        FakeEventPublisher publisher)
    {
        ICommandAggregateTypeResolver aggregateTypeResolver = Substitute.For<ICommandAggregateTypeResolver>();
        _ = aggregateTypeResolver.ResolveAsync(Arg.Any<CommandEnvelope>(), Arg.Any<CancellationToken>()).Returns(AggregateType);
        var statusStore = new InMemoryCommandStatusStore();
        var deadLetterPublisher = new FakeDeadLetterPublisher();
        var host = ActorHost.CreateForTest<AggregateActor>(new ActorTestOptions { ActorId = new ActorId(Identity.ActorId) });
        var actor = new AggregateActor(
            host,
            NullLogger<AggregateActor>.Instance,
            invoker,
            new FakeSnapshotManager(),
            new NoOpEventPayloadProtectionService(),
            statusStore,
            publisher,
            Options.Create(new EventDrainOptions()),
            Options.Create(new BackpressureOptions()),
            deadLetterPublisher,
            commandAggregateTypeResolver: aggregateTypeResolver);
        typeof(Actor).GetProperty(nameof(Actor.StateManager)).ShouldNotBeNull().SetValue(actor, stateManager);
        return (actor, statusStore, deadLetterPublisher);
    }

    private static object OverflowingCommand(string commandName)
        => commandName switch
        {
            nameof(CancelWorkItem) => new CancelWorkItem(Tenant, Item),
            nameof(ReportProgress) => new ReportProgress(Tenant, Item, 8m, Hour),
            nameof(SpawnChild) => new SpawnChild(Tenant, Item, new WorkItemId("child-001"), "Spawn child work", SuspendParentUntilChildCompletes: true),
            _ => throw new ArgumentOutOfRangeException(nameof(commandName), commandName, "Unknown ordinal exhaustion scenario."),
        };

    private static CommandEnvelope CommandFor(object command, string messageId)
        => new(
            MessageId: messageId,
            TenantId: Tenant.Value,
            Domain: Domain,
            AggregateId: Item.Value,
            CommandType: command.GetType().FullName!,
            Payload: JsonSerializer.SerializeToUtf8Bytes(command, command.GetType()),
            CorrelationId: messageId,
            CausationId: null,
            UserId: "test-user",
            Extensions: null);

    private static AggregateReconstructionResult Replay(RehydrationResult stream)
        => AggregateReplayer.Replay<WorkItemState>(new AggregateReconstructionRequest(
            TenantId: Tenant.Value,
            Domain: Domain,
            AggregateType: AggregateType,
            AggregateId: Item.Value,
            UpToSequence: stream.CurrentSequence,
            Events: [.. stream.Events.Select(static e => new ReplayEventEnvelope(
                e.SequenceNumber,
                e.EventTypeName,
                e.Payload,
                e.SerializationFormat,
                e.MetadataVersion,
                e.MessageId,
                e.CorrelationId,
                e.CausationId))],
            IncludeTimeline: false,
            RequestId: "work-item-ordinal-exhaustion"));
}

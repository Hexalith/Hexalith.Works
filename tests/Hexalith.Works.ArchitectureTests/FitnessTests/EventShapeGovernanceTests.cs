using Hexalith.EventStore.Contracts.Events;
using Hexalith.Works.ArchitectureTests.FitnessTests.Fixtures;
using Hexalith.Works.Contracts;
using Hexalith.Works.Testing;

using Shouldly;

namespace Hexalith.Works.ArchitectureTests.FitnessTests;

/// <summary>
/// Wire-shape governance for the durable v1 catalog. Every non-rejection domain event must declare a
/// <c>[PolymorphicSerialization]</c> wire contract, be sealed, carry the <c>AggregateId</c> + <c>Sequence</c>
/// stream-correlation properties, and follow the past-tense naming rule (no "Event" suffix); every command
/// must declare a <c>[PolymorphicSerialization]</c> wire contract, be sealed, and never carry a "Command"
/// suffix. Discovery reflects over the Contracts assembly, using event interfaces and the polymorphic command
/// surface instead of a fixed catalog size. Neither scan may be empty.
/// </summary>
public sealed class EventShapeGovernanceTests
{
    [Fact]
    public void P0_NonRejectionDomainEventsAreSealedCarryAggregateIdAndSequenceAndAvoidEventSuffix()
    {
        Type[] eventTypes = [.. ConcreteContracts().Where(IsNonRejectionDomainEvent)];
        eventTypes.ShouldNotBeEmpty("Expected to discover concrete non-rejection domain events.");

        string[] violations = [.. eventTypes.SelectMany(EventShapeViolations)];

        violations.ShouldBeEmpty("Every non-rejection domain event must declare a [PolymorphicSerialization] wire contract, be sealed, expose public AggregateId and Sequence properties for stream correlation, and use a past-tense name without an 'Event' suffix.");
    }

    [Fact]
    public void P0_CommandsAreSealedAndAvoidCommandSuffix()
    {
        Type[] commandTypes = [.. ConcreteContracts().Where(DurableContractDiscovery.IsCommand)];
        commandTypes.ShouldNotBeEmpty("Expected to discover concrete durable commands.");

        string[] violations = [.. commandTypes.SelectMany(CommandShapeViolations)];

        violations.ShouldBeEmpty("Every command must declare a [PolymorphicSerialization] wire contract, be sealed, and use an imperative name without a 'Command' suffix.");
    }

    /// <summary>Proves the command wire-shape check rejects an undecorated concrete polymorphic command.</summary>
    [Fact]
    public void CommandShapeCheckRejectsUndecoratedPolymorphicCommand()
    {
        Type candidate = typeof(UndecoratedPolymorphicCommandFixture);
        DurableContractDiscovery.ConcreteTypes(candidate.Assembly)
            .Where(DurableContractDiscovery.IsCommand)
            .ShouldContain(candidate);

        CommandShapeViolations(candidate).ShouldBe(
            [$"{candidate.Name} must declare a polymorphic wire contract"]);
    }

    /// <summary>Proves the event wire-shape check rejects an undecorated concrete non-rejection event.</summary>
    [Fact]
    public void EventShapeCheckRejectsUndecoratedDomainEvent()
    {
        Type candidate = typeof(UndecoratedEventPayloadFixture);
        DurableContractDiscovery.ConcreteTypes(candidate.Assembly)
            .Where(IsNonRejectionDomainEvent)
            .ShouldContain(candidate);

        EventShapeViolations(candidate).ShouldBe(
            [$"{candidate.Name} must declare a polymorphic wire contract"]);
    }

    private static IEnumerable<Type> ConcreteContracts()
        => DurableContractDiscovery.ConcreteTypes(typeof(WorksContractsAssembly).Assembly);

    private static bool IsNonRejectionDomainEvent(Type type)
        => typeof(IEventPayload).IsAssignableFrom(type) && !typeof(IRejectionEvent).IsAssignableFrom(type);

    private static IEnumerable<string> EventShapeViolations(Type eventType)
    {
        if (!DurableContractDiscovery.HasWireAttribute(eventType))
        {
            yield return $"{eventType.Name} must declare a polymorphic wire contract";
        }

        if (!eventType.IsSealed)
        {
            yield return $"{eventType.Name} is not sealed";
        }

        if (eventType.GetProperty("AggregateId") is null)
        {
            yield return $"{eventType.Name} has no public AggregateId property";
        }

        if (eventType.GetProperty("Sequence") is null)
        {
            yield return $"{eventType.Name} has no public Sequence property";
        }

        if (eventType.Name.EndsWith("Event", StringComparison.Ordinal))
        {
            yield return $"{eventType.Name} must not use the 'Event' suffix";
        }
    }

    private static IEnumerable<string> CommandShapeViolations(Type commandType)
    {
        if (!DurableContractDiscovery.HasWireAttribute(commandType))
        {
            yield return $"{commandType.Name} must declare a polymorphic wire contract";
        }

        if (!commandType.IsSealed)
        {
            yield return $"{commandType.Name} is not sealed";
        }

        if (commandType.Name.EndsWith("Command", StringComparison.Ordinal))
        {
            yield return $"{commandType.Name} must not use the 'Command' suffix";
        }
    }
}

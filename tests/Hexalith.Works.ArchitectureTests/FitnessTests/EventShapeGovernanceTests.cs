using Hexalith.EventStore.Contracts.Events;
using Hexalith.PolymorphicSerializations;
using Hexalith.Works.Contracts;

using Shouldly;

namespace Hexalith.Works.ArchitectureTests.FitnessTests;

/// <summary>
/// Wire-shape governance for the durable v1 catalog. Every non-rejection domain event must be sealed,
/// carry the <c>AggregateId</c> + <c>Sequence</c> stream-correlation properties, and follow the
/// past-tense naming rule (no "Event" suffix); every command must be sealed and never carry a
/// "Command" suffix. Discovery reflects over the Contracts assembly, using event interfaces and
/// the command decoration instead of a fixed catalog size. Neither scan may be empty.
/// </summary>
public sealed class EventShapeGovernanceTests
{
    [Fact]
    public void P0_NonRejectionDomainEventsAreSealedCarryAggregateIdAndSequenceAndAvoidEventSuffix()
    {
        Type[] eventTypes = [.. ConcreteContracts()
            .Where(type => typeof(IEventPayload).IsAssignableFrom(type) && !typeof(IRejectionEvent).IsAssignableFrom(type))];
        eventTypes.ShouldNotBeEmpty("Expected to discover concrete non-rejection domain events.");

        string[] violations = [.. eventTypes.SelectMany(EventShapeViolations)];

        violations.ShouldBeEmpty("Every non-rejection domain event must be sealed, expose public AggregateId and Sequence properties for stream correlation, and use a past-tense name without an 'Event' suffix.");
    }

    [Fact]
    public void P0_CommandsAreSealedAndAvoidCommandSuffix()
    {
        Type[] commandTypes = [.. ConcreteContracts().Where(type => !typeof(IEventPayload).IsAssignableFrom(type)
            && type.IsDefined(typeof(PolymorphicSerializationAttribute), inherit: false))];
        commandTypes.ShouldNotBeEmpty("Expected to discover concrete decorated commands.");

        string[] violations = [.. commandTypes.SelectMany(CommandShapeViolations)];

        violations.ShouldBeEmpty("Every command must be sealed and use an imperative name without a 'Command' suffix.");
    }

    private static IEnumerable<Type> ConcreteContracts()
        => typeof(WorksContractsAssembly).Assembly.GetTypes()
            .Where(type => !type.IsInterface && !type.IsAbstract && !type.ContainsGenericParameters);

    private static IEnumerable<string> EventShapeViolations(Type eventType)
    {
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

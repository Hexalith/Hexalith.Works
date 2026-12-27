using System.Reflection;

using Hexalith.EventStore.Contracts.Events;
using Hexalith.PolymorphicSerializations;
using Hexalith.Works.Contracts;
using Hexalith.Works.Contracts.Commands;
using Hexalith.Works.Testing;

using Shouldly;

namespace Hexalith.Works.IntegrationTests;

/// <summary>Defines the expected compatibility surface independently of samples, mappers, and fixtures.</summary>
internal static class WorkItemDurableCatalog
{
    private static readonly (IReadOnlyList<Type> Commands, IReadOnlyList<Type> SuccessEvents, IReadOnlyList<Type> Rejections,
        IReadOnlyList<Type> All) _inventory = Discover(typeof(WorksContractsAssembly).Assembly);

    /// <summary>Discovers commands by wire declaration or polymorphic inheritance.</summary>
    internal static IReadOnlyList<Type> Commands => _inventory.Commands;

    /// <summary>Commands routed through the distinct Registry protocol, including parent admission.</summary>
    internal static IReadOnlyList<Type> TreeCommands { get; } = [typeof(RequestChild), typeof(AdmitChild), typeof(RecordChildConflict),
        typeof(ReserveWorkTreeEdge), typeof(AuthorizeChildCreation), typeof(AttachWorkTreeEdge)];

    /// <summary>Discovers success events independently of their polymorphic registration.</summary>
    internal static IReadOnlyList<Type> SuccessEvents => _inventory.SuccessEvents;

    /// <summary>Discovers rejections separately because the rejection marker extends the event marker.</summary>
    internal static IReadOnlyList<Type> Rejections => _inventory.Rejections;

    /// <summary>The required inventory for both historical event corpora.</summary>
    internal static IReadOnlyList<Type> Events { get; } = [.. SuccessEvents, .. Rejections];

    /// <summary>All Works durable contracts, with each type classified once.</summary>
    internal static IReadOnlyList<Type> All => _inventory.All;

    /// <summary>The command subset with an explicit byte-exact compatibility requirement.</summary>
    internal static IReadOnlyList<Type> ExactCommands { get; } = [
        typeof(LinkConversation), typeof(RequestChild), typeof(AdmitChild), typeof(RecordChildConflict), typeof(ReserveWorkTreeEdge),
        typeof(AuthorizeChildCreation), typeof(AttachWorkTreeEdge), typeof(CreateWorkItem), typeof(SpawnChild)];

    /// <summary>Combines the assembly's independently discovered durable categories.</summary>
    internal static (IReadOnlyList<Type> Commands, IReadOnlyList<Type> SuccessEvents, IReadOnlyList<Type> Rejections, IReadOnlyList<Type> All)
        Discover(Assembly assembly)
    {
        IReadOnlyList<Type> commands = DiscoverCommands(assembly);
        IReadOnlyList<Type> successEvents = DiscoverSuccessEvents(assembly);
        IReadOnlyList<Type> rejections = DiscoverRejections(assembly);
        return (commands, successEvents, rejections, [.. commands, .. successEvents, .. rejections]);
    }

    /// <summary>Discovers concrete command candidates regardless of their location in the assembly.</summary>
    internal static IReadOnlyList<Type> DiscoverCommands(Assembly assembly)
        => Find(assembly, "commands", DurableContractDiscovery.IsCommand);

    /// <summary>Discovers concrete state-changing events, excluding rejection events.</summary>
    internal static IReadOnlyList<Type> DiscoverSuccessEvents(Assembly assembly)
        => Find(assembly, "success events", type =>
            typeof(IEventPayload).IsAssignableFrom(type) && !typeof(IRejectionEvent).IsAssignableFrom(type));

    /// <summary>Discovers concrete rejection events.</summary>
    internal static IReadOnlyList<Type> DiscoverRejections(Assembly assembly)
        => Find(assembly, "rejections", typeof(IRejectionEvent).IsAssignableFrom);

    /// <summary>Returns validated catalog samples for the supplied reflected contract types.</summary>
    internal static IEnumerable<T> SamplesFor<T>(IEnumerable<Type> contracts)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(contracts);
        IReadOnlyDictionary<Type, Polymorphic> samples = IndexSamples(WorkItemV1Catalog.All);
        return contracts.Select(contract => samples[contract]).Cast<T>();
    }

    /// <summary>Returns the frozen v1 fixture name for a durable contract.</summary>
    internal static string FixtureName(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);
        return $"{type.Name}.v1.json";
    }

    /// <summary>Requires one sample for each reflected contract and no unused samples.</summary>
    internal static IReadOnlyDictionary<Type, Polymorphic> IndexSamples(IEnumerable<Polymorphic> samples, IEnumerable<Type>? expected = null)
    {
        ArgumentNullException.ThrowIfNull(samples);
        Polymorphic[] evidence = [.. samples];
        AssertExactTypes(expected ?? All, evidence.Select(sample => sample.GetType()), "catalog samples");
        return evidence.ToDictionary(sample => sample.GetType());
    }

    /// <summary>Compares evidence with an independent inventory, diagnosing missing, orphaned, and duplicate types.</summary>
    internal static void AssertExactTypes(IEnumerable<Type> expected, IEnumerable<Type> actual, string evidence)
    {
        ArgumentNullException.ThrowIfNull(expected);
        ArgumentNullException.ThrowIfNull(actual);
        Type[] contracts = [.. expected];
        Type[] represented = [.. actual];
        contracts.ShouldNotBeEmpty("The reflected inventory must not be empty.");

        string[] differences = [
            .. contracts.Except(represented).Select(type => $"Missing: {type.FullName}"),
            .. represented.Except(contracts).Select(type => $"Orphaned: {type.FullName}"),
            .. represented.GroupBy(type => type).Where(group => group.Count() > 1)
                .Select(group => $"Duplicate: {group.Key.FullName}"),
        ];
        differences.Order(StringComparer.Ordinal).ShouldBeEmpty($"Works durable {evidence} must match the reflected contracts exactly.");
    }

    private static Type[] Find(Assembly assembly, string category, Func<Type, bool> predicate)
    {
        Type[] types = [.. DurableContractDiscovery.ConcreteTypes(assembly).Where(predicate).OrderBy(type => type.FullName, StringComparer.Ordinal)];
        types.ShouldNotBeEmpty($"The durable inventory must expose concrete {category}.");
        return types;
    }
}

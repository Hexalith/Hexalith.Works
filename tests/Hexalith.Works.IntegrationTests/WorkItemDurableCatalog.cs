using System.Reflection;

using Hexalith.EventStore.Contracts.Events;
using Hexalith.PolymorphicSerializations;
using Hexalith.Works.Contracts;
using Hexalith.Works.Contracts.Commands;

using Shouldly;

namespace Hexalith.Works.IntegrationTests;

/// <summary>Defines the expected compatibility surface independently of samples, mappers, and fixtures.</summary>
internal static class WorkItemDurableCatalog
{
    private static readonly Assembly ContractsAssembly = typeof(WorksContractsAssembly).Assembly;
    private static readonly Type[] ConcreteTypes = GetConcreteTypes(ContractsAssembly);

    /// <summary>Discovers decorated commands. Works commands do not implement a separate command marker.</summary>
    internal static IReadOnlyList<Type> Commands { get; } = DiscoverCommands(ContractsAssembly);

    /// <summary>Discovers success events independently of their polymorphic registration.</summary>
    internal static IReadOnlyList<Type> SuccessEvents { get; } = Find("success events", type =>
        typeof(IEventPayload).IsAssignableFrom(type) && !typeof(IRejectionEvent).IsAssignableFrom(type));

    /// <summary>Discovers rejections separately because the rejection marker extends the event marker.</summary>
    internal static IReadOnlyList<Type> Rejections { get; } = Find("rejections", typeof(IRejectionEvent).IsAssignableFrom);

    /// <summary>The required inventory for both historical event corpora.</summary>
    internal static IReadOnlyList<Type> Events { get; } = [.. SuccessEvents, .. Rejections];

    /// <summary>All Works durable contracts, with each type classified once.</summary>
    internal static IReadOnlyList<Type> All { get; } = [.. Commands, .. Events];

    /// <summary>The command subset with an explicit byte-exact compatibility requirement.</summary>
    internal static IReadOnlyList<Type> ExactCommands { get; } = [typeof(LinkConversation)];

    /// <summary>Discovers decorated non-event types regardless of their location in the assembly.</summary>
    internal static IReadOnlyList<Type> DiscoverCommands(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        return Find("commands", type => !typeof(IEventPayload).IsAssignableFrom(type) &&
            type.IsDefined(typeof(PolymorphicSerializationAttribute), inherit: false), GetConcreteTypes(assembly));
    }

    /// <summary>Returns the frozen v1 fixture name for a durable contract.</summary>
    internal static string FixtureName(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);
        return $"{type.Name}.v1.json";
    }

    /// <summary>Requires one sample for each reflected contract and no unused samples.</summary>
    internal static IReadOnlyDictionary<Type, Polymorphic> IndexSamples(IEnumerable<Polymorphic> samples)
    {
        ArgumentNullException.ThrowIfNull(samples);
        Polymorphic[] evidence = [.. samples];
        AssertExactTypes(All, evidence.Select(sample => sample.GetType()), "catalog samples");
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

    private static Type[] GetConcreteTypes(Assembly assembly)
        => [.. assembly.GetTypes().Where(type => !type.IsInterface && !type.IsAbstract && !type.ContainsGenericParameters)];

    private static Type[] Find(string category, Func<Type, bool> predicate, Type[]? candidates = null)
    {
        Type[] types = [.. (candidates ?? ConcreteTypes).Where(predicate).OrderBy(type => type.FullName, StringComparer.Ordinal)];
        types.ShouldNotBeEmpty($"The durable inventory must expose concrete {category}.");
        return types;
    }
}

using System.Reflection;

using Hexalith.EventStore.Contracts.Events;
using Hexalith.PolymorphicSerializations;

namespace Hexalith.Works.Testing;

/// <summary>Shared test-only reflection rules for the compiled durable contract surface.</summary>
internal static class DurableContractDiscovery
{
    /// <summary>Enumerates closed, concrete types without restricting namespace or visibility.</summary>
    internal static IEnumerable<Type> ConcreteTypes(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        return assembly.GetTypes().Where(IsConcrete);
    }

    /// <summary>Identifies commands by a declared wire contract or by deriving from the durable base.</summary>
    internal static bool IsCommand(Type type)
        => !typeof(IEventPayload).IsAssignableFrom(type) && (HasWireAttribute(type) || type.IsSubclassOf(typeof(Polymorphic)));

    /// <summary>Identifies declarations that belong in Contracts, including non-concrete durable bases and manual mappers.</summary>
    internal static bool IsDurableDeclaration(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);
        return HasWireAttribute(type)
            || typeof(IEventPayload).IsAssignableFrom(type)
            || type.IsSubclassOf(typeof(Polymorphic))
            || typeof(IPolymorphicSerializationMapper).IsAssignableFrom(type);
    }

    /// <summary>Identifies a wire declaration on the type itself.</summary>
    internal static bool HasWireAttribute(Type type)
        => type.IsDefined(typeof(PolymorphicSerializationAttribute), inherit: false);

    private static bool IsConcrete(Type type)
        => !type.IsInterface && !type.IsAbstract && !type.ContainsGenericParameters;
}

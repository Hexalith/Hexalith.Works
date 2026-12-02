using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

using Hexalith.PolymorphicSerializations;
using Hexalith.Works.Contracts;
using Hexalith.Works.Contracts.Commands;
using Hexalith.Works.Contracts.Extensions;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace Hexalith.Works.IntegrationTests;

/// <summary>
/// AC #5: proves the v1 event and command catalog is registered with
/// <see cref="Hexalith.PolymorphicSerializations"/> and that the library can <em>resolve</em> every
/// payload type. Each registered type is serialized through the empty <see cref="Polymorphic"/> base
/// (the resolution surface), asserted to carry the <c>$type</c> discriminator equal to its v1 type
/// name (no version suffix — NFR-12), and round-tripped back to the original concrete record. This is
/// the polymorphic <em>capability</em>; concrete-type (EventStore transport) serialization is proven
/// unchanged separately in <see cref="WorkItemRawActAdditivityTests"/>.
/// </summary>
public sealed class WorkItemSerializationRegistrationTests
{
    static WorkItemSerializationRegistrationTests()
        // Idempotent; safe to call from every test class that exercises the catalog.
        => HexalithWorksContractsSerialization.RegisterPolymorphicMappers();

    /// <summary>Checks the undeduplicated Works registrations and the actual base resolver against Contracts.</summary>
    [Fact]
    public void EveryDurableContractHasOneStableDiscriminator()
    {
        // The resolver deduplicates entries. Inspect the module's own DI registrations first so a
        // duplicate mapper cannot be hidden and a mapper contributed by another module cannot fill a gap.
        using ServiceProvider provider = new ServiceCollection()
            .AddHexalithWorksContractsPolymorphicMappers()
            .BuildServiceProvider();
        IPolymorphicSerializationMapper[] mappers = [.. provider.GetServices<IPolymorphicSerializationMapper>()];
        AssertDiscriminators(mappers.Select(mapper => mapper.JsonDerivedType));
        AssertFrozenDiscriminators(mappers.Select(mapper => mapper.JsonDerivedType));
        foreach (IPolymorphicSerializationMapper mapper in mappers)
        {
            Type contract = mapper.JsonDerivedType.DerivedType;
            mapper.Base.ShouldBe(typeof(Polymorphic), $"{contract.Name} must register on the durable payload base.");
            contract.IsDefined(typeof(PolymorphicSerializationAttribute), inherit: false)
                .ShouldBeTrue($"{contract.Name} must declare its polymorphic wire contract.");
        }

        JsonTypeInfo baseTypeInfo = new PolymorphicSerializationResolver()
            .GetTypeInfo(typeof(Polymorphic), new JsonSerializerOptions(JsonSerializerDefaults.Web));
        AssertDiscriminators(baseTypeInfo.PolymorphismOptions.ShouldNotBeNull().DerivedTypes
            .Where(entry => entry.DerivedType.Assembly == typeof(WorksContractsAssembly).Assembly));
    }

    /// <summary>Uses the real inventory to detect missing, duplicate, and orphaned sample evidence.</summary>
    [Fact]
    public void ReflectedContractsRejectMissingDuplicateAndOrphanedSamples()
    {
        IReadOnlyList<Polymorphic> complete = WorkItemV1Catalog.All;
        Type omitted = typeof(CreateWorkItem);
        _ = WorkItemDurableCatalog.IndexSamples(complete);
        Should.Throw<ShouldAssertException>(() =>
                WorkItemDurableCatalog.IndexSamples(complete.Where(sample => sample.GetType() != omitted)))
            .Message.ShouldContain($"Missing: {omitted.FullName}");
        Should.Throw<ShouldAssertException>(() => WorkItemDurableCatalog.IndexSamples([.. complete, complete.First()]))
            .Message.ShouldContain($"Duplicate: {complete.First().GetType().FullName}");
        Should.Throw<ShouldAssertException>(() => WorkItemDurableCatalog.IndexSamples([.. complete, new Polymorphic()]))
            .Message.ShouldContain($"Orphaned: {typeof(Polymorphic).FullName}");
    }

    /// <summary>Exposes a real new decoration to the same reflection and sample-coverage checks.</summary>
    [Fact]
    public void NewDecoratedCommandWithoutASampleFailsCompleteness()
    {
        Type newCommand = typeof(UncatalogedDurableCommand);
        var fixtureCommands = WorkItemDurableCatalog.DiscoverCommands(newCommand.Assembly);
        fixtureCommands.ShouldContain(newCommand);
        var expected = WorkItemDurableCatalog.All.Concat(fixtureCommands);

        Should.Throw<ShouldAssertException>(() => WorkItemDurableCatalog.AssertExactTypes(
                expected, WorkItemV1Catalog.All.Select(sample => sample.GetType()), "catalog samples"))
            .Message.ShouldContain($"Missing: {newCommand.FullName}");
    }

    [Fact]
    public void Every_registered_event_and_command_resolves_through_the_polymorphic_base()
    {
        IReadOnlyDictionary<Type, Polymorphic> samples = WorkItemDurableCatalog.IndexSamples(WorkItemV1Catalog.All);

        foreach (Type concreteType in WorkItemDurableCatalog.All)
        {
            Polymorphic payload = samples[concreteType];

            // Serialize THROUGH the base: this is the path that exercises PolymorphicSerializations'
            // resolver and emits the discriminator.
            string json = JsonSerializer.Serialize<Polymorphic>(payload, PolymorphicHelper.DefaultJsonSerializerOptions);

            using JsonDocument document = JsonDocument.Parse(json);
            document.RootElement.TryGetProperty(PolymorphicHelper.Discriminator, out JsonElement typeElement)
                .ShouldBeTrue($"{concreteType.Name} must serialize a \"{PolymorphicHelper.Discriminator}\" discriminator through the Polymorphic base.");

            // v1 discriminator == type name (NFR-12: no "Vn" suffix below version 2).
            typeElement.GetString().ShouldBe(concreteType.Name);
            document.RootElement.EnumerateObject().Any(property =>
                property.Name != PolymorphicHelper.Discriminator && property.Value.ValueKind != JsonValueKind.Null)
                .ShouldBeTrue($"{concreteType.Name} must exercise payload fields, not just its discriminator.");

            // Deserialize THROUGH the base resolves the discriminator back to the concrete type.
            Polymorphic roundTripped = JsonSerializer.Deserialize<Polymorphic>(json, PolymorphicHelper.DefaultJsonSerializerOptions)
                .ShouldNotBeNull();

            roundTripped.GetType().ShouldBe(concreteType);
            roundTripped.ShouldBe(payload); // record value-equality over every reported field.
        }
    }

    private static void AssertDiscriminators(IEnumerable<JsonDerivedType> registrations)
    {
        JsonDerivedType[] entries = [.. registrations];
        WorkItemDurableCatalog.AssertExactTypes(WorkItemDurableCatalog.All, entries.Select(entry => entry.DerivedType), "registrations");
        foreach (JsonDerivedType entry in entries)
        {
            entry.TypeDiscriminator.ShouldBe(entry.DerivedType.Name,
                $"{entry.DerivedType.FullName} must keep its v1 discriminator.");
        }

        string[] duplicates = [.. entries.GroupBy(entry => entry.TypeDiscriminator)
            .Where(group => group.Count() > 1).Select(group => $"{group.Key}")];
        duplicates.ShouldBeEmpty("Works durable discriminators must be unique.");
    }

    private static void AssertFrozenDiscriminators(IEnumerable<JsonDerivedType> registrations)
    {
        using Stream manifest = typeof(WorkItemSerializationRegistrationTests).Assembly
            .GetManifestResourceStream("WorksV1Discriminators").ShouldNotBeNull();
        using var reader = new StreamReader(manifest);
        string[] frozen = reader.ReadToEnd().Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        frozen.ShouldNotBeEmpty("The historical wire identity baseline must not be empty.");

        registrations.Select(entry => $"{entry.DerivedType.FullName}|{entry.TypeDiscriminator}").Order(StringComparer.Ordinal)
            .ShouldBe(frozen, ignoreOrder: false, customMessage: "Preserve frozen wire identities. Add a row only for a new durable type.");
    }

    /// <summary>Additive witnesses survive the actual polymorphic transport for all six changed durable records.</summary>
    [Fact]
    public void ExpiryFieldsRoundTripThroughPolymorphicDomainCatalog()
    {
        var tenant = new Hexalith.Works.Contracts.ValueObjects.TenantId("tenant-abi");
        var item = new Hexalith.Works.Contracts.ValueObjects.WorkItemId("item-abi");
        DateTimeOffset due = DateTimeOffset.UnixEpoch.AddDays(1);
        var witness = new Hexalith.Works.Contracts.ValueObjects.WorkItemExpirySchedule(due,
            Hexalith.EventStore.Contracts.Reminders.ReminderIdentityCodec.ComputeScheduleToken(tenant.Value, item.Value, due, 1), 1);
        var schedule = new Hexalith.Works.Contracts.ValueObjects.WorkItemSchedule();
        Polymorphic[] payloads = [
            new Hexalith.Works.Contracts.Commands.CreateWorkItem(tenant, item, "proof", Expiry: witness),
            new Hexalith.Works.Contracts.Commands.RescheduleWorkItem(tenant, item, schedule, Expiry: witness),
            new Hexalith.Works.Contracts.Commands.ExpireWorkItem(tenant, item, witness),
            new Hexalith.Works.Contracts.Events.WorkItemCreated(item.Value, 1, tenant, item, new("proof"), Expiry: witness),
            new Hexalith.Works.Contracts.Events.WorkItemRescheduled(item.Value, 2, tenant, item, schedule, Expiry: witness),
            new Hexalith.Works.Contracts.Events.WorkItemExpired(item.Value, 3, tenant, item, witness),
        ];
        foreach (Polymorphic payload in payloads)
        {
            string json = JsonSerializer.Serialize<Polymorphic>(payload, PolymorphicHelper.DefaultJsonSerializerOptions);
            json.ShouldContain(witness.ScheduleToken);
            JsonSerializer.Deserialize<Polymorphic>(json, PolymorphicHelper.DefaultJsonSerializerOptions).ShouldBe(payload);
        }
    }

}

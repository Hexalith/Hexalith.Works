using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

using Hexalith.PolymorphicSerializations;
using Hexalith.Works.Contracts;
using Hexalith.Works.Contracts.Commands;
using Hexalith.Works.Contracts.Extensions;
using Hexalith.Works.Testing;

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
            DurableContractDiscovery.HasWireAttribute(contract)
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

    /// <summary>Each new contract is classified once and rejected for missing evidence by name.</summary>
    [Theory]
    [InlineData(typeof(UncatalogedDurableCommand), "commands")]
    [InlineData(typeof(UncatalogedUndecoratedCommand), "commands")]
    [InlineData(typeof(UncatalogedDurableEvent), "success events")]
    [InlineData(typeof(UncatalogedPolymorphicEvent), "success events")]
    [InlineData(typeof(UncatalogedDurableRejection), "rejections")]
    [InlineData(typeof(UncatalogedPolymorphicRejection), "rejections")]
    public void NewContractWithoutASampleFailsCompleteness(Type newContract, string category)
    {
        ArgumentNullException.ThrowIfNull(newContract);
        var inventory = WorkItemDurableCatalog.Discover(newContract.Assembly);
        string[] categories = [.. new[]
        {
            (Name: "commands", Contracts: inventory.Commands),
            (Name: "success events", Contracts: inventory.SuccessEvents),
            (Name: "rejections", Contracts: inventory.Rejections),
        }.Where(entry => entry.Contracts.Contains(newContract)).Select(entry => entry.Name)];
        categories.ShouldBe([category]);

        Should.Throw<ShouldAssertException>(() => WorkItemDurableCatalog.IndexSamples(
                WorkItemV1Catalog.All, WorkItemDurableCatalog.All.Concat(inventory.All)))
            .Message.ShouldContain($"Missing: {newContract.FullName}");
    }

    /// <summary>Each discovery lane and the comparison independently reject vacuous inputs.</summary>
    [Fact]
    public void EmptyDiscoveryOrEvidenceFailsCompleteness()
    {
        Assembly empty = typeof(string).Assembly;
        Should.Throw<ShouldAssertException>(() => WorkItemDurableCatalog.DiscoverCommands(empty))
            .Message.ShouldContain("concrete commands");
        Should.Throw<ShouldAssertException>(() => WorkItemDurableCatalog.DiscoverSuccessEvents(empty))
            .Message.ShouldContain("concrete success events");
        Should.Throw<ShouldAssertException>(() => WorkItemDurableCatalog.DiscoverRejections(empty))
            .Message.ShouldContain("concrete rejections");
        Should.Throw<ShouldAssertException>(() => WorkItemDurableCatalog.AssertExactTypes([], [], "catalog samples"))
            .Message.ShouldContain("reflected inventory must not be empty");
        Should.Throw<ShouldAssertException>(() => WorkItemDurableCatalog.IndexSamples([]))
            .Message.ShouldContain($"Missing: {typeof(CreateWorkItem).FullName}");
    }

    /// <summary>Requires one mapper for every reflected type and refuses stale or extra registrations.</summary>
    [Fact]
    public void DiscriminatorCheckRejectsMissingDuplicateAndOrphanedRegistrations()
    {
        JsonDerivedType[] valid = ExampleRegistrations();
        JsonDerivedType first = valid[0];
        AssertDiscriminators(valid);

        Should.Throw<ShouldAssertException>(() => AssertDiscriminators(valid.Skip(1)))
            .Message.ShouldContain($"Missing: {first.DerivedType.FullName}");
        Should.Throw<ShouldAssertException>(() => AssertDiscriminators([.. valid, first]))
            .Message.ShouldContain($"Duplicate: {first.DerivedType.FullName}");
        Should.Throw<ShouldAssertException>(() => AssertDiscriminators([.. valid, new JsonDerivedType(typeof(UncatalogedDurableCommand), "Orphan")]))
            .Message.ShouldContain($"Orphaned: {typeof(UncatalogedDurableCommand).FullName}");
    }

    /// <summary>Distinct contracts cannot share a discriminator even with exact type membership.</summary>
    [Fact]
    public void DiscriminatorCheckRejectsReusedWireIdentity()
    {
        JsonDerivedType[] entries = ExampleRegistrations();
        entries[0] = new JsonDerivedType(entries[0].DerivedType, (string)entries[1].TypeDiscriminator!);

        Should.Throw<ShouldAssertException>(() => AssertDiscriminators(entries))
            .Message.ShouldContain("discriminators must be unique");
    }

    /// <summary>Missing, numeric, or renamed discriminators are incompatible with the v1 string identity.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData(7)]
    [InlineData("RenamedV2")]
    public void DiscriminatorCheckRejectsInvalidWireIdentity(object? discriminator)
    {
        JsonDerivedType[] entries = ExampleRegistrations();
        Type contract = entries[0].DerivedType;
        entries[0] = discriminator switch
        {
            string text => new JsonDerivedType(contract, text),
            int number => new JsonDerivedType(contract, number),
            _ => new JsonDerivedType(contract),
        };

        Should.Throw<ShouldAssertException>(() => AssertDiscriminators(entries))
            .Message.ShouldContain($"{contract.FullName} must keep its v1 discriminator");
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
        string[] duplicates = [.. entries.GroupBy(entry => entry.TypeDiscriminator)
            .Where(group => group.Count() > 1).Select(group => $"{group.Key}")];
        duplicates.ShouldBeEmpty("Works durable discriminators must be unique.");

        foreach (JsonDerivedType entry in entries)
        {
            entry.TypeDiscriminator.ShouldBe(entry.DerivedType.Name,
                $"{entry.DerivedType.FullName} must keep its v1 discriminator.");
        }
    }

    private static JsonDerivedType[] ExampleRegistrations()
        => [.. WorkItemDurableCatalog.All.Select(type => new JsonDerivedType(type, type.Name))];

    private static void AssertFrozenDiscriminators(IEnumerable<JsonDerivedType> registrations)
    {
        using Stream manifest = typeof(WorkItemSerializationRegistrationTests).Assembly
            .GetManifestResourceStream("WorksV1Discriminators").ShouldNotBeNull();
        using var reader = new StreamReader(manifest);
        string[] frozen = reader.ReadToEnd().Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        frozen.ShouldNotBeEmpty("The historical wire identity baseline must not be empty.");

        using Stream additions = typeof(WorkItemSerializationRegistrationTests).Assembly
            .GetManifestResourceStream("WorkTreeV1Discriminators").ShouldNotBeNull();
        using var additionsReader = new StreamReader(additions);
        string[] registry = additionsReader.ReadToEnd().Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        registry.ShouldNotBeEmpty();
        using Stream conflicts = typeof(WorkItemSerializationRegistrationTests).Assembly
            .GetManifestResourceStream("ChildConflictV1Discriminators").ShouldNotBeNull();
        using var conflictsReader = new StreamReader(conflicts);
        string[] conflict = conflictsReader.ReadToEnd().Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        conflict.Length.ShouldBe(2);
        registrations.Select(entry => $"{entry.DerivedType.FullName}|{entry.TypeDiscriminator}").Order(StringComparer.Ordinal)
            .ShouldBe(frozen.Concat(registry).Concat(conflict).Order(StringComparer.Ordinal).ToArray(), ignoreOrder: false, customMessage: "Preserve frozen wire identities. Add a row only for a new durable type.");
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

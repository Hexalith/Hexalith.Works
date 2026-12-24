using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;

using Hexalith.EventStore.Client.Discovery;
using Hexalith.EventStore.Client.Registration;
using Hexalith.EventStore.Contracts.Commands;
using Hexalith.EventStore.Contracts.Events;
using Hexalith.EventStore.Contracts.Routing;
using Hexalith.EventStore.Contracts.Serialization;
using Hexalith.EventStore.DomainService;
using Hexalith.EventStore.ServiceDefaults.Routing;
using Hexalith.PolymorphicSerializations;
using Hexalith.Works.Contracts.Commands;
using Hexalith.Works.Contracts.Events;
using Hexalith.Works.Contracts.Extensions;
using Hexalith.Works.Contracts.State;
using Hexalith.Works.IntegrationTests;
using Hexalith.Works.Recovery;
using Hexalith.Works.Routing;

using Microsoft.Extensions.DependencyInjection;

// No host entry point or transport. Exchange payloads and shared declarations only in scratch.
string mode = args[0], revision = args[1], corpus = args[2], exchange = args[3];
string[] shapes = ["CreateWorkItem", "SpawnChild", "WorkItemCreated", "ChildSpawned"];
string[] commands = ["AdmitChild", "RequestChild", "ReserveWorkTreeEdge", "AuthorizeChildCreation", "AttachWorkTreeEdge"];
string[] events = ["ChildAdmitted", "ChildRequested", "EdgeReserved", "ChildCreateAuthorized", "EdgeAttached", "EdgeRefused"];
#if SUCCESSOR
const string sdk = "7.5.1";
const bool next = true;
#else
const string sdk = "7.0.1";
const bool next = false;
#endif

Assembly host = typeof(WorksCatalogDeclarations).Assembly;
Assembly contracts = typeof(CreateWorkItem).Assembly;
var samples = WorkItemV1Catalog.All.ToDictionary(s => s.GetType().Name);
CheckAssembly(host, revision);
CheckAssembly(contracts, revision);
CheckAssembly(typeof(Hexalith.Works.Server.Aggregates.WorkItemAggregate).Assembly, revision);
CheckAssembly(typeof(EventStorePayloadSerialization).Assembly, sdk);
CheckAssembly(typeof(IdempotencyIntentCommand).Assembly, sdk);
CheckAssembly(typeof(CompiledRouteCatalogDeclarations).Assembly, sdk);
Console.WriteLine("catalog");
var source = host.GetCustomAttributes<RouteCatalogAdapterSourceAttribute>().Single().SourceType;
Require(source == typeof(WorksCatalogAdapters));
var adapters = (IReadOnlyList<IDeclaredIdempotencyIntentAdapter>)source
    .GetMethod("Create", BindingFlags.Public | BindingFlags.Static)!.Invoke(null, null)!;
CheckCatalog();
CheckCorpora();

foreach (string name in shapes)
{
    Console.WriteLine(name);
    Type type = samples[name].GetType();
    byte[] historical = Fixture(samples[name] is IEventPayload ? "EventPersisterGolden" : "CommandGolden", name);
    byte[] fenced = Fixture("WorkTreeGolden", name);
    string path = Path.Combine(exchange, name);
    if (mode == "write")
    {
        object value = next ? Decode(type, fenced) : samples[name];
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(value, type);
        Require(bytes.SequenceEqual(next ? fenced : historical));
        File.WriteAllBytes(path, bytes);
        continue;
    }

    byte[] input = File.ReadAllBytes(path);
    Require(input.SequenceEqual(next ? historical : fenced));
    object decoded = Decode(type, input);
    byte[] output = JsonSerializer.SerializeToUtf8Bytes(decoded, type);
#if SUCCESSOR
    Require(type.GetProperty("Authorization")!.GetValue(decoded) is null && output.SequenceEqual(historical));
    // Legacy child bookkeeping is a work-stream fact only. It cannot enter the Registry fold.
    if (decoded is IEventPayload fact)
        CheckLegacyFact(fact);
#else
    var prior = JsonNode.Parse(fenced)!.AsObject();
    Require(prior.Remove("Authorization") && type.GetProperty("Authorization") is null);
    Require(output.SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(prior)));
#endif
}
Console.WriteLine("complete");

#if SUCCESSOR
void CheckLegacyFact(IEventPayload fact)
{
    Require(fact is not IWorkTreeEvent);
    if (fact is WorkItemCreated created)
    {
        var state = new WorkItemState();
        state.Apply(created);
        Require(created.Authorization is null && state.Parent == created.Parent && state.CapturedUnit is null);
    }
    if (fact is ChildSpawned spawned)
    {
        var parent = new WorkItemState();
        parent.Apply((WorkItemCreated)Decode(typeof(WorkItemCreated), File.ReadAllBytes(Path.Combine(exchange, "WorkItemCreated"))));
        Require(parent.TenantId == spawned.TenantId && parent.WorkItemId == spawned.WorkItemId
            && spawned.AggregateId == parent.WorkItemId!.Value && spawned.Authorization is null);
        parent.Apply(spawned);
        Require(parent.SpawnedChildWorkItemIds.Single() == spawned.ChildWorkItemId && parent.Admissions.Count == 0
            && parent.Sequence == spawned.Sequence && parent.CapturedUnit is null);
    }
    try
    {
        Hexalith.Works.Server.Aggregates.RegistryEffectEvidence.Translate(fact, 1);
    }
    catch (InvalidOperationException)
    {
        return;
    }
    throw new InvalidDataException();
}
#endif

static JsonObject Normalize(RouteOperationContract operation)
{
    var node = JsonSerializer.SerializeToNode(operation)!.AsObject();
    if (operation.MessageType is "CreateWorkItem" or "SpawnChild")
    {
        // Only these two schemas add nullable authorization. Pin their entire successor digests
        // before stripping the addition and the independently checked SpawnChild ingress change.
#if SUCCESSOR
        Require(operation.Digest == (operation.MessageType == "CreateWorkItem"
            ? "d4e11f527e0db3f1fa9448aa4d9e0118224577f61e83a131b96565f579ce5f8b"
            : "5f4eb34b313c24a516a2999fc113c6871afe0d6db055cc03347f29bceeb982ef"));
        Require(node["RequestSchema"]!["properties"]!.AsObject().Remove("authorization"));
#endif
        node.Remove("Digest");
        node["Ingress"] = "public";
    }
    return node;
}

void CheckCatalog()
{
    var operations = CompiledRouteCatalogDeclarations.ReadOperations([host]);
    using var services = new ServiceCollection().AddEventStore(host).BuildServiceProvider();
    var aggregates = services.GetRequiredService<DiscoveryResult>().Aggregates;
    var routes = CompiledRouteCatalogDeclarations.Read([host]);
    var domains = routes.Where(r => r.Kind == "command").GroupBy(r => r.Domain).ToArray();
    Require(aggregates.Count == domains.Length);
    foreach (var domain in domains)
    {
        Type aggregate = aggregates.Single(a => a.DomainName == domain.Key).Type;
        var declared = domain.Select(r => r.Execution!.HandlerType).Order(StringComparer.Ordinal).ToArray();
        var handlers = aggregate.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance)
            .Where(m => m.Name == "Handle").Select(m => m.GetParameters()[0].ParameterType.FullName);
        Require(handlers.Order(StringComparer.Ordinal).SequenceEqual(declared));
        if (domain.Key == "work-tree")
        {
            var inventory = (IDomainCommandPayloadInventory)services.GetRequiredService(aggregate);
            Require(inventory.CommandPayloadTypes.Select(t => t.FullName).Order(StringComparer.Ordinal).SequenceEqual(declared));
        }
    }
    var types = WorksCatalogDeclarations.CommandTypes;
    Require(types.Count == (next ? 20 : 15) && types.Count == adapters.Count
        && types.Count == WorksCatalogDeclarations.Commands.Count
        && routes.Count == types.Count + 3 && routes.Count == operations.Count);
    Require(samples.Values.Where(x => x is not IEventPayload).Select(x => x.GetType()).ToHashSet().SetEquals(types));
    foreach (var route in routes)
    {
        RouteCatalogValidator.ValidateDeclaration(route);
        var operation = operations.Single(o => o.RouteId == route.RouteId);
        RouteCatalogValidator.ValidateOperationContract(operation);
        Require(operation.Digest == RouteCatalogCodec.ComputeOperationContractDigest(operation));
        bool restricted = route.Kind == "projection" || next && route.MessageType is
            "AdmitChild" or "ReserveWorkTreeEdge" or "AuthorizeChildCreation" or "AttachWorkTreeEdge" or "SpawnChild";
        Require(operation.Ingress == (restricted ? "internal" : "public") && operation.Eligibility == "UI-only");
        if (route.Kind != "command")
            continue;

        var adapter = adapters.Single(a => a.CommandType == route.MessageType);
        RouteCatalogValidator.ValidateDescriptor(adapter.Declaration.DescriptorSchema);
        var type = types.Single(t => t.FullName == route.Execution!.HandlerType);
        Require(type.Name == route.MessageType && adapter.Declaration.Route.RouteId == route.RouteId);
        Require(JsonSerializer.Serialize(adapter.Declaration) == JsonSerializer.Serialize(
            WorksCatalogDeclarations.Commands.Single(c => c.Route.RouteId == route.RouteId)));
        Require(route.Domain == (type.Name is "RequestChild" or "ReserveWorkTreeEdge" or "AuthorizeChildCreation"
            or "AttachWorkTreeEdge" ? "work-tree" : "work"));
        Decode(type, JsonSerializer.SerializeToUtf8Bytes(samples[type.Name], type));
    }
    // Schema and ingress change for fenced operations, but the existing intent bindings must survive.
    var shared = adapters.Where(a => !commands.Contains(a.CommandType)).OrderBy(a => a.CommandType, StringComparer.Ordinal)
        .Select(a => a.Declaration).ToArray();
    Require(shared.Length == 15);
    string catalog = Path.Combine(exchange, "shared.json");
    var stable = operations.Where(o => !commands.Contains(o.MessageType!)).OrderBy(o => o.RouteId, StringComparer.Ordinal)
        .Select(Normalize).ToArray();
    Require(stable.Length == 18);
    var intents = shared.Select(c =>
    {
        var sample = samples[c.Route.MessageType!];
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(sample, sample.GetType());
        return Intent(sample.GetType(), bytes);
    });
    byte[] declarations = JsonSerializer.SerializeToUtf8Bytes(new { shared, stable, intents });
    if (mode == "write")
    {
        File.WriteAllBytes(catalog, declarations);
    }
    else
    {
        byte[] peer = File.ReadAllBytes(catalog);
        Require(peer.SequenceEqual(declarations));
        using var document = JsonDocument.Parse(peer);
        var received = document.RootElement.GetProperty("shared").Deserialize<CommandIntentDeclaration[]>()!;
        foreach (var declaration in received)
        {
            RouteCatalogValidator.ValidateDeclaration(declaration.Route);
            RouteCatalogValidator.ValidateDescriptor(declaration.DescriptorSchema);
        }
        Require(JsonSerializer.Serialize(received) == JsonSerializer.Serialize(shared));
    }
    foreach (string name in commands.Concat(events))
    {
        string category = commands.Contains(name) ? "Commands" : "Events";
        Require((contracts.GetType($"Hexalith.Works.Contracts.{category}.{name}") != null) == next);
        Require(samples.ContainsKey(name) == next);
        if (!next && events.Contains(name))
        {
            try { WorksRecoveryEventDecoder.Decode(name, Fixture("EventPersisterGolden", name)); }
            catch (InvalidOperationException) { continue; }
            throw new InvalidOperationException();
        }
    }
}

void CheckCorpora()
{
    Console.WriteLine("discriminator");
    using var services = new ServiceCollection().AddHexalithWorksContractsPolymorphicMappers().BuildServiceProvider();
    var actual = services.GetServices<IPolymorphicSerializationMapper>().Select(m => m.JsonDerivedType)
        .Select(d => $"{d.DerivedType.FullName}|{d.TypeDiscriminator}").Order(StringComparer.Ordinal);
    string[] manifests = next ? ["Works", "WorkTree"] : ["Works"];
    var frozen = manifests.SelectMany(m => File.ReadAllLines(Path.Combine(corpus, "DiscriminatorGolden", m + ".v1.txt")))
        .Order(StringComparer.Ordinal).ToArray();
    Require(actual.SequenceEqual(frozen) && samples.Values.Select(s => $"{s.GetType().FullName}|{s.GetType().Name}")
        .Order(StringComparer.Ordinal).SequenceEqual(frozen));

    Console.WriteLine("events");
    foreach (var fact in samples.Values.OfType<IEventPayload>())
    {
        Type type = fact.GetType();
        byte[] bytes = Fixture("EventPersisterGolden", type.Name);
        Require(bytes.SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(fact, type)));
        Decode(type, bytes);
        object web = Decode(type, Fixture("Golden", type.Name));
        byte[] roundTrip = JsonSerializer.SerializeToUtf8Bytes(web, type, JsonSerializerOptions.Web);
        Require(web.Equals(Decode(type, roundTrip)));
#if SUCCESSOR
        if (web is WorkItemCreated legacy)
        {
            Require(legacy.Parent is not null);
            CheckLegacyFact(legacy);
        }
#endif
    }
    Console.WriteLine("commands");
    foreach (string file in Directory.GetFiles(Path.Combine(corpus, "CommandGolden"), "*.json"))
    {
        string name = Path.GetFileName(file).Split('.')[0];
        if (!next && commands.Contains(name))
            continue;
        var sample = samples[name];
        Require(File.ReadAllBytes(file).SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(sample, sample.GetType())));
    }
}

object Decode(Type type, byte[] bytes)
{
    object payload = JsonSerializer.Deserialize(bytes, type, EventStorePayloadSerialization.Options)!;
    Require(payload != null);
    if (payload is IEventPayload)
    {
        var validated = WorksRecoveryEventDecoder.Decode(type.Name, bytes);
        Require(JsonSerializer.SerializeToUtf8Bytes(payload, type).SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(validated, type)));
    }
    else
    {
        _ = Intent(type, bytes);
    }
    return payload!;
}

IdempotencyCanonicalIntent Intent(Type type, byte[] bytes)
{
    var adapter = adapters.Single(a => a.CommandType == type.Name);
    var target = adapter.Declaration.Route.Domain == "work-tree" ? "registry" :
        type.Name == "AdmitChild" ? JsonNode.Parse(bytes)!["Request"]!["Parent"]!["Value"]!.GetValue<string>() :
        JsonNode.Parse(bytes)!["WorkItemId"]!["Value"]!.GetValue<string>();
    var command = new IdempotencyIntentCommand(type.Name, "tenant-alpha", adapter.Declaration.Route.Domain, target, bytes, null);
    var intent = adapter.CreateIntent(command);
    var fields = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(bytes)!.Reverse().ToDictionary();
    var reordered = command with { Payload = JsonSerializer.SerializeToUtf8Bytes(fields) };
    Require(adapter.CreateIntent(reordered).SemanticPayload.SequenceEqual(intent.SemanticPayload));
    fields.Add("futureSemanticMember", JsonSerializer.SerializeToElement(true));
    var extended = command with { Payload = JsonSerializer.SerializeToUtf8Bytes(fields) };
    Require(!adapter.CreateIntent(extended).SemanticPayload.SequenceEqual(intent.SemanticPayload));
    Require(adapter.CreateIntent(command with { AggregateId = "other-work-item" }).CanonicalTarget != intent.CanonicalTarget);
    Require(adapter.RetentionTier == IdempotencyReplayRetentionTier.Mutation);
    return intent;
}

byte[] Fixture(string directory, string name) => File.ReadAllBytes(Path.Combine(corpus, directory, name + ".v1.json"));

static void CheckAssembly(Assembly assembly, string identity)
{
    Console.WriteLine("assembly");
    Require(Path.GetDirectoryName(assembly.Location) == Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory));
    string version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;
    Require(identity.Length == 40 ? version.EndsWith("+" + identity, StringComparison.Ordinal) : version.Split('+')[0] == identity);
}

static void Require(bool ok)
{
    if (!ok)
        throw new InvalidOperationException();
}

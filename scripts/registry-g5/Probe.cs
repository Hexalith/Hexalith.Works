using System.Reflection;
using System.Security.Cryptography;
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

// No host entry point or transport. Payloads, canonical intents and catalog metadata stay in scratch.
string mode = args[0], revision = args[1], corpus = args[2], exchange = args[3];
string[] shapes = ["CreateWorkItem", "SpawnChild", "WorkItemCreated", "ChildSpawned"];
string[] commands = ["AdmitChild", "RequestChild", "ReserveWorkTreeEdge", "AuthorizeChildCreation", "AttachWorkTreeEdge", "RecordChildConflict"];
string[] events = ["ChildAdmitted", "ChildRequested", "EdgeReserved", "ChildCreateAuthorized", "EdgeAttached", "EdgeRefused", "ChildRequestConflicted"];
#if SUCCESSOR
const string sdk = "8.0.0+2ecaf16cdea445be8310d0a1666528f8ddfd50a5";
const bool next = true;
#else
const string sdk = "7.0.1+d05f325e690e2a597da658d3c2d6955ee2e1b131";
const bool next = false;
#endif

Assembly host = typeof(WorksCatalogDeclarations).Assembly;
Assembly contracts = typeof(CreateWorkItem).Assembly;
var samples = WorkItemV1Catalog.All.ToDictionary(s => s.GetType().Name);
string? check = null;
var measured = new Dictionary<string, string>();
var expectedSdk = JsonSerializer.Deserialize<Dictionary<string, string>>(args[4])!;
IDeclaredIdempotencyIntentAdapter[] adapters;
IReadOnlyList<RouteOperationContract> operations;
try
{
    CheckAssembly(host, "Hexalith.Works");
    CheckAssembly(contracts, "Hexalith.Works.Contracts");
    CheckAssembly(typeof(Hexalith.Works.Server.Aggregates.WorkItemAggregate).Assembly, "Hexalith.Works.Server");
    CheckAssembly(typeof(EventStorePayloadSerialization).Assembly, "Hexalith.EventStore.Contracts");
    CheckAssembly(typeof(IdempotencyIntentCommand).Assembly, "Hexalith.EventStore.DomainService");
    CheckAssembly(typeof(CompiledRouteCatalogDeclarations).Assembly, "Hexalith.EventStore.ServiceDefaults");
    CheckAssembly(typeof(IPolymorphicSerializationMapper).Assembly, "Hexalith.PolymorphicSerializations");
    Console.WriteLine("client");
    CheckClient();

    Console.WriteLine("catalog");
    var source = host.GetCustomAttributes<RouteCatalogAdapterSourceAttribute>().Single();
    Require(source.SourceType == typeof(WorksCatalogAdapters));
    var factory = source.SourceType.GetMethod("Create", BindingFlags.Public | BindingFlags.Static)!;
    adapters = ((IEnumerable<IDeclaredIdempotencyIntentAdapter>)factory.Invoke(null, null)!).ToArray();
    operations = CompiledRouteCatalogDeclarations.ReadOperations([host]);
    CheckCatalog();
    CheckCorpora();
    CheckExchange();
    foreach (string name in shapes)
    {
        Console.WriteLine(name);
        CheckShape(name);
    }
    File.WriteAllText(args[5], JsonSerializer.Serialize(measured));
    Console.WriteLine("complete");
    return 0;
}
catch (Exception)
{
    // Do not export exception text, paths or values from a peer. The driver also restricts IDs.
    if (check != null)
        Console.WriteLine(check);
    return 1;
}

void SelectCheck(string phase, string? name)
{
    check = name is "get-work-item" or "whats-next" or "works-runtime-v3"
        || name != null && (samples.ContainsKey(name) || commands.Contains(name) || events.Contains(name))
        ? phase + "." + name : null;
}

void CheckExchange()
{
    Console.WriteLine("exchange");
    var shared = WorksCatalogDeclarations.Commands.Where(c => !commands.Contains(c.Route.MessageType!))
        .OrderBy(c => c.Route.RouteId, StringComparer.Ordinal).ToArray();
    Require(shared.Length == 15);
    var intents = shared.Select(c =>
    {
        SelectCheck("exchange", c.Route.MessageType);
        var sample = samples[c.Route.MessageType!];
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(sample, sample.GetType());
        return new { Bytes = bytes, Intent = Intent(sample.GetType(), bytes) };
    }).ToArray();
    var stable = operations.Where(o => !commands.Contains(o.MessageType!)).OrderBy(o => o.RouteId, StringComparer.Ordinal)
        .Select(operation =>
        {
            SelectCheck("exchange", operation.MessageType);
            return Normalize(operation);
        }).ToArray();
    check = null;
    Require(stable.Length == 18);

    // Both adapters must account for the full input, even when the old CLR reader drops the fence.
    var fenced = new[] { "CreateWorkItem", "SpawnChild" }.Select(name =>
    {
        SelectCheck("exchange", name);
        Type type = samples[name].GetType();
        byte[] bytes = Fixture("WorkTreeGolden", name);
        var intent = Intent(type, bytes);
        var changed = JsonNode.Parse(bytes)!;
        Require(changed["Authorization"]!["FencingToken"]!.GetValue<int>() == 1);
        changed["Authorization"]!["FencingToken"] = 2;
        var rotated = Intent(type, JsonSerializer.SerializeToUtf8Bytes(changed));
        Require(rotated.CanonicalTarget == intent.CanonicalTarget && !rotated.SemanticPayload.SequenceEqual(intent.SemanticPayload));
        return new { Bytes = bytes, Intent = intent, Rotated = rotated };
    }).ToArray();
    check = null;
    byte[] summary = JsonSerializer.SerializeToUtf8Bytes(new { shared, stable, intents, fenced });
    string catalog = Path.Combine(exchange, "catalog");
    if (mode == "write")
    {
        File.WriteAllBytes(catalog, summary);
        return;
    }
    Require(mode == "read");
    byte[] received = File.ReadAllBytes(catalog);
    var peer = JsonNode.Parse(received)!;
    var declarations = peer["shared"]!.Deserialize<CommandIntentDeclaration[]>()!;
    Require(declarations.Length == shared.Length);
    for (int i = 0; i < shared.Length; i++)
    {
        SelectCheck("exchange", shared[i].Route.MessageType);
        RouteCatalogValidator.ValidateDeclaration(declarations[i].Route);
        RouteCatalogValidator.ValidateDescriptor(declarations[i].DescriptorSchema);
        Require(JsonNode.DeepEquals(peer["shared"]![i], JsonSerializer.SerializeToNode(shared[i])));
        Require(JsonNode.DeepEquals(peer["intents"]![i], JsonSerializer.SerializeToNode(intents[i])));
    }
    for (int i = 0; i < stable.Length; i++)
    {
        SelectCheck("exchange", stable[i]["MessageType"]!.GetValue<string>());
        Require(JsonNode.DeepEquals(peer["stable"]![i], stable[i]));
    }
    for (int i = 0; i < fenced.Length; i++)
    {
        SelectCheck("exchange", shapes[i]);
        Require(JsonNode.DeepEquals(peer["fenced"]![i], JsonSerializer.SerializeToNode(fenced[i])));
    }
    check = null;
    Require(received.SequenceEqual(summary));
}

void CheckShape(string name)
{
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
        return;
    }

    byte[] input = File.ReadAllBytes(path);
    Require(input.SequenceEqual(next ? historical : fenced));
    object decoded = Decode(type, input);
    byte[] output = JsonSerializer.SerializeToUtf8Bytes(decoded, type);
#if SUCCESSOR
    Require(type.GetProperty("Authorization")!.GetValue(decoded) is null && output.SequenceEqual(historical));
    if (decoded is IEventPayload fact)
        NoRegistryEffect(fact);
    if (decoded is WorkItemCreated created)
    {
        var state = new WorkItemState();
        state.Apply(created);
        Require(state.Parent is null && state.CapturedUnit is null);
    }
    if (decoded is ChildSpawned spawned)
    {
        var parent = (WorkItemCreated)Decode(typeof(WorkItemCreated), File.ReadAllBytes(Path.Combine(exchange, "WorkItemCreated")));
        CheckBookkeeping(parent, spawned);
    }
#else
    var prior = JsonNode.Parse(fenced)!.AsObject();
    Require(prior.Remove("Authorization") && type.GetProperty("Authorization") is null);
    Require(output.SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(prior)));
#endif
}

#if SUCCESSOR
static void CheckBookkeeping(WorkItemCreated created, ChildSpawned spawned)
{
    var parent = new WorkItemState();
    parent.Apply(created);
    Require(parent.TenantId == spawned.TenantId && parent.WorkItemId == spawned.WorkItemId
        && spawned.AggregateId == parent.WorkItemId!.Value && created.Authorization is null && spawned.Authorization is null);
    parent.Apply(spawned);
    Require(parent.Parent == created.Parent && parent.SpawnedChildWorkItemIds.Single() == WorkItemV1Catalog.Child
        && parent.Admissions.Count == 0 && parent.Sequence == spawned.Sequence && parent.CapturedUnit is null);
}

static void NoRegistryEffect(IEventPayload fact)
{
    Require(fact is not IWorkTreeEvent);
    try
    {
        Hexalith.Works.Server.Aggregates.RegistryEffectEvidence.Translate(fact, 1);
        throw new InvalidDataException();
    }
    catch (InvalidOperationException) { }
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

// The SDK's single-operation validator checks syntax. The schema-three envelope also joins identity.
static bool Joined(RouteContractDeclaration route, RouteOperationContract operation) =>
    route.RouteId == operation.RouteId && route.ContractVersion == operation.ContractVersion
    && route.Kind == operation.Kind && route.Domain == operation.Domain
    && (route.MessageType ?? route.ProjectionType) == operation.MessageType
    && (operation.Ingress != "public" || route.Kind is "command" or "query" && route.Execution?.RequiresDelegatedContext != true);

#if SUCCESSOR
static bool Reviewed(CommandIntentDeclaration declaration, RouteOperationContract operation)
{
    // Reviewed Works f52027da10aa4ae0c4f3f605bd77339b50854c4d (unchanged route/contract declarations).
    // SHA-256 of the entire serialized declaration (including policy and descriptor), then SDK operation digest.
    var expected = declaration.Route.MessageType switch
    {
        "RecordChildConflict" => ("89923a5587b5199eea3f3db488e91232812a3f5eae62392058e2e8b0592bf064",
            "4ef9cfb24e02c4720b77339b12c3dc034bf672929af6eb9ac423c1479b7d865c"),
        "AdmitChild" => ("34e605a98cc92fe34f96fd186d30fe026478ed4fc57f728165328124713e6083",
            "16551bdc1d5dac058820d8372e0207a9dcd924b6c526dd276e718f6acc0af588"),
        "RequestChild" => ("9645d95a8f2bd8fa4d2be917a892dd62b6907dec9e06efcaed4ba599a67f23e1",
            "71b539a71738ce0a7dfb3ae744cfd8142b48dddad5f31ff1c53ba7ce70e74709"),
        "ReserveWorkTreeEdge" => ("3f956c97444a2babba216459d7216e42813585e5104ec58f04c100529a3c8b5e",
            "733308db9966e54e5b9858dfa4240867af7f0b3ce2aae840986153d024f54134"),
        "AuthorizeChildCreation" => ("e1bc214fa2f5730833b744c89d78d2d745201dcecf0506d4930a5cd2ba592a96",
            "9bec586ad705f52d3bdc204c14559dbf39c36db4dea5dc883f86f648dc510014"),
        "AttachWorkTreeEdge" => ("1897804362eca1676bbe8fd14be6295a62079f581fd58ceb2c867068918f8551",
            "747594b2bd389ccd79b921b280363e2f80f314682694784d24713e5255f7c38b"),
        _ => throw new InvalidDataException(),
    };
    return expected == (Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(declaration))), operation.Digest);
}
#endif

void CheckCatalog()
{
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
    Require(types.Count == (next ? 21 : 15) && types.Count == adapters.Length
        && types.Count == WorksCatalogDeclarations.Commands.Count
        && routes.Count == types.Count + 3 && routes.Count == operations.Count);
    Require(samples.Values.Where(x => x is not IEventPayload).Select(x => x.GetType()).ToHashSet().SetEquals(types));
    foreach (var route in routes)
    {
        SelectCheck("catalog", route.MessageType ?? route.ProjectionType);
        RouteCatalogValidator.ValidateDeclaration(route);
        var operation = operations.Single(o => o.RouteId == route.RouteId);
        RouteCatalogValidator.ValidateOperationContract(operation);
        Require(Joined(route, operation) && operation.Digest == RouteCatalogCodec.ComputeOperationContractDigest(operation));
        bool restricted = route.Kind == "projection" || next && route.MessageType is
            "AdmitChild" or "RecordChildConflict" or "ReserveWorkTreeEdge" or "AuthorizeChildCreation" or "AttachWorkTreeEdge" or "SpawnChild";
        Require(operation.Ingress == (restricted ? "internal" : "public") && operation.Eligibility == "UI-only");
        if (route.Kind != "command")
            continue;

        var adapter = adapters.Single(a => a.CommandType == route.MessageType);
        RouteCatalogValidator.ValidateDescriptor(adapter.Declaration.DescriptorSchema);
        var type = types.Single(t => t.FullName == route.Execution!.HandlerType);
        Require(type.Name == route.MessageType && adapter.Declaration.Route.RouteId == route.RouteId);
        Require(adapter.AdapterId == adapter.Declaration.AdapterId && adapter.OperationId == adapter.Declaration.OperationId
            && adapter.DescriptorVersion == adapter.Declaration.DescriptorSchema.Version);
#if SUCCESSOR
        if (commands.Contains(type.Name))
            Require(Reviewed(adapter.Declaration, operation));
        if (type.Name == "RequestChild")
        {
            var changed = operation with { Domain = "work" };
            changed = changed with { Digest = RouteCatalogCodec.ComputeOperationContractDigest(changed) };
            RouteCatalogValidator.ValidateOperationContract(changed);
            Require(!Joined(route, changed));
            Require(!Reviewed(adapter.Declaration with { PolicyVersion = "work-tree:request-child:local-policy-v2" }, operation));
        }
#endif
        Require(JsonSerializer.Serialize(adapter.Declaration) == JsonSerializer.Serialize(
            WorksCatalogDeclarations.Commands.Single(c => c.Route.RouteId == route.RouteId)));
        Require(route.Domain == (type.Name is "RequestChild" or "ReserveWorkTreeEdge" or "AuthorizeChildCreation"
            or "AttachWorkTreeEdge" ? "work-tree" : "work"));
        Decode(type, JsonSerializer.SerializeToUtf8Bytes(samples[type.Name], type));
    }
    foreach (string name in commands.Concat(events))
    {
        SelectCheck("catalog", name);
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
    check = null;
}

void CheckCorpora()
{
    Console.WriteLine("discriminator");
    using var services = new ServiceCollection().AddHexalithWorksContractsPolymorphicMappers().BuildServiceProvider();
    var actual = services.GetServices<IPolymorphicSerializationMapper>().Select(m => m.JsonDerivedType)
        .Select(d => $"{d.DerivedType.FullName}|{d.TypeDiscriminator}").Order(StringComparer.Ordinal);
    string[] manifests = next ? ["Works", "WorkTree", "ChildConflict"] : ["Works"];
    var frozen = manifests.SelectMany(m => File.ReadAllLines(Path.Combine(corpus, "DiscriminatorGolden", m + ".v1.txt")))
        .Order(StringComparer.Ordinal).ToArray();
    var mapped = actual.ToArray();
    var expected = samples.Values.Select(s => $"{s.GetType().FullName}|{s.GetType().Name}").Order(StringComparer.Ordinal).ToArray();
    foreach (string entry in expected)
    {
        SelectCheck("discriminator", entry.Split('|')[1]);
        Require(mapped.Contains(entry) && frozen.Contains(entry));
    }
    check = null;
    Require(mapped.SequenceEqual(frozen) && expected.SequenceEqual(frozen));

    Console.WriteLine("events");
    foreach (var fact in samples.Values.OfType<IEventPayload>())
    {
        Type type = fact.GetType();
        SelectCheck("events", type.Name);
        byte[] bytes = Fixture("EventPersisterGolden", type.Name);
        Require(bytes.SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(fact, type)));
        Decode(type, bytes);
        object web = Decode(type, Fixture("Golden", type.Name));
        Require(web.Equals(Decode(type, JsonSerializer.SerializeToUtf8Bytes(web, type, JsonSerializerOptions.Web))));
    }
#if SUCCESSOR
    SelectCheck("events", "WorkItemCreated");
    var created = (WorkItemCreated)Decode(typeof(WorkItemCreated), Fixture("Golden", "WorkItemCreated"));
    Require(created.Parent == WorkItemV1Catalog.Parent && created.Authorization is null);
    NoRegistryEffect(created);
    SelectCheck("events", "ChildSpawned");
    var spawned = (ChildSpawned)Decode(typeof(ChildSpawned), Fixture("Golden", "ChildSpawned"));
    Require(spawned.ChildWorkItemId == WorkItemV1Catalog.Child && spawned.Authorization is null);
    NoRegistryEffect(spawned);
    CheckBookkeeping(created, spawned);
#endif
    check = null;
    Console.WriteLine("commands");
    foreach (string file in Directory.GetFiles(Path.Combine(corpus, "CommandGolden"), "*.json"))
    {
        string name = Path.GetFileName(file).Split('.')[0];
        if (!next && commands.Contains(name))
            continue;
        SelectCheck("commands", name);
        var sample = samples[name];
        Require(File.ReadAllBytes(file).SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(sample, sample.GetType())));
    }
    check = null;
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
        Require(Intent(type, bytes) != null);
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
    Require(adapter.RetentionTier == IdempotencyReplayRetentionTier.Mutation && intent.PolicyVersion == adapter.Declaration.PolicyVersion);
    return intent;
}

byte[] Fixture(string directory, string name) => File.ReadAllBytes(Path.Combine(corpus, directory, name + ".v1.json"));

// Defer loading the discovery client until the diagnostic marker and exception boundary are active.
[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
void CheckClient()
{
    CheckAssembly(typeof(DiscoveryResult).Assembly, "Hexalith.EventStore.Client", client: true);
}

void CheckAssembly(Assembly assembly, string name, bool client = false)
{
    if (!client)
        Console.WriteLine("assembly");
    Require(assembly.GetName().Name == name && assembly.Location == Path.Combine(AppContext.BaseDirectory, name + ".dll"));
    string version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;
    using var file = File.OpenRead(assembly.Location);
    string digest = Convert.ToHexStringLower(SHA256.HashData(file));
    if (name.StartsWith("Hexalith.EventStore.", StringComparison.Ordinal) || name == "Hexalith.PolymorphicSerializations")
    {
        Require(version == (name == "Hexalith.PolymorphicSerializations"
            ? "2.0.7+1aec95842214d0e165ae403033305478de10c336"
            : sdk));
        string expected = expectedSdk[name];
        // A digest refusal here proves that the loader accepted the same release label and location.
        check = client ? "client.digest" : "assembly.digest";
        Require(digest == expected);
        check = null;
    }
    else
    {
        Require(version.EndsWith("+" + revision, StringComparison.Ordinal));
    }
    measured.Add(name, digest);
}

static void Require(bool ok)
{
    if (!ok)
        throw new InvalidOperationException();
}

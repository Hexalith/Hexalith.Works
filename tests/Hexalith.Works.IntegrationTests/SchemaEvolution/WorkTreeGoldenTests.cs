using System.Text.Json;
using System.Text.Json.Nodes;

using Hexalith.EventStore.Client.Gateway;
using Hexalith.EventStore.Client.Processes;
using Hexalith.EventStore.Contracts.Commands;
using Hexalith.EventStore.Contracts.Events;
using Hexalith.EventStore.Contracts.Results;
using Hexalith.EventStore.DomainService;
using Hexalith.Works.Routing;
using Hexalith.EventStore.Contracts.Processes;
using Hexalith.EventStore.Contracts.Streams;
using Hexalith.EventStore.Contracts.Effects;
using Hexalith.EventStore.Contracts.Projections;
using Hexalith.EventStore.Contracts.Serialization;
using Hexalith.Works.Contracts.Commands;
using Hexalith.Works.Contracts.Events;
using Hexalith.Works.Contracts.State;
using Hexalith.Works.Contracts.ValueObjects;
using Hexalith.Works.Recovery;
using Hexalith.Works.Runtime;
using Hexalith.Works.Server.Aggregates;

using Microsoft.Extensions.Options;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Hexalith.EventStore.Client.Reminders;

using NSubstitute;
using Shouldly;

namespace Hexalith.Works.IntegrationTests.SchemaEvolution;

/// <summary>Exact child-creation evidence and current-state adapter qualification.</summary>
public sealed class WorkTreeGoldenTests
{
    private static readonly RegistryChildCreationEvidenceAdapter _adapter = new();

    [Fact]
    public void RegistryReaderAcceptsAdditiveMetadataButRejectsUnknownState()
    {
        ProjectionEventDto dto = History()[0];
        var root = JsonNode.Parse(dto.Payload)!.AsObject();
        root["FutureMetadata"] = 42;
        var original = WorksRecoveryEventDecoder.Decode(dto.EventTypeName, dto.Payload);
        WorksRecoveryEventDecoder.Decode(dto.EventTypeName, JsonSerializer.SerializeToUtf8Bytes(root)).ShouldBe(original);
        Should.Throw<InvalidOperationException>(() => WorksRecoveryEventDecoder.Decode("FutureRegistryTransition", dto.Payload));

        foreach (int priority in new[] { 0, 999 })
        {
            root["Request"]!["Schedule"]!["Priority"] = priority;
            byte[] altered = JsonSerializer.SerializeToUtf8Bytes(root);
            Should.Throw<InvalidOperationException>(() => WorksRecoveryEventDecoder.Decode(dto.EventTypeName, altered));
            Should.Throw<InvalidOperationException>(() => _adapter.FoldCreating([dto with { Payload = altered }], "child-001"));
        }
    }

    [Fact]
    public void OrdinaryDispatchCannotAcceptAnEmbeddedProofAndPrivilegedDispatchRequiresOne()
    {
        var create = Read<CreateWorkItem>();
        var spawn = Read<SpawnChild>();
        var parent = new WorkItemState();
        Should.Throw<UnauthorizedAccessException>(() => WorkItemAggregate.Handle(create, null));
        Should.Throw<UnauthorizedAccessException>(() => WorkItemAggregate.Handle(spawn, parent));
        Should.Throw<InvalidOperationException>(() => WorkItemAggregate.CreateAuthorized(create with { Authorization = null }, null));
        Should.Throw<InvalidOperationException>(() => WorkItemAggregate.Bookkeep(spawn with { Authorization = null }, parent));
        parent.Sequence.ShouldBe(0);
    }

    [Fact]
    public void FencedBytesRoundTripAndMatchTheOriginalRequest()
    {
        ChildAuthorization proof = WorkItemV1Catalog.Authorization;
        proof.Admission.Digest.ShouldBe("WK9KXJVVV3YRJ2KTX9N73QGYNQG3QDPPZ3FNE6BHD9VKRDD31YTG");
        proof.Matches(Read<CreateWorkItem>()).ShouldBeTrue();
        proof.Matches(Read<WorkItemCreated>()).ShouldBeTrue();
        proof.Matches(Read<ChildSpawned>()).ShouldBeTrue();
        Read<SpawnChild>().Authorization.ShouldBe(proof);

        var child = new WorkItemState();
        child.Apply(Read<WorkItemCreated>());
        child.InitialEffort.ShouldBeNull();
        child.CapturedUnit.ShouldBe(new Unit("point"));
        WorkItemAggregate.Handle(new ReEstimate(child.TenantId!, child.WorkItemId!, 5, new Unit("hour")), child)
            .IsRejection.ShouldBeTrue();
        WorkItemAggregate.Handle(new ReEstimate(child.TenantId!, child.WorkItemId!, 5, new Unit("point")), child)
            .IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public void OnlyCurrentCreatingEvidenceMatchesTheSixFieldCommand()
    {
        ProjectionEventDto[] facts = History();
        RegistryChildCreation expected = new("tenant-alpha", "work-001", "child-001", "reservation-1", 1,
            WorkItemV1Catalog.Admission.Digest);
        _adapter.ReadCommand(Bytes<CreateWorkItem>()).ShouldBe(expected);
        _adapter.ReadAuthorization(facts[2]).ShouldBe(expected);
        _adapter.FoldCreating(facts[..2], expected.Child).ShouldBeNull();
        _adapter.FoldCreating(facts[..3], expected.Child).ShouldBe((expected, 3L));
        _adapter.FoldCreating(facts, expected.Child).ShouldBeNull();
        _adapter.FoldCreating(facts, "different-child").ShouldBeNull();
        Should.Throw<InvalidOperationException>(() => _adapter.FoldCreating([facts[0], facts[2]], expected.Child));
        Should.Throw<InvalidOperationException>(() => _adapter.FoldCreating(
            [.. facts[..3], facts[3] with { EventTypeName = "EdgeReleased" }], expected.Child));
        Should.Throw<InvalidOperationException>(() => _adapter.FoldCreating(
            [.. facts[..3], facts[3] with { EventTypeName = "foreign.EdgeAttached" }], expected.Child));
    }

    [Theory]
    [InlineData("ReservationId")]
    [InlineData("FencingToken")]
    [InlineData("Admission")]
    [InlineData("Digest")]
    [InlineData("ResolvedUnit")]
    [InlineData("SuspendParentUntilChildCompletes")]
    public void MissingEvidenceIsNeverAuthorization(string field)
    {
        ProjectionEventDto dto = History()[2];
        byte[] Remove(byte[] payload)
        {
            JsonNode root = JsonNode.Parse(payload)!;
            JsonNode proof = root["Authorization"]!;
            JsonNode container = field switch
            {
                "Digest" or "ResolvedUnit" => proof["Admission"]!,
                "SuspendParentUntilChildCompletes" => proof["Admission"]!["Request"]!,
                _ => proof,
            };
            container.AsObject().Remove(field).ShouldBeTrue();
            return JsonSerializer.SerializeToUtf8Bytes(root);
        }
        _adapter.ReadCommand(Remove(Bytes<CreateWorkItem>())).ShouldBeNull();
        _adapter.ReadAuthorization(dto with { Payload = Remove(dto.Payload) }).ShouldBeNull();
        Should.Throw<InvalidOperationException>(() => WorksRecoveryEventDecoder.Decode(dto.EventTypeName, Remove(dto.Payload)));
    }

    [Fact]
    public void TamperingCannotEnterEitherTheFoldOrTheDeliveryReader()
    {
        ChildAdmission admission = WorkItemV1Catalog.Admission;
        var reserved = JsonSerializer.Deserialize<EdgeReserved>(History()[1].Payload)!;
        ChildRequest altered = admission.Request with { Obligation = new Obligation("altered") };
        foreach (ChildAdmission evidence in new[] { admission with { Request = altered }, admission with { Digest = "changed" },
            admission with { ResolvedUnit = new Unit("hour") }, admission with { RequestId = "other" } })
        {
            var fact = reserved with { Admission = evidence };
            byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(fact);
            Should.Throw<InvalidOperationException>(() => WorksRecoveryEventDecoder.Decode(nameof(EdgeReserved), bytes));
            var state = new WorkTreeState();
            state.Apply(JsonSerializer.Deserialize<ChildRequested>(History()[0].Payload)!);
            Should.Throw<InvalidOperationException>(() => state.Apply(fact));
            state.Reservations.ShouldBeEmpty();
        }
    }

    [Theory]
    [InlineData("registry", 1, "work-001", nameof(AdmitChild), "wrk-THCZ5XFV7ZYVYRYNN84WAZNZV44SG51T98PWB8E0GZNWCYMM7QTG")]
    [InlineData("work-001", 2, "registry", nameof(ReserveWorkTreeEdge), "wrk-7TMYTASN38A48NVK6AZVJ78ZFP623NVJZ9WGDK3KH647SC1T7PE0")]
    [InlineData("registry", 2, "registry", nameof(AuthorizeChildCreation), "wrk-FVPJZ0G6GMCMG6C1CBEFV240J22JS650NJM9P3N5Q0099SQRRJYG")]
    [InlineData("registry", 3, "child-001", nameof(CreateWorkItem), "wrk-TY1EE02Z4DYP1SN03VEPTFERC02GFBKF2CPKYE57TCG48P4XJDC0")]
    [InlineData("child-001", 1, "registry", nameof(AttachWorkTreeEdge), "wrk-TV8JSAN81QPET1GR5WHRN641DPTSS709ZQH2GJ6V52AM2VPH5RNG")]
    [InlineData("registry", 4, "work-001", nameof(SpawnChild), "wrk-N1S8J8678M5Z45EVBKS8Y9XZDKCBAW93YCXRYTMA7CQPD5TQNCR0")]
    [InlineData("registry", 5, "work-001", nameof(RecordChildConflict), "wrk-NDGPGQQ9Z5W8AGXCVSH1JNYE6FJH537RYCWQRB7Y2NVDNGKJ6GC0")]
    public async Task VerifiedProcessesBindEveryLegToItsCommittedOccurrence(string source, int position, string target,
        string command, string messageId)
    {
        const string tenant = "tenant-alpha";
        string domain = source == "registry" ? "work-tree" : "work";
        StreamReadPage page = source switch
        {
            "registry" when position == 5 => Story48Streams.Page(tenant, source, [.. History().Select(dto =>
                WorksRecoveryEventDecoder.Decode(dto.EventTypeName, dto.Payload)),
                new EdgeRefused(source, 5, WorkItemV1Catalog.Tenant, WorkItemV1Catalog.Registry, WorkItemV1Catalog.Item,
                    WorkItemV1Catalog.Child, "request-1", WorkItemV1Catalog.ChangedDigest, "conflict")
                    { OriginalDigest = WorkItemV1Catalog.OriginalDigest }]) with { Domain = domain },
            "registry" => Story48Streams.Page(tenant, source, [.. History().Select(dto =>
                WorksRecoveryEventDecoder.Decode(dto.EventTypeName, dto.Payload))]) with { Domain = domain },
            "work-001" => Story48Streams.Page(tenant, source,
                new WorkItemCreated(source, 1, WorkItemV1Catalog.Tenant, WorkItemV1Catalog.Item, new Obligation("parent"),
                    new WorkItemEffort(3, new Unit("point"))),
                new ChildAdmitted(source, 2, WorkItemV1Catalog.Tenant, WorkItemV1Catalog.Item, WorkItemV1Catalog.Admission)),
            _ => Story48Streams.Page(tenant, source, Read<WorkItemCreated>()),
        };
        var gateway = Substitute.For<IEventStoreGatewayClient>();
        gateway.ReadWorkloadStreamAsync(Arg.Is<StreamReadRequest>(r => r.Domain == domain && r.AggregateId == source
            && r.Tenant == tenant && r.FromSequence == 0), Arg.Any<CancellationToken>()).Returns(page);
        var translator = new WorksProcessTranslator(new WorksSourceStreamReader(gateway, Options.Create(new WorksRecoveryOptions())));
        var process = new ProcessSource(tenant, domain, source);
        StreamReadEvent envelope = page.Events[position - 1];
        CancellationToken token = TestContext.Current.CancellationToken;
        ProcessEffect effect = (await translator.TranslateAsync(process, envelope, token)).ShouldHaveSingleItem();
        effect.TargetAggregate.ShouldBe(target);
        effect.CommandType.ShouldBe(command);
        effect.Ordinal.ShouldBe(0);
        var identity = new EffectIdentity(tenant, domain, source, position, effect.Kind, effect.TargetDomain, target, effect.Ordinal);
        EffectIdentityCodec.ComputeMessageId(identity).ShouldBe(messageId);
        var intents = new WorksSdkProofIntentRegistry(registryProof: true);
        string proofTarget = target == "registry" ? target : "work-sdk415-" + target;
        var submitted = new Hexalith.EventStore.Server.Pipeline.Commands.SubmitCommand(messageId, "sdk415-tree-proof",
            effect.TargetDomain, proofTarget, command, effect.CommandPayload, messageId, "works");
        Should.Throw<InvalidOperationException>(() => new WorksSdkProofIntentRegistry().Resolve(submitted));
        var descriptor = intents.Resolve(submitted);
        descriptor.CanonicalIntent.ShouldBe(intents.Resolve(submitted with { CorrelationId = "retry" }).CanonicalIntent);
        descriptor.CanonicalIntent.ShouldNotBeEmpty();
        Should.Throw<InvalidOperationException>(() => intents.Resolve(submitted with { Domain = "foreign" }));
        Should.Throw<InvalidOperationException>(() => intents.Resolve(submitted with { Tenant = "foreign" }));
        if (command == nameof(AdmitChild))
            WorksEffectPurposes.ForCommand(identity, command).ShouldBe("works.registry-admit");
        else
            WorksEffectPurposes.ForCommand(identity, command).ShouldStartWith("works.registry-");
        var authority = Substitute.For<Hexalith.EventStore.Client.Reminders.IReminderDelegationTokenProvider>();
        var submission = new TrustedEffectSubmission(identity, command, effect.CommandPayload, messageId, messageId);
        RegistryEffectEvidence.Matches(envelope, submission, envelope.MessageId!).ShouldBeTrue();
        RegistryEffectEvidence.Matches(envelope, submission, "wrong-message").ShouldBeFalse();
        RegistryEffectEvidence.Matches(envelope, submission with { MessageId = "other" }, envelope.MessageId!).ShouldBeFalse();
        RegistryEffectEvidence.Matches(envelope, submission with { IdempotencyKey = "other" }, envelope.MessageId!).ShouldBeFalse();
        RegistryEffectEvidence.Matches(envelope, submission with { CommandType = "other" }, envelope.MessageId!).ShouldBeFalse();
        RegistryEffectEvidence.Matches(envelope, submission with { CommandPayload = [.. effect.CommandPayload, 32] }, envelope.MessageId!).ShouldBeFalse();
        RegistryEffectEvidence.Matches(envelope with { EventTypeName = "foreign." + envelope.EventTypeName }, submission, envelope.MessageId!).ShouldBeFalse();
        RegistryEffectEvidence.Matches(envelope with { Payload = [] }, submission, envelope.MessageId!).ShouldBeFalse();
        RegistryEffectEvidence.Matches(envelope with { PayloadVersion = 2 }, submission, envelope.MessageId!).ShouldBeFalse();
        foreach (EffectIdentity changed in new[] { identity with { Tenant = "other" }, identity with { SourceAggregate = "other" },
            identity with { SourceDomain = "foreign" }, identity with { SourceEnvelopeSequence = position + 1 },
            identity with { Ordinal = 1 }, identity with { TargetDomain = "foreign" }, identity with { TargetAggregate = "other" },
            identity with { EffectKind = EffectKindCatalog.Expiry } })
        {
            string changedKey = EffectIdentityCodec.ComputeMessageId(changed);
            RegistryEffectEvidence.Matches(envelope, submission with
                { Identity = changed, MessageId = changedKey, IdempotencyKey = changedKey }, envelope.MessageId!).ShouldBeFalse();
        }
        await Should.ThrowAsync<InvalidOperationException>(() => new WorksProcessDelegationProvider(authority)
            .CreateAsync(submission, envelope.MessageId!, token));
        authority.ReceivedCalls().ShouldBeEmpty();
        var policy = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            { [$"Works:WorkTree:Tenants:{tenant}:TopologyQuota"] = "1" }).Build();
        var environment = Substitute.For<IHostEnvironment>();
        environment.EnvironmentName.Returns(Environments.Production);
        var streams = new WorksSourceStreamReader(gateway, Options.Create(new WorksRecoveryOptions()));
        var provider = new WorksProcessDelegationProvider(authority, streams, policy, environment);
        // A tenant quota alone cannot enable either public intake or signing retained plans outside the preview.
        await Should.ThrowAsync<InvalidOperationException>(() => provider.CreateAsync(submission, envelope.MessageId!, token));
        var request = new RequestChild("request", WorkItemV1Catalog.Admission.Request);
        var intake = new Hexalith.EventStore.Contracts.Commands.CommandEnvelope("request", tenant, "work-tree", "registry",
            nameof(RequestChild), JsonSerializer.SerializeToUtf8Bytes(request), "correlation", null, "user", null);
        var aggregate = new WorkTreeEventStoreAggregate(policy, environment);
        Should.Throw<UnauthorizedAccessException>(() => aggregate.Handle(request, null, intake));
        environment.EnvironmentName.Returns(Environments.Development);
        aggregate.Handle(request, null, intake).IsSuccess.ShouldBeTrue();
        await Should.ThrowAsync<InvalidOperationException>(() => provider.CreateAsync(submission, "wrong-message", token));
        await Should.ThrowAsync<InvalidOperationException>(() => provider.CreateAsync(submission with
            { CommandPayload = [.. effect.CommandPayload, 32] }, envelope.MessageId!, token));
        await Should.ThrowAsync<InvalidOperationException>(() => provider.CreateAsync(submission with
            { IdempotencyKey = "different" }, envelope.MessageId!, token));
        foreach (var other in new[] { identity with { Ordinal = 1 }, identity with { TargetAggregate = "other" },
            identity with { Tenant = "other" }, identity with { SourceEnvelopeSequence = 99 } })
        {
            string key = EffectIdentityCodec.ComputeMessageId(other);
            await Should.ThrowAsync<InvalidOperationException>(() => provider.CreateAsync(submission with
                { Identity = other, MessageId = key, IdempotencyKey = key }, envelope.MessageId!, token));
        }
        authority.ReceivedCalls().ShouldBeEmpty();
        var expectedRequest = new ReminderDelegationRequest(submission, "works", WorksEffectPurposes.ForCommand(identity, command), envelope.MessageId!);
        authority.GetDelegationTokenAsync(expectedRequest, token).Returns("proof");
        (await provider.CreateAsync(submission, envelope.MessageId!, token)).ShouldBe(
            new TrustedEffectContext("works", expectedRequest.Purpose, envelope.MessageId!, "proof"));
        await authority.Received(1).GetDelegationTokenAsync(expectedRequest, token);
        if (command == nameof(RecordChildConflict))
        {
            WorksEffectPurposes.ForCommand(identity, command).ShouldBe("works.registry-conflict");
            effect.CommandPayload.ShouldBe(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "SchemaEvolution",
                "CommandGolden", "RecordChildConflict.v1.json")));
        }
        if (command == nameof(CreateWorkItem)) effect.CommandPayload.ShouldBe(Bytes<CreateWorkItem>());
        if (command == nameof(SpawnChild)) effect.CommandPayload.ShouldBe(Bytes<SpawnChild>());
        if (command == nameof(ReserveWorkTreeEdge))
            JsonSerializer.Deserialize<ReserveWorkTreeEdge>(effect.CommandPayload)!.ParentAdmissionSequence.ShouldBe(position);
        await Should.ThrowAsync<InvalidOperationException>(() => translator.TranslateAsync(process,
            envelope with { MessageId = "not-committed" }, token).AsTask());
    }

    private static ProjectionEventDto[] History() => [.. new[] { nameof(ChildRequested), nameof(EdgeReserved),
        nameof(ChildCreateAuthorized), nameof(EdgeAttached) }.Select((name, index) => new ProjectionEventDto(name,
            File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "SchemaEvolution", "EventPersisterGolden", name + ".v1.json")),
            "json", index + 1, DateTimeOffset.UnixEpoch, "correlation"))];

    private static byte[] Bytes<T>() => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "SchemaEvolution",
        "WorkTreeGolden", typeof(T).Name + ".v1.json"));

    private static T Read<T>() where T : class
    {
        byte[] bytes = Bytes<T>();
        T value = JsonSerializer.Deserialize<T>(bytes, EventStorePayloadSerialization.Options).ShouldNotBeNull();
        JsonSerializer.SerializeToUtf8Bytes(value).ShouldBe(bytes);
        return value;
    }

    [Fact]
    public void FencedCorpusHasExactlyFourSourceAndCopiedFixtures() =>
        GoldenCorpusFiles.AssertMatches(["CreateWorkItem.v1.json", "SpawnChild.v1.json", "WorkItemCreated.v1.json",
            "ChildSpawned.v1.json"], GoldenCorpusFiles.SourceDirectory("WorkTreeGolden"),
            Path.Combine(AppContext.BaseDirectory, "SchemaEvolution", "WorkTreeGolden"));

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void CallerCasesExerciseEveryDeclaredAdapter(int start)
    {
        var cases = new RegistryUiCallerCases("ordinary").ForStart(start);
        var adapters = WorksCatalogAdapters.Create();
        cases.Select(c => c.Command.GetType()).Distinct().ShouldBe(WorksCatalogDeclarations.CommandTypes, ignoreOrder: true);
        adapters.Count.ShouldBe(21);
        WorksCatalogDeclarations.Commands.Count.ShouldBe(21);
        foreach (var input in cases)
        {
            CommandEnvelope envelope = input.Envelope();
            var declaration = WorksCatalogDeclarations.Commands.Single(c => c.Route.MessageType == envelope.CommandType);
            declaration.Route.Domain.ShouldBe(envelope.Domain);
            declaration.Route.Execution!.HandlerType.ShouldBe(input.Command.GetType().FullName);
            var adapter = adapters.Single(a => a.CommandType == envelope.CommandType);
            JsonSerializer.Serialize(adapter.Declaration).ShouldBe(JsonSerializer.Serialize(declaration));
            adapter.CreateIntent(new IdempotencyIntentCommand(envelope.CommandType, envelope.TenantId,
                envelope.Domain, envelope.AggregateId, envelope.Payload, null)).ShouldNotBeNull();
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void OrdinarySequenceAndSeparateTrustedReplayAttachOnlyTheRequestedChild(int start)
    {
        const string tenant = "sdk415-tree-q131-01";
        string prefix = $"q131-s{start}-";
        var cases = new RegistryUiCallerCases("ordinary").ForStart(start);
        var steps = cases.Where(c => c.ExpectedDispatch).Select(c => c.Envelope()).ToArray();
        steps.Select(e => e.AggregateId).ShouldBe([prefix + "task", prefix + "task", prefix + "task", prefix + "parent", "registry"]);
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            [$"Works:WorkTree:Tenants:{tenant}:TopologyQuota"] = "1",
            [$"Works:WorkTree:Tenants:{tenant}:MaxDepth"] = "32",
        }).Build();
        var environment = Substitute.For<IHostEnvironment>();
        environment.EnvironmentName.Returns(Environments.Development);
        var tree = new WorkTreeEventStoreAggregate(config, environment);
        var limits = WorkTreeEventStoreAggregate.Limits(config, environment, tenant);
        limits.Quota.ShouldBe(1);
        limits.Depth.ShouldBe(32);

        var task = ReplayTask("ordinary", steps[0], steps[1], steps[2]).ShouldNotBeNull();
        var other = new RegistryUiCallerCases("second").ForStart(start);
        var otherAssignment = other[1].Envelope();
        ReplayTask("second", other[0].Envelope(), otherAssignment, other[2].Envelope()).ShouldNotBeNull();
        ReplayTask("ordinary", steps[0], steps[1] with { Payload = otherAssignment.Payload }, steps[2]).ShouldBeNull();
        var parent = new WorkItemState();
        var child = new WorkItemState();
        var registry = new WorkTreeState();
        var parentHistory = new List<IEventPayload>();
        var childHistory = new List<IEventPayload>();
        var history = new List<IWorkTreeEvent>();

        var root = Fact<WorkItemCreated>(WorkItemEventStoreAggregate.Handle(Payload<CreateWorkItem>(steps[3]), parent, steps[3]));
        parentHistory.Add(root);
        parent.Apply(root);
        parent.Status.ShouldBe(WorkItemStatus.Created);
        parent.Parent.ShouldBeNull();
        var request = Payload<RequestChild>(steps[4]);
        request.RequestId.ShouldBe(steps[4].MessageId);
        request.Request.Parent.ShouldBe(parent.WorkItemId);
        request.Request.Child.Value.ShouldBe(prefix + "child");
        request.Request.SuspendParentUntilChildCompletes.ShouldBeFalse();
        Record<ChildRequested>(tree.Handle(request, registry, steps[4]));

        var admitted = Fact<ChildAdmitted>(Leg<AdmitChild>(history,
            (c, e) => WorkItemEventStoreAggregate.Handle(c, parent, e), c => WorkItemAggregate.Admit(c, parent)));
        parentHistory.Add(admitted);
        parent.Apply(admitted);
        Record<EdgeReserved>(Leg<ReserveWorkTreeEdge>(parentHistory,
            (c, e) => tree.Handle(c, registry, e), c => WorkTreeAggregate.Reserve(c, registry, limits.Quota, limits.Depth)));
        Record<ChildCreateAuthorized>(Leg<AuthorizeChildCreation>(history,
            (c, e) => WorkTreeEventStoreAggregate.Handle(c, registry, e), c => WorkTreeAggregate.Authorize(c, registry)));
        var created = Fact<WorkItemCreated>(Leg<CreateWorkItem>(history,
            (c, e) => WorkItemEventStoreAggregate.Handle(c, child, e), c => WorkItemAggregate.CreateAuthorized(c, child)));
        childHistory.Add(created);
        child.Apply(created);
        child.Parent.ShouldBe(new ParentWorkItemReference(request.Request.TenantId, request.Request.Parent));
        registry.Attached.ShouldBeEmpty();
        Record<EdgeAttached>(Leg<AttachWorkTreeEdge>(childHistory,
            (c, e) => WorkTreeEventStoreAggregate.Handle(c, registry, e), c => WorkTreeAggregate.Attach(c, registry)));
        parent.Apply(Fact<ChildSpawned>(Leg<SpawnChild>(history,
            (c, e) => WorkItemEventStoreAggregate.Handle(c, parent, e), c => WorkItemAggregate.Bookkeep(c, parent))));
        parent.Status.ShouldBe(WorkItemStatus.Created);
        parent.SpawnedChildWorkItemIds.ShouldHaveSingleItem().ShouldBe(request.Request.Child);
        parent.AwaitConditions.ShouldBeEmpty();
        task.Status.ShouldBe(WorkItemStatus.InProgress);
        task.SpawnedChildWorkItemIds.ShouldBeEmpty();

        var replay = new WorkTreeState();
        foreach (var fact in history)
            replay.Replay(fact);
        replay.Creating.ShouldBeEmpty();
        var edge = replay.Attached.ShouldHaveSingleItem();
        edge.Key.ShouldBe(prefix + "child");
        edge.Value.Authorization.Admission.Request.ShouldBe(request.Request);

        void Record<T>(DomainResult result) where T : class, IWorkTreeEvent
        {
            var fact = Fact<T>(result);
            history.Add(fact);
            registry.Replay(fact);
        }

        // Use the stream's envelope count, independently of any domain payload Sequence.
        DomainResult Leg<T>(IReadOnlyList<IEventPayload> stream, Func<T, CommandEnvelope, DomainResult> ordinary,
            Func<T, DomainResult> trusted) where T : class
        {
            var effect = RegistryEffectEvidence.Translate(stream[^1], stream.Count).ShouldHaveSingleItem();
            var test = cases.Single(c => c.Command is T && (c.Command is not CreateWorkItem create || create.Authorization != null));
            var envelope = test.Envelope();
            effect.CommandType.ShouldBe(envelope.CommandType);
            effect.TargetDomain.ShouldBe(envelope.Domain);
            effect.TargetAggregate.ShouldBe(envelope.AggregateId);
            effect.CommandPayload.ShouldBe(envelope.Payload);
            byte[] Snapshot() => JsonSerializer.SerializeToUtf8Bytes(new { task, parent, child, registry });
            byte[] before = Snapshot();
            void Deny(CommandEnvelope input)
            {
                var command = Payload<T>(input);
                Should.Throw<UnauthorizedAccessException>(() => ordinary(command, input));
                Snapshot().ShouldBe(before);
            }
            Deny(envelope);
            if (test.Command is CreateWorkItem authorized)
            {
                var bare = cases.Single(c => c.Command is CreateWorkItem { Parent: not null, Authorization: null }).Envelope();
                bare.Payload.ShouldBe(JsonSerializer.SerializeToUtf8Bytes(authorized with { Authorization = null }));
                Deny(bare);
            }
            return trusted(JsonSerializer.Deserialize<T>(effect.CommandPayload, EventStorePayloadSerialization.Options).ShouldNotBeNull());
        }
    }

    private static WorkItemState? ReplayTask(string subject, CommandEnvelope create, CommandEnvelope assign, CommandEnvelope claim)
    {
        create.UserId.ShouldBe(subject);
        assign.UserId.ShouldBe(subject);
        claim.UserId.ShouldBe(subject);
        var expected = new ExecutorBinding(new PartyId(subject), Channel.Cli, AuthorityLevel.Contribute);
        var task = new WorkItemState();
        task.Apply(Fact<WorkItemCreated>(WorkItemEventStoreAggregate.Handle(Payload<CreateWorkItem>(create), task, create)));
        task.Apply(Fact<WorkItemAssigned>(WorkItemEventStoreAggregate.Handle(Payload<AssignWorkItem>(assign), task, assign)));
        task.Status.ShouldBe(WorkItemStatus.Assigned);
        // The kernel allows assignment to another executor. A later claim would hide that case error.
        if (task.ExecutorBinding != expected)
            return null;
        task.Apply(Fact<WorkItemClaimed>(WorkItemEventStoreAggregate.Handle(Payload<ClaimWorkItem>(claim), task, claim)));
        task.Status.ShouldBe(WorkItemStatus.InProgress);
        task.ExecutorBinding.ShouldBe(expected);
        return task;
    }

    private static T Payload<T>(CommandEnvelope envelope) where T : class
    {
        envelope.CommandType.ShouldBe(typeof(T).Name);
        return JsonSerializer.Deserialize<T>(envelope.Payload, EventStorePayloadSerialization.Options).ShouldNotBeNull();
    }

    private static T Fact<T>(DomainResult result) where T : class, IEventPayload
    {
        var fact = result.Events.ShouldHaveSingleItem().ShouldBeOfType<T>();
        return WorksRecoveryEventDecoder.Decode(typeof(T).Name, JsonSerializer.SerializeToUtf8Bytes(fact)).ShouldBeOfType<T>();
    }
}

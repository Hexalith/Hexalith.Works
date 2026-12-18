using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Reflection;
using System.Text;
using System.Text.Json;

using Hexalith.EventStore.Client.Aggregates;
using Hexalith.EventStore.Client.Gateway;
using Hexalith.EventStore.Client.Processes;
using Hexalith.EventStore.Client.Handlers;
using Hexalith.Works.Server.Aggregates;
using Hexalith.EventStore.Client.Projections;
using Hexalith.EventStore.Contracts.Commands;
using Hexalith.EventStore.Contracts.Events;
using Hexalith.EventStore.Contracts.Identity;
using Hexalith.EventStore.Contracts.Replay;
using Hexalith.EventStore.Contracts.Results;
using Hexalith.EventStore.Contracts.Serialization;
using Hexalith.EventStore.Contracts.Streams;
using Hexalith.EventStore.DomainService;
using Hexalith.EventStore.Server.DomainServices;
using Hexalith.EventStore.Server.Events;
using Hexalith.EventStore.Testing.Fakes;
using Hexalith.Works.Contracts.Commands;
using Hexalith.Works.Contracts.Events;
using Hexalith.Works.Contracts.Events.Rejections;
using Hexalith.Works.Contracts.State;
using Hexalith.Works.Contracts.ValueObjects;
using Hexalith.Works.Recovery;
using Hexalith.Works.Runtime;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using NSubstitute;

using Shouldly;

using ContractEventEnvelope = Hexalith.EventStore.Contracts.Events.EventEnvelope;
using StoredEventEnvelope = Hexalith.EventStore.Server.Events.EventEnvelope;

namespace Hexalith.Works.IntegrationTests;

/// <summary>
/// Proves that EventStore envelope positions, rather than Works payload ordinals, define persisted
/// ordering across rejection-position snapshots, mid-stream rejections, and repeated rejections before create.
/// </summary>
public sealed class EnvelopeCanonicalSequencingTests
{
    private const string Domain = "work";
    private const string AggregateType = "work-item";
    private const string DomainServiceVersion = "v1";
    private const string OversizedObligationSentinel = "UNPERSISTED-OVERSIZED-OBLIGATION";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly TenantId Tenant = new("tenant-alpha");
    private static readonly WorkItemId Item = new("work-001");
    private static readonly AggregateIdentity Identity = new(Tenant.Value, Domain, Item.Value);
    private static readonly DateTimeOffset SnapshotCreatedAt = new(2026, 8, 28, 0, 0, 0, TimeSpan.Zero);

    /// <summary>Qualifies padded Obligations from admission through commit and bounded recovery.</summary>
    /// <param name="spawnChild">Whether to pad a child spawn instead of a root creation.</param>
    /// <param name="padBoth">Whether both creation and spawn carry boundary-sized padding.</param>
    /// <param name="configuredLimit">The raw optional byte-limit setting.</param>
    [Theory]
    [InlineData(false, false, null)]
    [InlineData(true, false, null)]
    [InlineData(true, true, null)]
    [InlineData(true, true, "")]
    [InlineData(true, true, " \t")]
    public async Task PaddedObligationNearWriterLimitRemainsRecoverable(bool spawnChild, bool padBoth, string? configuredLimit)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var stateManager = new InMemoryStateManager();
        var persister = new EventPersister(stateManager, Substitute.For<ILogger<EventPersister>>(),
            new NoOpEventPayloadProtectionService());
        var reader = new EventStreamReader(stateManager, Substitute.For<ILogger<EventStreamReader>>());

        int writerLimit = new DomainServiceOptions().MaxEventSizeBytes;
        string original = padBoth ? new string(' ', writerLimit - 1024) + "Original padded parent "
            : "Parent obligation";
        RehydrationResult? prior = null;
        if (spawnChild)
        {
            var create = new CreateWorkItem(Tenant, Item, original);
            const string createMessage = "01ARZ3NDEKTSV4RRFFQ69G5FAV";
            DomainResult created = await ProcessAsync(create, createMessage, currentStream: null);
            await CommitAsync(stateManager, persister, create, createMessage, created, ct);
            prior = (await reader.RehydrateAsync(Identity, snapshot: null, ct)).ShouldNotBeNull();
        }

        string obligation = new string(' ', writerLimit - 1024) + "Keep this verbatim ";
        object command = spawnChild
            ? new SpawnChild(Tenant, Item, new WorkItemId("work-child"), obligation)
            : new CreateWorkItem(Tenant, Item, obligation);
        const string message = "01ARZ3NDEKTSV4RRFFQ69G5FAW";
        DomainResult result = await ProcessAsync(command, message, prior);
        result.IsSuccess.ShouldBeTrue();
        await CommitAsync(stateManager, persister, command, message, result, ct);
        RehydrationResult committed = (await reader.RehydrateAsync(Identity, snapshot: null, ct)).ShouldNotBeNull();
        StreamReadEvent[] events = [.. committed.Events.Select(envelope => new StreamReadEvent(
            envelope.SequenceNumber, envelope.EventTypeName, envelope.Payload, envelope.SerializationFormat,
            envelope.MetadataVersion, envelope.MessageId, envelope.CorrelationId, envelope.CausationId,
            envelope.Timestamp, envelope.UserId)
        {
            GlobalPosition = envelope.GlobalPosition,
            PayloadVersion = envelope.PayloadVersion,
        })];
        StreamReadEvent paddedEvent = events[^1];
        paddedEvent.Payload.Length.ShouldBeInRange(writerLimit - 1024, writerLimit);
        var page = new StreamReadPage(Tenant.Value, Domain, Item.Value, events,
            new StreamReadMetadata(0, null, committed.CurrentSequence, committed.CurrentSequence, events.Length, false, null));
        byte[] responsePage = JsonSerializer.SerializeToUtf8Bytes(page, JsonOptions);
        int legacyLimit = new EventStoreProcessOptions().MaxEventBytes;
        JsonSerializer.SerializeToUtf8Bytes(paddedEvent).Length.ShouldBeGreaterThan(legacyLimit);
        if (padBoth)
        {
            events.Length.ShouldBe(2);
            events.ShouldAllBe(e => e.Payload.Length >= writerLimit - 1024 && e.Payload.Length <= writerLimit);
            responsePage.Length.ShouldBeGreaterThan(2 * writerLimit);
            responsePage.Length.ShouldBeLessThan(new EventStoreProcessOptions().MaxPageBytes);
        }

        // A host explicitly configured with the legacy limit is still bounded by it.
        (ProcessRunResult legacy, ProcessSourceState legacyState) = await RecoverAsync(
            legacyLimit.ToString(System.Globalization.CultureInfo.InvariantCulture));
        legacy.Status.ShouldBe(ProcessSourceStatus.Quarantined);
        legacy.ReasonCode.ShouldBe("invalid-evidence");
        legacyState.Checkpoint.ShouldBeLessThan(committed.CurrentSequence);

        (ProcessRunResult current, ProcessSourceState currentState) = await RecoverAsync(configuredLimit);
        currentState.Status.ShouldBe(ProcessSourceStatus.Active);
        current.Checkpoint.ShouldBe(committed.CurrentSequence);
        currentState.Checkpoint.ShouldBe(committed.CurrentSequence);
        currentState.ReasonCode.ShouldBeNull();

        async Task<(ProcessRunResult, ProcessSourceState)> RecoverAsync(string? explicitLimit)
        {
            using var configuration = new ConfigurationManager();
            if (explicitLimit is not null)
                configuration["EventStore:Processes:MaxEventBytes"] = explicitLimit;

            configuration["Authentication:WorkloadIssuer:Workload"] = "works";
            configuration["Authentication:JwtBearer:Issuer"] = "works-recovery-test-issuer";
            configuration["Authentication:JwtBearer:Audience"] = "hexalith-eventstore";
            configuration["Authentication:JwtBearer:SigningKey"] = "works-recovery-test-signing-key-with-32-bytes-minimum";
            configuration["Authentication:JwtBearer:AllowedAlgorithms:0"] = "HS256";

            IHostEnvironment environment = Substitute.For<IHostEnvironment>();
            environment.EnvironmentName.Returns(Environments.Development);
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddSingleton(environment);
            services.AddSingleton<IConfiguration>(configuration);
            services.AddWorksReminderAndCascadeRecovery(configuration);
            services.AddSingleton<IReadModelStore>(new InMemoryReadModelStore());
            int pageRequests = 0;
            services.AddHttpClient(nameof(IEventStoreGatewayClient)).ConfigurePrimaryHttpMessageHandler(() =>
                new WorksSdkHttpEvidenceHandler(async (message, token) =>
                {
                    message.Method.ShouldBe(HttpMethod.Post);
                    message.RequestUri.ShouldNotBeNull().AbsolutePath.ShouldBe("/api/v1/streams/read/workload");
                    StreamReadRequest request = (await message.Content.ShouldNotBeNull()
                        .ReadFromJsonAsync<StreamReadRequest>(JsonOptions, token).ConfigureAwait(false)).ShouldNotBeNull();
                    request.Tenant.ShouldBe(Tenant.Value);
                    request.Domain.ShouldBe(Domain);
                    request.AggregateId.ShouldBe(Item.Value);
                    request.FromSequence.ShouldBe(0);
                    request.PageSize.ShouldBeGreaterThanOrEqualTo(events.Length);
                    pageRequests++;
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new ByteArrayContent(responsePage) { Headers = { ContentType = new MediaTypeHeaderValue("application/json") } },
                    };
                }));
            using ServiceProvider provider = services.BuildServiceProvider();
            using IServiceScope scope = provider.CreateScope();
            var source = new ProcessSource(Tenant.Value, Domain, Item.Value);
            ProcessRunResult recovered = await scope.ServiceProvider.GetRequiredService<CheckpointedProcessRunner>()
                .RunAsync(source, ct).ConfigureAwait(true);
            if (string.IsNullOrWhiteSpace(explicitLimit))
            {
                recovered.Status.ShouldBe(ProcessSourceStatus.Active);
                var options = scope.ServiceProvider.GetRequiredService<IOptions<EventStoreProcessOptions>>().Value;
                int fullWriterEnvelopeBytes = JsonSerializer.SerializeToUtf8Bytes(paddedEvent with { Payload = new byte[writerLimit] }).Length;
                options.MaxEventBytes.ShouldBe(1536 * 1024);
                options.MaxEventBytes.ShouldBeGreaterThan(fullWriterEnvelopeBytes);
                options.MaxPageBytes.ShouldBe(new EventStoreProcessOptions().MaxPageBytes);
                IReadOnlyList<WorksCommittedEvent> history = await scope.ServiceProvider.GetRequiredService<WorksSourceStreamReader>()
                    .ReadAsync(source.Tenant, source.Aggregate, ct).ConfigureAwait(true);
                string recoveredText = spawnChild
                    ? history[^1].Payload.ShouldBeOfType<ChildSpawned>().Obligation.Description
                    : history[^1].Payload.ShouldBeOfType<WorkItemCreated>().Obligation.Description;
                string.Equals(recoveredText, obligation, StringComparison.Ordinal).ShouldBeTrue();
                if (padBoth)
                {
                    string.Equals(history[0].Payload.ShouldBeOfType<WorkItemCreated>().Obligation.Description,
                        original, StringComparison.Ordinal).ShouldBeTrue();
                }
            }

            pageRequests.ShouldBeGreaterThanOrEqualTo(string.IsNullOrWhiteSpace(explicitLimit) ? 2 : 1);
            return (recovered, await scope.ServiceProvider.GetRequiredService<ProcessCheckpointStore>()
                .GetAsync(source, ct).ConfigureAwait(true));
        }
    }

    /// <summary>Works honors explicit envelope budgets and retains the SDK's fail-closed page validation.</summary>
    [Theory]
    [InlineData("262144", null, 262144)]
    [InlineData("262144", "131072", null)]
    [InlineData(null, "1048576", null)]
    public void ProcessRecoveryHonorsExplicitEnvelopeLimitAndRefusesAnUndersizedPage(
        string? configuredEnvelopeBytes, string? configuredPageBytes, int? expectedEnvelopeBytes)
    {
        using var configuration = new ConfigurationManager();
        if (configuredEnvelopeBytes is not null)
            configuration["EventStore:Processes:MaxEventBytes"] = configuredEnvelopeBytes;
        if (configuredPageBytes is not null)
            configuration["EventStore:Processes:MaxPageBytes"] = configuredPageBytes;

        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddWorksReminderAndCascadeRecovery(configuration);
        using ServiceProvider provider = services.BuildServiceProvider();
        var options = provider.GetRequiredService<IOptions<EventStoreProcessOptions>>();
        if (expectedEnvelopeBytes is int expected)
        {
            options.Value.MaxEventBytes.ShouldBe(expected);
            options.Value.MaxPageBytes.ShouldBe(new EventStoreProcessOptions().MaxPageBytes);
        }
        else
        {
            Should.Throw<OptionsValidationException>(() => _ = options.Value).Failures
                .ShouldContain(failure => failure.Contains("MaxPageBytes must fit MaxEventBytes", StringComparison.Ordinal));
        }
    }

    /// <summary>Blank overrides use the Works default without writing to providers or losing the lower-priority value.</summary>
    [Fact]
    public void ProcessRecoveryBindsLateConfigurationWithoutWritingToProviders()
    {
        const string key = "EventStore:Processes:MaxEventBytes";
        const string maxPageKey = "EventStore:Processes:MaxPageBytes";
        using var fallback = (ConfigurationRoot)new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [key] = "262144" }).Build();
        using var effective = (ConfigurationRoot)new ConfigurationBuilder()
            .AddConfiguration(fallback)
            .AddInMemoryCollection(new Dictionary<string, string?> { [key] = "  ", [maxPageKey] = "2097152" }).Build();
        IConfiguration configuration = Substitute.For<IConfiguration>();
        configuration[key].Returns(_ => effective[key]);
        configuration.GetSection(Arg.Any<string>()).Returns(call => effective.GetSection(call.Arg<string>()));
        configuration.When(instance => instance[Arg.Any<string>()] = Arg.Any<string?>())
            .Do(_ => throw new NotSupportedException("Configuration is read-only."));

        var services = new ServiceCollection();
        services.AddWorksReminderAndCascadeRecovery(fallback);
        services.AddSingleton(configuration);
        using ServiceProvider provider = services.BuildServiceProvider();
        var factory = provider.GetRequiredService<IOptionsFactory<EventStoreProcessOptions>>();
        EventStoreProcessOptions defaults = factory.Create(Options.DefaultName);
        defaults.MaxEventBytes.ShouldBe(1536 * 1024);
        defaults.MaxPageBytes.ShouldBe(2097152);
        effective[key].ShouldBe("  ");
        fallback[key].ShouldBe("262144");

        effective.Providers.Last().Set(key, "524288");
        factory.Create(Options.DefaultName).MaxEventBytes.ShouldBe(524288);
        fallback[key].ShouldBe("262144");
    }

    /// <summary>The Works binder preserves the SDK change token when a blank override becomes explicit.</summary>
    [Fact]
    public void ProcessRecoveryRefreshesTheMonitoredEnvelopeLimitOnConfigurationReload()
    {
        const string key = "EventStore:Processes:MaxEventBytes";
        using var configuration = (ConfigurationRoot)new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [key] = " " })
            .Build();
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddWorksReminderAndCascadeRecovery(configuration);
        using ServiceProvider provider = services.BuildServiceProvider();
        var monitor = provider.GetRequiredService<IOptionsMonitor<EventStoreProcessOptions>>();
        monitor.CurrentValue.MaxEventBytes.ShouldBe(1536 * 1024);

        configuration[key] = "262144";
        configuration.Reload();

        monitor.CurrentValue.MaxEventBytes.ShouldBe(262144);
    }

    /// <summary>Works requires ownership of the SDK binder and can be registered repeatedly.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ProcessRecoveryRejectsSdkFirstRegistrationButAllowsRepeatWorksRegistration(bool sdkFirst)
    {
        using var configuration = new ConfigurationManager();
        configuration["EventStore:Processes:MaxEventBytes"] = " ";
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration);
        if (sdkFirst)
        {
            services.AddEventStoreProcesses<WorksProcessSourceCatalog, WorksProcessTranslator>();
            int countBefore = services.Count;
            Should.Throw<InvalidOperationException>(() => services.AddWorksReminderAndCascadeRecovery(configuration))
                .Message.ShouldContain("Register Works recovery before EventStore processes");
            services.Count.ShouldBe(countBefore);
            return;
        }

        services.AddWorksReminderAndCascadeRecovery(configuration);
        services.AddWorksReminderAndCascadeRecovery(configuration);
        using ServiceProvider provider = services.BuildServiceProvider();
        var configurators = provider.GetServices<IConfigureOptions<EventStoreProcessOptions>>().ToArray();
        configurators.Length.ShouldBe(2);
        provider.GetServices<IConfigureOptions<EventStoreProcessOptions>>().ShouldBe(configurators);
        provider.GetRequiredService<IOptions<EventStoreProcessOptions>>().Value.MaxEventBytes.ShouldBe(1536 * 1024);
    }

    /// <summary>Empty or whitespace overrides on Works-defaulted process limits fall back to Works defaults without failing validation.</summary>
    [Theory]
    [InlineData("", "")]
    [InlineData("  ", "  ")]
    [InlineData("", null)]
    [InlineData(null, "")]
    public void ProcessRecoveryTreatsBlankEffectsAndQuantumOverridesAsWorksDefaults(
        string? configuredEffects, string? configuredQuantum)
    {
        using var configuration = new ConfigurationManager();
        if (configuredEffects is not null)
            configuration["EventStore:Processes:MaxEffectsPerEnvelope"] = configuredEffects;
        if (configuredQuantum is not null)
            configuration["EventStore:Processes:SourceServiceQuantum"] = configuredQuantum;

        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddWorksReminderAndCascadeRecovery(configuration);
        using ServiceProvider provider = services.BuildServiceProvider();
        EventStoreProcessOptions options = provider.GetRequiredService<IOptions<EventStoreProcessOptions>>().Value;
        options.MaxEffectsPerEnvelope.ShouldBe(5);
        options.SourceServiceQuantum.ShouldBe(TimeSpan.FromSeconds(15));
        options.MaxEventBytes.ShouldBe(1536 * 1024);
    }

    /// <summary>Preceding host options survive missing or blank settings, while explicit settings still override them.</summary>
    [Theory]
    [InlineData(null, null, null, 327680, 3, 10)]
    [InlineData(" ", "", "  ", 327680, 3, 10)]
    [InlineData("524288", "4", "00:00:14", 524288, 4, 14)]
    public void ProcessRecoveryKeepsProgrammaticOptionsUnlessConfigurationExplicitlyOverridesThem(
        string? configuredBytes, string? configuredEffects, string? configuredQuantum,
        int expectedBytes, int expectedEffects, int expectedQuantumSeconds)
    {
        using var configuration = new ConfigurationManager();
        if (configuredBytes is not null)
            configuration["EventStore:Processes:MaxEventBytes"] = configuredBytes;
        if (configuredEffects is not null)
            configuration["EventStore:Processes:MaxEffectsPerEnvelope"] = configuredEffects;
        if (configuredQuantum is not null)
            configuration["EventStore:Processes:SourceServiceQuantum"] = configuredQuantum;

        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration);
        services.Configure<EventStoreProcessOptions>(options =>
        {
            options.MaxEventBytes = 327680;
            options.MaxEffectsPerEnvelope = 3;
            options.SourceServiceQuantum = TimeSpan.FromSeconds(10);
        });
        services.AddWorksReminderAndCascadeRecovery(configuration);
        using ServiceProvider provider = services.BuildServiceProvider();

        EventStoreProcessOptions options = provider.GetRequiredService<IOptions<EventStoreProcessOptions>>().Value;
        options.MaxEventBytes.ShouldBe(expectedBytes);
        options.MaxEffectsPerEnvelope.ShouldBe(expectedEffects);
        options.SourceServiceQuantum.ShouldBe(TimeSpan.FromSeconds(expectedQuantumSeconds));
    }

    /// <summary>Filtering uses the enumerated values rather than a key read from a previous configuration version.</summary>
    [Fact]
    public void ProcessRecoveryFiltersAndBindsTheSameEffectiveConfigurationView()
    {
        const string sectionName = EventStoreProcessOptions.SectionName;
        const string limitName = nameof(EventStoreProcessOptions.MaxEventBytes);
        using var configuration = new ConfigurationManager();
        configuration[$"{sectionName}:{limitName}"] = "524288";
        IConfigurationSection effectiveSection = configuration.GetSection(sectionName);
        IConfigurationSection section = Substitute.For<IConfigurationSection>();
        section.Path.Returns(effectiveSection.Path);
        // Model a reload between a direct key read and enumerating the effective children.
        section[limitName].Returns(" ");
        section.GetChildren().Returns(effectiveSection.GetChildren());
        IConfiguration hostConfiguration = Substitute.For<IConfiguration>();
        hostConfiguration.GetSection(sectionName).Returns(section);
        var services = new ServiceCollection();
        services.AddSingleton(hostConfiguration);
        services.AddWorksReminderAndCascadeRecovery(configuration);
        using ServiceProvider provider = services.BuildServiceProvider();

        provider.GetRequiredService<IOptionsFactory<EventStoreProcessOptions>>().Create(Options.DefaultName)
            .MaxEventBytes.ShouldBe(524288);
    }

    /// <summary>A blank setting receives its Works default without discarding explicit sibling limits.</summary>
    [Theory]
    [InlineData(" ", "4", "00:00:14.500", 1536 * 1024, 4, 14500)]
    [InlineData("262144", "", "00:00:14.500", 262144, 5, 14500)]
    [InlineData("262144", "4", " ", 262144, 4, 15000)]
    public void ProcessRecoveryRetainsExplicitSiblingOverrides(
        string envelopeBytes, string effects, string quantum, int expectedBytes, int expectedEffects, int expectedMilliseconds)
    {
        using var configuration = new ConfigurationManager();
        configuration["EventStore:Processes:MaxEventBytes"] = envelopeBytes;
        configuration["EventStore:Processes:MaxEffectsPerEnvelope"] = effects;
        configuration["EventStore:Processes:SourceServiceQuantum"] = quantum;
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddWorksReminderAndCascadeRecovery(configuration);
        using ServiceProvider provider = services.BuildServiceProvider();

        EventStoreProcessOptions options = provider.GetRequiredService<IOptions<EventStoreProcessOptions>>().Value;
        options.MaxEventBytes.ShouldBe(expectedBytes);
        options.MaxEffectsPerEnvelope.ShouldBe(expectedEffects);
        options.SourceServiceQuantum.ShouldBe(TimeSpan.FromMilliseconds(expectedMilliseconds));
    }

    /// <summary>A malformed nonblank override fails SDK options binding instead of silently using the default.</summary>
    [Fact]
    public void ProcessRecoveryRejectsMalformedEnvelopeByteLimit()
    {
        using var configuration = new ConfigurationManager();
        configuration["EventStore:Processes:MaxEventBytes"] = "not-a-number";
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddWorksReminderAndCascadeRecovery(configuration);
        using ServiceProvider provider = services.BuildServiceProvider();
        Should.Throw<InvalidOperationException>(() => _ = provider.GetRequiredService<IOptions<EventStoreProcessOptions>>().Value);
    }

    [Theory]
    [InlineData("missing-obligation")]
    [InlineData("cross-tenant-parent")]
    [InlineData("over-limit-obligation")]
    public async Task CommittedRejectionThenCreateUsesEnvelopeCanonicalSequencing(string rejectionLedgerName)
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        var stateManager = new InMemoryStateManager();
        var persister = new EventPersister(
            stateManager,
            Substitute.For<ILogger<EventPersister>>(),
            new NoOpEventPayloadProtectionService());
        var reader = new EventStreamReader(stateManager, Substitute.For<ILogger<EventStreamReader>>());

        CreateWorkItem rejectedCommand = RejectedCreate(rejectionLedgerName);
        DomainResult rejectionResult = await ProcessAsync(rejectedCommand, "01ARZ3NDEKTSV4RRFFQ69G5FAV", currentStream: null);

        rejectionResult.IsRejection.ShouldBeTrue();
        IRejectionEvent rejection = rejectionResult.Events.Single().ShouldBeAssignableTo<IRejectionEvent>();
        AssertLedgerEvidence(rejectionLedgerName, rejection);

        _ = await persister.PersistEventsAsync(
            Identity,
            AggregateType,
            CommandFor(rejectedCommand, "01ARZ3NDEKTSV4RRFFQ69G5FAV"),
            rejectionResult,
            DomainServiceVersion,
            cancellationToken);
        await stateManager.SaveStateAsync(cancellationToken);

        stateManager.CommittedState.ShouldContainKey($"{Identity.EventStreamKeyPrefix}1");
        RehydrationResult rejectionOnlyStream = (await reader.RehydrateAsync(Identity, snapshot: null, cancellationToken)).ShouldNotBeNull();
        rejectionOnlyStream.Events.Select(static envelope => envelope.SequenceNumber).ShouldBe([1L]);

        AggregateReconstructionResult rejectionOnlyReplay = Replay(rejectionOnlyStream, includeTimeline: true);
        rejectionOnlyReplay.Status.ShouldBe(AggregateReconstructionStatus.Succeeded);
        rejectionOnlyReplay.LastAppliedSequenceNumber.ShouldBe(1);
        IReadOnlyList<AggregateReconstructionTimelineEntry> rejectionTimeline = rejectionOnlyReplay.Timeline.ShouldNotBeNull();
        rejectionTimeline.Count.ShouldBe(1);
        rejectionTimeline[0].SequenceNumber.ShouldBe(1);
        AssertUnknownStateIsUnchanged(rejectionTimeline[0].StateJson);
        AssertUnknownStateIsUnchanged(rejectionOnlyReplay.StateJson);

        string paddedObligation = PaddedBoundaryObligation('p');
        var acceptedCommand = new CreateWorkItem(Tenant, Item, paddedObligation);
        var aggregate = new WorkItemEventStoreAggregate();
        DomainResult createResult = await aggregate.ProcessAsync(
            CommandFor(acceptedCommand, "01ARZ3NDEKTSV4RRFFQ69G5FAW"),
            ToDomainServiceCurrentState(rejectionOnlyStream), cancellationToken);
        WorkItemCreated created = createResult.Events.Single().ShouldBeOfType<WorkItemCreated>();
        created.Sequence.ShouldBe(1);

        _ = await persister.PersistEventsAsync(
            Identity,
            AggregateType,
            CommandFor(acceptedCommand, "01ARZ3NDEKTSV4RRFFQ69G5FAW"),
            createResult,
            DomainServiceVersion,
            cancellationToken);
        await stateManager.SaveStateAsync(cancellationToken);

        stateManager.CommittedState.ShouldContainKey($"{Identity.EventStreamKeyPrefix}2");
        RehydrationResult committedStream = (await reader.RehydrateAsync(Identity, snapshot: null, cancellationToken)).ShouldNotBeNull();
        committedStream.Events.Select(static envelope => envelope.SequenceNumber).ShouldBe([1L, 2L]);

        StoredEventEnvelope persistedRejection = committedStream.Events[0];
        StoredEventEnvelope persistedCreate = committedStream.Events[1];
        persistedRejection.EventTypeName.ShouldContain(rejection.GetType().Name);
        persistedCreate.EventTypeName.ShouldContain(nameof(WorkItemCreated));
        byte[] expectedRejectionPayload = JsonSerializer.SerializeToUtf8Bytes(rejection, rejection.GetType());
        persistedRejection.Payload.ShouldBe(expectedRejectionPayload);
        using JsonDocument rejectionJson = JsonDocument.Parse(persistedRejection.Payload);
        rejectionJson.RootElement.GetRawText().ShouldNotContain(OversizedObligationSentinel, Case.Insensitive);
        IRejectionEvent persistedRejectionPayload = JsonSerializer
            .Deserialize(persistedRejection.Payload, rejection.GetType(), JsonOptions)
            .ShouldNotBeNull()
            .ShouldBeAssignableTo<IRejectionEvent>();
        persistedRejectionPayload.ShouldBe(rejection);
        AssertLedgerEvidence(rejectionLedgerName, persistedRejectionPayload);
        WorkItemCreated persistedCreated = JsonSerializer.Deserialize<WorkItemCreated>(persistedCreate.Payload, JsonOptions)
            .ShouldNotBeNull();
        persistedCreated.Sequence.ShouldBe(1);
        persistedCreated.Obligation.Description.ShouldBe(paddedObligation);

        AggregateReconstructionResult completedReplay = Replay(committedStream, includeTimeline: true);
        completedReplay.Status.ShouldBe(AggregateReconstructionStatus.Succeeded);
        completedReplay.LastAppliedSequenceNumber.ShouldBe(2);
        IReadOnlyList<AggregateReconstructionTimelineEntry> completedTimeline = completedReplay.Timeline.ShouldNotBeNull();
        completedTimeline.Select(static entry => entry.SequenceNumber).ShouldBe([1L, 2L]);
        AssertState(completedTimeline[0].StateJson, WorkItemStatus.Unknown, expectedPayloadOrdinal: 0);
        AssertState(completedTimeline[1].StateJson, WorkItemStatus.Created, expectedPayloadOrdinal: 1);
        AssertState(completedReplay.StateJson, WorkItemStatus.Created, expectedPayloadOrdinal: 1, expectedObligation: paddedObligation);
        AssertNoPersistedObligation(
            stateManager, CommandFor(rejectedCommand, "01ARZ3NDEKTSV4RRFFQ69G5FAV"), persistedRejection, completedReplay);
    }

    [Fact]
    public async Task SnapshotAfterRejectionRehydratesAtCurrentSequenceWithoutTail()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        var stateManager = new InMemoryStateManager();
        var persister = new EventPersister(
            stateManager,
            Substitute.For<ILogger<EventPersister>>(),
            new NoOpEventPayloadProtectionService());
        var reader = new EventStreamReader(stateManager, Substitute.For<ILogger<EventStreamReader>>());

        var rejectedCommand = new CreateWorkItem(Tenant, Item, Obligation: null);
        DomainResult rejectionResult = await ProcessAsync(
            rejectedCommand,
            "01ARZ3NDEKTSV4RRFFQ69G5FB0",
            currentStream: null);
        rejectionResult.IsRejection.ShouldBeTrue();
        await CommitAsync(
            stateManager,
            persister,
            rejectedCommand,
            "01ARZ3NDEKTSV4RRFFQ69G5FB0",
            rejectionResult,
            cancellationToken);

        RehydrationResult rejectionStream = (await reader.RehydrateAsync(Identity, snapshot: null, cancellationToken)).ShouldNotBeNull();
        AggregateReconstructionResult rejectionReplay = Replay(rejectionStream, includeTimeline: true);
        AssertUnknownStateIsUnchanged(rejectionReplay.StateJson);

        var snapshotState = new WorkItemState();
        ApplyByConvention(snapshotState, rejectionResult.Events.Single().ShouldBeAssignableTo<IRejectionEvent>());
        SerializeState(snapshotState).ShouldBe(rejectionReplay.StateJson);
        // Persisted snapshots carry folded JSON, as required by the corrected SDK reader.
        JsonElement snapshotDocument = JsonSerializer.SerializeToElement(snapshotState, JsonOptions);
        var rejectionPositionSnapshot = new SnapshotRecord(
            SequenceNumber: 1,
            State: snapshotDocument,
            CreatedAt: SnapshotCreatedAt,
            Domain: Domain,
            AggregateId: Item.Value,
            TenantId: Tenant.Value);

        RehydrationResult snapshotBacked = (await reader.RehydrateAsync(Identity, rejectionPositionSnapshot, cancellationToken)).ShouldNotBeNull();
        snapshotBacked.Events.ShouldBeEmpty();
        snapshotBacked.LastSnapshotSequence.ShouldBe(1);
        snapshotBacked.CurrentSequence.ShouldBe(1);
        snapshotBacked.SnapshotState.ShouldBeOfType<JsonElement>().GetRawText().ShouldBe(snapshotDocument.GetRawText());

        var acceptedCommand = new CreateWorkItem(Tenant, Item, "Create through a rejection-position snapshot");
        DomainResult createResult = await ProcessAsync(
            acceptedCommand,
            "01ARZ3NDEKTSV4RRFFQ69G5FB1",
            snapshotBacked);
        createResult.Events.Single().ShouldBeOfType<WorkItemCreated>().Sequence.ShouldBe(1);
        await CommitAsync(
            stateManager,
            persister,
            acceptedCommand,
            "01ARZ3NDEKTSV4RRFFQ69G5FB1",
            createResult,
            cancellationToken);

        RehydrationResult committed = (await reader.RehydrateAsync(Identity, snapshot: null, cancellationToken)).ShouldNotBeNull();
        committed.Events.Select(static envelope => envelope.SequenceNumber).ShouldBe([1L, 2L]);
        AggregateReconstructionResult completedReplay = Replay(committed, includeTimeline: true);
        AssertState(completedReplay.StateJson, WorkItemStatus.Created, expectedPayloadOrdinal: 1);

        // Everything above is also satisfied by a rehydration that DROPS the snapshot: the
        // rejection-position snapshot state is byte-identical to a default WorkItemState, and the
        // pinned rehydrator maps a missing snapshot with no tail to a null state, from which the
        // aggregate reads the same Unknown status and the same next ordinal 1. One more command is
        // therefore driven through a snapshot carrying ESTABLISHED state, where dropping the snapshot
        // flips the outcome from rejection to success.
        var createPositionSnapshot = new SnapshotRecord(
            SequenceNumber: 2,
            State: JsonSerializer.SerializeToElement(PopulatedState(), JsonOptions),
            CreatedAt: SnapshotCreatedAt,
            Domain: Domain,
            AggregateId: Item.Value,
            TenantId: Tenant.Value);

        RehydrationResult establishedSnapshot =
            (await reader.RehydrateAsync(Identity, createPositionSnapshot, cancellationToken)).ShouldNotBeNull();
        establishedSnapshot.Events.ShouldBeEmpty();
        establishedSnapshot.LastSnapshotSequence.ShouldBe(2);
        establishedSnapshot.CurrentSequence.ShouldBe(2);

        DomainResult duplicateCreate = await ProcessAsync(
            new CreateWorkItem(Tenant, Item, "Duplicate create through an established-state snapshot"),
            "01ARZ3NDEKTSV4RRFFQ69G5FB8",
            establishedSnapshot);
        duplicateCreate.IsRejection.ShouldBeTrue(
            "A create handled through a Created-state snapshot must reject; accepting it would mean the "
            + "snapshot state never reached the aggregate and the snapshot-backed path proves nothing.");
        duplicateCreate.Events
            .Single()
            .ShouldBeOfType<WorkItemTransitionRejected>()
            .FromStatus.ShouldBe(WorkItemStatus.Created);
    }

    [Theory]
    [InlineData("invalid-transition", false)]
    [InlineData("over-limit-obligation", false)]
    [InlineData("over-limit-obligation", true)]
    [InlineData("missing-obligation", false)]
    [InlineData("missing-obligation", true)]
    public async Task MidStreamRejectionAdvancesEnvelopeButNotPayloadOrdinal(string rejectionKind, bool suspendParent)
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        var stateManager = new InMemoryStateManager();
        var persister = new EventPersister(
            stateManager,
            Substitute.For<ILogger<EventPersister>>(),
            new NoOpEventPayloadProtectionService());
        var reader = new EventStreamReader(stateManager, Substitute.For<ILogger<EventStreamReader>>());

        string paddedParentObligation = PaddedBoundaryObligation('p');
        string paddedChildObligation = PaddedBoundaryObligation('c');
        var create = new CreateWorkItem(Tenant, Item, paddedParentObligation);
        await CommitNextAsync(create, "01ARZ3NDEKTSV4RRFFQ69G5FB2").ConfigureAwait(true);
        if (suspendParent)
        {
            await CommitNextAsync(new AssignWorkItem(Tenant, Item, WorkItemV1Catalog.Binding),
                "01ARZ3NDEKTSV4RRFFQ69G5FB9").ConfigureAwait(true);
            await CommitNextAsync(new ClaimWorkItem(Tenant, Item, WorkItemV1Catalog.Binding),
                "01ARZ3NDEKTSV4RRFFQ69G5FBA").ConfigureAwait(true);
        }

        WorkItemStatus from = suspendParent ? WorkItemStatus.InProgress : WorkItemStatus.Created;
        long beforeRejection = suspendParent ? 3 : 1;
        var child = new WorkItemId("child-midstream-obligation");
        (object Command, IRejectionEvent Expected) rejection = rejectionKind switch
        {
            "invalid-transition" => (new CompleteWorkItem(Tenant, Item), new WorkItemTransitionRejected(Tenant, Item, from, "Complete")),
            "over-limit-obligation" => (new SpawnChild(Tenant, Item, child, OversizedObligation(), SuspendParentUntilChildCompletes: suspendParent),
                new WorkItemTransitionRejected(Tenant, Item, from, nameof(SpawnChild))),
            "missing-obligation" => (new SpawnChild(Tenant, Item, child, "\t\r\n", SuspendParentUntilChildCompletes: suspendParent),
                new WorkItemCannotBeCreatedWithoutObligation(Tenant, child)),
            _ => throw new ArgumentOutOfRangeException(nameof(rejectionKind)),
        };

        var (rejectedCommand, expectedRejection) = rejection;
        const string rejectedMessageId = "01ARZ3NDEKTSV4RRFFQ69G5FB3";
        DomainResult rejectionResult = await CommitNextAsync(rejectedCommand, rejectedMessageId).ConfigureAwait(true);
        rejectionResult.IsRejection.ShouldBeTrue();
        rejectionResult.Events.ShouldHaveSingleItem().ShouldBe(expectedRejection);

        // The next successful act gets the next Works ordinal, despite the rejection envelope.
        bool assignAfterRejection = rejectionKind == "invalid-transition";
        object nextCommand = assignAfterRejection
            ? new AssignWorkItem(Tenant, Item, WorkItemV1Catalog.Binding)
            : new SpawnChild(Tenant, Item, child, paddedChildObligation, SuspendParentUntilChildCompletes: suspendParent);
        WorkItemStatus finalStatus = assignAfterRejection
            ? WorkItemStatus.Assigned
            : suspendParent ? WorkItemStatus.Suspended : from;
        int acceptedCount = suspendParent ? 2 : 1;
        long finalOrdinal = beforeRejection + acceptedCount;
        DomainResult accepted = await CommitNextAsync(nextCommand, "01ARZ3NDEKTSV4RRFFQ69G5FB4").ConfigureAwait(true);
        accepted.IsSuccess.ShouldBeTrue();
        if (assignAfterRejection)
        {
            accepted.Events.ShouldHaveSingleItem().ShouldBeOfType<WorkItemAssigned>().Sequence.ShouldBe(beforeRejection + 1);
        }
        else
        {
            accepted.Events.Count.ShouldBe(acceptedCount);
            accepted.Events[0].ShouldBeOfType<ChildSpawned>().Sequence.ShouldBe(beforeRejection + 1);
            if (suspendParent)
            {
                WorkItemSuspended suspension = accepted.Events[1].ShouldBeOfType<WorkItemSuspended>();
                suspension.Sequence.ShouldBe(finalOrdinal);
                suspension.AwaitConditions.ShouldBe([AwaitCondition.ChildCompleted(child)]);
            }
        }

        RehydrationResult committed = (await reader.RehydrateAsync(Identity, snapshot: null, cancellationToken)).ShouldNotBeNull();
        long[] envelopePositions = [.. Enumerable.Range(1, (int)finalOrdinal + 1).Select(position => (long)position)];
        committed.Events.Select(static envelope => envelope.SequenceNumber).ShouldBe(envelopePositions);
        int rejectionIndex = (int)beforeRejection;
        StoredEventEnvelope persistedRejection = committed.Events[rejectionIndex];
        persistedRejection.EventTypeName.ShouldContain(expectedRejection.GetType().Name);
        persistedRejection.Payload.ShouldBe(JsonSerializer.SerializeToUtf8Bytes(expectedRejection, expectedRejection.GetType()));
        JsonSerializer.Deserialize<WorkItemCreated>(committed.Events[0].Payload, JsonOptions)
            .ShouldNotBeNull().Obligation.Description.ShouldBe(paddedParentObligation);
        if (assignAfterRejection)
        {
            JsonSerializer.Deserialize<WorkItemAssigned>(committed.Events[^1].Payload, JsonOptions)
                .ShouldNotBeNull().Sequence.ShouldBe(beforeRejection + 1);
        }
        else
        {
            ChildSpawned persistedSpawn = JsonSerializer.Deserialize<ChildSpawned>(
                committed.Events[rejectionIndex + 1].Payload, JsonOptions).ShouldNotBeNull();
            persistedSpawn.Sequence.ShouldBe(beforeRejection + 1);
            persistedSpawn.Obligation.Description.ShouldBe(paddedChildObligation);
            if (suspendParent)
            {
                WorkItemSuspended suspension = JsonSerializer.Deserialize<WorkItemSuspended>(committed.Events[^1].Payload, JsonOptions)
                    .ShouldNotBeNull();
                suspension.Sequence.ShouldBe(finalOrdinal);
                suspension.AwaitConditions.ShouldBe([AwaitCondition.ChildCompleted(child)]);
            }
        }

        AggregateReconstructionResult replay = Replay(committed, includeTimeline: true);
        replay.Status.ShouldBe(AggregateReconstructionStatus.Succeeded);
        IReadOnlyList<AggregateReconstructionTimelineEntry> timeline = replay.Timeline.ShouldNotBeNull();
        timeline.Select(static entry => entry.SequenceNumber).ShouldBe(envelopePositions);
        AssertState(timeline[rejectionIndex - 1].StateJson, from, expectedPayloadOrdinal: beforeRejection);
        AssertState(timeline[rejectionIndex].StateJson, from, expectedPayloadOrdinal: beforeRejection);
        timeline[rejectionIndex].StateJson.ShouldBe(timeline[rejectionIndex - 1].StateJson);
        AssertState(timeline[^1].StateJson, finalStatus, expectedPayloadOrdinal: finalOrdinal);
        AssertState(replay.StateJson, finalStatus, expectedPayloadOrdinal: finalOrdinal, expectedObligation: paddedParentObligation);
        if (suspendParent)
        {
            using JsonDocument finalState = JsonDocument.Parse(replay.StateJson.ShouldNotBeNull());
            finalState.RootElement.GetProperty("awaitConditions").Deserialize<AwaitCondition[]>(JsonOptions)
                .ShouldNotBeNull().ShouldBe([AwaitCondition.ChildCompleted(child)]);
        }
        AssertNoPersistedObligation(stateManager, CommandFor(rejectedCommand, rejectedMessageId), persistedRejection, replay);

        async Task<DomainResult> CommitNextAsync(object command, string messageId)
        {
            RehydrationResult? currentStream = await reader.RehydrateAsync(Identity, snapshot: null, cancellationToken)
                .ConfigureAwait(false);
            DomainResult result = await ProcessAsync(command, messageId, currentStream).ConfigureAwait(false);
            await CommitAsync(stateManager, persister, command, messageId, result, cancellationToken).ConfigureAwait(false);
            return result;
        }
    }

    private static void AssertNoPersistedObligation(
        InMemoryStateManager store,
        CommandEnvelope rejectedCommand,
        StoredEventEnvelope persistedRejection,
        AggregateReconstructionResult replay)
    {
        using JsonDocument payload = JsonDocument.Parse(persistedRejection.Payload);
        string encodedCommand = Convert.ToBase64String(rejectedCommand.Payload);
        using JsonDocument command = JsonDocument.Parse(rejectedCommand.Payload);
        string? encodedObligation = command.RootElement.TryGetProperty(nameof(CreateWorkItem.Obligation), out JsonElement obligation)
            && obligation.ValueKind == JsonValueKind.String
            && obligation.GetString() is { } text
            && WorkItemObligationPolicy.ExceedsMaxLength(text)
            ? Convert.ToBase64String(Encoding.UTF8.GetBytes(text))
            : null;
        AssertBounded(payload.RootElement.GetRawText());
        AssertBounded(JsonSerializer.Serialize(persistedRejection, JsonOptions));
        AssertBounded(replay.StateJson);
        foreach (AggregateReconstructionTimelineEntry entry in replay.Timeline.ShouldNotBeNull())
        {
            AssertBounded(entry.StateJson);
        }

        foreach (var (key, value) in store.CommittedState)
        {
            AssertBounded(key);
            AssertBounded(JsonSerializer.Serialize(value, value.GetType(), JsonOptions));
        }

        void AssertBounded(string? json)
        {
            json?.ShouldNotContain(OversizedObligationSentinel, Case.Insensitive);
            json?.ShouldNotContain(encodedCommand, Case.Sensitive);
            if (encodedObligation is not null)
            {
                json?.ShouldNotContain(encodedObligation, Case.Sensitive);
            }
        }
    }

    [Fact]
    public async Task RepeatedPreCreateRejectionsPreserveIndependentEvidenceBeforeCreate()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        var stateManager = new InMemoryStateManager();
        var persister = new EventPersister(
            stateManager,
            Substitute.For<ILogger<EventPersister>>(),
            new NoOpEventPayloadProtectionService());
        var reader = new EventStreamReader(stateManager, Substitute.For<ILogger<EventStreamReader>>());

        CreateWorkItem missingObligation = RejectedCreate("missing-obligation");
        DomainResult firstRejection = await ProcessAsync(missingObligation, "01ARZ3NDEKTSV4RRFFQ69G5FB5", currentStream: null);
        await CommitAsync(
            stateManager,
            persister,
            missingObligation,
            "01ARZ3NDEKTSV4RRFFQ69G5FB5",
            firstRejection,
            cancellationToken);

        RehydrationResult afterFirst = (await reader.RehydrateAsync(Identity, snapshot: null, cancellationToken)).ShouldNotBeNull();
        CreateWorkItem crossTenantParent = RejectedCreate("cross-tenant-parent");
        DomainResult secondRejection = await ProcessAsync(crossTenantParent, "01ARZ3NDEKTSV4RRFFQ69G5FB6", afterFirst);
        await CommitAsync(
            stateManager,
            persister,
            crossTenantParent,
            "01ARZ3NDEKTSV4RRFFQ69G5FB6",
            secondRejection,
            cancellationToken);

        RehydrationResult afterSecond = (await reader.RehydrateAsync(Identity, snapshot: null, cancellationToken)).ShouldNotBeNull();
        var create = new CreateWorkItem(Tenant, Item, "Create after two persisted rejections");
        DomainResult createResult = await ProcessAsync(create, "01ARZ3NDEKTSV4RRFFQ69G5FB7", afterSecond);
        createResult.Events.Single().ShouldBeOfType<WorkItemCreated>().Sequence.ShouldBe(1);
        await CommitAsync(stateManager, persister, create, "01ARZ3NDEKTSV4RRFFQ69G5FB7", createResult, cancellationToken);

        RehydrationResult committed = (await reader.RehydrateAsync(Identity, snapshot: null, cancellationToken)).ShouldNotBeNull();
        committed.Events.Select(static envelope => envelope.SequenceNumber).ShouldBe([1L, 2L, 3L]);
        WorkItemCannotBeCreatedWithoutObligation persistedFirst = JsonSerializer
            .Deserialize<WorkItemCannotBeCreatedWithoutObligation>(committed.Events[0].Payload, JsonOptions)
            .ShouldNotBeNull();
        persistedFirst.ShouldBe(firstRejection.Events.Single());
        WorkItemCannotReferenceParentFromAnotherTenant persistedSecond = JsonSerializer
            .Deserialize<WorkItemCannotReferenceParentFromAnotherTenant>(committed.Events[1].Payload, JsonOptions)
            .ShouldNotBeNull();
        persistedSecond.ShouldBe(secondRejection.Events.Single());
        persistedSecond.Parent.ShouldBe(new ParentWorkItemReference(new TenantId("tenant-beta"), new WorkItemId("parent-001")));

        AggregateReconstructionResult replay = Replay(committed, includeTimeline: true);
        IReadOnlyList<AggregateReconstructionTimelineEntry> timeline = replay.Timeline.ShouldNotBeNull();
        AssertState(timeline[0].StateJson, WorkItemStatus.Unknown, expectedPayloadOrdinal: 0);
        AssertState(timeline[1].StateJson, WorkItemStatus.Unknown, expectedPayloadOrdinal: 0);
        AssertState(timeline[2].StateJson, WorkItemStatus.Created, expectedPayloadOrdinal: 1);
    }

    [Fact]
    public void EveryV1RejectionApplyAndReplayPathIsANoOpForUnknownAndPopulatedState()
    {
        foreach (IRejectionEvent rejection in WorkItemDurableCatalog.SamplesFor<IRejectionEvent>(WorkItemDurableCatalog.Rejections))
        {
            var unknown = new WorkItemState();
            string unknownBefore = SerializeState(unknown);
            ApplyByConvention(unknown, rejection);
            SerializeState(unknown).ShouldBe(unknownBefore);
            unknown.AggregateIdentity.ShouldBeNull();

            WorkItemState populated = PopulatedState();
            string populatedBefore = SerializeState(populated);
            ApplyByConvention(populated, rejection);
            SerializeState(populated).ShouldBe(populatedBefore);

            AggregateReconstructionResult unknownReplay = ReplayPayloads([rejection]);
            unknownReplay.Status.ShouldBe(AggregateReconstructionStatus.Succeeded);
            unknownReplay.LastAppliedSequenceNumber.ShouldBe(1);
            AssertUnknownStateIsUnchanged(unknownReplay.StateJson);

            AggregateReconstructionResult populatedReplay = ReplayPayloads([CreatedPayload(), rejection]);
            populatedReplay.Status.ShouldBe(AggregateReconstructionStatus.Succeeded);
            populatedReplay.LastAppliedSequenceNumber.ShouldBe(2);
            IReadOnlyList<AggregateReconstructionTimelineEntry> timeline = populatedReplay.Timeline.ShouldNotBeNull();
            timeline.Count.ShouldBe(2);
            timeline[1].StateJson.ShouldBe(timeline[0].StateJson);
            AssertState(populatedReplay.StateJson, WorkItemStatus.Created, expectedPayloadOrdinal: 1);
        }
    }

    private static CreateWorkItem RejectedCreate(string rejectionLedgerName)
        => rejectionLedgerName switch
        {
            "missing-obligation" => new CreateWorkItem(Tenant, Item, Obligation: null),
            "over-limit-obligation" => new CreateWorkItem(Tenant, Item, OversizedObligation()),
            "cross-tenant-parent" => new CreateWorkItem(
                Tenant,
                Item,
                "Rejected foreign parent",
                Parent: new ParentWorkItemReference(new TenantId("tenant-beta"), new WorkItemId("parent-001"))),
            _ => throw new ArgumentOutOfRangeException(nameof(rejectionLedgerName), rejectionLedgerName, "Unknown rejection ledger name."),
        };

    private static void AssertLedgerEvidence(string rejectionLedgerName, IRejectionEvent rejection)
    {
        switch (rejectionLedgerName)
        {
            case "missing-obligation":
                _ = rejection.ShouldBeOfType<WorkItemCannotBeCreatedWithoutObligation>();
                break;
            case "over-limit-obligation":
                rejection.ShouldBe(new WorkItemTransitionRejected(Tenant, Item, WorkItemStatus.Unknown, nameof(CreateWorkItem)));
                break;
            case "cross-tenant-parent":
                WorkItemCannotReferenceParentFromAnotherTenant crossTenant =
                    rejection.ShouldBeOfType<WorkItemCannotReferenceParentFromAnotherTenant>();
                crossTenant.Parent.TenantId.ShouldBe(new TenantId("tenant-beta"));
                crossTenant.Parent.WorkItemId.ShouldBe(new WorkItemId("parent-001"));
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(rejectionLedgerName), rejectionLedgerName, "Unknown rejection ledger name.");
        }
    }

    private static string PaddedBoundaryObligation(char content)
        => "\t " + new string(content, WorkItemObligationPolicy.MaxTrimmedLength) + " \r\n";

    private static string OversizedObligation()
        => OversizedObligationSentinel + new string('x', WorkItemObligationPolicy.MaxTrimmedLength + 1 - OversizedObligationSentinel.Length);

    private static CommandEnvelope CommandFor(object command, string messageId)
    {
        // Every Works command carries TenantId/WorkItemId but they share no common interface, so the
        // envelope identity is read off the command by name rather than pinned to the fixture constants:
        // a command aimed at another tenant or work item must not be silently re-addressed to this
        // aggregate by the harness that is supposed to prove addressing.
        PropertyInfo tenantProperty = command.GetType()
            .GetProperty(nameof(CreateWorkItem.TenantId))
            .ShouldNotBeNull();
        PropertyInfo workItemProperty = command.GetType()
            .GetProperty(nameof(CreateWorkItem.WorkItemId))
            .ShouldNotBeNull();

        return new(
            MessageId: messageId,
            TenantId: tenantProperty.GetValue(command).ShouldBeOfType<TenantId>().Value,
            Domain: Domain,
            AggregateId: workItemProperty.GetValue(command).ShouldBeOfType<WorkItemId>().Value,
            CommandType: command.GetType().FullName!,
            Payload: JsonSerializer.SerializeToUtf8Bytes(command, command.GetType()),
            CorrelationId: messageId,
            CausationId: null,
            UserId: "test-user",
            Extensions: null);
    }

    private static Task<DomainResult> ProcessAsync(object command, string messageId, RehydrationResult? currentStream)
    {
        var current = currentStream is null ? null : ToDomainServiceCurrentState(currentStream);
        // Recreate pre-cutover history for sequencing tests. No ordinary child command is admitted by the host.
        return command switch
        {
            SpawnChild legacy => Task.FromResult(WorkItemAggregate.Handle(legacy, DomainStateReplay.Rehydrate<WorkItemState>(current))),
            CreateWorkItem { Parent: not null } legacy => Task.FromResult(WorkItemAggregate.Handle(legacy, DomainStateReplay.Rehydrate<WorkItemState>(current))),
            _ => new WorkItemEventStoreAggregate().ProcessAsync(CommandFor(command, messageId), current),
        };
    }

    private static async Task CommitAsync(
        InMemoryStateManager stateManager,
        EventPersister persister,
        object command,
        string messageId,
        DomainResult result,
        CancellationToken cancellationToken)
    {
        _ = await persister.PersistEventsAsync(
            Identity,
            AggregateType,
            CommandFor(command, messageId),
            result,
            DomainServiceVersion,
            cancellationToken).ConfigureAwait(false);
        await stateManager.SaveStateAsync(cancellationToken).ConfigureAwait(false);
    }

    private static AggregateReconstructionResult Replay(RehydrationResult stream, bool includeTimeline)
        => AggregateReplayer.Replay<WorkItemState>(new AggregateReconstructionRequest(
            TenantId: Tenant.Value,
            Domain: Domain,
            AggregateType: AggregateType,
            AggregateId: Item.Value,
            UpToSequence: stream.CurrentSequence,
            // Deliberately handed to the replayer in DESCENDING envelope order: canonical ordering must come
            // from AggregateReplayer's own sort over envelope SequenceNumber, never from the caller's input
            // order. A single-envelope stream makes the reversal a no-op, so the multi-envelope committed
            // stream is what actually exercises it.
            Events: stream.Events
                .AsEnumerable()
                .Reverse()
                .Select(static envelope => new ReplayEventEnvelope(
                    envelope.SequenceNumber,
                    envelope.EventTypeName,
                    envelope.Payload,
                    envelope.SerializationFormat,
                    envelope.MetadataVersion,
                    envelope.MessageId,
                    envelope.CorrelationId,
                    envelope.CausationId))
                .ToArray(),
            IncludeTimeline: includeTimeline,
            RequestId: "envelope-canonical-sequencing"));

    private static DomainServiceCurrentState ToDomainServiceCurrentState(RehydrationResult stream)
        => new(
            SnapshotState: stream.SnapshotState,
            Events: [.. stream.Events.Select(ToContractEnvelope)],
            LastSnapshotSequence: stream.LastSnapshotSequence,
            CurrentSequence: stream.CurrentSequence);

    private static ContractEventEnvelope ToContractEnvelope(StoredEventEnvelope envelope)
        => new(
            new EventMetadata(
                envelope.MessageId,
                envelope.AggregateId,
                envelope.AggregateType,
                envelope.TenantId,
                envelope.Domain,
                envelope.SequenceNumber,
                envelope.GlobalPosition,
                envelope.Timestamp,
                envelope.CorrelationId,
                envelope.CausationId,
                envelope.UserId,
                envelope.DomainServiceVersion,
                envelope.EventTypeName,
                envelope.MetadataVersion,
                envelope.SerializationFormat),
            envelope.Payload,
            envelope.Extensions is null ? null : new Dictionary<string, string>(envelope.Extensions));

    private static AggregateReconstructionResult ReplayPayloads(IReadOnlyList<IEventPayload> payloads)
        => AggregateReplayer.Replay<WorkItemState>(new AggregateReconstructionRequest(
            TenantId: Tenant.Value,
            Domain: Domain,
            AggregateType: AggregateType,
            AggregateId: Item.Value,
            UpToSequence: payloads.Count,
            Events: [.. payloads.Select((payload, index) => new ReplayEventEnvelope(
                SequenceNumber: index + 1,
                EventTypeName: payload.GetType().FullName ?? payload.GetType().Name,
                Payload: JsonSerializer.SerializeToUtf8Bytes(payload, payload.GetType()),
                SerializationFormat: "json",
                MetadataVersion: 1,
                MessageId: $"01ARZ3NDEKTSV4RRFFQ69G5F{index + 1:D2}",
                CorrelationId: "01ARZ3NDEKTSV4RRFFQ69G5FAV",
                CausationId: "01ARZ3NDEKTSV4RRFFQ69G5FAV"))],
            IncludeTimeline: true,
            RequestId: "all-rejection-no-op-contracts"));

    private static WorkItemCreated CreatedPayload()
        => new(Item.Value, 1, Tenant, Item, new Obligation("Populate state before applying rejection"));

    private static WorkItemState PopulatedState()
    {
        var state = new WorkItemState();
        state.Apply(CreatedPayload());
        return state;
    }

    private static void ApplyByConvention(WorkItemState state, IRejectionEvent rejection)
    {
        MethodInfo apply = typeof(WorkItemState).GetMethod(nameof(WorkItemState.Apply), [rejection.GetType()])
            .ShouldNotBeNull();
        _ = apply.Invoke(state, [rejection]);
    }

    private static string SerializeState(WorkItemState state)
        => JsonSerializer.Serialize(state, EventStorePayloadSerialization.Options);

    private static void AssertUnknownStateIsUnchanged(string? stateJson)
    {
        string actual = stateJson.ShouldNotBeNull();
        actual.ShouldBe(SerializeState(new WorkItemState()));

        using JsonDocument document = JsonDocument.Parse(actual);
        document.RootElement.GetProperty("aggregateIdentity").ValueKind.ShouldBe(JsonValueKind.Null);
        document.RootElement.GetProperty("tenantId").ValueKind.ShouldBe(JsonValueKind.Null);
        document.RootElement.GetProperty("workItemId").ValueKind.ShouldBe(JsonValueKind.Null);
        document.RootElement.GetProperty("status").GetString().ShouldBe(nameof(WorkItemStatus.Unknown));
        document.RootElement.GetProperty("sequence").GetInt64().ShouldBe(0);
    }

    private static void AssertState(
        string? stateJson, WorkItemStatus expectedStatus, long expectedPayloadOrdinal, string? expectedObligation = null)
    {
        using JsonDocument document = JsonDocument.Parse(stateJson.ShouldNotBeNull());
        document.RootElement.GetProperty("status").GetString().ShouldBe(expectedStatus.ToString());
        document.RootElement.GetProperty("sequence").GetInt64().ShouldBe(expectedPayloadOrdinal);
        if (expectedObligation is not null)
        {
            document.RootElement.GetProperty("obligation").GetProperty("description").GetString().ShouldBe(expectedObligation);
        }
    }

}

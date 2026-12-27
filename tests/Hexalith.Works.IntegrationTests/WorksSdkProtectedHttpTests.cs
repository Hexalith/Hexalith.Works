using System.Collections;
using System.Security.Cryptography;
using System.Security.Claims;
using Hexalith.EventStore.Client.Gateway;
using Hexalith.EventStore.Client.Subscriptions;
using Hexalith.EventStore.Client.Reminders;
using Hexalith.EventStore.Client.Effects;
using Hexalith.EventStore.Contracts.Streams;
using Hexalith.EventStore.Client.Processes;
using Hexalith.EventStore.Contracts.Commands;
using Hexalith.EventStore.Contracts.Effects;
using Hexalith.EventStore.Contracts.Reminders;
using Hexalith.EventStore.Contracts.Results;
using Hexalith.EventStore.DomainService;
using Hexalith.Works.Contracts.Commands;
using Hexalith.Works.Contracts.State;
using Hexalith.Works.Recovery;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

using Hexalith.EventStore.Client.Projections;
using Hexalith.EventStore.Contracts.Events;
using Hexalith.EventStore.Contracts.Projections;
using Hexalith.EventStore.Contracts.Queries;
using Dapr.Client;

using Hexalith.EventStore.Contracts.Identity;
using Hexalith.EventStore.Contracts.Security;
using Hexalith.EventStore.Contracts.Serialization;
using Hexalith.EventStore.Server.DomainServices;
using Hexalith.EventStore.Server.Events;
using Hexalith.EventStore.ServiceDefaults.Authentication;
using Hexalith.EventStore.ServiceDefaults.Routing;
using Hexalith.EventStore.Testing.Fakes;
using Hexalith.Parties.Client;
using Hexalith.Parties.Contracts.Models;
using Hexalith.Parties.Contracts.ValueObjects;
using Hexalith.Platform.Works.Runtime;
using Hexalith.Works.Contracts.Events;
using Hexalith.Works.Contracts.Events.Rejections;
using Hexalith.Works.Contracts.Models;
using Hexalith.Works.Contracts.ValueObjects;
using Hexalith.Works.Projections;
using Hexalith.Works.Projections.SharedRebuild;
using Hexalith.Works.Queries;
using Hexalith.Works.Runtime;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

using NSubstitute;
using Shouldly;

namespace Hexalith.Works.IntegrationTests;

/// <summary>Exercises the real SDK-mode HTTP authentication pipeline.</summary>
public sealed class WorksSdkProtectedHttpTests
{
    private const string AppId = "works-sdk-http-test";
    private const string Issuer = "works-sdk-http-issuer";
    private const string ChannelToken = "works-sdk-http-channel-token";
    private const string SigningKey = "works-sdk-http-signing-key-with-32-bytes-minimum";
    private const string Tenant = "tenant-sdk";
    private const string Actor = "01ARZ3NDEKTSV4RRFFQ69G5FAV";
    private const string HumanBearer = "works-sdk-synthetic-human-bearer";

    /// <summary>Protected command ingress returns bounded note refusals and keeps submitted notes out of diagnostics.</summary>
    [Fact]
    public async Task OverLimitActNotesReturnBoundedRejectionsWithoutExposingNotesAsync()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using var logs = new WorksReminderRecoveryLogCapture();
        await using WebApplication app = BuildProtectedHost(new InMemoryReadModelStore(), "http://127.0.0.1:8999",
            settings: ["--Logging:LogLevel:Default=Debug"],
            configure: services => services.AddLogging(builder => builder.AddProvider(logs)));
        await app.StartAsync(ct).ConfigureAwait(true);
        using var client = WorksHttpCatalogFixture.Client(app, Address(app));

        var tenant = new TenantId(Tenant);
        var item = new WorkItemId("bounded-act-notes");
        var hour = new Unit("hour");
        var binding = new ExecutorBinding(new PartyId("executor"), Channel.Mcp, AuthorityLevel.Coordinate);
        var state = new WorkItemState();
        state.Apply(new WorkItemCreated(item.Value, 1, tenant, item, new Obligation("Act-note HTTP proof"), new WorkItemEffort(10m, hour)));
        state.Apply(new WorkItemAssigned(item.Value, 2, tenant, item, binding));
        state.Apply(new WorkItemClaimed(item.Value, 3, tenant, item, binding));

        const string sentinel = "PROTECTED-ACT-NOTE-SENTINEL";
        string note = sentinel + new string('x', WorkItemActNotePolicy.MaxLength + 1 - sentinel.Length);
        (string CommandType, byte[] Payload, IRejectionEvent Expected)[] commands =
        [
            (nameof(ReportProgress), JsonSerializer.SerializeToUtf8Bytes(new ReportProgress(tenant, item, 1m, hour, note)),
                new WorkItemProgressRejected(tenant, item, WorkItemActNotePolicy.TooLongReason)),
            (nameof(ReEstimate), JsonSerializer.SerializeToUtf8Bytes(new ReEstimate(tenant, item, 12m, hour, note)),
                new WorkItemReEstimateRejected(tenant, item, WorkItemActNotePolicy.TooLongReason)),
            (nameof(RescheduleWorkItem), JsonSerializer.SerializeToUtf8Bytes(new RescheduleWorkItem(tenant, item, new WorkItemSchedule(Priority.High), note)),
                new WorkItemTransitionRejected(tenant, item, WorkItemStatus.InProgress, nameof(RescheduleWorkItem))),
        ];

        foreach (var (commandType, payload, expected) in commands)
        {
            var envelope = new CommandEnvelope(Actor, Tenant, "work", item.Value, commandType, payload, Actor, null, Actor, null);
            using HttpRequestMessage request = Request("/process", new DomainServiceRequest(envelope, state),
                channel: true, assertion: Assertion("domain-service:process"));
            using HttpResponseMessage response = await client.SendAsync(request, ct).ConfigureAwait(true);

            response.StatusCode.ShouldBe(HttpStatusCode.OK);
            string body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(true);
            AssertNoNoteEcho(body);
            DomainServiceWireResult result = JsonSerializer.Deserialize<DomainServiceWireResult>(body, EventStorePayloadSerialization.Options)
                .ShouldNotBeNull();
            result.IsRejection.ShouldBeTrue();
            result.ResultPayload.ShouldBeNull();
            result.PostCommandStateJson.ShouldBeNull();
            DomainServiceWireEvent wireEvent = result.Events.ShouldHaveSingleItem();
            wireEvent.EventTypeName.ShouldBe(expected.GetType().FullName);
            using JsonDocument document = JsonDocument.Parse(wireEvent.Payload);
            JsonElement expectedPayload = JsonSerializer.SerializeToElement(expected, expected.GetType());
            JsonElement.DeepEquals(document.RootElement, expectedPayload).ShouldBeTrue();
        }

        await app.StopAsync(ct).ConfigureAwait(true);
        var entries = logs.Entries;
        entries.ShouldContain(entry => entry.Message.Contains("/process", StringComparison.Ordinal));
        foreach (var (_, message, exception, properties, scopeValues) in entries)
        {
            AssertNoNoteEcho(message);
            AssertNoNoteEcho(exception?.ToString());
            foreach (string? rendered in properties.Keys.Cast<object?>()
                .Concat(properties.Values).Concat(scopeValues).SelectMany(LogValueRepresentations))
            {
                AssertNoNoteEcho(rendered);
            }
        }

        void AssertNoNoteEcho(string? value)
        {
            value?.ShouldNotContain(sentinel, Case.Insensitive);
            value?.ShouldNotContain(Convert.ToBase64String(Encoding.UTF8.GetBytes(note)), Case.Sensitive);
            foreach (var (_, payload, _) in commands)
            {
                value?.ShouldNotContain(Convert.ToBase64String(payload), Case.Sensitive);
            }
        }
    }

    /// <summary>Protected command ingress returns bounded obligation refusals and keeps submitted obligations out of responses and logs.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OverLimitObligationsReturnBoundedRejectionsWithoutExposingObligationsAsync(bool createWithLeadingPadding)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using var logs = new WorksReminderRecoveryLogCapture();
        IEndpointRouteBuilder? routeBuilder = null;
        await using WebApplication app = BuildProtectedHost(new InMemoryReadModelStore(), "http://127.0.0.1:8999",
            settings: ["--Logging:LogLevel:Default=Debug"],
            configure: services =>
            {
                services.AddWorksPlatformHosting().AddLogging(builder => builder.AddProvider(logs));
                // The startup filter wraps the application pipeline. Capture the SDK routes from their owning builder.
                WorksHttpCatalogFixture.Register(services, AppId,
                    captureEndpoints: () => routeBuilder.ShouldNotBeNull().DataSources.SelectMany(source => source.Endpoints).ToArray());
            });
        routeBuilder = app;
        await app.StartAsync(ct).ConfigureAwait(true);
        using var client = WorksHttpCatalogFixture.Client(app, Address(app));

        var tenant = new TenantId(Tenant);
        var createItem = new WorkItemId("bounded-obligation-create");
        var acceptedItem = new WorkItemId("bounded-obligation-accepted");
        var mismatchItem = new WorkItemId("bounded-obligation-mismatch");
        var parentItem = new WorkItemId("bounded-obligation-parent");
        var childItem = new WorkItemId("bounded-obligation-child");
        var parentState = new WorkItemState();
        const string parentSentinel = "PROTECTED-EXISTING-PARENT-OBLIGATION-SENTINEL";
        var parentCreated = new WorkItemCreated(parentItem.Value, 1, tenant, parentItem, new Obligation(parentSentinel));
        parentState.Apply(parentCreated);
        var activeParent = new WorkItemState();
        activeParent.Apply(parentCreated);
        var binding = new ExecutorBinding(new PartyId("executor"), Channel.Mcp, AuthorityLevel.Coordinate);
        activeParent.Apply(new WorkItemAssigned(parentItem.Value, 2, tenant, parentItem, binding));
        activeParent.Apply(new WorkItemClaimed(parentItem.Value, 3, tenant, parentItem, binding));

        const string createSentinel = "PROTECTED-CREATE-OBLIGATION-SENTINEL";
        const string spawnSentinel = "PROTECTED-SPAWN-OBLIGATION-SENTINEL";
        const string acceptedCreateSentinel = "PROTECTED-ACCEPTED-CREATE-OBLIGATION-SENTINEL";
        const string acceptedSpawnSentinel = "PROTECTED-ACCEPTED-SPAWN-OBLIGATION-SENTINEL";
        const string mismatchSentinel = "PROTECTED-MISMATCH-OBLIGATION-SENTINEL";
        const string invalidJsonSentinel = "PROTECTED-INVALID-JSON-OBLIGATION-SENTINEL";
        const string spawnMismatchSentinel = "PROTECTED-SPAWN-MISMATCH-OBLIGATION-SENTINEL";
        const string spawnInvalidJsonSentinel = "PROTECTED-SPAWN-INVALID-JSON-OBLIGATION-SENTINEL";
        string[] allSentinels = [createSentinel, spawnSentinel, acceptedCreateSentinel, acceptedSpawnSentinel,
            mismatchSentinel, invalidJsonSentinel, spawnMismatchSentinel, spawnInvalidJsonSentinel, parentSentinel];
        string overLimitCreateObligation = UnicodeBoundaryObligation(createSentinel, WorkItemObligationPolicy.MaxTrimmedLength + 1, createWithLeadingPadding);
        string overLimitSpawnObligation = UnicodeBoundaryObligation(spawnSentinel, WorkItemObligationPolicy.MaxTrimmedLength + 1, !createWithLeadingPadding);
        List<string> encodedPayloads =
        [
            .. allSentinels.Select(static sentinel => Convert.ToBase64String(Encoding.UTF8.GetBytes(sentinel))),
            Convert.ToBase64String(Encoding.UTF8.GetBytes(overLimitCreateObligation)),
            Convert.ToBase64String(Encoding.UTF8.GetBytes(overLimitSpawnObligation)),
        ];
        (string AggregateId, string CommandType, byte[] Payload, WorkItemState? State, IRejectionEvent Expected)[] commands =
        [
            (createItem.Value, nameof(CreateWorkItem),
                JsonSerializer.SerializeToUtf8Bytes(new CreateWorkItem(tenant, createItem, overLimitCreateObligation)),
                null,
                new WorkItemTransitionRejected(tenant, createItem, WorkItemStatus.Unknown, nameof(CreateWorkItem))),
            (parentItem.Value, nameof(SpawnChild),
                JsonSerializer.SerializeToUtf8Bytes(new SpawnChild(tenant, parentItem, childItem, overLimitSpawnObligation)),
                parentState,
                new WorkItemTransitionRejected(tenant, parentItem, WorkItemStatus.Created, nameof(SpawnChild))),
            (parentItem.Value, nameof(SpawnChild), JsonSerializer.SerializeToUtf8Bytes(
                new SpawnChild(tenant, parentItem, childItem, overLimitSpawnObligation, SuspendParentUntilChildCompletes: true)),
                activeParent,
                new WorkItemTransitionRejected(tenant, parentItem, WorkItemStatus.InProgress, nameof(SpawnChild))),
            (createItem.Value, nameof(CreateWorkItem),
                JsonSerializer.SerializeToUtf8Bytes(new CreateWorkItem(tenant, createItem, "   ")),
                null,
                new WorkItemCannotBeCreatedWithoutObligation(tenant, createItem)),
            (parentItem.Value, nameof(SpawnChild),
                JsonSerializer.SerializeToUtf8Bytes(new SpawnChild(tenant, parentItem, childItem, "\t\r\n")),
                parentState,
                new WorkItemCannotBeCreatedWithoutObligation(tenant, childItem)),
        ];

        foreach (var (aggregateId, commandType, payload, state, expected) in commands)
        {
            var envelope = new CommandEnvelope(Actor, Tenant, "work", aggregateId, commandType, payload, Actor, null, Actor, null);
            using HttpResponseMessage response = await SendAsync(envelope, state).ConfigureAwait(true);
            if (commandType == nameof(SpawnChild))
            {
                response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
                (await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(true)).ShouldBeEmpty();
                continue;
            }

            response.StatusCode.ShouldBe(HttpStatusCode.OK);
            string body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(true);
            AssertNoLogEcho(body);

            DomainServiceWireResult result = JsonSerializer.Deserialize<DomainServiceWireResult>(body, EventStorePayloadSerialization.Options)
                .ShouldNotBeNull();
            result.IsRejection.ShouldBeTrue();
            result.ResultPayload.ShouldBeNull();
            result.PostCommandStateJson.ShouldBeNull();
            DomainServiceWireEvent wireEvent = result.Events.ShouldHaveSingleItem();
            wireEvent.EventTypeName.ShouldBe(expected.GetType().FullName);
            using JsonDocument document = JsonDocument.Parse(wireEvent.Payload);
            JsonElement expectedPayload = JsonSerializer.SerializeToElement(expected, expected.GetType());
            JsonElement.DeepEquals(document.RootElement, expectedPayload).ShouldBeTrue();
        }

        var deniedEnvelope = new CommandEnvelope(
            Actor, Tenant, "work", createItem.Value, nameof(CreateWorkItem),
            JsonSerializer.SerializeToUtf8Bytes(new CreateWorkItem(tenant, createItem, overLimitCreateObligation)),
            Actor, null, Actor, null);
        using (HttpRequestMessage request = Request("/process", new DomainServiceRequest(deniedEnvelope, null)))
        using (HttpResponseMessage response = await client.SendAsync(request, ct).ConfigureAwait(true))
        {
            response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
            string body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(true);
            AssertNoLogEcho(body);
        }

        string acceptedCreateObligation = UnicodeBoundaryObligation(acceptedCreateSentinel, WorkItemObligationPolicy.MaxTrimmedLength, createWithLeadingPadding);
        string acceptedSpawnObligation = UnicodeBoundaryObligation(acceptedSpawnSentinel, WorkItemObligationPolicy.MaxTrimmedLength, !createWithLeadingPadding);
        DomainServiceWireEvent createdWire = (await AcceptAsync(
            acceptedItem, new CreateWorkItem(tenant, acceptedItem, acceptedCreateObligation), null).ConfigureAwait(true)).ShouldHaveSingleItem();
        createdWire.EventTypeName.ShouldBe(typeof(WorkItemCreated).FullName);
        WorkItemCreated created = JsonSerializer.Deserialize<WorkItemCreated>(createdWire.Payload, EventStorePayloadSerialization.Options)
            .ShouldNotBeNull();
        created.Sequence.ShouldBe(1);
        created.Obligation.Description.ShouldBe(acceptedCreateObligation);

        var ordinarySpawn = new SpawnChild(tenant, parentItem, childItem, acceptedSpawnObligation, SuspendParentUntilChildCompletes: true);
        using (var response = await SendAsync(new CommandEnvelope(Actor, Tenant, "work", parentItem.Value, nameof(SpawnChild),
            JsonSerializer.SerializeToUtf8Bytes(ordinarySpawn), Actor, null, Actor, null), activeParent).ConfigureAwait(true))
        {
            response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
            (await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(true)).ShouldBeEmpty();
        }

        const string mismatchDiagnostic = "CreateWorkItem payload identity does not match its command envelope.";
        var mismatch = new CommandEnvelope(
            Actor, Tenant, "work", "other-work-item", nameof(CreateWorkItem),
            JsonSerializer.SerializeToUtf8Bytes(new CreateWorkItem(tenant, mismatchItem, mismatchSentinel)),
            Actor, null, Actor, null);
        await AssertProcessFailureAsync(mismatch, mismatchSentinel, state: null).ConfigureAwait(true);

        byte[] validJson = JsonSerializer.SerializeToUtf8Bytes(new CreateWorkItem(tenant, createItem, invalidJsonSentinel));
        var malformed = new CommandEnvelope(
            Actor, Tenant, "work", createItem.Value, nameof(CreateWorkItem), validJson[..^1], Actor, null, Actor, null);
        await AssertProcessFailureAsync(malformed, invalidJsonSentinel, state: null).ConfigureAwait(true);

        var spawnMismatch = new CommandEnvelope(
            Actor, Tenant, "work", mismatchItem.Value, nameof(SpawnChild),
            JsonSerializer.SerializeToUtf8Bytes(new SpawnChild(tenant, mismatchItem, childItem, spawnMismatchSentinel)),
            Actor, null, Actor, null);
        using (var response = await SendAsync(spawnMismatch, parentState).ConfigureAwait(true))
        {
            response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
            (await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(true)).ShouldBeEmpty();
        }

        byte[] validSpawnJson = JsonSerializer.SerializeToUtf8Bytes(new SpawnChild(tenant, parentItem, childItem, spawnInvalidJsonSentinel));
        var malformedSpawn = new CommandEnvelope(
            Actor, Tenant, "work", parentItem.Value, nameof(SpawnChild), validSpawnJson[..^1], Actor, null, Actor, null);
        using (var response = await SendAsync(malformedSpawn, parentState).ConfigureAwait(true))
        {
            response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
            (await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(true)).ShouldBeEmpty();
        }

        await app.StopAsync(ct).ConfigureAwait(true);
        var entries = logs.Entries;
        entries.ShouldContain(entry => entry.Message.Contains("/process", StringComparison.Ordinal));
        entries.ShouldContain(entry => entry.Exception != null
            && entry.Exception.ToString().Contains(mismatchDiagnostic, StringComparison.Ordinal));
        entries.ShouldContain(entry => entry.Exception != null
            && entry.Exception.ToString().Contains(nameof(JsonException), StringComparison.Ordinal));
        foreach (var entry in entries)
        {
            AssertNoLogEcho(entry.Message);
            AssertNoLogEcho(entry.Exception?.ToString());
            foreach (string key in entry.Properties.Keys)
            {
                AssertNoLogEcho(key);
            }

            foreach (string? rendered in entry.Properties.Values.Concat(entry.ScopeValues).SelectMany(LogValueRepresentations))
            {
                AssertNoLogEcho(rendered);
            }
        }

        void AssertNoLogEcho(string? text)
        {
            foreach (string secret in allSentinels)
            {
                text?.ShouldNotContain(secret, Case.Insensitive);
            }

            foreach (string encodedPayload in encodedPayloads)
            {
                text?.ShouldNotContain(encodedPayload, Case.Sensitive);
            }
        }

        async Task<IReadOnlyList<DomainServiceWireEvent>> AcceptAsync(WorkItemId aggregateId, object command, WorkItemState? state)
        {
            Type commandType = command.GetType();
            var envelope = new CommandEnvelope(Actor, Tenant, "work", aggregateId.Value, commandType.Name,
                JsonSerializer.SerializeToUtf8Bytes(command, commandType), Actor, null, Actor, null);
            using HttpResponseMessage response = await SendAsync(envelope, state).ConfigureAwait(true);
            response.StatusCode.ShouldBe(HttpStatusCode.OK);
            string body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(true);
            DomainServiceWireResult result = JsonSerializer.Deserialize<DomainServiceWireResult>(body, EventStorePayloadSerialization.Options)
                .ShouldNotBeNull();
            result.IsRejection.ShouldBeFalse();
            return result.Events;
        }

        async Task AssertProcessFailureAsync(CommandEnvelope envelope, string sentinel, WorkItemState? state)
        {
            using HttpResponseMessage response = await SendAsync(envelope, state, "application/problem+json").ConfigureAwait(true);
            response.StatusCode.ShouldBe(HttpStatusCode.InternalServerError);
            response.Content.Headers.ContentType.ShouldNotBeNull().MediaType.ShouldBe("application/problem+json");
            string body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(true);
            ProblemDetails problem = JsonSerializer.Deserialize<ProblemDetails>(body, JsonSerializerOptions.Web).ShouldNotBeNull();
            problem.Status.ShouldBe((int)HttpStatusCode.InternalServerError);
            problem.Title.ShouldNotBeNullOrWhiteSpace();
            body.ShouldNotContain(sentinel, Case.Insensitive);
            AssertNoLogEcho(body);
        }

        async Task<HttpResponseMessage> SendAsync(CommandEnvelope envelope, WorkItemState? state, string accept = "application/json")
        {
            encodedPayloads.Add(Convert.ToBase64String(envelope.Payload));
            using var request = Request("/process", new DomainServiceRequest(envelope, state),
                channel: true, assertion: Assertion("domain-service:process"));
            request.Headers.Accept.ParseAdd(accept);
            return await client.SendAsync(request, ct).ConfigureAwait(true);
        }

    }

    /// <summary>The real command invoker accepts and commits a near-writer-limit obligation without trimming it.</summary>
    [Fact]
    public async Task NearWriterLimitObligationPersistsVerbatimThroughProtectedInvokerAsync()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using WebApplication app = BuildProtectedHost(new InMemoryReadModelStore(), "http://127.0.0.1:8999");
        await app.StartAsync(ct).ConfigureAwait(true);
        string address = Address(app);
        using HttpClient receiver = WorksHttpCatalogFixture.Client(app, address);
        using var sidecar = new HttpClient(new WorksSdkHttpEvidenceHandler(async (message, token) =>
        {
            message.Method.ShouldBe(HttpMethod.Post);
            message.RequestUri.ShouldNotBeNull().AbsolutePath.ShouldEndWith("/method/process");
            // Relay the actual SDK request content to the isolated protected receiver.
            using var forwarded = new HttpRequestMessage(HttpMethod.Post, "/process") { Content = message.Content };
            forwarded.Headers.Add(DaprAppChannelToken.HeaderName, ChannelToken);
            forwarded.Headers.Add(EventStoreWorkloadAuthenticationDefaults.AssertionHeaderName, Assertion("domain-service:process"));
            return await receiver.SendAsync(forwarded, token).ConfigureAwait(false);
        }));
        IHttpClientFactory clients = Substitute.For<IHttpClientFactory>();
        clients.CreateClient(Arg.Any<string>()).Returns(sidecar);
        var options = new DomainServiceOptions();
        using DaprClient dapr = new DaprClientBuilder().UseHttpEndpoint(address).Build();
        var invoker = new DaprDomainServiceInvoker(app.Services.GetRequiredService<IRouteCatalogAuthority>(), dapr, clients,
            Substitute.For<IDomainServiceResolver>(), Options.Create(options), TimeProvider.System, NullLogger<DaprDomainServiceInvoker>.Instance);

        var tenant = new TenantId(Tenant);
        var item = new WorkItemId("near-writer-obligation");
        string obligation = new string(' ', options.MaxEventSizeBytes - 1024) + "Keep this verbatim ";
        var command = new CreateWorkItem(tenant, item, obligation);
        var envelope = new CommandEnvelope(Actor, Tenant, "work", item.Value, nameof(CreateWorkItem),
            JsonSerializer.SerializeToUtf8Bytes(command), Actor, null, Actor, null);
        DomainResult result = await invoker.InvokeAsync(envelope, currentState: null, ct).ConfigureAwait(true);
        result.IsSuccess.ShouldBeTrue();
        ISerializedEventPayload accepted = result.Events.ShouldHaveSingleItem().ShouldBeAssignableTo<ISerializedEventPayload>();
        accepted.PayloadBytes.Length.ShouldBeInRange(options.MaxEventSizeBytes - 1024, options.MaxEventSizeBytes);

        var store = new InMemoryStateManager();
        var persister = new EventPersister(store, NullLogger<EventPersister>.Instance, new NoOpEventPayloadProtectionService());
        var identity = new AggregateIdentity(Tenant, "work", item.Value);
        await persister.PersistEventsAsync(identity, "work-item", envelope, result, "v1", ct).ConfigureAwait(true);
        await store.SaveStateAsync(ct).ConfigureAwait(true);
        var reader = new EventStreamReader(store, NullLogger<EventStreamReader>.Instance);
        var committed = (await reader.RehydrateAsync(identity, snapshot: null, ct).ConfigureAwait(true)).ShouldNotBeNull();
        byte[] payload = committed.Events.ShouldHaveSingleItem().Payload;
        payload.AsSpan().SequenceEqual(accepted.PayloadBytes).ShouldBeTrue();
        WorkItemCreated created = JsonSerializer.Deserialize<WorkItemCreated>(payload, EventStorePayloadSerialization.Options)
            .ShouldNotBeNull();
        string.Equals(created.Obligation.Description, obligation, StringComparison.Ordinal).ShouldBeTrue();
    }

    private static string UnicodeBoundaryObligation(string sentinel, int trimmedLength, bool leadingPadding)
    {
        int remainingUnits = trimmedLength - sentinel.Length;
        string text = sentinel + string.Concat(Enumerable.Repeat("\U0001F600", remainingUnits / 2))
            + new string('x', remainingUnits % 2);
        return leadingPadding ? "\u00A0" + text : text + "\u3000";
    }

    /// <summary>The authenticated public gateway maps actual Works Obligation refusals to redacted HTTP 422 responses.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task PublicGatewayReturnsBoundedObligationRejectionProblemDetailsAsync(bool spawnChild, bool blank)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using WebApplication domain = BuildProtectedHost(new InMemoryReadModelStore(), "http://127.0.0.1:8999");
        await domain.StartAsync(ct).ConfigureAwait(true);
        var authority = domain.Services.GetRequiredService<Hexalith.EventStore.ServiceDefaults.Routing.IRouteCatalogAuthority>();
        using HttpClient domainClient = WorksHttpCatalogFixture.Client(domain, Address(domain));

        var tenant = new TenantId(Tenant);
        var item = new WorkItemId("gateway-obligation");
        var child = new WorkItemId("gateway-obligation-child");
        var state = new WorkItemState();
        state.Apply(new WorkItemCreated(item.Value, 1, tenant, item, new Obligation("Existing parent obligation")));
        const string sentinel = "GATEWAY-REJECTED-OBLIGATION-SENTINEL";
        string obligation = blank ? "\t\r\n\u00A0\u3000"
            : UnicodeBoundaryObligation(sentinel, WorkItemObligationPolicy.MaxTrimmedLength + 1, spawnChild);
        IRejectionEvent expected = blank
            ? new WorkItemCannotBeCreatedWithoutObligation(tenant, spawnChild ? child : item)
            : new WorkItemTransitionRejected(tenant, item,
                spawnChild ? WorkItemStatus.Created : WorkItemStatus.Unknown, spawnChild ? nameof(SpawnChild) : nameof(CreateWorkItem));
        Type rejectionType = expected.GetType();
        object command = spawnChild ? new SpawnChild(tenant, item, child, obligation) : new CreateWorkItem(tenant, item, obligation);
        Type commandType = command.GetType();
        string? encodedCommand = null;
        var commands = Substitute.For<Hexalith.EventStore.Server.Commands.ICommandRouter>();
        commands.RouteCommandAsync(
                Arg.Any<Hexalith.EventStore.Server.Pipeline.Commands.SubmitCommand>(),
                Arg.Any<CancellationToken>())
            .Returns(call => RouteToDomainAsync(
                call.Arg<Hexalith.EventStore.Server.Pipeline.Commands.SubmitCommand>(), call.Arg<CancellationToken>()));

        const string messageId = "gateway-obligation-message";
        var statuses = new InMemoryCommandStatusStore();
        using var gatewayLogs = new WorksReminderRecoveryLogCapture();
        await using WebApplication gateway = WorksGatewayHttpFixture.Build(authority,
            Substitute.For<Hexalith.EventStore.Server.Queries.IQueryRouter>(), commands,
            statuses, new InMemoryCommandArchiveStore(), Issuer, SigningKey, logCapture: gatewayLogs);
        await gateway.StartAsync(ct).ConfigureAwait(true);
        using var client = new HttpClient { BaseAddress = new Uri(Address(gateway)) };
        using HttpRequestMessage request = Request("/api/v1/commands",
            new SubmitCommandRequest(messageId, Tenant, "work", item.Value, commandType.Name,
                JsonSerializer.SerializeToElement(command, commandType)), bearer: GatewayUiToken("ui", "command:submit"));
        using HttpResponseMessage response = await client.SendAsync(request, ct).ConfigureAwait(true);
        string body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(true);
        body.Length.ShouldBeLessThan(1024);
        List<string> encodedPayloads =
        [
            Convert.ToBase64String(Encoding.UTF8.GetBytes(sentinel)),
            Convert.ToBase64String(Encoding.UTF8.GetBytes(obligation)),
            Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(command, commandType)),
        ];
        if (!blank)
            encodedPayloads.Add(Convert.ToBase64String(Encoding.UTF8.GetBytes(obligation.Trim())));
        if (spawnChild)
        {
            // The public gateway refuses the internal operation before payload validation or actor dispatch.
            response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
            encodedCommand.ShouldBeNull();
            AssertNoRejectedContent(body);
            await gateway.StopAsync(ct).ConfigureAwait(true);
            AssertSafeLogs();
            state.SpawnedChildWorkItemIds.ShouldBeEmpty();
            return;
        }
        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        response.Content.Headers.ContentType.ShouldNotBeNull().MediaType.ShouldBe("application/problem+json");
        encodedPayloads.Add(encodedCommand.ShouldNotBeNull());
        AssertNoRejectedContent(body);
        using JsonDocument problem = JsonDocument.Parse(body);
        problem.RootElement.GetProperty("status").GetInt32().ShouldBe((int)HttpStatusCode.UnprocessableEntity);
        string reasonCode = blank ? "work-item-cannot-be-created-without-obligation" : "work-item-transition-rejected";
        problem.RootElement.GetProperty("rejectionType").GetString().ShouldBe(rejectionType.FullName);
        problem.RootElement.GetProperty("title").GetString().ShouldBe(blank ? "Work Item Cannot Be Created Without Obligation" : "Work Item Transition Rejected");
        problem.RootElement.GetProperty("type").GetString().ShouldBe($"https://hexalith.io/problems/domain-rejections/{reasonCode}");
        problem.RootElement.GetProperty("detail").GetString().ShouldBe("The command was syntactically valid but rejected by domain business rules or validation.");
        problem.RootElement.GetProperty("reasonCode").GetString().ShouldBe(reasonCode);
        problem.RootElement.GetProperty("correctiveAction").GetString().ShouldBe(blank ? "Correct the command payload and retry."
            : "Review the rejection detail, correct the request, and retry when appropriate.");
        problem.RootElement.GetProperty("tenantId").GetString().ShouldBe(Tenant);
        var persistedStatus = (await statuses.ReadStatusAsync(Tenant, messageId, ct).ConfigureAwait(true)).ShouldNotBeNull();
        persistedStatus.MessageId.ShouldBe(messageId);
        persistedStatus.AggregateId.ShouldBe(item.Value);
        IReadOnlyList<CommandStatusRecord> statusHistory = statuses.GetStatusHistory(Tenant, messageId);
        statusHistory.ShouldNotBeEmpty();
        foreach (CommandStatusRecord status in statusHistory)
        {
            status.EventCount.GetValueOrDefault().ShouldBe(0);
            AssertNoRejectedContent(JsonSerializer.Serialize(status));
        }

        AssertNoRejectedContent(JsonSerializer.Serialize(persistedStatus));
        state.Sequence.ShouldBe(1);
        state.SpawnedChildWorkItemIds.ShouldBeEmpty();

        await gateway.StopAsync(ct).ConfigureAwait(true);
        var entries = gatewayLogs.Entries;
        entries.ShouldContain(entry => entry.Message.Contains("/api/v1/commands", StringComparison.Ordinal));
        entries.ShouldContain(entry => entry.EventId == 1100
            && entry.Message.Contains("Stage=CommandReceived", StringComparison.Ordinal)
            && Equals(entry.Properties.GetValueOrDefault("CommandType"), commandType.Name));
        entries.ShouldContain(entry => entry.Message.Contains("Domain rejection returned to caller", StringComparison.Ordinal));
        AssertSafeLogs();

        void AssertSafeLogs()
        {
            foreach (var (_, message, exception, properties, scopeValues) in gatewayLogs.Entries)
            {
                AssertNoRejectedContent(message);
                AssertNoRejectedContent(exception?.ToString());
                foreach (string? rendered in properties.Keys.Cast<object?>()
                    .Concat(properties.Values).Concat(scopeValues).SelectMany(LogValueRepresentations))
                {
                    AssertNoRejectedContent(rendered);
                }
            }
        }

        void AssertNoRejectedContent(string? value)
        {
            value?.ShouldNotContain(sentinel, Case.Insensitive);
            foreach (string payload in encodedPayloads)
            {
                value?.ShouldNotContain(payload, Case.Sensitive);
            }
        }

        // Bridge the gateway's actor seam to actual protected Works dispatch, not a pre-made refusal.
        async Task<Hexalith.EventStore.Server.Actors.CommandProcessingResult> RouteToDomainAsync(
            Hexalith.EventStore.Server.Pipeline.Commands.SubmitCommand submit, CancellationToken token)
        {
            encodedCommand = Convert.ToBase64String(submit.Payload);
            var envelope = new CommandEnvelope(submit.MessageId, submit.Tenant, submit.Domain, submit.AggregateId,
                submit.CommandType, submit.Payload, submit.CorrelationId, null, submit.UserId, submit.Extensions);
            using HttpRequestMessage call = Request("/process", new DomainServiceRequest(envelope, spawnChild ? state : null),
                channel: true, assertion: Assertion("domain-service:process"));
            using HttpResponseMessage result = await domainClient.SendAsync(call, token).ConfigureAwait(false);
            result.StatusCode.ShouldBe(HttpStatusCode.OK);
            DomainServiceWireResult wire = (await result.Content.ReadFromJsonAsync<DomainServiceWireResult>(
                EventStorePayloadSerialization.Options, token).ConfigureAwait(false)).ShouldNotBeNull();
            wire.IsRejection.ShouldBeTrue();
            wire.PostCommandStateJson.ShouldBeNull();
            DomainServiceWireEvent rejected = wire.Events.ShouldHaveSingleItem();
            rejected.EventTypeName.ShouldBe(rejectionType.FullName);
            JsonSerializer.Deserialize(rejected.Payload, rejectionType, EventStorePayloadSerialization.Options).ShouldBe(expected);
            return new Hexalith.EventStore.Server.Actors.CommandProcessingResult(
                Accepted: false, CorrelationId: submit.CorrelationId, RejectionEventType: rejected.EventTypeName);
        }
    }

    private static IReadOnlyList<string?> LogValueRepresentations(object? value)
        => value switch
        {
            byte[] array => BinaryLogValueRepresentations(array),
            ReadOnlyMemory<byte> memory => BinaryLogValueRepresentations(memory.Span),
            Memory<byte> memory => BinaryLogValueRepresentations(memory.Span),
            ArraySegment<byte> segment => BinaryLogValueRepresentations(segment.AsSpan()),
            _ => [value?.ToString()],
        };

    private static IReadOnlyList<string?> BinaryLogValueRepresentations(ReadOnlySpan<byte> bytes)
        => [Encoding.UTF8.GetString(bytes), Convert.ToBase64String(bytes)];

    /// <summary>Structured scopes are captured separately from the properties delivered to observers.</summary>
    [Fact]
    public void RecoveryLogCaptureRetainsActiveStructuredScopeValues()
    {
        using var logs = new WorksReminderRecoveryLogCapture();
        using ILoggerFactory factory = LoggerFactory.Create(builder => builder.AddProvider(logs));
        ILogger logger = factory.CreateLogger(nameof(WorksSdkProtectedHttpTests));
        IReadOnlyDictionary<string, object?>? observedProperties = null;
        logs.Recorded = (_, properties) => observedProperties = properties;

        Memory<byte> binaryScope = "<<scope-memory>>"u8.ToArray().AsMemory(2, "scope-memory"u8.Length);
        using (logger.BeginScope(new Dictionary<string, object?> { ["Request"] = "scope-value", ["BinaryScope"] = binaryScope }))
        using (logger.BeginScope(new Dictionary<string, string> { ["TypedScopeKey"] = "typed-value" }))
        using (logger.BeginScope(new Hashtable { ["LegacyScopeKey"] = "legacy-value" }))
        using (logger.BeginScope(new[] { KeyValuePair.Create("GenericScopeKey", 123) }))
        {
            logger.LogInformation("Outcome {Outcome} then {Outcome}", "applied", "repeated");
        }

        var entry = logs.Entries.ShouldHaveSingleItem();
        foreach (string expected in new[] { "Request", "scope-value", "TypedScopeKey", "typed-value", "LegacyScopeKey", "legacy-value" })
        {
            entry.ScopeValues.ShouldContain(expected);
        }

        entry.ScopeValues.ShouldContain("GenericScopeKey");
        entry.ScopeValues.ShouldContain(123);
        string?[] renderedScope = [.. entry.ScopeValues.SelectMany(LogValueRepresentations)];
        renderedScope.ShouldContain("scope-memory");
        renderedScope.ShouldContain(Convert.ToBase64String("scope-memory"u8));
        entry.Properties["Outcome"].ShouldBe("applied");
        entry.Properties["Outcome#2"].ShouldBe("repeated");
        observedProperties.ShouldBeSameAs(entry.Properties);
        entry.Properties.ShouldNotContainKey("Request");

        logger.LogInformation("After scope");
        logs.Entries[1].ScopeValues.ShouldBeEmpty();
    }

    /// <summary>Every SDK store interface uses the request-scoped counter that protects denial assertions.</summary>
    [Fact]
    public async Task QueryObservationCountsSingleBulkAndBatchStoresThroughHostBindings()
    {
        var inner = new InMemoryReadModelStore();
        var store = new QueryWindowStore(inner);
        await using WebApplication app = BuildProtectedHost(store, "http://127.0.0.1:8999");
        IReadModelStore single = app.Services.GetRequiredService<IReadModelStore>();
        IReadModelBulkStore bulk = app.Services.GetRequiredService<IReadModelBulkStore>();
        IReadModelBatchStore batch = app.Services.GetRequiredService<IReadModelBatchStore>();
        single.ShouldBeSameAs(store);
        bulk.ShouldBeSameAs(store);
        batch.ShouldBeSameAs(store);
        CancellationToken ct = TestContext.Current.CancellationToken;
        int round = 0;
        async Task ExerciseAllAsync(bool counted)
        {
            string key = "probe-" + ++round;
            int expected = store.Operations;
            void AssertCount()
            {
                expected += counted ? 1 : 0;
                store.Operations.ShouldBe(expected);
            }

            await single.GetAsync<string>("statestore", key, ct).ConfigureAwait(true);
            AssertCount();
            await single.SaveAsync("statestore", key, "saved", ct).ConfigureAwait(true);
            AssertCount();
            (await single.TrySaveAsync("statestore", key + "-conditional", "conditional", string.Empty, ct)
                .ConfigureAwait(true)).ShouldBeTrue();
            AssertCount();
            await bulk.GetManyAsync<string>("statestore", [key], 1, ct).ConfigureAwait(true);
            AssertCount();
            var manifest = new ReadModelBatch(
                new ReadModelBatchScope("statestore", Tenant, "work", "probe", "observation", key),
                [ReadModelBatchOperation.Write(key, "batched", ReadModelBatchConcurrency.LastWrite)]);
            (await batch.ExecuteAsync(manifest, ct).ConfigureAwait(true)).IsSuccess.ShouldBeTrue();
            AssertCount();
            inner.Snapshot<string>("statestore", key).ShouldBe("batched");
            inner.Snapshot<string>("statestore", key + "-conditional").ShouldBe("conditional");
        }

        await ExerciseAllAsync(counted: false).ConfigureAwait(true);
        store.Observe = true;
        await ExerciseAllAsync(counted: false).ConfigureAwait(true);
        using (QueryWindowStore.EnterRequest())
        {
            await ExerciseAllAsync(counted: true).ConfigureAwait(true);
            store.Observe = false;
            await ExerciseAllAsync(counted: false).ConfigureAwait(true);
        }
        store.Observe = true;
        await ExerciseAllAsync(counted: false).ConfigureAwait(true);
        store.Operations.ShouldBe(5);
    }

    /// <summary>Post-start background store traffic cannot contaminate a denied query; authorized HTTP reads still count.</summary>
    [Fact]
    public async Task BackgroundReadsDuringDeniedHttpQueryStayOutsideRequestObservation()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        int restricted = 1;
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using WebApplication parties = BuildPartiesGateway((request, _) =>
        {
            AssertIdentityRequest(request);
            PartyIdentityResult identity = CurrentIdentity();
            return Results.Ok(new SubmitQueryResponse("identity", JsonSerializer.SerializeToElement(identity with
            { Evidence = identity.Evidence! with { IsRestricted = Volatile.Read(ref restricted) != 0 } })));
        });
        parties.Use(async (context, next) =>
        {
            entered.TrySetResult();
            await release.Task.WaitAsync(ct).ConfigureAwait(false);
            await next(context).ConfigureAwait(false);
        });
        await parties.StartAsync(ct).ConfigureAwait(true);
        var inner = new InMemoryReadModelStore();
        var store = new QueryWindowStore(inner);
        var coordinator = new SharedProjectionEpochCoordinator(store, store);
        await PopulateRuntimeAsync(coordinator).ConfigureAwait(true);
        await using WebApplication app = BuildProtectedHost(store, Address(parties), coordinator,
            [$"--Works:Query:PartiesGatewayBearerToken={ServiceBearer()}"]);
        await app.StartAsync(ct).ConfigureAwait(true);
        using var client = WorksHttpCatalogFixture.Client(app, Address(app));
        store.Observe = true;
        QueryEnvelope query = ExecutorQuery() with { CallerAuthority = new QueryCallerAuthority("authenticated-caller", [], []) };
        using var requestLifetime = CancellationTokenSource.CreateLinkedTokenSource(ct);
        HttpResponseMessage? response = null;
        Exception? primaryFailure = null;
        Task<HttpResponseMessage> pending = client.SendAsync(Request("/query", query, channel: true,
            assertion: Assertion("domain-service:query", "eventstore", query)), requestLifetime.Token);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), ct).ConfigureAwait(true);
            await Task.Run(async () =>
            {
                for (int i = 0; i < 32; i++)
                    _ = await app.Services.GetRequiredService<IReadModelStore>()
                        .GetAsync<string>("statestore", "background-read", ct).ConfigureAwait(false);
            }, ct).ConfigureAwait(true);
            store.Operations.ShouldBe(0);
        }
        catch (Exception exception)
        {
            primaryFailure = exception;
            throw;
        }
        finally
        {
            release.TrySetResult();
            if (primaryFailure is not null) await requestLifetime.CancelAsync().ConfigureAwait(true);
            try { response = await pending.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken.None).ConfigureAwait(true); }
            catch when (primaryFailure is not null) { }
            if (primaryFailure is not null) response?.Dispose();
        }
        using HttpResponseMessage denied = response.ShouldNotBeNull();
        denied.StatusCode.ShouldBe(HttpStatusCode.OK);
        QueryResult refusal = (await denied.Content.ReadFromJsonAsync<QueryResult>(ct).ConfigureAwait(true)).ShouldNotBeNull();
        refusal.Success.ShouldBeFalse();
        refusal.ErrorMessage.ShouldBe(QueryAdapterFailureReason.Forbidden);
        store.Operations.ShouldBe(0);
        Volatile.Write(ref restricted, 0);
        using HttpResponseMessage allowed = await client.SendAsync(Request("/query", query, channel: true,
            assertion: Assertion("domain-service:query", "eventstore", query)), ct).ConfigureAwait(true);
        allowed.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await allowed.Content.ReadFromJsonAsync<QueryResult>(ct).ConfigureAwait(true)).ShouldNotBeNull().Success.ShouldBeTrue();
        store.Operations.ShouldBeGreaterThan(0);
    }

    [Fact]
    public async Task RejectedNamedProjectionIngressPreservesPersistedFamilyAndCheckpoint()
    {
        var store = new InMemoryReadModelStore();
        var coordinator = new SharedProjectionEpochCoordinator(store, store);
        await using WebApplication app = BuildProtectedHost(store, "http://127.0.0.1:8999", coordinator);
        await app.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
        using var client = WorksHttpCatalogFixture.Client(app, Address(app));
        var tenant = new TenantId(Tenant);
        var workItem = new WorkItemId("mine");
        ProjectionDispatchRequest created = NamedDelivery(new WorkItemCreated("mine", 1, tenant, workItem,
            new Obligation("Protected delivery")), 1);
        using HttpResponseMessage accepted = await client.SendAsync(Request("/project/v2", created,
            channel: true, assertion: Assertion("domain-service:project")),
            TestContext.Current.CancellationToken).ConfigureAwait(true);
        accepted.StatusCode.ShouldBe(HttpStatusCode.OK);

        var handler = new WorkItemSharedProjectionRebuildHandler(Options.Create(new WorksProjectionOptions { UseSdkDelivery = true }));
        SharedProjectionScope scope = handler.CreateScope(Tenant);
        string[] keys = [WorksReadModelKeys.RuntimeRollUpKey("mine"), WorksReadModelKeys.RuntimeTopologyKey,
            WorksReadModelKeys.RuntimeHistoryKey("mine"), WorksReadModelKeys.RuntimeParkingKey("mine")];
        var before = await WorksRuntimeIndexReader.ReadAsync(coordinator, scope, TestContext.Current.CancellationToken, keys).ConfigureAwait(true);
        before.IsAvailable.ShouldBeTrue();
        before.Value.ShouldNotBeNull().Documents.Values.ShouldAllBe(value => value != null);
        (await coordinator.GetCheckpointAsync(scope, "mine", TestContext.Current.CancellationToken)
            .ConfigureAwait(true))!.Position.ShouldBe(1);

        ProjectionDispatchRequest queued = NamedDelivery(new WorkItemQueued("mine", 2, tenant, workItem), 2);
        foreach ((bool channel, string? assertion, HttpStatusCode expected) in new[]
        {
            (false, Assertion("domain-service:project"), HttpStatusCode.Unauthorized),
            (true, (string?)null, HttpStatusCode.Unauthorized),
            (true, Assertion("domain-service:query"), HttpStatusCode.Forbidden),
            (true, Assertion("domain-service:project", "other-caller"), HttpStatusCode.Unauthorized),
        })
        {
            using HttpResponseMessage denied = await client.SendAsync(Request("/project/v2", queued, channel, assertion),
                TestContext.Current.CancellationToken).ConfigureAwait(true);
            denied.StatusCode.ShouldBe(expected);
            (await coordinator.GetCheckpointAsync(scope, "mine", TestContext.Current.CancellationToken)
                .ConfigureAwait(true))!.Position.ShouldBe(1);
            var after = await WorksRuntimeIndexReader.ReadAsync(coordinator, scope, TestContext.Current.CancellationToken, keys).ConfigureAwait(true);
            after.IsAvailable.ShouldBeTrue();
            after.Generation.ShouldBe(before.Generation);
            AssertSameRuntimeDocuments(before.Value.ShouldNotBeNull(), after.Value.ShouldNotBeNull());

            (await coordinator.GetStatusAsync(scope, TestContext.Current.CancellationToken)
                .ConfigureAwait(true)).PendingDeliveryCount.ShouldBe(0);
        }
    }

    /// <summary>Invalid wakeups remain retryable and never commit discovery, reminders or completion markers.</summary>
    [Theory]
    [InlineData("foreign-domain")]
    [InlineData("foreign-tenant")]
    [InlineData("foreign-aggregate")]
    [InlineData("reserved-tenant")]
    public async Task RefusedWakeupReturnsRetryableFailureWithoutStateWrites(string scenario)
    {
        var store = new InMemoryReadModelStore();
        var markers = new InMemoryEventStoreDomainEventMarkerStore();
        IReminderRegistrar reminders = Substitute.For<IReminderRegistrar>();
        await using WebApplication app = BuildWakeupHost(store, markers, reminders);
        await app.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
        string tenant = scenario == "reserved-tenant" ? "tenants" : Tenant;
        var created = new WorkItemCreated("wakeup", 1, new TenantId(tenant), new WorkItemId("wakeup"), new Obligation("synthetic"));
        var envelope = new EventStoreDomainEventEnvelope("01ARZ3NDEKTSV4RRFFQ69G5FAV",
            scenario == "foreign-aggregate" ? "foreign-item" : "wakeup", scenario == "foreign-tenant" ? "foreign-tenant" : tenant,
            typeof(WorkItemCreated).FullName!, 1, DateTimeOffset.UnixEpoch, "wakeup-proof", "json",
            JsonSerializer.SerializeToUtf8Bytes(created))
        { Domain = scenario == "foreign-domain" ? "foreign" : "work" };
        using var client = WorksHttpCatalogFixture.Client(app, Address(app));
        for (int attempt = 0; attempt < 2; attempt++)
        {
            using HttpResponseMessage response = await client.SendAsync(Delivery("work", envelope),
                TestContext.Current.CancellationToken).ConfigureAwait(true);
            // The SDK rejects a mismatched domain before acquiring a delivery marker.
            response.StatusCode.ShouldBe(scenario == "foreign-domain" || attempt > 0
                ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.InternalServerError);
            store.Count.ShouldBe(0);
            reminders.ReceivedCalls().ShouldBeEmpty();
        }
        (await markers.TryAcquireContentAsync(envelope.MessageId, EventStorePayloadFingerprint.ComputeDelivery(envelope),
            TestContext.Current.CancellationToken)).Result.ShouldBe(scenario == "foreign-domain"
                ? EventStoreDomainEventMarkerAcquisitionResult.Acquired : EventStoreDomainEventMarkerAcquisitionResult.InProgress);

        // Positive control on the same host: a matching committed fact is accepted and commits its discovery effect.
        var valid = new WorkItemCreated("wakeup", 1, new TenantId(Tenant), new WorkItemId("wakeup"), new Obligation("synthetic"));
        var validEnvelope = new EventStoreDomainEventEnvelope("01ARZ3NDEKTSV4RRFFQ69G5FAW", "wakeup", Tenant,
            typeof(WorkItemCreated).FullName!, 1, DateTimeOffset.UnixEpoch, "wakeup-control", "json",
            JsonSerializer.SerializeToUtf8Bytes(valid))
        { Domain = "work" };
        using (HttpResponseMessage accepted = await client.SendAsync(Delivery("work", validEnvelope),
            TestContext.Current.CancellationToken).ConfigureAwait(true))
        {
            accepted.IsSuccessStatusCode.ShouldBeTrue($"A matching wakeup must be accepted; got {(int)accepted.StatusCode}.");
        }

        using IServiceScope scope = app.Services.CreateScope();
        (await scope.ServiceProvider.GetRequiredService<ProcessCheckpointStore>()
            .ContainsCandidateAsync(new ProcessSource(Tenant, "work", "wakeup"), TestContext.Current.CancellationToken)
            .ConfigureAwait(true)).ShouldBeTrue();
        store.Count.ShouldBeGreaterThan(0);
        _ = await reminders.Received(1).ConvergeAsync(new ReminderTarget(Tenant, "work", "wakeup"), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        (await markers.TryAcquireContentAsync(validEnvelope.MessageId, EventStorePayloadFingerprint.ComputeDelivery(validEnvelope),
            TestContext.Current.CancellationToken)).Result.ShouldBe(EventStoreDomainEventMarkerAcquisitionResult.Completed);
    }

    /// <summary>Both topics can deliver the same message ID without losing Registry discovery or scheduling Registry reminders.</summary>
    [Fact]
    public async Task WorkAndRegistryWakeupsHaveSeparateDeliveryMarkers()
    {
        var store = new InMemoryReadModelStore();
        IReminderRegistrar reminders = Substitute.For<IReminderRegistrar>();
        await using WebApplication app = BuildWakeupHost(store, new InMemoryEventStoreDomainEventMarkerStore(), reminders);
        await app.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
        using var client = WorksHttpCatalogFixture.Client(app, Address(app));
        string tenant = WorkItemV1Catalog.Tenant.Value;
        var created = new WorkItemCreated("wakeup", 1, WorkItemV1Catalog.Tenant, new WorkItemId("wakeup"), new Obligation("synthetic"));
        var requested = new ChildRequested("registry", 1, WorkItemV1Catalog.Tenant, WorkItemV1Catalog.Registry, "request-1", WorkItemV1Catalog.Request);
        foreach (var envelope in new[]
        {
            new EventStoreDomainEventEnvelope(Actor, "wakeup", tenant, typeof(WorkItemCreated).FullName!, 1,
                DateTimeOffset.UnixEpoch, "work-control", "json", JsonSerializer.SerializeToUtf8Bytes(created)) { Domain = "work" },
            new EventStoreDomainEventEnvelope(Actor, "registry", tenant, typeof(ChildRequested).FullName!, 1,
                DateTimeOffset.UnixEpoch, "tree-control", "json", JsonSerializer.SerializeToUtf8Bytes(requested)) { Domain = "work-tree" },
        })
        {
            using HttpRequestMessage delivery = Delivery(envelope.Domain!, envelope);
            using HttpResponseMessage response = await client.SendAsync(delivery, TestContext.Current.CancellationToken).ConfigureAwait(true);
            response.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        using IServiceScope scope = app.Services.CreateScope();
        var processes = scope.ServiceProvider.GetRequiredService<ProcessCheckpointStore>();
        foreach (ProcessSource source in new[] { new ProcessSource(tenant, "work", "wakeup"), new ProcessSource(tenant, "work-tree", "registry") })
        {
            (await processes.ContainsCandidateAsync(source, TestContext.Current.CancellationToken).ConfigureAwait(true)).ShouldBeTrue();
        }

        reminders.ReceivedCalls().Count().ShouldBe(1);
        _ = await reminders.Received(1).ConvergeAsync(new ReminderTarget(tenant, "work", "wakeup"), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    private static WebApplication BuildWakeupHost(InMemoryReadModelStore store, InMemoryEventStoreDomainEventMarkerStore markers,
        IReminderRegistrar reminders)
        => BuildProtectedHost(store, "http://127.0.0.1:8999", settings:
            ["--EventStore:Reminders:ReconciliationEnabled=false", "--EventStore:Processes:ReconciliationEnabled=false"], configure: services =>
        {
            services.RemoveAll<IEventStoreDomainEventMarkerStore>();
            services.AddSingleton<IEventStoreDomainEventMarkerStore>(markers);
            services.RemoveAll<IReminderRegistrar>();
            services.AddSingleton(reminders);
        });

    private static HttpRequestMessage Delivery(string domain, EventStoreDomainEventEnvelope envelope)
    {
        var cloudEvent = new
        {
            specversion = "1.0",
            id = envelope.MessageId,
            source = $"hexalith-eventstore/{envelope.TenantId}/{envelope.Domain}",
            type = envelope.EventTypeName,
            topic = $"{domain}.events",
            pubsubname = "pubsub",
            datacontenttype = "application/json",
            data = envelope,
        };
        var request = new HttpRequestMessage(HttpMethod.Post, $"/{domain}/events")
        {
            Content = JsonContent.Create(cloudEvent, new MediaTypeHeaderValue("application/cloudevents+json"), JsonSerializerOptions.Web),
        };
        request.Headers.Add(DaprAppChannelToken.HeaderName, ChannelToken);
        return request;
    }

    [Fact]
    public async Task PublishedPartiesTransportAuthorizesPersistedExecutorWorkWithSyntheticCurrentAuthority()
    {
        int identityRequests = 0;
        await using WebApplication parties = BuildPartiesGateway((request, context) =>
        {
            identityRequests++;
            context.Request.Headers.Authorization.ToString().ShouldBe($"Bearer {HumanBearer}");
            AssertIdentityRequest(request);
            return Results.Ok(new SubmitQueryResponse("identity", JsonSerializer.SerializeToElement(CurrentIdentity())));
        });
        await parties.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);

        var store = new InMemoryReadModelStore();
        var coordinator = new SharedProjectionEpochCoordinator(store, store);
        await PopulateRuntimeAsync(coordinator).ConfigureAwait(true);
        using HttpClient client = PartiesClient(Address(parties), HumanBearer);
        var policy = new WorksQueryPolicy(new HttpPartiesIdentityClient(client), Options.Create(new WorksQueryOptions()));
        var options = Options.Create(new WorksProjectionOptions { UseSdkDelivery = true });
        QueryResult list = await new WhatsNextQueryHandler(policy, coordinator)
            .ExecuteAsync(ExecutorQuery(), TestContext.Current.CancellationToken).ConfigureAwait(true);
        list.Success.ShouldBeTrue();
        list.Metadata.ShouldNotBeNull().Lifecycle.ShouldBe(ProjectionLifecycleState.Current);
        list.GetPayload().EnumerateArray().Select(item =>
            item.GetProperty("workItemId").GetProperty("value").GetString()).ShouldBe(["mine", "queue"]);

        foreach ((string aggregate, bool expected) in new[] { ("mine", true), ("queue", true), ("foreign", false) })
        {
            QueryResult detail = await new GetWorkItemQueryHandler(policy, coordinator)
                .ExecuteAsync(ExecutorQuery() with
                {
                    AggregateId = aggregate,
                    QueryType = GetWorkItemQueryHandler.GetWorkItemQueryType,
                }, TestContext.Current.CancellationToken).ConfigureAwait(true);
            detail.Success.ShouldBeTrue();
            detail.GetPayload().GetProperty("found").GetBoolean().ShouldBe(expected);
        }

        identityRequests.ShouldBe(4);
        var projection = new WorkItemSharedProjectionRebuildHandler(Options.Create(new WorksProjectionOptions { UseSdkDelivery = true }));
        SharedProjectionScope scope = projection.CreateScope(Tenant);
        (await coordinator.GetCheckpointAsync(scope, "mine", TestContext.Current.CancellationToken)
            .ConfigureAwait(true))!.Position.ShouldBe(2);
        (await WorksRuntimeIndexReader.ReadAsync(coordinator, scope, TestContext.Current.CancellationToken)
            .ConfigureAwait(true)).Value.ShouldNotBeNull().Indexes.Queue.MemberWorkItemIds.ShouldBe(["foreign", "mine", "queue"]);
    }

    [Theory]
    [InlineData("status")]
    [InlineData("watermark")]
    [InlineData("tenant")]
    [InlineData("aggregate")]
    public async Task ExecutorDetailRefusesContaminatedRollupWithTruthfulUnavailableMetadata(string contamination)
    {
        await using WebApplication parties = BuildPartiesGateway((request, context) =>
        {
            context.Request.Headers.Authorization.ToString().ShouldBe($"Bearer {HumanBearer}");
            AssertIdentityRequest(request);
            return Results.Ok(new SubmitQueryResponse("identity", JsonSerializer.SerializeToElement(CurrentIdentity())));
        });
        await parties.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
        var store = new InMemoryReadModelStore();
        var coordinator = new SharedProjectionEpochCoordinator(store, store);
        await PopulateRuntimeAsync(coordinator).ConfigureAwait(true);
        var options = Options.Create(new WorksProjectionOptions { UseSdkDelivery = true });
        var projection = new WorkItemSharedProjectionRebuildHandler(options);
        SharedProjectionScope scope = projection.CreateScope(Tenant);
        string[] keys = [WorksReadModelKeys.RuntimeTopologyKey, .. new[] { "mine", "foreign", "queue" }.SelectMany(aggregate => new[] {
                WorksReadModelKeys.RuntimeRollUpKey(aggregate), WorksReadModelKeys.RuntimeParkingKey(aggregate),
                WorksReadModelKeys.RuntimeHistoryKey(aggregate) })];
        var family = await WorksRuntimeIndexReader.ReadAsync(coordinator, scope, TestContext.Current.CancellationToken, keys)
            .ConfigureAwait(true);
        family.IsAvailable.ShouldBeTrue();
        var documents = family.Value.ShouldNotBeNull().Documents;
        WorkItemRollUp rollUp = documents[WorksReadModelKeys.RuntimeRollUpKey("mine")].ShouldNotBeNull().As<WorkItemRollUp>();
        rollUp = contamination switch
        {
            "status" => rollUp with { Status = WorkItemStatus.Completed },
            "watermark" => rollUp with { LatestAcceptedSourceSequence = rollUp.LatestAcceptedSourceSequence + 1 },
            "tenant" => rollUp with { TenantId = new TenantId("tenant-other") },
            _ => rollUp with { WorkItemId = new WorkItemId("foreign") },
        };
        _ = await coordinator.BeginAsync(scope, "contaminated", "sealed", new Dictionary<string, long>
        {
            ["mine"] = 2,
            ["foreign"] = 2,
            ["queue"] = 2,
        }, TestContext.Current.CancellationToken).ConfigureAwait(true);
        ReadModelBatchOperation[] operations = [.. documents.Select(pair => ReadModelBatchOperation.Write(
            pair.Key, pair.Key == WorksReadModelKeys.RuntimeRollUpKey("mine")
                ? WorksRuntimeDocument.From(rollUp) : pair.Value!, ReadModelBatchConcurrency.LastWrite))];
        _ = await coordinator.StageAsync(scope, "contaminated", operations,
            TestContext.Current.CancellationToken).ConfigureAwait(true);
        await coordinator.CommitAsync(scope, "contaminated", TestContext.Current.CancellationToken).ConfigureAwait(true);

        using HttpClient client = PartiesClient(Address(parties), HumanBearer);
        var policy = new WorksQueryPolicy(new HttpPartiesIdentityClient(client), Options.Create(new WorksQueryOptions()));
        QueryResult result = await new GetWorkItemQueryHandler(policy, coordinator)
            .ExecuteAsync(ExecutorQuery() with { QueryType = GetWorkItemQueryHandler.GetWorkItemQueryType },
                TestContext.Current.CancellationToken).ConfigureAwait(true);
        result.Success.ShouldBeFalse();
        result.ErrorMessage.ShouldBe("projection-unavailable");
        result.Metadata.ShouldNotBeNull().Lifecycle.ShouldBe(ProjectionLifecycleState.Unavailable);
        result.Metadata.IsDegraded.ShouldBe(true);
        WorkItemRollUp persisted = (await coordinator.ReadAsync<WorksRuntimeDocument>(scope, WorksReadModelKeys.RuntimeRollUpKey("mine"),
            TestContext.Current.CancellationToken).ConfigureAwait(true)).Value.ShouldNotBeNull().As<WorkItemRollUp>();
        persisted.TenantId.ShouldBe(rollUp.TenantId);
        persisted.WorkItemId.ShouldBe(rollUp.WorkItemId);
        persisted.Status.ShouldBe(rollUp.Status);
        persisted.LatestAcceptedSourceSequence.ShouldBe(rollUp.LatestAcceptedSourceSequence);
    }

    [Theory]
    [InlineData("missing-bearer")]
    [InlineData("wrong-bearer")]
    [InlineData("expired-binding")]
    [InlineData("future-binding")]
    [InlineData("expired-custody")]
    [InlineData("unsafe-custody")]
    [InlineData("wrong-actor")]
    [InlineData("wrong-party")]
    [InlineData("wrong-tenant")]
    [InlineData("inactive")]
    [InlineData("restricted")]
    [InlineData("erased")]
    [InlineData("stale")]
    [InlineData("degraded")]
    public async Task PublishedIdentityTransportDeniesUnavailableAuthorityBeforeWorksStateAccess(string failure)
    {
        int identityRequests = 0;
        PartyIdentityResult identity = CurrentIdentity();
        PartyIdentityEvidence evidence = identity.Evidence!;
        HumanActorBindingEvidence binding = evidence.HumanBinding!;
        DateTimeOffset now = DateTimeOffset.UtcNow;
        evidence = failure switch
        {
            "expired-binding" => evidence with { HumanBinding = binding with { ValidUntil = now.AddMinutes(-1) } },
            "future-binding" => evidence with { HumanBinding = binding with { ValidFrom = now.AddMinutes(1) } },
            "expired-custody" => evidence with { HumanBinding = binding with { Custody = binding.Custody with { ExpiresAt = now.AddMinutes(-1) } } },
            "unsafe-custody" => evidence with { HumanBinding = binding with { Custody = binding.Custody with { RestoreSafe = false } } },
            "wrong-actor" => evidence with { HumanBinding = binding with { ActorId = "01ARZ3NDEKTSV4RRFFQ69G5FAA" } },
            "wrong-party" => evidence with { PartyId = "party-other" },
            "wrong-tenant" => evidence with { TenantId = "tenant-other" },
            "inactive" => evidence with { IsActive = false },
            "restricted" => evidence with { IsRestricted = true },
            "erased" => evidence with { IsErasingOrErased = true },
            _ => evidence,
        };
        await using WebApplication parties = BuildPartiesGateway((request, context) =>
        {
            identityRequests++;
            if (context.Request.Headers.Authorization.ToString() != $"Bearer {HumanBearer}")
            {
                return Results.Unauthorized();
            }

            AssertIdentityRequest(request);
            return Results.Ok(new SubmitQueryResponse("identity", JsonSerializer.SerializeToElement(identity with { Evidence = evidence }),
                Metadata: new QueryResponseMetadata(IsStale: failure == "stale", IsDegraded: failure == "degraded")));
        });
        await parties.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
        IReadModelStore store = Substitute.For<IReadModelStore>();
        using HttpClient client = PartiesClient(Address(parties),
            failure == "missing-bearer" ? null : failure == "wrong-bearer" ? "untrusted" : HumanBearer);
        var policy = new WorksQueryPolicy(new HttpPartiesIdentityClient(client), Options.Create(new WorksQueryOptions()));
        var options = Options.Create(new WorksProjectionOptions { UseSdkDelivery = true });
        foreach (string queryType in new[] { WhatsNextQueryHandler.WhatsNextQueryType, GetWorkItemQueryHandler.GetWorkItemQueryType })
        {
            QueryEnvelope query = ExecutorQuery() with { QueryType = queryType };
            QueryResult result = queryType == WhatsNextQueryHandler.WhatsNextQueryType
                ? await new WhatsNextQueryHandler(policy).ExecuteAsync(query,
                    TestContext.Current.CancellationToken).ConfigureAwait(true)
                : await new GetWorkItemQueryHandler(policy).ExecuteAsync(query,
                    TestContext.Current.CancellationToken).ConfigureAwait(true);
            result.Success.ShouldBeFalse();
            result.ErrorMessage.ShouldBe(QueryAdapterFailureReason.Forbidden);
        }

        identityRequests.ShouldBe(failure == "missing-bearer" ? 0 : 2);
        store.ReceivedCalls().ShouldBeEmpty();
    }

    /// <summary>Default and custom gateways bind exact caller authority before reading persisted Executor work.</summary>
    /// <param name="gatewayOverride">A paired gateway override, or null to exercise both defaults.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("designated-gateway")]
    public async Task ConfiguredServiceBearerAuthorizesProtectedExecutorQueriesWithSyntheticCurrentAuthority(string? gatewayOverride)
    {
        string gateway = gatewayOverride ?? "eventstore";
        int identityRequests = 0;
        await using WebApplication parties = BuildAuthenticatedPartiesGateway((request, context) =>
        {
            identityRequests++;
            context.User.Identity.ShouldNotBeNull().IsAuthenticated.ShouldBeTrue();
            context.User.FindFirst("sub").ShouldNotBeNull().Value.ShouldBe("works-identity-reader");
            AssertIdentityRequest(request);
            return Results.Ok(new SubmitQueryResponse("identity", JsonSerializer.SerializeToElement(CurrentIdentity())));
        });
        await parties.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
        var store = new QueryWindowStore(new InMemoryReadModelStore());
        var coordinator = new SharedProjectionEpochCoordinator(store, store);
        await PopulateRuntimeAsync(coordinator).ConfigureAwait(true);
        store.Observe = true;
        List<string> settings = [$"--Works:Query:PartiesGatewayBearerToken={ServiceBearer()}"];
        if (gatewayOverride is not null)
        {
            settings.Add($"--Works:Query:GatewayWorkloadId={gatewayOverride}");
            settings.Add($"--Authentication:QueryAuthority:GatewayWorkloadId={gatewayOverride}");
            settings.Add($"--Authentication:Workload:AllowedCallers:0={gatewayOverride}");
        }
        await using WebApplication app = BuildProtectedHost(store, Address(parties), coordinator, [.. settings]);
        await app.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
        using var client = WorksHttpCatalogFixture.Client(app, Address(app));

        // The protected SDK receiver sees only the gateway assertion. Its published Parties client
        // authenticates independently; neither payload flags nor the actor's bearer supply service authority.
        QueryEnvelope listQuery = ExecutorQuery() with
        {
            AuthenticatedWorkloadId = gateway,
            CallerAuthority = new QueryCallerAuthority("authenticated-caller", [], []),
        };
        using HttpResponseMessage listResponse = await client.SendAsync(Request("/query", listQuery,
            channel: true, assertion: Assertion("domain-service:query", gateway, listQuery)),
            TestContext.Current.CancellationToken).ConfigureAwait(true);
        listResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        QueryResult list = (await listResponse.Content.ReadFromJsonAsync<QueryResult>(
            cancellationToken: TestContext.Current.CancellationToken).ConfigureAwait(true)).ShouldNotBeNull();
        list.Success.ShouldBeTrue();
        list.Metadata.ShouldNotBeNull().Lifecycle.ShouldBe(ProjectionLifecycleState.Current);
        list.GetPayload().EnumerateArray().Select(item =>
            item.GetProperty("workItemId").GetProperty("value").GetString()).ShouldBe(["mine", "queue"]);

        foreach ((string aggregate, bool expected) in new[] { ("mine", true), ("queue", true), ("foreign", false) })
        {
            QueryEnvelope detailQuery = listQuery with
            {
                AggregateId = aggregate,
                QueryType = GetWorkItemQueryHandler.GetWorkItemQueryType,
            };
            using HttpResponseMessage detailResponse = await client.SendAsync(Request("/query", detailQuery,
                channel: true, assertion: Assertion("domain-service:query", gateway, detailQuery)),
                TestContext.Current.CancellationToken).ConfigureAwait(true);
            detailResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
            QueryResult detail = (await detailResponse.Content.ReadFromJsonAsync<QueryResult>(
                cancellationToken: TestContext.Current.CancellationToken).ConfigureAwait(true)).ShouldNotBeNull();
            detail.Success.ShouldBeTrue();
            detail.GetPayload().GetProperty("found").GetBoolean().ShouldBe(expected);
            detail.Metadata.ShouldNotBeNull().Lifecycle.ShouldBe(ProjectionLifecycleState.Current);
        }

        store.Operations.ShouldBeGreaterThan(0, "The observation must detect authorized state access.");
        int authorizedOperations = store.Operations;
        using (HttpResponseMessage deniedCaller = await client.SendAsync(Request("/query", listQuery,
            channel: true, assertion: Assertion("domain-service:query", "unapproved-gateway", listQuery)),
            TestContext.Current.CancellationToken).ConfigureAwait(true))
        {
            deniedCaller.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        }
        using (HttpResponseMessage missingDigest = await client.SendAsync(Request("/query", listQuery,
            channel: true, assertion: Assertion("domain-service:query", gateway)),
            TestContext.Current.CancellationToken).ConfigureAwait(true))
        {
            missingDigest.StatusCode.ShouldBe(HttpStatusCode.OK);
            QueryResult denied = (await missingDigest.Content.ReadFromJsonAsync<QueryResult>(
                cancellationToken: TestContext.Current.CancellationToken).ConfigureAwait(true)).ShouldNotBeNull();
            denied.Success.ShouldBeFalse();
            denied.ErrorMessage.ShouldBe("safe-denial");
        }
        using (HttpResponseMessage deniedDigest = await client.SendAsync(Request("/query",
            listQuery with { CorrelationId = "tampered-correlation" }, channel: true,
            assertion: Assertion("domain-service:query", gateway, listQuery)),
            TestContext.Current.CancellationToken).ConfigureAwait(true))
        {
            deniedDigest.StatusCode.ShouldBe(HttpStatusCode.OK);
            QueryResult denied = (await deniedDigest.Content.ReadFromJsonAsync<QueryResult>(
                cancellationToken: TestContext.Current.CancellationToken).ConfigureAwait(true)).ShouldNotBeNull();
            denied.Success.ShouldBeFalse();
            denied.ErrorMessage.ShouldBe("safe-denial");
        }

        identityRequests.ShouldBe(4, "Rejected caller and query bindings must not reach Parties identity resolution.");
        store.Operations.ShouldBe(authorizedOperations, "Rejected authority must not access single, bulk or batch state stores.");
        var projection = new WorkItemSharedProjectionRebuildHandler(Options.Create(new WorksProjectionOptions { UseSdkDelivery = true }));
        SharedProjectionScope scope = projection.CreateScope(Tenant);
        foreach (string aggregate in new[] { "mine", "queue", "foreign" })
        {
            (await coordinator.GetCheckpointAsync(scope, aggregate, TestContext.Current.CancellationToken)
                .ConfigureAwait(true))!.Position.ShouldBe(2);
        }

        (await WorksRuntimeIndexReader.ReadAsync(coordinator, scope, TestContext.Current.CancellationToken)
            .ConfigureAwait(true)).Value.ShouldNotBeNull().Indexes.Queue.MemberWorkItemIds.ShouldBe(["foreign", "mine", "queue"]);
    }

    [Theory]
    [InlineData("rejected")]
    [InlineData("expired")]
    public async Task RejectedServiceBearerDeniesProtectedExecutorBeforeWorksStateAccess(string failure)
    {
        int identityRequests = 0;
        await using WebApplication parties = BuildAuthenticatedPartiesGateway((_, _) =>
        {
            identityRequests++;
            return Results.Ok(new SubmitQueryResponse("identity", JsonSerializer.SerializeToElement(CurrentIdentity())));
        });
        await parties.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
        var store = new QueryWindowStore(new InMemoryReadModelStore());
        string bearer = failure == "expired" ? ServiceBearer(expired: true) : "rejected-service-credential";
        await using WebApplication app = BuildProtectedHost(store, Address(parties), settings:
            [$"--Works:Query:PartiesGatewayBearerToken={bearer}"]);
        await app.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
        store.Observe = true;
        using var client = WorksHttpCatalogFixture.Client(app, Address(app));
        foreach (string queryType in new[] { WhatsNextQueryHandler.WhatsNextQueryType, GetWorkItemQueryHandler.GetWorkItemQueryType })
        {
            using HttpResponseMessage response = await client.SendAsync(Request("/query", ExecutorQuery() with { QueryType = queryType },
                channel: true, assertion: Assertion("domain-service:query")),
                TestContext.Current.CancellationToken).ConfigureAwait(true);
            response.StatusCode.ShouldBe(HttpStatusCode.OK);
            QueryResult result = (await response.Content.ReadFromJsonAsync<QueryResult>(
                cancellationToken: TestContext.Current.CancellationToken).ConfigureAwait(true)).ShouldNotBeNull();
            result.Success.ShouldBeFalse();
            result.ErrorMessage.ShouldBe(QueryAdapterFailureReason.Forbidden);
        }

        identityRequests.ShouldBe(0);
        store.Operations.ShouldBe(0, "A rejected or expired service bearer must not read or write Works state.");
    }

    /// <summary>Captured authority changes only when a host is replaced, even after a secret reload.</summary>
    [Fact]
    public async Task ServiceBearerRotationRequiresReplacementHostAndPreservesProjectionState()
    {
        string original = ServiceBearer(credentialId: "original");
        string replacement = ServiceBearer(credentialId: "replacement");
        using var authorityConfiguration = new ConfigurationManager();
        authorityConfiguration["Works:Query:PartiesGatewayBearerToken"] = original;
        string accepted = original;
        int identityRequests = 0;
        await using WebApplication parties = BuildAuthenticatedPartiesGateway((request, context) =>
        {
            identityRequests++;
            AssertIdentityRequest(request);
            return string.Equals(context.Request.Headers.Authorization, "Bearer " + accepted, StringComparison.Ordinal)
                ? Results.Ok(new SubmitQueryResponse("identity", JsonSerializer.SerializeToElement(CurrentIdentity())))
                : Results.Unauthorized();
        });
        await parties.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
        var store = new QueryWindowStore(new InMemoryReadModelStore());
        var coordinator = new SharedProjectionEpochCoordinator(store, store);
        await PopulateRuntimeAsync(coordinator).ConfigureAwait(true);
        store.Observe = true;
        var projection = new WorkItemSharedProjectionRebuildHandler(Options.Create(new WorksProjectionOptions { UseSdkDelivery = true }));
        SharedProjectionScope scope = projection.CreateScope(Tenant);
        var before = await WorksRuntimeIndexReader.ReadAsync(coordinator, scope, TestContext.Current.CancellationToken).ConfigureAwait(true);
        before.IsAvailable.ShouldBeTrue();

        await using (WebApplication originalHost = BuildProtectedHost(store, Address(parties), coordinator,
            queryConfiguration: authorityConfiguration))
        {
            await originalHost.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
            await RequireQueryAsync(originalHost, true).ConfigureAwait(true);
            accepted = replacement;
            await RequireQueryAsync(originalHost, false).ConfigureAwait(true);

            // Reload an existing secret provider; a running host does not acquire new configuration sources.
            authorityConfiguration["Works:Query:PartiesGatewayBearerToken"] = replacement;
            ((IConfigurationRoot)authorityConfiguration).Reload();
            originalHost.Configuration["Works:Query:PartiesGatewayBearerToken"].ShouldBe(replacement);
            originalHost.Services.GetRequiredService<IOptions<WorksQueryOptions>>().Value
                .PartiesGatewayBearerToken.ShouldBe(original);
            await RequireQueryAsync(originalHost, false).ConfigureAwait(true);
            await originalHost.StopAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
        }

        await using (WebApplication replacementHost = BuildProtectedHost(store, Address(parties), coordinator,
            [$"--Works:Query:PartiesGatewayBearerToken={replacement}"]))
        {
            await replacementHost.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
            await RequireQueryAsync(replacementHost, true).ConfigureAwait(true);
        }

        identityRequests.ShouldBe(4);
        var after = await WorksRuntimeIndexReader.ReadAsync(coordinator, scope, TestContext.Current.CancellationToken).ConfigureAwait(true);
        after.IsAvailable.ShouldBeTrue();
        after.Generation.ShouldBe(before.Generation);
        AssertSameRuntimeDocuments(before.Value.ShouldNotBeNull(), after.Value.ShouldNotBeNull());
        foreach (string aggregate in new[] { "mine", "queue", "foreign" })
        {
            (await coordinator.GetCheckpointAsync(scope, aggregate, TestContext.Current.CancellationToken)
                .ConfigureAwait(true))!.Position.ShouldBe(2);
        }

        async Task RequireQueryAsync(WebApplication host, bool allowed)
        {
            int beforeOperations = store.Operations;
            QueryEnvelope query = ExecutorQuery() with { CallerAuthority = new QueryCallerAuthority("authenticated-caller", [], []) };
            using var client = WorksHttpCatalogFixture.Client(host, Address(host));
            using HttpResponseMessage response = await client.SendAsync(Request("/query", query, channel: true,
                assertion: Assertion("domain-service:query", query: query)), TestContext.Current.CancellationToken).ConfigureAwait(true);
            response.StatusCode.ShouldBe(HttpStatusCode.OK);
            QueryResult result = (await response.Content.ReadFromJsonAsync<QueryResult>(
                cancellationToken: TestContext.Current.CancellationToken).ConfigureAwait(true)).ShouldNotBeNull();
            result.Success.ShouldBe(allowed);
            if (allowed)
            {
                store.Operations.ShouldBeGreaterThan(beforeOperations, "The observation must detect authorized state access.");
                result.Metadata.ShouldNotBeNull().Lifecycle.ShouldBe(ProjectionLifecycleState.Current);
                result.GetPayload().EnumerateArray().Select(item =>
                    item.GetProperty("workItemId").GetProperty("value").GetString()).ShouldBe(["mine", "queue"]);
            }
            else
            {
                result.ErrorMessage.ShouldBe(QueryAdapterFailureReason.Forbidden);
                store.Operations.ShouldBe(beforeOperations, "Revoked authority must deny before any single, bulk or batch state access.");
            }
        }
    }

    [Fact]
    public async Task ProtectedExecutorQueryWithoutForwardedBearerDeniesBeforeIdentityOrWorksStateAccess()
    {
        int identityRequests = 0;
        await using WebApplication parties = BuildPartiesGateway((request, _) =>
        {
            identityRequests++;
            AssertIdentityRequest(request);
            return Results.Ok(new SubmitQueryResponse("identity", JsonSerializer.SerializeToElement(CurrentIdentity())));
        });
        await parties.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
        IReadModelStore store = Substitute.For<IReadModelStore>();
        await using WebApplication app = BuildProtectedHost(store, Address(parties));
        await app.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
        store.ClearReceivedCalls();
        using var client = WorksHttpCatalogFixture.Client(app, Address(app));

        // Canonical EventStore invocation strips the human bearer. The actual Works typed client
        // registration cannot acquire authority from the workload assertion alone.
        foreach (string queryType in new[] { WhatsNextQueryHandler.WhatsNextQueryType, GetWorkItemQueryHandler.GetWorkItemQueryType })
        {
            using HttpResponseMessage response = await client.SendAsync(Request("/query",
                ExecutorQuery() with { QueryType = queryType },
                channel: true, assertion: Assertion("domain-service:query")),
                TestContext.Current.CancellationToken).ConfigureAwait(true);
            response.StatusCode.ShouldBe(HttpStatusCode.OK);
            QueryResult result = (await response.Content.ReadFromJsonAsync<QueryResult>(
                cancellationToken: TestContext.Current.CancellationToken).ConfigureAwait(true)).ShouldNotBeNull();
            result.Success.ShouldBeFalse();
            result.ErrorMessage.ShouldBe(QueryAdapterFailureReason.Forbidden);
        }

        identityRequests.ShouldBe(0);
        store.ReceivedCalls().ShouldBeEmpty();
    }

    [Fact]
    public async Task FrozenSdkRejectsHumanBearerOnAuthenticatedQueryIngressBeforeWorksStateAccess()
    {
        IReadModelStore store = Substitute.For<IReadModelStore>();
        await using WebApplication app = BuildProtectedHost(store, "http://127.0.0.1:8999");
        await app.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
        store.ClearReceivedCalls();
        using var client = WorksHttpCatalogFixture.Client(app, Address(app));
        using HttpResponseMessage response = await client.SendAsync(Request("/query", ExecutorQuery(),
            channel: true, assertion: Assertion("domain-service:query"), bearer: HumanBearer),
            TestContext.Current.CancellationToken).ConfigureAwait(true);
        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        store.ReceivedCalls().ShouldBeEmpty();
    }

    /// <summary>
    /// R29R-B1 qualification. A bound assertion (CallerAuthority plus its digest claim) refuses every caller-identity
    /// mutation before Parties resolution or state access. An unbound assertion leaves the caller named by the
    /// envelope: Works authorizes the tenant, actor, user, party and workload fields as sent, so one captured unbound
    /// assertion can be replayed with another caller's identity. The rows expecting another caller's work record the
    /// open gap tracked in deferred-work.md; a fix must turn them into refusals.
    /// </summary>
    /// <param name="scenario">The envelope and assertion shape submitted to the protected query endpoint.</param>
    /// <param name="expected">The returned work items, or the refusal.</param>
    [Theory]
    [InlineData("unbound-own", "mine,queue")]
    [InlineData("unbound-replayed-forged-actor", "foreign,queue")]
    [InlineData("unbound-forged-actor-detail", "found:foreign")]
    [InlineData("unbound-forged-tenant", "projection-unavailable")]
    [InlineData("unbound-forged-workload", "foreign,mine,queue")]
    [InlineData("unbound-mismatched-party", "Forbidden")]
    [InlineData("unbound-unpermitted-workload", "Forbidden")]
    [InlineData("bound-own", "mine,queue")]
    [InlineData("bound-forged-actor", "safe-denial")]
    [InlineData("bound-forged-workload-only", "safe-denial")]
    [InlineData("bound-coordinator", "safe-denial")]
    [InlineData("digest-without-authority", "safe-denial")]
    public async Task UnboundQueryAssertionsLeaveTheCallerNamedByTheEnvelope(string scenario, string expected)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        const string victimActor = "01ARZ3NDEKTSV4RRFFQ69G5FAW";
        const string otherTenant = "tenant-sdk-other";
        var identityRequests = new List<string>();
        await using WebApplication parties = BuildAuthenticatedPartiesGateway((request, _) =>
        {
            var resolve = request.Payload.ShouldNotBeNull()
                .Deserialize<Hexalith.Parties.Contracts.Queries.ResolvePartyIdentity>(JsonSerializerOptions.Web).ShouldNotBeNull();
            identityRequests.Add(resolve.TenantId + "/" + resolve.PartyId + "@" + resolve.ExpectedActorId);
            // A cooperating directory: it confirms exactly the binding that each request names.
            PartyIdentityResult current = CurrentIdentity();
            PartyIdentityEvidence evidence = current.Evidence!;
            PartyIdentityResult resolved = resolve.PartyId == "party-other" && resolve.ExpectedActorId == victimActor
                ? current with { Evidence = evidence with { PartyId = "party-other",
                    HumanBinding = evidence.HumanBinding! with { PartyId = "party-other", ActorId = victimActor } } }
                : resolve.TenantId == otherTenant
                    ? current with { Evidence = evidence with { TenantId = otherTenant,
                        HumanBinding = evidence.HumanBinding! with { TenantId = otherTenant } } }
                    : current;
            return Results.Ok(new SubmitQueryResponse("identity", JsonSerializer.SerializeToElement(resolved)));
        });
        await parties.StartAsync(ct).ConfigureAwait(true);
        var store = new QueryWindowStore(new InMemoryReadModelStore());
        var coordinator = new SharedProjectionEpochCoordinator(store, store);
        await PopulateRuntimeAsync(coordinator).ConfigureAwait(true);
        store.Observe = true;
        await using WebApplication app = BuildProtectedHost(store, Address(parties), coordinator,
            [$"--Works:Query:PartiesGatewayBearerToken={ServiceBearer()}", "--Works:Query:PermittedCoordinatorWorkloads:0=scheduler"]);
        await app.StartAsync(ct).ConfigureAwait(true);
        using var client = WorksHttpCatalogFixture.Client(app, Address(app));

        QueryEnvelope own = ExecutorQuery() with { Payload = JsonSerializer.SerializeToUtf8Bytes(new { partyId = "party-mine" }) };
        QueryEnvelope ownBound = own with { CallerAuthority = new QueryCallerAuthority("authenticated-caller", [], []) };
        QueryEnvelope ForgeActor(QueryEnvelope query) => query with
        {
            OriginalActorId = victimActor,
            UserId = victimActor,
            Payload = JsonSerializer.SerializeToUtf8Bytes(new { partyId = "party-other" }),
        };
        QueryEnvelope Coordinator(QueryEnvelope query, string workload) => query with
        {
            IsDelegated = false,
            OriginalActorId = null,
            AuthenticatedWorkloadId = workload,
        };
        string ownAssertion = Assertion("domain-service:query");
        int operationsBefore = 0;
        (QueryEnvelope sent, string assertion) = scenario switch
        {
            "unbound-own" => (own, ownAssertion),
            "unbound-replayed-forged-actor" => (ForgeActor(own), ownAssertion),
            "unbound-forged-actor-detail" => (ForgeActor(own) with { AggregateId = "foreign", QueryType = GetWorkItemQueryHandler.GetWorkItemQueryType }, ownAssertion),
            "unbound-forged-tenant" => (own with { TenantId = otherTenant }, ownAssertion),
            "unbound-forged-workload" => (Coordinator(own, "scheduler"), ownAssertion),
            "unbound-mismatched-party" => (own with { Payload = JsonSerializer.SerializeToUtf8Bytes(new { partyId = "party-other" }) }, ownAssertion),
            "unbound-unpermitted-workload" => (Coordinator(own, "rogue"), ownAssertion),
            "bound-own" => (ownBound, Assertion("domain-service:query", query: ownBound)),
            "bound-forged-actor" => (ForgeActor(ownBound), Assertion("domain-service:query", query: ownBound)),
            "bound-forged-workload-only" => (ownBound with { AuthenticatedWorkloadId = "scheduler" }, Assertion("domain-service:query", query: ownBound)),
            "bound-coordinator" => (Coordinator(ownBound, "scheduler"), Assertion("domain-service:query", query: Coordinator(ownBound, "scheduler"))),
            "digest-without-authority" => (own, Assertion("domain-service:query", query: ownBound)),
            _ => throw new ArgumentOutOfRangeException(nameof(scenario)),
        };
        if (scenario == "unbound-replayed-forged-actor")
        {
            // The legitimate request consumes nothing: the same unbound assertion string is accepted again.
            using HttpResponseMessage legitimate = await client.SendAsync(Request("/query", own, channel: true, assertion: ownAssertion), ct).ConfigureAwait(true);
            legitimate.StatusCode.ShouldBe(HttpStatusCode.OK);
            identityRequests.Clear();
            operationsBefore = store.Operations;
        }

        using HttpResponseMessage response = await client.SendAsync(Request("/query", sent, channel: true, assertion: assertion), ct).ConfigureAwait(true);
        string outcome;
        if (response.StatusCode != HttpStatusCode.OK)
        {
            outcome = "http-" + (int)response.StatusCode;
        }
        else
        {
            QueryResult result = (await response.Content.ReadFromJsonAsync<QueryResult>(cancellationToken: ct).ConfigureAwait(true)).ShouldNotBeNull();
            outcome = !result.Success ? result.ErrorMessage ?? "failure"
                : sent.QueryType == GetWorkItemQueryHandler.GetWorkItemQueryType
                    ? (result.GetPayload().GetProperty("found").GetBoolean() ? "found:" : "missing:") + sent.AggregateId
                    : string.Join(',', result.GetPayload().EnumerateArray().Select(item => item.GetProperty("workItemId").GetProperty("value").GetString()));
        }

        bool gap = scenario is "unbound-replayed-forged-actor" or "unbound-forged-actor-detail" or "unbound-forged-tenant" or "unbound-forged-workload";
        if (gap)
            outcome.ShouldBe(expected, "R29R-B1 open gap (deferred-work.md): an unbound assertion admits the identity named by the envelope. Update this row when the gap closes.");
        else
            outcome.ShouldBe(expected);
        // Every refusal precedes Works state access. Bound refusals also precede Parties resolution; unbound policy
        // refusals show which checks still hold: the Parties binding must match, and the workload must be permitted.
        bool refused = expected is "safe-denial" or "Forbidden";
        if (refused)
            (store.Operations - operationsBefore).ShouldBe(0, "A refusal must precede every Works state read.");
        else
            (store.Operations - operationsBefore).ShouldBeGreaterThan(0, "An admitted query reads the named tenant's projection.");
        identityRequests.ShouldBe(scenario switch
        {
            "unbound-own" or "bound-own" => [Tenant + "/party-mine@" + Actor],
            "unbound-replayed-forged-actor" or "unbound-forged-actor-detail" => [Tenant + "/party-other@" + victimActor],
            "unbound-forged-tenant" => [otherTenant + "/party-mine@" + Actor],
            "unbound-mismatched-party" => [Tenant + "/party-other@" + Actor],
            _ => [],
        });
    }

    /// <summary>
    /// R29R-B1 mint-path trace. The public gateway captures and binds caller authority for a Works query only when
    /// <c>Authentication:QueryAuthority:RequiredQueries:work</c> lists it; otherwise the canonical Works query arrives unbound.
    /// A bound delegated query still passes Works authorization end to end.
    /// </summary>
    /// <param name="required">Whether the gateway configuration requires authority for the what's-next query.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PublicGatewayBindsWorksQueryAuthorityOnlyWhenTheDomainRequiresIt(bool required)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var identity = new WorksSdkPlatformAuthorityFixture(Tenant, Actor, Issuer, SigningKey, CurrentIdentity);
        await using WebApplication parties = identity.Build(null);
        await parties.StartAsync(ct).ConfigureAwait(true);
        var store = new InMemoryReadModelStore();
        var coordinator = new SharedProjectionEpochCoordinator(store, store);
        await PopulateRuntimeAsync(coordinator).ConfigureAwait(true);
        await using WebApplication domain = BuildProtectedHost(store, Address(parties), coordinator,
            [$"--Works:Query:PartiesGatewayBearerToken={ServiceBearer()}"]);
        await domain.StartAsync(ct).ConfigureAwait(true);
        using var domainClient = WorksHttpCatalogFixture.Client(domain, Address(domain));
        var authority = domain.Services.GetRequiredService<Hexalith.EventStore.ServiceDefaults.Routing.IRouteCatalogAuthority>();
        var invoked = new List<QueryEnvelope>();
        HttpStatusCode? domainStatus = null;
        // Stands in for DaprDomainQueryInvoker, which signs the outbound assertion with the query digest only when the
        // gateway captured CallerAuthority; this test observes the gateway's capture decision, not the Dapr transport.
        var invoker = new WorksGatewayDomainQueryInvoker(async (query, token) =>
        {
            invoked.Add(query);
            using var call = Request("/query", query, channel: true, assertion: Assertion("domain-service:query",
                query: query.CallerAuthority is null ? null : query));
            using var response = await domainClient.SendAsync(call, token).ConfigureAwait(false);
            domainStatus = response.StatusCode;
            return response.StatusCode == HttpStatusCode.OK
                ? (await response.Content.ReadFromJsonAsync<QueryResult>(cancellationToken: token).ConfigureAwait(false))!
                : QueryResult.Failure("domain-" + (int)response.StatusCode);
        });
        var inner = Substitute.For<Hexalith.EventStore.Server.Queries.IQueryRouter>();
        var registry = Substitute.For<Hexalith.EventStore.Queries.IDomainQueryHandlerRegistry>();
        var router = new Hexalith.EventStore.Queries.HandlerAwareQueryRouter(authority, inner, registry, invoker,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<Hexalith.EventStore.Queries.HandlerAwareQueryRouter>.Instance);
        await using WebApplication gateway = WorksGatewayHttpFixture.Build(authority, router,
            Substitute.For<Hexalith.EventStore.Server.Commands.ICommandRouter>(), new InMemoryCommandStatusStore(), new InMemoryCommandArchiveStore(),
            Issuer, SigningKey, required
                ? new Dictionary<string, string?> { ["Authentication:QueryAuthority:RequiredQueries:work:0"] = WhatsNextQueryHandler.WhatsNextQueryType }
                : null);
        await gateway.StartAsync(ct).ConfigureAwait(true);
        using var client = new HttpClient { BaseAddress = new Uri(Address(gateway)) };
        using var request = Request("/api/v1/queries", new SubmitQueryRequest(Tenant, "work", "mine", WhatsNextQueryHandler.WhatsNextQueryType,
            Payload: JsonSerializer.SerializeToElement(new { partyId = "party-mine" })), bearer: GatewayUiToken("ui"));
        using var result = await client.SendAsync(request, ct).ConfigureAwait(true);
        result.StatusCode.ShouldBe(HttpStatusCode.OK, await result.Content.ReadAsStringAsync(ct).ConfigureAwait(true));
        var body = (await result.Content.ReadFromJsonAsync<SubmitQueryResponse>(cancellationToken: ct).ConfigureAwait(true))!;
        body.Payload.EnumerateArray().Select(item => item.GetProperty("workItemId").GetProperty("value").GetString()).ShouldBe(["mine", "queue"]);
        domainStatus.ShouldBe(HttpStatusCode.OK);
        QueryEnvelope minted = invoked.ShouldHaveSingleItem();
        minted.UserId.ShouldBe(Actor);
        minted.OriginalActorId.ShouldBe(Actor);
        minted.AuthenticatedWorkloadId.ShouldBe("eventstore");
        minted.IsDelegated.ShouldBeTrue();
        if (required)
        {
            QueryCallerAuthority captured = minted.CallerAuthority.ShouldNotBeNull();
            captured.Origin.ShouldBe("authenticated-caller");
            captured.Permissions.ShouldContain("query:read");
        }
        else
        {
            minted.CallerAuthority.ShouldBeNull("the canonical Works query is not listed, so the gateway mints an unbound assertion");
        }

        inner.ReceivedCalls().ShouldBeEmpty();
        registry.ReceivedCalls().ShouldBeEmpty();
    }

    [Theory]
    [InlineData("/query")]
    [InlineData("/query/")]
    [InlineData("/QUERY")]
    public async Task GatewayOnlyIngressAppliesToEveryQueryRouteSpelling(string route)
    {
        var store = new QueryWindowStore(new InMemoryReadModelStore());
        await using WebApplication app = BuildProtectedHost(store, "http://127.0.0.1:8999", settings:
            ["--Works:Query:GatewayWorkloadId=designated-gateway", "--Authentication:QueryAuthority:GatewayWorkloadId=designated-gateway",
                "--Works:Query:PermittedCoordinatorWorkloads:0=scheduler"]);
        await app.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
        store.Observe = true;
        using var client = WorksHttpCatalogFixture.Client(app, Address(app));
        QueryEnvelope query = ExecutorQuery() with
        {
            IsDelegated = false,
            OriginalActorId = null,
            AuthenticatedWorkloadId = "scheduler",
        };
        using HttpResponseMessage response = await client.SendAsync(Request(route, query,
            channel: true, assertion: Assertion("domain-service:query")),
            TestContext.Current.CancellationToken).ConfigureAwait(true);
        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        store.Operations.ShouldBe(0);
    }

    [Fact]
    public async Task Query_and_named_projection_require_channel_and_exact_operation_assertions()
    {
        await using WebApplication app = WorksHost.Build(
            [
                "--environment=Development",
                "--Logging:LogLevel:Default=Error",
                "--Works:Projection:UseSdkDelivery=true",
                "--Works:Query:PartiesGatewayBaseAddress=http://127.0.0.1:8999",
                "--Works:Recovery:RunReconciliationOnStartup=false",
                $"--{DaprAppChannelToken.ConfigurationKey}={ChannelToken}",
                $"--EventStore:DomainService:AppId={AppId}",
                $"--Authentication:JwtBearer:Issuer={Issuer}",
                "--Authentication:JwtBearer:Audience=hexalith-eventstore",
                $"--Authentication:JwtBearer:SigningKey={SigningKey}",
                $"--Authentication:JwtBearer:AllowedAlgorithms:0={SecurityAlgorithms.HmacSha256}",
                "--Authentication:JwtBearer:RequireHttpsMetadata=false",
            ], webHost => webHost.UseUrls("http://127.0.0.1:0"), services => WorksHttpCatalogFixture.Register(services, AppId));
        await app.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
        string address = app.Services.GetRequiredService<IServer>().Features
            .Get<IServerAddressesFeature>().ShouldNotBeNull().Addresses.Single();
        using var client = WorksHttpCatalogFixture.Client(app, address);
        QueryEnvelope query = new("tenant-sdk", "work", "work-sdk", WhatsNextQueryHandler.WhatsNextQueryType,
            [], "corr-http", "untrusted-user", null, false, null, null, "eventstore", false, null, null);

        foreach (string route in new[] { "/query", "/project/v2", "/project" })
        {
            using HttpResponseMessage missing = await client.SendAsync(Request(route, query),
                TestContext.Current.CancellationToken).ConfigureAwait(true);
            missing.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);

            using HttpResponseMessage channelOnly = await client.SendAsync(Request(route, query, channel: true),
                TestContext.Current.CancellationToken).ConfigureAwait(true);
            channelOnly.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);

            using HttpResponseMessage wrongOperation = await client.SendAsync(Request(route, query,
                channel: true, assertion: Assertion("domain-service:process")),
                TestContext.Current.CancellationToken).ConfigureAwait(true);
            wrongOperation.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        }

        using HttpResponseMessage validQuery = await client.SendAsync(Request("/query", query,
            channel: true, assertion: Assertion("domain-service:query")),
            TestContext.Current.CancellationToken).ConfigureAwait(true);
        validQuery.StatusCode.ShouldBe(HttpStatusCode.OK);
        QueryResult? denied = await validQuery.Content.ReadFromJsonAsync<QueryResult>(
            cancellationToken: TestContext.Current.CancellationToken).ConfigureAwait(true);
        denied.ShouldNotBeNull().Success.ShouldBeFalse();
        denied.ErrorMessage.ShouldBe(QueryAdapterFailureReason.Forbidden);

        using HttpResponseMessage validNamed = await client.SendAsync(Request("/project/v2", query,
            channel: true, assertion: Assertion("domain-service:project")),
            TestContext.Current.CancellationToken).ConfigureAwait(true);
        validNamed.StatusCode.ShouldNotBe(HttpStatusCode.Unauthorized);
        validNamed.StatusCode.ShouldNotBe(HttpStatusCode.Forbidden);

        // The canonical SDK has no legacy handler in named-delivery mode. Its 404 closes the
        // gateway's legacy intent, so subsequent commands can advance the named projection.
        using HttpResponseMessage legacyUnavailable = await client.SendAsync(Request("/project",
            new ProjectionRequest("tenant-sdk", "work", "work-sdk", []),
            channel: true, assertion: Assertion("domain-service:project")),
            TestContext.Current.CancellationToken).ConfigureAwait(true);
        legacyUnavailable.StatusCode.ShouldBe(HttpStatusCode.NotFound);

        using HttpResponseMessage foreignOrigin = await client.SendAsync(Request("/query", query,
            channel: true, assertion: Assertion("domain-service:query", "other-caller")),
            TestContext.Current.CancellationToken).ConfigureAwait(true);
        foreignOrigin.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    /// <summary>The actual Works host refuses unprotected legacy routes before accepting requests.</summary>
    /// <param name="route">An SDK operation, discovery, actor or subscription route without its required policy.</param>
    /// <param name="topic">Whether the endpoint receives pub/sub deliveries.</param>
    [Theory]
    [InlineData("/project", false)]
    [InlineData("/dapr/config", false)]
    [InlineData("/actors/WorksSdkReminderActor/test/method/ScheduleResumeAsync", false)]
    [InlineData("/work/events", true)]
    public async Task UnprotectedLegacyRoutesFailTheSdkStartupInventory(string route, bool topic)
    {
        await using WebApplication app = BuildProtectedHost(new InMemoryReadModelStore(), "http://127.0.0.1:8999");
        RouteHandlerBuilder endpoint = app.MapPost(route, () => Results.NoContent());
        if (topic) endpoint.WithTopic("pubsub", "work.events");
        InvalidOperationException refusal = await Should.ThrowAsync<InvalidOperationException>(() =>
            app.StartAsync(TestContext.Current.CancellationToken)).ConfigureAwait(true);
        refusal.Message.ShouldContain("HTTP endpoint inventory failed");
        refusal.Message.ShouldContain(route);
    }

    [Fact]
    public async Task Event_delivery_and_actor_callbacks_require_the_sidecar_channel()
    {
        await using WebApplication app = WorksHost.Build(
            [
                "--environment=Development",
                "--Logging:LogLevel:Default=Error",
                "--Works:Recovery:RunReconciliationOnStartup=false",
                "--Works:Query:PartiesGatewayBaseAddress=http://127.0.0.1:8999",
                $"--{DaprAppChannelToken.ConfigurationKey}={ChannelToken}",
                $"--EventStore:DomainService:AppId={AppId}",
                $"--Authentication:JwtBearer:Issuer={Issuer}",
                "--Authentication:JwtBearer:Audience=hexalith-eventstore",
                $"--Authentication:JwtBearer:SigningKey={SigningKey}",
                $"--Authentication:JwtBearer:AllowedAlgorithms:0={SecurityAlgorithms.HmacSha256}",
                "--Authentication:JwtBearer:RequireHttpsMetadata=false",
            ], webHost => webHost.UseUrls("http://127.0.0.1:0"));
        await app.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
        string address = app.Services.GetRequiredService<IServer>().Features
            .Get<IServerAddressesFeature>().ShouldNotBeNull().Addresses.Single();
        using var client = new HttpClient { BaseAddress = new Uri(address) };

        using var discovery = new HttpRequestMessage(HttpMethod.Get, "/dapr/config");
        discovery.Headers.Add(DaprAppChannelToken.HeaderName, ChannelToken);
        using HttpResponseMessage discovered = await client.SendAsync(discovery, TestContext.Current.CancellationToken).ConfigureAwait(true);
        discovered.StatusCode.ShouldBe(HttpStatusCode.OK);
        using JsonDocument config = await JsonDocument.ParseAsync(await discovered.Content.ReadAsStreamAsync(TestContext.Current.CancellationToken)
            .ConfigureAwait(true), cancellationToken: TestContext.Current.CancellationToken).ConfigureAwait(true);
        config.RootElement.GetProperty("entities").EnumerateArray().Select(entity => entity.GetString())
            .ShouldContain("WorksSdkReminderActor");

        RouteEndpoint[] actorRoutes = [.. app.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(endpoint => endpoint.RoutePattern.RawText?.Contains("actors/", StringComparison.Ordinal) == true)];
        foreach (string suffix in new[] { "/method/{methodName}", "/method/remind/{reminderName}" })
        {
            RouteEndpoint endpoint = actorRoutes.Single(endpoint => endpoint.RoutePattern.RawText!.EndsWith(suffix, StringComparison.Ordinal));
            endpoint.Metadata.GetMetadata<HttpMethodMetadata>().ShouldNotBeNull().HttpMethods.ShouldContain("PUT");
            endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>().Select(data => data.Policy)
                .ShouldContain(EventStoreDomainServicePolicies.SidecarChannel);
        }

        foreach ((HttpMethod method, string route) in new[] { (HttpMethod.Post, "/work/events"), (HttpMethod.Post, "/work-tree/events"),
            (HttpMethod.Get, "/dapr/config"),
            (HttpMethod.Delete, "/actors/WorksSdkReminderActor/unused-synthetic-actor") })
        {
            using var missing = new HttpRequestMessage(method, route);
            using HttpResponseMessage missingResponse = await client.SendAsync(missing,
                TestContext.Current.CancellationToken).ConfigureAwait(true);
            missingResponse.StatusCode.ShouldBe(HttpStatusCode.Unauthorized, route);

            using var wrong = new HttpRequestMessage(method, route);
            wrong.Headers.Add(DaprAppChannelToken.HeaderName, "not-the-channel-token");
            using HttpResponseMessage wrongResponse = await client.SendAsync(wrong,
                TestContext.Current.CancellationToken).ConfigureAwait(true);
            wrongResponse.StatusCode.ShouldBe(HttpStatusCode.Unauthorized, route);

            using var valid = new HttpRequestMessage(method, route);
            valid.Headers.Add(DaprAppChannelToken.HeaderName, ChannelToken);
            using HttpResponseMessage validResponse = await client.SendAsync(valid,
                TestContext.Current.CancellationToken).ConfigureAwait(true);
            validResponse.StatusCode.ShouldNotBe(HttpStatusCode.Unauthorized, route);
            validResponse.StatusCode.ShouldNotBe(HttpStatusCode.Forbidden, route);
            if (method == HttpMethod.Delete) validResponse.StatusCode.ShouldBe(HttpStatusCode.OK, route);
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("disabled-reader")]
    [InlineData("untrusted-reader")]
    [InlineData("inactive-actor")]
    [InlineData("expired")]
    [InlineData("missing")]
    [InlineData("binding-actor")]
    [InlineData("expired-binding")]
    [InlineData("unsafe-custody")]
    [InlineData("unavailable-custody")]
    [InlineData("missing-service-surface")]
    [InlineData("ui-service-surface")]
    public async Task ProtectedExecutorUsesCanonicalGatewayAndRealPlatformReaderAdmission(string? failure)
    {
        var authority = new WorksSdkPlatformAuthorityFixture(Tenant, Actor, Issuer, SigningKey, CurrentIdentity);
        await using WebApplication parties = authority.Build(failure);
        await parties.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
        var persisted = new InMemoryReadModelStore();
        var coordinator = new SharedProjectionEpochCoordinator(persisted, persisted);
        await PopulateRuntimeAsync(coordinator).ConfigureAwait(true);
        IReadModelStore forbiddenStore = Substitute.For<IReadModelStore>();
        IReadModelStore store = failure is null ? persisted : forbiddenStore;
        string[] settings = failure == "missing" ? [] : [$"--Works:Query:PartiesGatewayBearerToken={ServiceBearer(failure == "expired",
            surface: failure == "missing-service-surface" ? null : failure == "ui-service-surface" ? "ui" : "service")}"];
        await using WebApplication app = BuildProtectedHost(store, Address(parties), failure is null ? coordinator : null, settings);
        await app.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
        forbiddenStore.ClearReceivedCalls();
        using var client = WorksHttpCatalogFixture.Client(app, Address(app));
        foreach (string queryType in new[] { WhatsNextQueryHandler.WhatsNextQueryType, GetWorkItemQueryHandler.GetWorkItemQueryType })
        {
            using HttpResponseMessage response = await client.SendAsync(Request("/query", ExecutorQuery() with { QueryType = queryType },
                channel: true, assertion: Assertion("domain-service:query")), TestContext.Current.CancellationToken).ConfigureAwait(true);
            response.StatusCode.ShouldBe(HttpStatusCode.OK);
            QueryResult result = (await response.Content.ReadFromJsonAsync<QueryResult>(cancellationToken: TestContext.Current.CancellationToken)
                .ConfigureAwait(true)).ShouldNotBeNull();
            result.Success.ShouldBe(failure is null);
            if (failure is null)
            {
                result.Metadata.ShouldNotBeNull().Lifecycle.ShouldBe(ProjectionLifecycleState.Current);
                if (queryType == WhatsNextQueryHandler.WhatsNextQueryType)
                    result.GetPayload().EnumerateArray().Select(item => item.GetProperty("workItemId").GetProperty("value").GetString())
                        .ShouldBe(["mine", "queue"]);
                else result.GetPayload().GetProperty("found").GetBoolean().ShouldBeTrue();
            }
            else result.ErrorMessage.ShouldBe(QueryAdapterFailureReason.Forbidden);
        }
        authority.VerifiedQueries.ShouldBe(failure is null or "binding-actor" or "expired-binding" or "unsafe-custody" or "unavailable-custody" ? 2 : 0);
        forbiddenStore.ReceivedCalls().ShouldBeEmpty();
        var projection = new WorkItemSharedProjectionRebuildHandler(Options.Create(new WorksProjectionOptions { UseSdkDelivery = true }));
        (await coordinator.GetCheckpointAsync(projection.CreateScope(Tenant), "mine", TestContext.Current.CancellationToken)
            .ConfigureAwait(true))!.Position.ShouldBe(2);
    }

    /// <summary>The real public gateway preserves Works query payloads, response routing and independent Party authorization.</summary>
    [Theory]
    [InlineData("get-work-item", "ui", HttpStatusCode.OK)]
    [InlineData("whats-next", "ui", HttpStatusCode.OK)]
    [InlineData("get-work-item", "agent", HttpStatusCode.Forbidden)]
    [InlineData("whats-next", "missing", HttpStatusCode.Forbidden)]
    [InlineData("get-work-item", "forged", HttpStatusCode.Unauthorized)]
    [InlineData("whats-next", "forged-header", HttpStatusCode.Forbidden)]
    [InlineData("get-work-item", "wrong-tenant", HttpStatusCode.Forbidden)]
    [InlineData("whats-next", "wrong-domain", HttpStatusCode.Forbidden)]
    [InlineData("get-work-item", "wrong-permission", HttpStatusCode.Forbidden)]
    [InlineData("whats-next", "nondelegated", HttpStatusCode.Forbidden)]
    [InlineData("get-work-item", "restricted-party", HttpStatusCode.Forbidden)]
    public async Task PublicGatewayPreservesWorksQueryPayloadAndDomainAuthority(string queryType, string scenario, HttpStatusCode expected)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var identity = new WorksSdkPlatformAuthorityFixture(Tenant, Actor, Issuer, SigningKey, () =>
        {
            var current = CurrentIdentity();
            return scenario == "restricted-party" ? current with { Evidence = current.Evidence! with { IsRestricted = true } } : current;
        });
        await using WebApplication parties = identity.Build(scenario == "restricted-party" ? "restricted-party" : null);
        await parties.StartAsync(ct).ConfigureAwait(true);
        var store = new InMemoryReadModelStore();
        var coordinator = new SharedProjectionEpochCoordinator(store, store);
        await PopulateRuntimeAsync(coordinator).ConfigureAwait(true);
        await using WebApplication domain = BuildProtectedHost(store, Address(parties), coordinator,
            [$"--Works:Query:PartiesGatewayBearerToken={ServiceBearer()}"]);
        await domain.StartAsync(ct).ConfigureAwait(true);
        using var domainClient = WorksHttpCatalogFixture.Client(domain, Address(domain));
        var authority = domain.Services.GetRequiredService<Hexalith.EventStore.ServiceDefaults.Routing.IRouteCatalogAuthority>();
        int invocations = 0;
        var invoker = new WorksGatewayDomainQueryInvoker(async (query, token) =>
        {
            invocations++;
            query.Payload.ShouldBe(JsonSerializer.SerializeToUtf8Bytes(new { partyId = "party-mine" }));
            query.OriginalActorId.ShouldBe(Actor);
            query.AuthenticatedWorkloadId.ShouldBe("eventstore");
            query.IsDelegated.ShouldBe(scenario != "nondelegated");
            using var call = Request("/query", query, channel: true, assertion: Assertion("domain-service:query",
                query: query.CallerAuthority is null ? null : query));
            using var response = await domainClient.SendAsync(call, token).ConfigureAwait(false);
            response.StatusCode.ShouldBe(HttpStatusCode.OK);
            return (await response.Content.ReadFromJsonAsync<QueryResult>(cancellationToken: token).ConfigureAwait(false))!;
        });
        var inner = Substitute.For<Hexalith.EventStore.Server.Queries.IQueryRouter>();
        var registry = Substitute.For<Hexalith.EventStore.Queries.IDomainQueryHandlerRegistry>();
        var router = new Hexalith.EventStore.Queries.HandlerAwareQueryRouter(authority, inner, registry, invoker,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<Hexalith.EventStore.Queries.HandlerAwareQueryRouter>.Instance);
        await using WebApplication gateway = WorksGatewayHttpFixture.Build(authority, router,
            Substitute.For<Hexalith.EventStore.Server.Commands.ICommandRouter>(), new InMemoryCommandStatusStore(), new InMemoryCommandArchiveStore(), Issuer, SigningKey);
        await gateway.StartAsync(ct).ConfigureAwait(true);
        using var client = new HttpClient { BaseAddress = new Uri(Address(gateway)) };
        using var request = Request("/api/v1/queries", new SubmitQueryRequest(Tenant, "work", "mine", queryType,
            Payload: JsonSerializer.SerializeToElement(new { partyId = "party-mine" })), bearer: GatewayUiToken(scenario));
        if (scenario == "forged-header") request.Headers.Add("X-EventStore-Surface", "ui");
        using var result = await client.SendAsync(request, ct).ConfigureAwait(true);
        result.StatusCode.ShouldBe(expected, await result.Content.ReadAsStringAsync(ct).ConfigureAwait(true));
        if (expected == HttpStatusCode.OK)
        {
            var body = (await result.Content.ReadFromJsonAsync<SubmitQueryResponse>(cancellationToken: ct).ConfigureAwait(true))!;
            if (queryType == GetWorkItemQueryHandler.GetWorkItemQueryType) body.Payload.GetProperty("found").GetBoolean().ShouldBeTrue();
            else body.Payload.ValueKind.ShouldBe(JsonValueKind.Array);
            invocations.ShouldBe(1);
            identity.VerifiedQueries.ShouldBeGreaterThan(0);
        }
        else if (scenario is not ("nondelegated" or "restricted-party"))
        {
            invocations.ShouldBe(0);
            identity.VerifiedQueries.ShouldBe(0);
        }
        inner.ReceivedCalls().ShouldBeEmpty();
        registry.ReceivedCalls().ShouldBeEmpty();
    }

    /// <summary>Actual public command admission retains UI-only eligibility, existing RBAC and durable advisory writes.</summary>
    [Theory]
    [InlineData("ui", HttpStatusCode.Accepted)]
    [InlineData("agent", HttpStatusCode.Forbidden)]
    [InlineData("missing", HttpStatusCode.Forbidden)]
    [InlineData("forged", HttpStatusCode.Unauthorized)]
    [InlineData("forged-header", HttpStatusCode.Forbidden)]
    [InlineData("wrong-tenant", HttpStatusCode.Forbidden)]
    [InlineData("wrong-domain", HttpStatusCode.Forbidden)]
    [InlineData("wrong-permission", HttpStatusCode.Forbidden)]
    public async Task PublicGatewayPreservesWorksCommandAdmission(string scenario, HttpStatusCode expected)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using WebApplication domain = BuildProtectedHost(new InMemoryReadModelStore(), "http://127.0.0.1:8999");
        await domain.StartAsync(ct).ConfigureAwait(true);
        var authority = domain.Services.GetRequiredService<Hexalith.EventStore.ServiceDefaults.Routing.IRouteCatalogAuthority>();
        var commands = Substitute.For<Hexalith.EventStore.Server.Commands.ICommandRouter>();
        commands.RouteCommandAsync(Arg.Any<Hexalith.EventStore.Server.Pipeline.Commands.SubmitCommand>(), Arg.Any<CancellationToken>())
            .Returns(new Hexalith.EventStore.Server.Actors.CommandProcessingResult(true));
        var statuses = new InMemoryCommandStatusStore();
        var archives = new InMemoryCommandArchiveStore();
        await using WebApplication gateway = WorksGatewayHttpFixture.Build(authority,
            Substitute.For<Hexalith.EventStore.Server.Queries.IQueryRouter>(), commands, statuses, archives, Issuer, SigningKey);
        await gateway.StartAsync(ct).ConfigureAwait(true);
        using var client = new HttpClient { BaseAddress = new Uri(Address(gateway)) };
        using var request = Request("/api/v1/commands", new SubmitCommandRequest("gateway-create-message", Tenant, "work", "gateway-create", nameof(CreateWorkItem),
            JsonSerializer.SerializeToElement(new CreateWorkItem(new TenantId(Tenant), new WorkItemId("gateway-create"), "UI command proof"))),
            bearer: GatewayUiToken(scenario, "command:submit"));
        if (scenario == "forged-header") request.Headers.Add("X-EventStore-Surface", "ui");
        using var response = await client.SendAsync(request, ct).ConfigureAwait(true);
        response.StatusCode.ShouldBe(expected);
        if (expected == HttpStatusCode.Accepted)
        {
            await commands.Received(1).RouteCommandAsync(Arg.Is<Hexalith.EventStore.Server.Pipeline.Commands.SubmitCommand>(command =>
                command.Tenant == Tenant && command.Domain == "work" && command.CommandType == nameof(CreateWorkItem)), Arg.Any<CancellationToken>());
            statuses.GetStatusCount().ShouldBe(1);
            archives.GetArchiveCount().ShouldBe(1);
        }
        else
        {
            commands.ReceivedCalls().ShouldBeEmpty();
            statuses.GetStatusCount().ShouldBe(0);
            archives.GetArchiveCount().ShouldBe(0);
        }
    }

    private static string GatewayUiToken(string scenario, string permission = "query:read")
    {
        var claims = new Dictionary<string, object>
        {
            ["sub"] = Actor, ["azp"] = "eventstore", ["eventstore:tenant"] = scenario == "wrong-tenant" ? "foreign-tenant" : Tenant,
            ["eventstore:domain"] = scenario == "wrong-domain" ? "foreign" : "work",
            ["eventstore:permission"] = scenario == "wrong-permission" ? "unrelated" : permission,
        };
        if (scenario != "missing") claims["eventstore:surface"] = scenario is "agent" or "forged-header" ? "agent" : "ui";
        if (scenario != "nondelegated") claims["act"] = JsonSerializer.Serialize(new { sub = "synthetic-delegated-ui" });
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Issuer, Audience = WorksGatewayHttpFixture.Audience, Expires = DateTime.UtcNow.AddMinutes(5), Claims = claims,
            SigningCredentials = new(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(scenario == "forged" ? SigningKey + "-foreign" : SigningKey)), SecurityAlgorithms.HmacSha256),
        });
    }

    private static void AssertSameRuntimeDocuments(WorksRuntimeIndexView before, WorksRuntimeIndexView after)
    {
        after.Documents.Keys.Order(StringComparer.Ordinal).ShouldBe(before.Documents.Keys.Order(StringComparer.Ordinal));
        foreach ((string key, WorksRuntimeDocument? prior) in before.Documents)
        {
            WorksRuntimeDocument current = after.Documents[key].ShouldNotBeNull();
            WorksRuntimeDocument expected = prior.ShouldNotBeNull();
            current.Kind.ShouldBe(expected.Kind);
            current.Value.GetRawText().ShouldBe(expected.Value.GetRawText());
        }
    }

    private static HttpRequestMessage Request(string route, object query, bool channel = false, string? assertion = null, string? bearer = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, route)
        {
            Content = JsonContent.Create(query, options: JsonSerializerOptions.Web),
        };
        if (channel)
        {
            request.Headers.Add(DaprAppChannelToken.HeaderName, ChannelToken);
        }

        if (assertion is not null)
        {
            request.Headers.Add(EventStoreWorkloadAuthenticationDefaults.AssertionHeaderName, assertion);
        }

        if (bearer is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        }

        return request;
    }

    [Theory]
    [InlineData("ordinary")]
    [InlineData("scheduled")]
    [InlineData("cascade")]
    [InlineData("stale")]
    [InlineData("missing-origin")]
    [InlineData("audit-outage")]
    [InlineData("purpose")]
    [InlineData("workload")]
    [InlineData("kind")]
    [InlineData("digest")]
    [InlineData("target")]
    [InlineData("causation")]
    [InlineData("caller")]
    public async Task ExpiryRequiresAuthenticatedBoundOriginAndCurrentWitness(string scenario)
    {
        var store = new InMemoryReadModelStore();
        await using WebApplication app = BuildProtectedHost(scenario == "audit-outage" ? new OriginAuditUnavailableReadModelStore(store) : store, "http://127.0.0.1:8999", settings:
            ["--Works:Recovery:UseSdkRuntime=true", "--EventStore:Processes:ReconciliationEnabled=false", "--EventStore:Reminders:ReconciliationEnabled=false"]);
        await app.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
        using var client = WorksHttpCatalogFixture.Client(app, Address(app));
        var tenant = new TenantId(Tenant);
        var item = new WorkItemId("expiry-origin");
        DateTimeOffset due = DateTimeOffset.UnixEpoch.AddDays(1);
        WorkItemExpirySchedule Witness(long revision) => new(due,
            ReminderIdentityCodec.ComputeScheduleToken(Tenant, item.Value, due, revision), revision);
        var state = new WorkItemState();
        state.Apply(new WorkItemCreated(item.Value, 1, tenant, item, new Obligation("origin proof"), Expiry: scenario == "ordinary" ? null : Witness(2)));
        var command = new ExpireWorkItem(tenant, item, scenario is "ordinary" or "cascade" ? null : Witness(scenario == "stale" ? 1 : 2));
        byte[] payload = JsonSerializer.SerializeToUtf8Bytes(command);
        string kind = scenario == "cascade" ? EffectKindCatalog.CascadeExpire : scenario == "kind" ? EffectKindCatalog.DateResume : EffectKindCatalog.Expiry;
        var identity = new EffectIdentity(Tenant, "work", "source-origin", 9, kind, "work", item.Value, 0);
        string message = EffectIdentityCodec.ComputeMessageId(identity);
        string workload = scenario == "workload" ? "other-worker" : "works";
        var envelope = new CommandEnvelope(message, Tenant, "work", item.Value, nameof(ExpireWorkItem),
            payload, message, "committed-source", workload, new() { ["trusted-purpose"] = "works.cascade-expire" });
        var request = new DomainServiceRequest(envelope, state)
        {
            TrustedEffectOrigin = scenario is "ordinary" or "missing-origin" ? null : new TrustedEffectOrigin(identity, workload,
                scenario is "purpose" or "audit-outage" ? "wrong-purpose" : WorksEffectPurposes.ForKind(kind),
                scenario == "causation" ? "different-source" : "committed-source", nameof(ExpireWorkItem),
                EffectIdentityCodec.RenderDigest(SHA256.HashData(payload))),
        };
        if (scenario == "digest") request = request with { Command = envelope with { Payload = [123] } };
        if (scenario == "target") request = request with { Command = envelope with { AggregateId = "foreign-target" } };
        using HttpResponseMessage response = await client.SendAsync(Request("/process", request, channel: true,
            assertion: Assertion("domain-service:process", scenario == "caller" ? "foreign-caller" : "eventstore")),
            TestContext.Current.CancellationToken).ConfigureAwait(true);
        if (scenario is "ordinary" or "scheduled" or "cascade" or "stale")
        {
            response.StatusCode.ShouldBe(HttpStatusCode.OK);
            DomainServiceWireResult result = (await response.Content.ReadFromJsonAsync<DomainServiceWireResult>(
                cancellationToken: TestContext.Current.CancellationToken).ConfigureAwait(true))!;
            result.IsRejection.ShouldBe(scenario == "stale");
            result.Events.Any(value => value.EventTypeName.EndsWith(nameof(WorkItemExpired), StringComparison.Ordinal)).ShouldBe(scenario != "stale");
        }
        else if (scenario == "audit-outage")
        {
            response.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
            response.Headers.RetryAfter!.Delta.ShouldBe(TimeSpan.FromSeconds(1));
            (await response.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken)).ShouldBeEmpty();
            store.Snapshot<object>("statestore", "eventstore:trusted-effect-origin:v1:denials").ShouldBeNull();
        }
        else
        {
            response.StatusCode.ShouldBe(scenario == "caller" ? HttpStatusCode.Unauthorized : HttpStatusCode.Forbidden);
            if (scenario == "caller")
                store.Snapshot<object>("statestore", "eventstore:trusted-effect-origin:v1:denials").ShouldBeNull();
            else
            {
                (await response.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken)).ShouldBeEmpty();
                Dictionary<string, JsonElement> audit = store.Snapshot<Dictionary<string, JsonElement>>("statestore", "eventstore:trusted-effect-origin:v1:denials")!;
                audit.ShouldNotBeNull()["count"].GetInt64().ShouldBe(1);
                audit["reasonCode"].GetString().ShouldBe(scenario is "purpose" or "workload" or "kind" or "missing-origin"
                    ? "adapter-authorization-denied" : "origin-binding-denied");
                string safe = JsonSerializer.Serialize(audit);
                safe.ShouldNotContain("committed-source");
                safe.ShouldNotContain("different-source");
                safe.ShouldNotContain("expiry-origin");
                safe.ShouldNotContain(SigningKey);
            }
        }
    }

    [Theory]
    [InlineData(nameof(CancelWorkItem), EffectKindCatalog.CascadeCancel, false, HttpStatusCode.OK, false, Tenant)]
    [InlineData(nameof(CancelWorkItem), EffectKindCatalog.DateResume, false, HttpStatusCode.Forbidden, false, Tenant)]
    [InlineData(nameof(ResumeWorkItem), EffectKindCatalog.DateResume, false, HttpStatusCode.OK, false, Tenant)]
    [InlineData(nameof(ResumeWorkItem), EffectKindCatalog.ChildCompletionResume, false, HttpStatusCode.OK, false, Tenant)]
    [InlineData(nameof(ResumeWorkItem), EffectKindCatalog.Expiry, false, HttpStatusCode.Forbidden, false, Tenant)]
    [InlineData(nameof(ResumeWorkItem), EffectKindCatalog.CascadeCancel, false, HttpStatusCode.Forbidden, false, Tenant)]
    [InlineData(nameof(ExpireWorkItem), EffectKindCatalog.CascadeExpire, true, HttpStatusCode.OK, true, Tenant)]
    [InlineData(nameof(ExpireWorkItem), EffectKindCatalog.Expiry, false, HttpStatusCode.Forbidden, false, Tenant)]
    [InlineData(nameof(CancelWorkItem), EffectKindCatalog.CascadeCancel, false, HttpStatusCode.Forbidden, false, "TENANT-SDK")]
    [InlineData(nameof(CancelWorkItem), EffectKindCatalog.CascadeCancel, false, HttpStatusCode.Forbidden, false, "Tenant-sdk")]
    [InlineData(nameof(ResumeWorkItem), EffectKindCatalog.DateResume, false, HttpStatusCode.Forbidden, false, "TENANT-SDK")]
    [InlineData(nameof(ResumeWorkItem), EffectKindCatalog.DateResume, false, HttpStatusCode.Forbidden, false, "Tenant-sdk")]
    [InlineData(nameof(ExpireWorkItem), EffectKindCatalog.CascadeExpire, true, HttpStatusCode.Forbidden, false, "TENANT-SDK")]
    [InlineData(nameof(ExpireWorkItem), EffectKindCatalog.CascadeExpire, true, HttpStatusCode.Forbidden, false, "Tenant-sdk")]
    public async Task DelegatedOriginMatrixAllowsOnlyItsPurposeCommandPairs(
        string commandType, string kind, bool withWitness, HttpStatusCode expectedStatus, bool expectedRejection, string envelopeTenant)
    {
        var store = new InMemoryReadModelStore();
        await using WebApplication app = BuildProtectedHost(store, "http://127.0.0.1:8999", settings:
            ["--Works:Recovery:UseSdkRuntime=true", "--EventStore:Processes:ReconciliationEnabled=false", "--EventStore:Reminders:ReconciliationEnabled=false"]);
        await app.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
        using var client = WorksHttpCatalogFixture.Client(app, Address(app));
        var tenant = new TenantId(Tenant);
        var item = new WorkItemId("origin-matrix");
        DateTimeOffset due = DateTimeOffset.UnixEpoch.AddDays(1);
        var witness = new WorkItemExpirySchedule(due, ReminderIdentityCodec.ComputeScheduleToken(Tenant, item.Value, due, 2), 2);
        var state = new WorkItemState();
        var created = new WorkItemCreated(item.Value, 1, tenant, item, new Obligation("matrix proof"));
        state.Apply(created);
        AwaitCondition condition = kind == EffectKindCatalog.ChildCompletionResume
            ? AwaitCondition.ChildCompleted(new WorkItemId("completed-child")) : AwaitCondition.DateReached(due);
        object currentState = commandType == nameof(ResumeWorkItem)
            ? Story48Streams.Page(Tenant, item.Value, created, new WorkItemSuspended(item.Value, 2, tenant, item, [condition])).Events
            : state;
        byte[] payload = commandType switch
        {
            nameof(CancelWorkItem) => JsonSerializer.SerializeToUtf8Bytes(new CancelWorkItem(tenant, item)),
            nameof(ResumeWorkItem) => JsonSerializer.SerializeToUtf8Bytes(new ResumeWorkItem(tenant, item, condition)),
            _ => JsonSerializer.SerializeToUtf8Bytes(new ExpireWorkItem(tenant, item, withWitness ? witness : null)),
        };
        var identity = new EffectIdentity(Tenant, "work", "source-matrix", 9, kind, "work", item.Value, 0);
        string message = EffectIdentityCodec.ComputeMessageId(identity);
        var envelope = new CommandEnvelope(message, envelopeTenant, "work", item.Value, commandType,
            payload, message, "committed-source", "works", new() { ["trusted-purpose"] = WorksEffectPurposes.ForKind(kind) });
        var request = new DomainServiceRequest(envelope, currentState)
        {
            TrustedEffectOrigin = new TrustedEffectOrigin(identity, "works", WorksEffectPurposes.ForKind(kind), "committed-source",
                commandType, EffectIdentityCodec.RenderDigest(SHA256.HashData(payload))),
        };
        using HttpResponseMessage response = await client.SendAsync(Request("/process", request, channel: true,
            assertion: Assertion("domain-service:process", "eventstore")), TestContext.Current.CancellationToken).ConfigureAwait(true);
        response.StatusCode.ShouldBe(expectedStatus);
        if (expectedStatus == HttpStatusCode.OK)
        {
            DomainServiceWireResult result = (await response.Content.ReadFromJsonAsync<DomainServiceWireResult>(
                cancellationToken: TestContext.Current.CancellationToken).ConfigureAwait(true))!;
            result.IsRejection.ShouldBe(expectedRejection);
            result.Events.Any(value => value.EventTypeName.EndsWith(nameof(WorkItemCancelled), StringComparison.Ordinal))
                .ShouldBe(commandType == nameof(CancelWorkItem));
            result.Events.Any(value => value.EventTypeName.EndsWith(nameof(WorkItemResumed), StringComparison.Ordinal))
                .ShouldBe(commandType == nameof(ResumeWorkItem));
        }
        else
        {
            (await response.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken)).ShouldBeEmpty();
        }
    }

    /// <summary>Protected command ingress refuses every reserved spelling without mutating persisted projections.</summary>
    [Theory]
    [InlineData("TENANTS", false)]
    [InlineData("TeNaNtS", false)]
    [InlineData("TENANTS", true)]
    [InlineData("TeNaNtS", true)]
    public async Task ReservedTenantHttpCommandPreservesPersistedState(string reserved, bool payloadReserved)
    {
        var store = new InMemoryReadModelStore();
        var coordinator = new SharedProjectionEpochCoordinator(store, store);
        await PopulateRuntimeAsync(coordinator);
        var projection = new WorkItemSharedProjectionRebuildHandler(Options.Create(new WorksProjectionOptions { UseSdkDelivery = true }));
        SharedProjectionScope scope = projection.CreateScope(Tenant);
        var before = await WorksRuntimeIndexReader.ReadAsync(coordinator, scope, TestContext.Current.CancellationToken);
        int beforeCount = store.Count;
        await using WebApplication app = BuildProtectedHost(store, "http://127.0.0.1:8999", coordinator,
            ["--EventStore:Processes:ReconciliationEnabled=false", "--EventStore:Reminders:ReconciliationEnabled=false"]);
        await app.StartAsync(TestContext.Current.CancellationToken);
        using var client = WorksHttpCatalogFixture.Client(app, Address(app));
        var command = new CreateWorkItem(new TenantId(payloadReserved ? reserved : Tenant), new WorkItemId("reserved-http"), "refused");
        var envelope = new CommandEnvelope("01ARZ3NDEKTSV4RRFFQ69G5FAV", payloadReserved ? Tenant : reserved,
            "work", "reserved-http", nameof(CreateWorkItem), JsonSerializer.SerializeToUtf8Bytes(command),
            "01ARZ3NDEKTSV4RRFFQ69G5FAV", null, "actor-reserved", null);

        using HttpResponseMessage response = await client.SendAsync(Request("/process", new DomainServiceRequest(envelope, null),
            channel: true, assertion: Assertion("domain-service:process")), TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.InternalServerError);
        store.Count.ShouldBe(beforeCount);
        var after = await WorksRuntimeIndexReader.ReadAsync(coordinator, scope, TestContext.Current.CancellationToken);
        AssertSameRuntimeDocuments(before.Value.ShouldNotBeNull(), after.Value.ShouldNotBeNull());
        after.Generation.ShouldBe(before.Generation);
        (await coordinator.GetCheckpointAsync(scope, "mine", TestContext.Current.CancellationToken)).ShouldNotBeNull().Position.ShouldBe(2);
        store.Snapshot<object>("statestore", WorksReadModelKeys.PendingDateAwaitRegistryKey).ShouldBeNull();
    }

    /// <summary>An expiry-bearing create or reschedule must address the stream its envelope names.</summary>
    [Theory]
    [InlineData(nameof(CreateWorkItem), "tenant")]
    [InlineData(nameof(CreateWorkItem), "domain")]
    [InlineData(nameof(CreateWorkItem), "aggregate")]
    [InlineData(nameof(RescheduleWorkItem), "tenant")]
    [InlineData(nameof(RescheduleWorkItem), "domain")]
    [InlineData(nameof(RescheduleWorkItem), "aggregate")]
    public void WitnessedCreateAndRescheduleRejectForeignEnvelopeAddress(string commandType, string foreign)
    {
        var tenant = new TenantId(Tenant);
        var item = new WorkItemId("address-matrix");
        DateTimeOffset due = DateTimeOffset.UnixEpoch.AddDays(1);
        var witness = new WorkItemExpirySchedule(due, ReminderIdentityCodec.ComputeScheduleToken(Tenant, item.Value, due, 1), 1);
        CommandEnvelope envelope = new("01ARZ3NDEKTSV4RRFFQ69G5FAV", foreign == "tenant" ? "foreign-tenant" : Tenant,
            foreign == "domain" ? "foreign" : "work", foreign == "aggregate" ? "foreign-item" : item.Value, commandType,
            [123], "01ARZ3NDEKTSV4RRFFQ69G5FAV", null, "test-user", null);
        var state = new WorkItemState();
        state.Apply(new WorkItemCreated(item.Value, 1, tenant, item, new Obligation("address proof")));

        _ = Should.Throw<InvalidOperationException>(() => commandType == nameof(CreateWorkItem)
            ? WorkItemEventStoreAggregate.Handle(new CreateWorkItem(tenant, item, "address proof", Expiry: witness), null, envelope)
            : WorkItemEventStoreAggregate.Handle(new RescheduleWorkItem(tenant, item, new WorkItemSchedule(), Expiry: witness), state, envelope));
    }

    [Fact]
    public async Task ProcessDispositionIngressRequiresProtectedTransportAndCurrentAuthority()
    {
        var store = new InMemoryReadModelStore();
        bool authenticatedPrincipalObserved = false;
        var defaultAuthorizer = new WorksProcessDispositionAuthorizer();
        var observedAuthorizer = Substitute.For<IProcessDispositionAuthorizer>();
        observedAuthorizer.AuthorizeAsync(Arg.Any<System.Security.Claims.ClaimsPrincipal>(), Arg.Any<ProcessSource>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            var principal = call.Arg<System.Security.Claims.ClaimsPrincipal>();
            authenticatedPrincipalObserved = principal.Identity?.IsAuthenticated == true;
            return defaultAuthorizer.AuthorizeAsync(principal, call.Arg<ProcessSource>(), call.Arg<CancellationToken>());
        });
        await using WebApplication app = BuildProtectedHost(store, "http://127.0.0.1:8999", settings:
            ["--Works:Recovery:UseSdkRuntime=true", "--EventStore:Processes:ReconciliationEnabled=false", "--EventStore:Reminders:ReconciliationEnabled=false"],
            configure: services =>
            {
                services.RemoveAll<IProcessDispositionAuthorizer>();
                services.AddSingleton(observedAuthorizer);
            });
        await app.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
        using var client = WorksHttpCatalogFixture.Client(app, Address(app));
        var source = new ProcessSource(Tenant, "work", "existing-source");
        ProcessCheckpointStore checkpoints = app.Services.GetRequiredService<ProcessCheckpointStore>();
        app.Services.GetRequiredService<IProcessDispositionAuditSink>().ShouldBeOfType<WorksProcessDispositionAuditSink>();
        await checkpoints.EnsureCandidateAsync(source, cancellationToken: TestContext.Current.CancellationToken).ConfigureAwait(true);
        ProcessSourceState owned = (await checkpoints.AcquireAsync(source, TestContext.Current.CancellationToken).ConfigureAwait(true))!;
        owned = await checkpoints.UpdateOwnedAsync(owned, state => state with
        {
            Checkpoint = 1,
            Status = ProcessSourceStatus.Quarantined,
            FailureSequence = 2,
            ReasonCode = "invalid-evidence",
        }, TestContext.Current.CancellationToken).ConfigureAwait(true);
        await checkpoints.ReleaseAsync(owned, TestContext.Current.CancellationToken).ConfigureAwait(true);
        var before = await store.GetAsync<ProcessSourceState>("statestore", ProcessStateKeys.Source(source), TestContext.Current.CancellationToken).ConfigureAwait(true);
        string bearer = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Issuer,
            Audience = "hexalith-eventstore",
            Expires = DateTime.UtcNow.AddMinutes(5),
            Claims = new Dictionary<string, object> { ["sub"] = "synthetic-operator" },
            SigningCredentials = new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(SigningKey)), SecurityAlgorithms.HmacSha256),
        });
        foreach ((bool channel, string? assertion, string? credential, HttpStatusCode status) in new[]
        {
            (false, (string?)null, (string?)null, HttpStatusCode.Unauthorized),
            (true, Assertion("domain-service:query"), (string?)null, HttpStatusCode.Forbidden),
            (true, Assertion("domain-service:process"), (string?)null, HttpStatusCode.Forbidden),
            (true, Assertion("domain-service:process"), bearer, HttpStatusCode.Unauthorized),
        })
        {
            using HttpResponseMessage denied = await client.SendAsync(Request("/work/processes/revalidate",
                new WorksProcessDispositionRequest(source, "synthetic revalidation"), channel, assertion, credential),
                TestContext.Current.CancellationToken).ConfigureAwait(true);
            denied.StatusCode.ShouldBe(status);
            (await store.GetAsync<ProcessSourceState>("statestore", ProcessStateKeys.Source(source), TestContext.Current.CancellationToken).ConfigureAwait(true)).ShouldBe(before);
        }
        authenticatedPrincipalObserved.ShouldBeTrue();
        await observedAuthorizer.Received(1).AuthorizeAsync(Arg.Any<System.Security.Claims.ClaimsPrincipal>(), source, Arg.Any<CancellationToken>());
    }

    /// <summary>Malformed and foreign sources refuse before any business-state read or audit.</summary>
    [Theory]
    [InlineData("blank-tenant", HttpStatusCode.BadRequest)]
    [InlineData("invalid-source", HttpStatusCode.BadRequest)]
    [InlineData("invalid-domain", HttpStatusCode.BadRequest)]
    [InlineData("foreign-domain", HttpStatusCode.Forbidden)]
    [InlineData("foreign-tenant", HttpStatusCode.Forbidden)]
    public async Task InvalidOrForeignRevalidationDoesNotReadBusinessStateOrAudit(string scenario, HttpStatusCode expected)
    {
        IReadModelStore store = Substitute.For<IReadModelStore>();
        var authorizer = Substitute.For<IProcessDispositionAuthorizer>();
        authorizer.AuthorizeAsync(Arg.Any<ClaimsPrincipal>(), Arg.Any<ProcessSource>(), Arg.Any<CancellationToken>()).Returns(false);
        var audit = Substitute.For<IProcessDispositionAuditSink>();
        await using WebApplication app = BuildProtectedHost(store, "http://127.0.0.1:8999", settings:
            ["--Works:Recovery:UseSdkRuntime=true", "--EventStore:Processes:ReconciliationEnabled=false", "--EventStore:Reminders:ReconciliationEnabled=false"],
            configure: services =>
            {
                services.RemoveAll<IProcessDispositionAuthorizer>();
                services.AddSingleton(authorizer);
                services.RemoveAll<IProcessDispositionAuditSink>();
                services.AddSingleton(audit);
            });
        await app.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
        store.ClearReceivedCalls();
        using var client = WorksHttpCatalogFixture.Client(app, Address(app));
        var source = new ProcessSource(scenario == "blank-tenant" ? " " : scenario == "foreign-tenant" ? "foreign-tenant" : Tenant,
            scenario == "foreign-domain" ? "foreign" : scenario == "invalid-domain" ? "invalid/domain" : "work",
            scenario == "invalid-source" ? " " : "revalidation-one");

        using HttpResponseMessage response = await client.SendAsync(Request("/work/processes/revalidate",
            new WorksProcessDispositionRequest(source, "synthetic repair"), channel: true, assertion: Assertion("domain-service:process")),
            TestContext.Current.CancellationToken).ConfigureAwait(true);

        response.StatusCode.ShouldBe(expected);
        store.ReceivedCalls().ShouldBeEmpty();
        audit.ReceivedCalls().ShouldBeEmpty();
        await authorizer.Received(scenario == "foreign-tenant" ? 1 : 0).AuthorizeAsync(Arg.Any<ClaimsPrincipal>(),
            Arg.Any<ProcessSource>(), Arg.Any<CancellationToken>());
    }

    /// <summary>Malformed requests and unavailable audit authority fail before disposition or audit state changes.</summary>
    [Theory]
    [InlineData("null-source", HttpStatusCode.BadRequest)]
    [InlineData("blank-reason", HttpStatusCode.BadRequest)]
    [InlineData("long-reason", HttpStatusCode.BadRequest)]
    [InlineData("invalid-source", HttpStatusCode.BadRequest)]
    [InlineData("audit-unavailable", HttpStatusCode.ServiceUnavailable)]
    public async Task InvalidOrUnauditableProcessDispositionPreservesDurableState(string scenario, HttpStatusCode expected)
    {
        var store = new InMemoryReadModelStore();
        var source = new ProcessSource(Tenant, "work", "invalid-disposition");
        var authorizer = Substitute.For<IProcessDispositionAuthorizer>();
        authorizer.AuthorizeAsync(Arg.Any<ClaimsPrincipal>(), Arg.Any<ProcessSource>(), Arg.Any<CancellationToken>()).Returns(true);
        var audit = Substitute.For<IProcessDispositionAuditSink>();
        audit.RecordAsync(Arg.Any<ClaimsPrincipal>(), Arg.Any<ProcessSource>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call => new WorksProcessDispositionAuditSink().RecordAsync(call.Arg<ClaimsPrincipal>(),
                call.Arg<ProcessSource>(), call.Arg<string>(), call.Arg<CancellationToken>()));
        await using WebApplication app = BuildProtectedHost(store, "http://127.0.0.1:8999", settings:
            ["--Works:Recovery:UseSdkRuntime=true", "--EventStore:Processes:ReconciliationEnabled=false", "--EventStore:Reminders:ReconciliationEnabled=false"],
            configure: services =>
            {
                services.RemoveAll<IProcessDispositionAuthorizer>();
                services.AddSingleton(authorizer);
                services.RemoveAll<IProcessDispositionAuditSink>();
                services.AddSingleton(audit);
            });
        await app.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
        using var client = WorksHttpCatalogFixture.Client(app, Address(app));
        ProcessCheckpointStore checkpoints = app.Services.GetRequiredService<ProcessCheckpointStore>();
        await checkpoints.EnsureCandidateAsync(source, cancellationToken: TestContext.Current.CancellationToken).ConfigureAwait(true);
        ProcessSourceState owned = (await checkpoints.AcquireAsync(source, TestContext.Current.CancellationToken).ConfigureAwait(true))!;
        owned = await checkpoints.UpdateOwnedAsync(owned, state => state with
        { Checkpoint = 1, Status = ProcessSourceStatus.Quarantined, FailureSequence = 2, ReasonCode = "invalid-evidence" },
            TestContext.Current.CancellationToken).ConfigureAwait(true);
        await checkpoints.ReleaseAsync(owned, TestContext.Current.CancellationToken).ConfigureAwait(true);
        var before = await store.GetAsync<ProcessSourceState>("statestore", ProcessStateKeys.Source(source),
            TestContext.Current.CancellationToken).ConfigureAwait(true);
        string beforeSweep = JsonSerializer.Serialize(await store.GetAsync<ProcessSweepState>("statestore", ProcessStateKeys.Sweep,
            TestContext.Current.CancellationToken).ConfigureAwait(true));
        int beforeCount = store.Count;
        var request = scenario switch
        {
            "null-source" => new WorksProcessDispositionRequest(null!, "synthetic repair"),
            "blank-reason" => new WorksProcessDispositionRequest(source, " "),
            "long-reason" => new WorksProcessDispositionRequest(source, new string('x', 257)),
            "invalid-source" => new WorksProcessDispositionRequest(source with { Aggregate = " " }, "synthetic repair"),
            _ => new WorksProcessDispositionRequest(source, "synthetic repair"),
        };
        using HttpResponseMessage response = await client.SendAsync(Request("/work/processes/revalidate", request,
            channel: true, assertion: Assertion("domain-service:process")), TestContext.Current.CancellationToken).ConfigureAwait(true);
        response.StatusCode.ShouldBe(expected);
        (await store.GetAsync<ProcessSourceState>("statestore", ProcessStateKeys.Source(source),
            TestContext.Current.CancellationToken).ConfigureAwait(true)).ShouldBe(before);
        JsonSerializer.Serialize(await store.GetAsync<ProcessSweepState>("statestore", ProcessStateKeys.Sweep,
            TestContext.Current.CancellationToken).ConfigureAwait(true)).ShouldBe(beforeSweep);
        store.Count.ShouldBe(beforeCount, "denial must persist no audit or disposition writes");
        await audit.Received(scenario == "audit-unavailable" ? 1 : 0).RecordAsync(Arg.Any<ClaimsPrincipal>(),
            Arg.Any<ProcessSource>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    /// <summary>Authorized HTTP disposition durably audits before mutation, preserves the checkpoint, and reuses SDK evidence validation.</summary>
    [Theory]
    [InlineData(false, HttpStatusCode.NoContent)]
    [InlineData(true, HttpStatusCode.Accepted)]
    public async Task AuthorizedProcessDispositionAuditsBeforeImmediateOrDeferredRevalidation(bool retainOwner, HttpStatusCode expected)
    {
        const string auditKey = "story415:http-disposition-audit";
        const string reason = "synthetic evidence repair";
        var store = new InMemoryReadModelStore();
        var source = new ProcessSource(Tenant, "work", "authorized-disposition");
        var tenant = new TenantId(Tenant);
        var item = new WorkItemId(source.Aggregate);
        StreamReadPage committed = Story48Streams.Page(Tenant, source.Aggregate,
            new WorkItemCreated(source.Aggregate, 1, tenant, item, new Obligation("HTTP recovery")),
            new WorkItemCancelled(source.Aggregate, 2, tenant, item));
        bool repaired = false;
        IEventStoreGatewayClient gateway = Substitute.For<IEventStoreGatewayClient>();
        gateway.ReadWorkloadStreamAsync(Arg.Any<StreamReadRequest>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            StreamReadRequest request = call.Arg<StreamReadRequest>();
            StreamReadPage page = repaired ? committed : committed with
            { Events = [committed.Events[0], committed.Events[1] with { EventTypeName = "UnknownWorksFact" }] };
            StreamReadEvent[] tail = [.. page.Events.Where(fact => fact.SequenceNumber > request.FromSequence)];
            return page with
            {
                Events = tail,
                Metadata = page.Metadata with
                { FromSequence = request.FromSequence, EventCount = tail.Length, LastSequenceReturned = tail.LastOrDefault()?.SequenceNumber }
            };
        });
        var authorizer = Substitute.For<IProcessDispositionAuthorizer>();
        authorizer.AuthorizeAsync(Arg.Any<ClaimsPrincipal>(), source, Arg.Any<CancellationToken>()).Returns(call =>
        {
            var principal = call.Arg<ClaimsPrincipal>();
            principal.Identity.ShouldNotBeNull().IsAuthenticated.ShouldBeTrue();
            principal.FindFirst(ClaimTypes.NameIdentifier).ShouldNotBeNull().Value.ShouldBe("workload:eventstore");
            return true;
        });
        string expectedSource = "";
        string? expectedSweepETag = null;
        int auditCount = 0;
        int auditedWrites = 0;
        var audit = Substitute.For<IProcessDispositionAuditSink>();
        audit.RecordAsync(Arg.Any<ClaimsPrincipal>(), source, reason, Arg.Any<CancellationToken>()).Returns(async call =>
        {
            CancellationToken cancellationToken = call.Arg<CancellationToken>();
            JsonSerializer.Serialize((await store.GetAsync<ProcessSourceState>("statestore", ProcessStateKeys.Source(source),
                cancellationToken).ConfigureAwait(true)).Value).ShouldBe(expectedSource);
            (await store.GetAsync<ProcessSweepState>("statestore", ProcessStateKeys.Sweep, cancellationToken)
                .ConfigureAwait(true)).ETag.ShouldBe(expectedSweepETag);
            string actor = call.Arg<ClaimsPrincipal>().FindFirst(ClaimTypes.NameIdentifier).ShouldNotBeNull().Value;
            _ = await ReadModelWritePolicy.UpdateAsync<List<Dictionary<string, string>>>(store, "statestore", auditKey,
                prior => [.. prior ?? [], new() { ["actor"] = actor, ["tenant"] = source.Tenant,
                    ["domain"] = source.Domain, ["aggregate"] = source.Aggregate, ["reason"] = reason }],
                cancellationToken: cancellationToken).ConfigureAwait(true);
            auditCount++;
            store.ConcurrentWriteBeforeTrySave = () =>
            {
                List<Dictionary<string, string>> durable = store.Snapshot<List<Dictionary<string, string>>>("statestore", auditKey)!;
                durable.Count.ShouldBe(auditCount);
                durable[^1]["actor"].ShouldBe("workload:eventstore");
                durable[^1]["aggregate"].ShouldBe(source.Aggregate);
                durable[^1]["reason"].ShouldBe(reason);
                auditedWrites++;
            };
        });
        ITrustedEffectSubmitter submitter = Substitute.For<ITrustedEffectSubmitter>();
        await using WebApplication app = BuildProtectedHost(store, "http://127.0.0.1:8999", settings:
            ["--Works:Recovery:UseSdkRuntime=true", "--EventStore:Processes:ReconciliationEnabled=false", "--EventStore:Reminders:ReconciliationEnabled=false", "--EventStore:Processes:SourcesPerPass=1", "--EventStore:Processes:SupportedCandidateCount=1"],
            configure: services =>
            {
                services.RemoveAll<IProcessDispositionAuthorizer>();
                services.AddSingleton(authorizer);
                services.RemoveAll<IProcessDispositionAuditSink>();
                services.AddSingleton(audit);
                services.RemoveAll<IEventStoreGatewayClient>();
                services.AddSingleton(gateway);
                services.RemoveAll<ITrustedEffectSubmitter>();
                services.AddSingleton(submitter);
            });
        await app.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
        using var client = WorksHttpCatalogFixture.Client(app, Address(app));
        ProcessCheckpointStore checkpoints = app.Services.GetRequiredService<ProcessCheckpointStore>();
        await checkpoints.EnsureCandidateAsync(source, cancellationToken: TestContext.Current.CancellationToken).ConfigureAwait(true);
        ProcessSourceState owned = (await checkpoints.AcquireAsync(source, TestContext.Current.CancellationToken).ConfigureAwait(true))!;
        owned = await checkpoints.UpdateOwnedAsync(owned, state => state with
        { Checkpoint = 1, Status = ProcessSourceStatus.Quarantined, Attempts = 2, FailureSequence = 2, ReasonCode = "invalid-evidence" },
            TestContext.Current.CancellationToken).ConfigureAwait(true);
        if (!retainOwner) await checkpoints.ReleaseAsync(owned, TestContext.Current.CancellationToken).ConfigureAwait(true);
        ProcessSourceState before = await checkpoints.GetAsync(source, TestContext.Current.CancellationToken).ConfigureAwait(true);
        async Task<HttpResponseMessage> RevalidateAsync()
        {
            store.ConcurrentWriteBeforeTrySave = null;
            expectedSource = JsonSerializer.Serialize(await checkpoints.GetAsync(source, TestContext.Current.CancellationToken).ConfigureAwait(true));
            expectedSweepETag = (await store.GetAsync<ProcessSweepState>("statestore", ProcessStateKeys.Sweep,
                TestContext.Current.CancellationToken).ConfigureAwait(true)).ETag;
            return await client.SendAsync(Request("/work/processes/revalidate", new WorksProcessDispositionRequest(source, reason),
                channel: true, assertion: Assertion("domain-service:process")), TestContext.Current.CancellationToken).ConfigureAwait(true);
        }
        using HttpResponseMessage response = await RevalidateAsync().ConfigureAwait(true);
        response.StatusCode.ShouldBe(expected);
        ProcessSourceState after = await checkpoints.GetAsync(source, TestContext.Current.CancellationToken).ConfigureAwait(true);
        after.Checkpoint.ShouldBe(1);
        ProcessSweepStore sweeps = app.Services.GetRequiredService<ProcessSweepStore>();
        string sourceId = ProcessStateKeys.SourceId(source);
        ProcessSweepState sweep = await sweeps.GetAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
        ProcessPendingDisposition pending = sweep.Pending[sourceId];
        pending.Applied.ShouldBeFalse();
        pending.ClaimToken.ShouldBeNull();
        long preparedGeneration = pending.PreparedGeneration;
        if (retainOwner)
        {
            after.ShouldBe(before);
            JsonSerializer.SerializeToElement(pending).TryGetProperty("mutationCycle", out _).ShouldBeFalse();
            await checkpoints.ReleaseAsync(owned, TestContext.Current.CancellationToken).ConfigureAwait(true);
            _ = await app.Services.GetRequiredService<ProcessReconciler>().RunPassAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
            sweep = await sweeps.GetAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
            pending = sweep.Pending[sourceId];
            after = await checkpoints.GetAsync(source, TestContext.Current.CancellationToken).ConfigureAwait(true);
        }

        // Source mutation is durable now, but a fresh sweep cycle still needs to cover it.
        pending.Applied.ShouldBeFalse();
        pending.ClaimToken.ShouldBeNull();
        pending.PreparedGeneration.ShouldBe(preparedGeneration);
        JsonSerializer.SerializeToElement(pending).GetProperty("mutationCycle").GetInt64().ShouldBe(sweep.Cycle);
        after.Status.ShouldBe(ProcessSourceStatus.Revalidating);
        after.LastDispositionGeneration.ShouldBe(preparedGeneration);
        after.LastDispositionGeneration.ShouldBeGreaterThan(before.LastDispositionGeneration);
        after.Checkpoint.ShouldBe(before.Checkpoint);
        after.FailureSequence.ShouldBeNull();
        after.ReasonCode.ShouldBeNull();
        after.Attempts.ShouldBe(0);
        await using AsyncServiceScope scope = app.Services.CreateAsyncScope();
        CheckpointedProcessRunner runner = scope.ServiceProvider.GetRequiredService<CheckpointedProcessRunner>();
        ProcessRunResult invalid = await runner.RunAsync(source, TestContext.Current.CancellationToken).ConfigureAwait(true);
        invalid.Status.ShouldBe(ProcessSourceStatus.Quarantined);
        invalid.Checkpoint.ShouldBe(1);
        (await checkpoints.GetAsync(source, TestContext.Current.CancellationToken).ConfigureAwait(true)).ReasonCode.ShouldBe("invalid-evidence");
        repaired = true;
        (await runner.RunAsync(source, TestContext.Current.CancellationToken).ConfigureAwait(true)).Status.ShouldBe(ProcessSourceStatus.Quarantined);
        using HttpResponseMessage retry = await RevalidateAsync().ConfigureAwait(true);
        retry.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await checkpoints.GetAsync(source, TestContext.Current.CancellationToken).ConfigureAwait(true)).Checkpoint.ShouldBe(1);
        ProcessRunResult recovered = await runner.RunAsync(source, TestContext.Current.CancellationToken).ConfigureAwait(true);
        recovered.Status.ShouldBe(ProcessSourceStatus.Active);
        recovered.Checkpoint.ShouldBe(2);
        ProcessSourceState persisted = await checkpoints.GetAsync(source, TestContext.Current.CancellationToken).ConfigureAwait(true);
        persisted.Checkpoint.ShouldBe(2);
        persisted.ReasonCode.ShouldBeNull();
        store.Snapshot<List<Dictionary<string, string>>>("statestore", auditKey).ShouldNotBeNull().Count.ShouldBe(2);
        auditedWrites.ShouldBeGreaterThan(0);
        submitter.ReceivedCalls().ShouldBeEmpty();
    }

    /// <summary>
    /// Counts store operations for the in-flight HTTP request after <see cref="Observe"/> is enabled.
    /// Startup and background recovery traffic stay outside that request and are not counted.
    /// </summary>
    private sealed class QueryWindowStore(InMemoryReadModelStore inner) : IReadModelStore, IReadModelBulkStore, IReadModelBatchStore
    {
        private static readonly AsyncLocal<int> RequestDepth = new();
        private int _operations;

        public bool Observe { get; set; }

        public int Operations => _operations;

        internal static IDisposable EnterRequest()
        {
            RequestDepth.Value++;
            return new RequestScope();
        }

        public Task<ReadModelEntry<TValue>> GetAsync<TValue>(string storeName, string key, CancellationToken cancellationToken = default)
            where TValue : class
        {
            Note();
            return inner.GetAsync<TValue>(storeName, key, cancellationToken);
        }

        public Task SaveAsync<TValue>(string storeName, string key, TValue value, CancellationToken cancellationToken = default)
            where TValue : class
        {
            Note();
            return inner.SaveAsync(storeName, key, value, cancellationToken);
        }

        public Task<bool> TrySaveAsync<TValue>(string storeName, string key, TValue value, string etag, CancellationToken cancellationToken = default)
            where TValue : class
        {
            Note();
            return inner.TrySaveAsync(storeName, key, value, etag, cancellationToken);
        }

        public Task<IReadOnlyList<ReadModelBulkEntry<TValue>>> GetManyAsync<TValue>(string storeName,
            IReadOnlyList<string> keys, int parallelism, CancellationToken cancellationToken = default)
            where TValue : class
        {
            Note();
            return inner.GetManyAsync<TValue>(storeName, keys, parallelism, cancellationToken);
        }

        public Task<ReadModelBatchResult> ExecuteAsync(ReadModelBatch batch, CancellationToken cancellationToken = default)
        {
            Note();
            return inner.ExecuteAsync(batch, cancellationToken);
        }

        private void Note()
        {
            if (Observe && RequestDepth.Value > 0)
            {
                _ = Interlocked.Increment(ref _operations);
            }
        }

        private sealed class RequestScope : IDisposable
        {
            public void Dispose() => RequestDepth.Value--;
        }
    }

    /// <summary>Marks the HTTP pipeline so only that request's store access is attributed to the denial check.</summary>
    private sealed class QueryRequestObservationFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next)
            => app =>
            {
                app.Use(async (context, continuation) =>
                {
                    using (QueryWindowStore.EnterRequest())
                        await continuation(context).ConfigureAwait(false);
                });
                next(app);
            };
    }

    /// <summary>Exercises each discovered Registry receiver over the protected SDK process route.</summary>
    [Fact]
    public async Task RegistryAdmissionRequiresExactCommittedSourceAtTheParent()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        var tenant = new TenantId(Tenant);
        var parent = new WorkItemId("parent");
        var child = new WorkItemId("child");
        var request = new ChildRequest(tenant, parent, child, new Obligation("Synthetic request"));
        var registry = new WorkTreeState();
        var item = new WorkItemState();
        var created = new WorkItemCreated(parent.Value, 1, tenant, parent, new Obligation("Parent"));
        item.Apply(created);
        var history = new List<IEventPayload>();
        var gateway = Substitute.For<IEventStoreGatewayClient>();
        gateway.ReadWorkloadStreamAsync(Arg.Is<StreamReadRequest>(read => read.Tenant == Tenant && read.Domain == "work-tree"
            && read.AggregateId == "registry" && read.FromSequence == 0), Arg.Any<CancellationToken>()).Returns(_ =>
                Story48Streams.Page(Tenant, "registry", [.. history]) with { Domain = "work-tree" });
        await using WebApplication app = BuildProtectedHost(new InMemoryReadModelStore(), "http://127.0.0.1:8999",
            settings: [$"--Works:WorkTree:Tenants:{Tenant}:TopologyQuota=1", "--EventStore:Processes:ReconciliationEnabled=false",
                "--EventStore:Reminders:ReconciliationEnabled=false"], configure: services => services.AddSingleton(gateway));
        await app.StartAsync(token).ConfigureAwait(true);
        using var client = WorksHttpCatalogFixture.Client(app, Address(app));

        async Task<DomainServiceWireResult?> SendAsync(object command, string target, object? state, string? source,
            int occurrence, string? negative = null)
        {
            string type = command.GetType().Name;
            string domain = target == "registry" ? "work-tree" : "work";
            string sourceDomain = source == "registry" ? "work-tree" : "work";
            var identity = new EffectIdentity(Tenant, sourceDomain, source ?? parent.Value, occurrence,
                EffectKindCatalog.Registry, domain, target, 0);
            string message = EffectIdentityCodec.ComputeMessageId(identity);
            string cause = negative == "message" ? "foreign" : $"message-{source}-{occurrence - 1}";
            string workload = negative == "workload" ? "foreign" : "works";
            byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(command, command.GetType());
            var envelope = new CommandEnvelope(message, Tenant, domain, target, type, bytes, message, cause, workload, null);
            var input = new DomainServiceRequest(envelope, state)
            {
                TrustedEffectOrigin = source is null ? null : new TrustedEffectOrigin(identity, workload,
                    negative == "purpose" ? "works.registry-reserve" : WorksEffectPurposes.ForCommand(identity, type),
                    cause, type, EffectIdentityCodec.RenderDigest(SHA256.HashData(bytes))),
            };
            using HttpResponseMessage response = await client.SendAsync(Request("/process", input, channel: true,
                assertion: Assertion("domain-service:process")), token).ConfigureAwait(true);
            if (negative is not null)
            {
                response.StatusCode.ShouldBe(HttpStatusCode.Forbidden, negative);
                (await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false)).ShouldBeEmpty();
                return null;
            }
            response.StatusCode.ShouldBe(HttpStatusCode.OK, type);
            return await response.Content.ReadFromJsonAsync<DomainServiceWireResult>(cancellationToken: token).ConfigureAwait(false);
        }

        async Task<T> ApplyAsync<T>(object command, string target, object? state, string? source, int occurrence)
            where T : class, IEventPayload
        {
            var result = (await SendAsync(command, target, state, source, occurrence).ConfigureAwait(false)).ShouldNotBeNull();
            var fact = result.Events.ShouldHaveSingleItem();
            fact.EventTypeName.ShouldBe(typeof(T).FullName);
            T payload = JsonSerializer.Deserialize<T>(fact.Payload, EventStorePayloadSerialization.Options).ShouldNotBeNull();
            if (payload is IWorkTreeEvent edge)
            {
                history.Add(edge);
                registry.Replay(edge);
            }
            return payload;
        }

        await SendAsync(new RequestChild(new string('x', 262144), request), "registry", null, null, 1, "key-size");
        _ = await ApplyAsync<ChildRequested>(new RequestChild("request", request), "registry", null, null, 1);
        var admit = new AdmitChild("request", request);
        foreach (string negative in new[] { "workload", "purpose", "message" })
            await SendAsync(admit, parent.Value, item, "registry", 1, negative);
        await SendAsync(admit, parent.Value, item, null, 1, "ordinary");
        await SendAsync(admit, "other-parent", item, "registry", 1, "target");
        var alternate = new WorkItemId("alternate-parent");
        var alternateState = new WorkItemState();
        alternateState.Apply(new WorkItemCreated(alternate.Value, 1, tenant, alternate, new Obligation("Other parent")));
        await SendAsync(admit with { Request = request with { Parent = alternate } },
            alternate.Value, alternateState, "registry", 1, "different valid parent");
        await SendAsync(admit, parent.Value, item, "registry", 2, "uncommitted");
        await SendAsync(admit with { RequestId = "changed" }, parent.Value, item, "registry", 1, "request");
        await SendAsync(admit with { Request = request with { TenantId = new TenantId("other") } },
            parent.Value, item, "registry", 1, "tenant");
        var admitted = await ApplyAsync<ChildAdmitted>(admit, parent.Value, item, "registry", 1);
        item.Apply(admitted);
        _ = await ApplyAsync<EdgeReserved>(new ReserveWorkTreeEdge(admitted.Admission, 2), "registry", registry, parent.Value, 2);
        var authorized = await ApplyAsync<ChildCreateAuthorized>(new AuthorizeChildCreation(admitted.Admission, 2),
            "registry", registry, "registry", 2);
        var create = new CreateWorkItem(tenant, child, request.Obligation.Description, Parent: new(tenant, parent))
            { Authorization = authorized.Authorization };
        await SendAsync(create, child.Value, null, null, 1, "ordinary");
        await SendAsync(create with { Authorization = null }, child.Value, null, "registry", 3, "missing token");
        _ = await ApplyAsync<WorkItemCreated>(create, child.Value, null, "registry", 3);
        _ = await ApplyAsync<EdgeAttached>(new AttachWorkTreeEdge(authorized.Authorization, 1), "registry", registry, child.Value, 1);
        await SendAsync(create, child.Value, null, null, 1, "consumed authorization without trusted origin");
        var spawn = new SpawnChild(tenant, parent, child, request.Obligation.Description) { Authorization = authorized.Authorization };
        await SendAsync(spawn, parent.Value, item, null, 1, "ordinary");
        var spawned = await ApplyAsync<ChildSpawned>(spawn, parent.Value, item, "registry", 4);
        spawned.Authorization.ShouldBe(authorized.Authorization);
        item.Apply(spawned);
        var changed = new RequestChild("request", request with { Obligation = new Obligation("changed") });
        var refusal = await ApplyAsync<EdgeRefused>(changed, "registry", registry, null, 5);
        var conflict = new RecordChildConflict(tenant, parent, "request", ChildAdmission.ComputeDigest("request", request, null),
            ChildAdmission.ComputeDigest("request", changed.Request, null));
        refusal.OriginalDigest.ShouldBe(conflict.OriginalDigest);
        await SendAsync(conflict, parent.Value, item, null, 5, "ordinary");
        await SendAsync(conflict, parent.Value, item, "registry", 4, "unrelated");
        await SendAsync(conflict with { ConflictingDigest = conflict.OriginalDigest }, parent.Value, item, "registry", 5, "digest");
        var recorded = await ApplyAsync<ChildRequestConflicted>(conflict, parent.Value, item, "registry", 5);
        item.Apply(recorded);
        item.Admissions.Single().ShouldBe(admitted.Admission);
        item.SpawnedChildWorkItemIds.Single().ShouldBe(child);
        (await SendAsync(conflict, parent.Value, item, "registry", 5)).ShouldNotBeNull().Events.ShouldBeEmpty();

        async Task AssertAuthorizeAsync(object command, string target, HttpStatusCode expected, string caseName)
        {
            string type = command.GetType().Name;
            byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(command, command.GetType());
            var envelope = new CommandEnvelope("auth-" + caseName, Tenant, "work", target, type, bytes, "auth-" + caseName, null, "works", null);
            using HttpResponseMessage response = await client.SendAsync(
                Request("/process/authorize", new DomainServiceRequest(envelope, null), channel: true,
                    assertion: Assertion("domain-service:process")), token).ConfigureAwait(true);
            response.StatusCode.ShouldBe(expected, caseName);
            if (expected == HttpStatusCode.Forbidden)
            {
                response.Headers.TryGetValues(CommandPreAdmissionAuthorizationContract.DenialHeaderName, out IEnumerable<string>? denial).ShouldBeTrue(caseName);
                denial.ShouldBe([CommandPreAdmissionAuthorizationContract.DenialHeaderValue]);
                (await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false)).ShouldBeEmpty(caseName);
            }
            else
            {
                response.Headers.TryGetValues(CommandPreAdmissionAuthorizationContract.DecisionHeaderName, out IEnumerable<string>? decision).ShouldBeTrue(caseName);
                decision.ShouldBe([CommandPreAdmissionAuthorizationContract.AllowedDecisionValue]);
            }
        }

        await AssertAuthorizeAsync(new CreateWorkItem(tenant, new WorkItemId("root-item"), "Root obligation"),
            "root-item", HttpStatusCode.NoContent, "ordinary-root-create");
        await AssertAuthorizeAsync(create, child.Value, HttpStatusCode.Forbidden, "ordinary-consumed-auth-create");
        await AssertAuthorizeAsync(new CreateWorkItem(tenant, child, request.Obligation.Description, Parent: new(tenant, parent)),
            child.Value, HttpStatusCode.Forbidden, "ordinary-parented-create");
        await AssertAuthorizeAsync(new CreateWorkItem(tenant, child, request.Obligation.Description) { Authorization = authorized.Authorization },
            child.Value, HttpStatusCode.Forbidden, "ordinary-auth-only-create");
        await AssertAuthorizeAsync(spawn, parent.Value, HttpStatusCode.Forbidden, "ordinary-spawn-child");
        await AssertAuthorizeAsync(conflict, parent.Value, HttpStatusCode.Forbidden, "ordinary-conflict");
    }

    /// <summary>
    /// Verifies the request-scoped legacy-tree startup filter admits pre-cutover SpawnChild and parented
    /// CreateWorkItem only for non-Registry Development proof hosts, even though hosting startups execute
    /// before WorksHost registers WorksRegistryAdmission and WorkItemEventStoreAggregate.
    /// </summary>
    [Theory]
    [InlineData(true, false, HttpStatusCode.OK)]
    [InlineData(false, false, HttpStatusCode.Forbidden)]
    [InlineData(true, true, HttpStatusCode.Forbidden)]
    public async Task LegacyTreeProofStartupFilterAllowsPreCutoverSetupOnlyInNonRegistryDevelopmentProofAsync(
        bool legacyFlag, bool registryAdmission, HttpStatusCode expected)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string[] settings =
        [
            "--WORKS_SDK_PROOF=1",
            "--WORKS_SDK_PROOF_ROLE=works",
            $"--{WorksLegacyTreeProofService.FlagKey}={(legacyFlag ? "1" : "0")}",
            $"--Platform:Works:RegistryAdmission={(registryAdmission ? "true" : "false")}",
            $"--Platform:Works:WorkTree:Tenants:{Tenant}:TopologyQuota=1",
        ];
        await using WebApplication app = BuildProtectedHost(
            new InMemoryReadModelStore(),
            "http://127.0.0.1:8999",
            settings: settings,
            configureWebHost: web => web.ConfigureServices(static services =>
            {
                services.AddScoped<WorksLegacyTreeProofAggregate>();
                services.AddSingleton<IStartupFilter, WorksLegacyTreeProofStartupFilter>();
            }));
        await app.StartAsync(ct).ConfigureAwait(true);
        using var client = WorksHttpCatalogFixture.Client(app, Address(app));

        var tenant = new TenantId(Tenant);
        var parent = new WorkItemId("legacy-parent");
        var child = new WorkItemId("legacy-child");
        var parentState = new WorkItemState();
        parentState.Apply(new WorkItemCreated(parent.Value, 1, tenant, parent, new Obligation("Legacy parent")));

        var spawn = new SpawnChild(tenant, parent, child, "Legacy child");
        var spawnEnvelope = new CommandEnvelope("legacy-spawn", Tenant, "work", parent.Value, nameof(SpawnChild),
            JsonSerializer.SerializeToUtf8Bytes(spawn), "legacy-spawn", null, "works", null);
        using HttpResponseMessage spawnResponse = await client.SendAsync(
            Request("/process", new DomainServiceRequest(spawnEnvelope, parentState), channel: true,
                assertion: Assertion("domain-service:process")), ct).ConfigureAwait(true);
        spawnResponse.StatusCode.ShouldBe(expected, "SpawnChild");
        if (expected == HttpStatusCode.OK)
        {
            DomainServiceWireResult spawnWire = (await spawnResponse.Content.ReadFromJsonAsync<DomainServiceWireResult>(
                EventStorePayloadSerialization.Options, ct).ConfigureAwait(true)).ShouldNotBeNull();
            spawnWire.Events.ShouldContain(e => e.EventTypeName.EndsWith(nameof(ChildSpawned), StringComparison.Ordinal));
        }

        var createChild = new CreateWorkItem(tenant, child, "Legacy child", Parent: new(tenant, parent));
        var createEnvelope = new CommandEnvelope("legacy-create", Tenant, "work", child.Value, nameof(CreateWorkItem),
            JsonSerializer.SerializeToUtf8Bytes(createChild), "legacy-create", null, "works", null);
        using HttpResponseMessage createResponse = await client.SendAsync(
            Request("/process", new DomainServiceRequest(createEnvelope, null), channel: true,
                assertion: Assertion("domain-service:process")), ct).ConfigureAwait(true);
        createResponse.StatusCode.ShouldBe(expected, "Parented CreateWorkItem");
        if (expected == HttpStatusCode.OK)
        {
            DomainServiceWireResult createWire = (await createResponse.Content.ReadFromJsonAsync<DomainServiceWireResult>(
                EventStorePayloadSerialization.Options, ct).ConfigureAwait(true)).ShouldNotBeNull();
            createWire.Events.ShouldContain(e => e.EventTypeName.EndsWith(nameof(WorkItemCreated), StringComparison.Ordinal));
        }

        await app.StopAsync(ct).ConfigureAwait(true);
    }

    private static WebApplication BuildProtectedHost(IReadModelStore store, string partiesAddress,
        SharedProjectionEpochCoordinator? coordinator = null, string[]? settings = null, Action<IServiceCollection>? configure = null,
        IConfiguration? queryConfiguration = null, Action<IWebHostBuilder>? configureWebHost = null)
        => WorksHost.Build([
            "--environment=Development",
            "--Logging:LogLevel:Default=Error",
            "--Works:Projection:UseSdkDelivery=true",
            $"--Works:Query:PartiesGatewayBaseAddress={partiesAddress}",
            "--Works:Recovery:RunReconciliationOnStartup=false",
            $"--{DaprAppChannelToken.ConfigurationKey}={ChannelToken}",
            $"--EventStore:DomainService:AppId={AppId}",
            $"--Authentication:JwtBearer:Issuer={Issuer}",
            "--Authentication:JwtBearer:Audience=hexalith-eventstore",
            $"--Authentication:JwtBearer:SigningKey={SigningKey}",
            $"--Authentication:JwtBearer:AllowedAlgorithms:0={SecurityAlgorithms.HmacSha256}",
            "--Authentication:JwtBearer:RequireHttpsMetadata=false",
            .. settings ?? [],
        ], webHost =>
        {
            configureWebHost?.Invoke(webHost);
            webHost.UseUrls("http://127.0.0.1:0");
            if (queryConfiguration is not null)
                webHost.ConfigureAppConfiguration((_, configuration) => configuration.AddConfiguration(queryConfiguration));
        }, services =>
        {
            services.RemoveAll<IReadModelStore>();
            services.AddSingleton(store);
            if (store is QueryWindowStore)
                services.AddSingleton<IStartupFilter, QueryRequestObservationFilter>();
            if (store is IReadModelBatchStore batches)
            {
                services.RemoveAll<IReadModelBatchStore>();
                services.AddSingleton(batches);
            }
            if (store is IReadModelBulkStore bulk)
            {
                services.RemoveAll<IReadModelBulkStore>();
                services.AddSingleton(bulk);
            }
            if (coordinator is not null)
            {
                services.RemoveAll<SharedProjectionEpochCoordinator>();
                services.AddSingleton(coordinator);
            }
            WorksHttpCatalogFixture.Register(services, AppId);
            configure?.Invoke(services);
        });

    private static WebApplication BuildPartiesGateway(Func<SubmitQueryRequest, HttpContext, IResult> query)
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder(["--Logging:LogLevel:Default=Error"]);
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        WebApplication app = builder.Build();
        app.MapPost("/api/v1/queries", query);
        return app;
    }

    private static WebApplication BuildAuthenticatedPartiesGateway(Func<SubmitQueryRequest, HttpContext, IResult> query)
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder(["--Logging:LogLevel:Default=Error"]);
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
        {
            options.MapInboundClaims = false;
            options.TokenValidationParameters = new TokenValidationParameters
            {
                ValidIssuer = Issuer,
                ValidAudience = "parties-identity-reader",
                IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(SigningKey)),
                ValidateIssuer = true,
                ValidateAudience = true,
                ValidateIssuerSigningKey = true,
                ValidateLifetime = true,
                ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
                ClockSkew = TimeSpan.Zero,
            };
        });
        builder.Services.AddAuthorization();
        WebApplication app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapPost("/api/v1/queries", query).RequireAuthorization();
        return app;
    }

    private static string ServiceBearer(bool expired = false, string credentialId = "service-authority", string? surface = "service")
    {
        DateTime now = DateTime.UtcNow;
        var claims = new Dictionary<string, object>
        {
            ["sub"] = "works-identity-reader",
            ["azp"] = "works",
            ["jti"] = credentialId,
            ["eventstore:tenant"] = Tenant,
            ["eventstore:domain"] = "party",
            ["eventstore:permission"] = "query:read",
        };
        if (surface is not null) claims["eventstore:surface"] = surface;
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Issuer,
            Audience = "parties-identity-reader",
            Claims = claims,
            IssuedAt = expired ? now.AddHours(-3) : now.AddMinutes(-2),
            NotBefore = expired ? now.AddHours(-3) : now.AddMinutes(-2),
            Expires = expired ? now.AddHours(-2) : now.AddMinutes(5),
            SigningCredentials = new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(SigningKey)),
                SecurityAlgorithms.HmacSha256),
        });
    }

    /// <summary>Without a configured service bearer the Parties transport fails closed before any request is sent.</summary>
    [Fact]
    public async Task Parties_gateway_handler_rejects_requests_without_a_service_bearer()
    {
        var inner = new CountingHandler();
        using var client = new HttpClient(new WorksPartiesGatewayAuthorizationHandler { InnerHandler = inner })
        {
            BaseAddress = new Uri("http://parties.invalid"),
        };

        _ = await Should.ThrowAsync<InvalidOperationException>(() => client.GetAsync("/probe"));
        inner.Calls.ShouldBe(0);
    }

    private sealed class CountingHandler : HttpMessageHandler
    {
        internal int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        }
    }

    private static HttpClient PartiesClient(string address, string? bearer)
    {
        var handler = new WorksPartiesGatewayAuthorizationHandler { InnerHandler = new HttpClientHandler() };
        var client = new HttpClient(handler) { BaseAddress = new Uri(address) };
        if (bearer is not null)
        {
            // Mirrors WorksHost: the configured service bearer is the only credential ever sent to Parties.
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        }

        return client;
    }

    private static string Address(WebApplication app)
        => app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()
            .ShouldNotBeNull().Addresses.Single();

    private static QueryEnvelope ExecutorQuery()
        => new(Tenant, "work", "mine", WhatsNextQueryHandler.WhatsNextQueryType,
            JsonSerializer.SerializeToUtf8Bytes(new { partyId = "party-mine", allWork = true, role = "coordinator" }),
            "corr-http", Actor, null, true, null, Actor, "eventstore", true, null, null);

    private static ProjectionDispatchRequest NamedDelivery(IEventPayload payload, long sequence)
    {
        var dto = new ProjectionEventDto(payload.GetType().Name, JsonSerializer.SerializeToUtf8Bytes(payload, payload.GetType()),
            "json", sequence, DateTimeOffset.UnixEpoch, "corr-http", GlobalPosition: sequence);
        return new ProjectionDispatchRequest(new ProjectionRequest(Tenant, "work", "mine", [dto]),
            [WorksReadModelKeys.RuntimeFamily], $"http-delivery-{sequence}", ProjectionRouteCatalogFingerprint.Compute(
                AppId, "v1", [new ProjectionDispatchRoute("work", WorksReadModelKeys.RuntimeFamily)]));
    }

    private static PartyIdentityResult CurrentIdentity()
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        var custody = new IdentityHistoryCustodyEvidence("policy", "party-actor-history-v1", now.AddDays(1),
            1, "custody", true, true, true);
        var binding = new HumanActorBindingEvidence(Tenant, "party-mine", Actor, 1, 1,
            now.AddMinutes(-1), now.AddHours(1), "source", "provenance", custody);
        return new PartyIdentityResult(PartyIdentityOutcome.Resolved,
            new PartyIdentityEvidence(1, Tenant, "party-mine", PartyIdentityClassification.Human,
                true, false, false, 2, now, "observation", binding));
    }

    private static void AssertIdentityRequest(SubmitQueryRequest request)
    {
        request.Tenant.ShouldBe(Tenant);
        request.Domain.ShouldBe("party");
        request.AggregateId.ShouldBe("party-mine");
        request.QueryType.ShouldBe(typeof(Hexalith.Parties.Contracts.Queries.ResolvePartyIdentity).FullName);
        var query = request.Payload.ShouldNotBeNull().Deserialize<Hexalith.Parties.Contracts.Queries.ResolvePartyIdentity>(JsonSerializerOptions.Web)
            .ShouldNotBeNull();
        query.TenantId.ShouldBe(Tenant);
        query.PartyId.ShouldBe("party-mine");
        query.ExpectedActorId.ShouldBe(Actor);
    }

    private static async Task PopulateRuntimeAsync(SharedProjectionEpochCoordinator coordinator)
    {
        var handler = new WorkItemSharedProjectionRebuildHandler(Options.Create(new WorksProjectionOptions { UseSdkDelivery = true }));
        SharedProjectionScope scope = handler.CreateScope(Tenant);
        SharedProjectionLease lease = await coordinator.RegisterWriterAsync(scope, handler.OrdinaryWriterId,
            TestContext.Current.CancellationToken).ConfigureAwait(true);
        var tenant = new TenantId(Tenant);
        foreach (string aggregate in new[] { "mine", "foreign", "queue" })
        {
            var workItem = new WorkItemId(aggregate);
            IEventPayload[] events = [
                new WorkItemCreated(aggregate, 1, tenant, workItem, new Obligation(aggregate)),
                aggregate == "queue" ? new WorkItemQueued(aggregate, 2, tenant, workItem)
                    : new WorkItemAssigned(aggregate, 2, tenant, workItem, new ExecutorBinding(
                        new PartyId(aggregate == "mine" ? "party-mine" : "party-other"), Channel.Mcp, AuthorityLevel.Coordinate)),
            ];
            for (int index = 0; index < events.Length; index++)
            {
                IEventPayload payload = events[index];
                var dto = new ProjectionEventDto(payload.GetType().Name, JsonSerializer.SerializeToUtf8Bytes(payload, payload.GetType()),
                    "json", index + 1, DateTimeOffset.UnixEpoch, "corr-http", GlobalPosition: index + 1);
                var delivery = new SharedProjectionDelivery(aggregate, index + 1,
                    JsonSerializer.SerializeToUtf8Bytes(new ProjectionRequest(Tenant, "work", aggregate, [dto]), JsonSerializerOptions.Web),
                    JsonSerializer.SerializeToUtf8Bytes(index + 1));
                (await coordinator.JournalAsync(scope, lease, delivery, TestContext.Current.CancellationToken)
                    .ConfigureAwait(true)).ShouldBe(SharedProjectionJournalResult.Journaled);
                (await coordinator.CatchUpAsync(scope,
                    (current, generation, token) => handler.FoldCatchUpAsync(current, generation, coordinator, token),
                    TestContext.Current.CancellationToken).ConfigureAwait(true)).ShouldBe(1);
                lease = await coordinator.RefreshLeaseAsync(scope, handler.OrdinaryWriterId,
                    TestContext.Current.CancellationToken).ConfigureAwait(true);
            }
        }
    }

    private static string Assertion(string operation, string caller = "eventstore", QueryEnvelope? query = null)
    {
        DateTime now = DateTime.UtcNow;
        var claims = new Dictionary<string, object>
        {
            [EventStoreWorkloadAuthenticationDefaults.CallerClaimType] = caller,
            [EventStoreWorkloadAuthenticationDefaults.OperationClaimType] = new[] { operation },
            ["eventstore:surface"] = "service",
        };
        if (query is not null)
        {
            foreach ((string key, string value) in QueryCallerAuthorityBinding.Bind(query))
                claims.Add(key, value);
        }
        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = Issuer,
            Audience = AppId,
            IssuedAt = now,
            NotBefore = now,
            Expires = now.AddMinutes(2),
            Claims = claims,
            SigningCredentials = new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(SigningKey)), SecurityAlgorithms.HmacSha256),
        };
        return new JsonWebTokenHandler { SetDefaultTimesOnTokenCreation = false }.CreateToken(descriptor);
    }
}

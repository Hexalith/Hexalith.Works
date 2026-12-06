using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;

using Aspire.Hosting;
using Aspire.Hosting.Testing;

using Dapr.Client;

using Hexalith.EventStore.Admin.Abstractions.Models.Common;
using Hexalith.EventStore.Client.Subscriptions;
using Hexalith.EventStore.Contracts.Serialization;
using Hexalith.EventStore.Server.DomainServices;
using Hexalith.Works.Contracts.Events;

using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

using Shouldly;

using StackExchange.Redis;

namespace Hexalith.Works.IntegrationTests;

/// <summary>Proves the protected live subscriber hop and replay of an already-applied delivery across a fleet restore.</summary>
internal sealed class WorksSubscriberRollbackProof
{
    private const string Topic = "work.events";
    private const string DeadLetterTopic = "deadletter.work.events";
    private const string OperationsState = "eventstore-operations||EventStoreDeadLetterDrainActor||" + DeadLetterTopic + "||";
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);
    private static readonly string _scope = EventStorePayloadFingerprint.Compute(
        JsonSerializer.SerializeToUtf8Bytes(new[] { "works", "pubsub", Topic, "/work/events" }));
    private readonly EventStoreDomainEventMarkerRecord _completion;

    private WorksSubscriberRollbackProof(string messageId, int payloadBytes, EventStoreDomainEventMarkerRecord completion)
    {
        MessageId = messageId;
        PayloadBytes = payloadBytes;
        _completion = completion;
    }

    /// <summary>Gets the SDK event message identity.</summary>
    public string MessageId { get; }

    /// <summary>Gets the verified size of the event payload before Base64 encoding.</summary>
    public int PayloadBytes { get; }

    /// <summary>Creates a valid obligation near the EventStore writer's byte ceiling.</summary>
    internal static string NearWriterLimitObligation()
        => new string(' ', new DomainServiceOptions().MaxEventSizeBytes - 1024) + "Executor-visible delegated query item ";

    /// <summary>Reads the actual Dapr publication and the durable subscriber marker written after the Operations precheck.</summary>
    internal static async Task<WorksSubscriberRollbackProof> ObserveAsync(
        DaprClient works, string redisEndpoint, string tenant, string item, string obligation, CancellationToken token)
    {
        using ConnectionMultiplexer redis = await ConnectionMultiplexer.ConnectAsync(redisEndpoint).WaitAsync(token).ConfigureAwait(false);
        byte[] body = await FindPublicationAsync(redis.GetDatabase(), data =>
            data.GetProperty("aggregateId").GetString() == item && data.GetProperty("tenantId").GetString() == tenant
            && data.GetProperty("sequenceNumber").GetInt64() == 1, token).ConfigureAwait(false);
        using var cloudEvent = JsonDocument.Parse(body);
        var envelope = cloudEvent.RootElement.GetProperty("data").Deserialize<EventStoreDomainEventEnvelope>(_json).ShouldNotBeNull();
        cloudEvent.RootElement.GetProperty("id").GetString().ShouldBe(envelope.MessageId);
        int limit = new DomainServiceOptions().MaxEventSizeBytes;
        envelope.Payload.Length.ShouldBeInRange(limit - 1024, limit);
        body.Length.ShouldBeGreaterThan(limit + 8192, "The publication must exceed the old Operations observation budget.");
        WorkItemCreated created = JsonSerializer.Deserialize<WorkItemCreated>(envelope.Payload, EventStorePayloadSerialization.Options).ShouldNotBeNull();
        string.Equals(created.Obligation.Description, obligation, StringComparison.Ordinal).ShouldBeTrue(
            "The live broker event must preserve the admitted obligation verbatim.");

        EventStoreDomainEventMarkerRecord? marker = null;
        await WaitAsync(async ct =>
        {
            marker = await ReadMarkerAsync(works, envelope.MessageId, ct).ConfigureAwait(false);
            return marker?.State == EventStoreDomainEventMarkerState.Completed;
        }, "The near-limit event did not reach durable subscriber completion.", token).ConfigureAwait(false);
        return new(envelope.MessageId, envelope.Payload.Length, marker.ShouldNotBeNull());
    }

    /// <summary>Captures the same broker delivery as a lost-acknowledgement duplicate before taking the fleet snapshot.</summary>
    internal async Task RetainAsync(DistributedApplication app, string redisEndpoint, CancellationToken token)
    {
        using ConnectionMultiplexer redis = await ConnectionMultiplexer.ConnectAsync(redisEndpoint).WaitAsync(token).ConfigureAwait(false);
        IDatabase database = redis.GetDatabase();
        byte[] body = await FindPublicationAsync(database, data => data.GetProperty("messageId").GetString() == MessageId, token).ConfigureAwait(false);
        var resource = await WorksAppHostTestReadiness.WaitForResourceHealthyAsync(app, "works", token, token).ConfigureAwait(false);
        using HttpClient sidecar = await WorksAppHostTestReadiness.CreateDaprClientAsync(app, resource, "Works", token).ConfigureAwait(false);
        using var content = new ByteArrayContent(body);
        // Model the broker's dead-letter forward without changing the original CloudEvent identity or topic.
        using HttpResponseMessage response = await sidecar.PostAsync(
            "v1.0/publish/pubsub/" + DeadLetterTopic + "?metadata.rawPayload=true", content, token).ConfigureAwait(false);
        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        await WaitAsync(async ct => (await ReadStateAsync(database, OperationsState + "item:" + MessageId, ct).ConfigureAwait(false)) is not null,
            "Operations did not durably capture the subscriber duplicate before the fleet snapshot.", token).ConfigureAwait(false);
    }

    /// <summary>Retries the restored item using the real Admin.Server and checks Operations audit and subscriber end state.</summary>
    internal async Task<object> RetryAsync(DistributedApplication app, string redisEndpoint, string tenant, RSA authority, CancellationToken token)
    {
        using ConnectionMultiplexer redis = await ConnectionMultiplexer.ConnectAsync(redisEndpoint).WaitAsync(token).ConfigureAwait(false);
        IDatabase database = redis.GetDatabase();
        string itemKey = OperationsState + "item:" + MessageId;
        JsonElement restored = (await ReadStateAsync(database, itemKey, token).ConfigureAwait(false)).ShouldNotBeNull();
        string hash = restored.GetProperty("bodySha256").GetString().ShouldNotBeNull();
        var worksResource = await WorksAppHostTestReadiness.WaitForResourceHealthyAsync(app, "works", token, token).ConfigureAwait(false);
        using DaprClient works = await WorksAppHostTestReadiness.CreateSdkDaprClientAsync(app, worksResource, token).ConfigureAwait(false);
        (await ReadMarkerAsync(works, MessageId, token).ConfigureAwait(false)).ShouldBe(_completion);

        const string subject = "works-subscriber-rollback-operator";
        var signingKey = new RsaSecurityKey(authority.ExportParameters(includePrivateParameters: true)) { KeyId = "story415-ephemeral" };
        using HttpClient admin = app.CreateHttpClient("eventstore-admin");
        admin.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = WorksSdkProofDelegationProvider.Issuer,
            Audience = "hexalith-eventstore",
            Expires = DateTime.UtcNow.AddMinutes(10),
            SigningCredentials = new SigningCredentials(signingKey, SecurityAlgorithms.RsaSha256),
            Claims = new Dictionary<string, object>
            {
                ["sub"] = subject,
                ["eventstore:tenant"] = tenant,
                ["eventstore:permission"] = "command:replay",
            },
        }));

        string path = "/api/v1/admin/dead-letters/" + Uri.EscapeDataString(tenant) + "/retry";
        var action = new { actionId = "works-55-subscriber-rollback", messageIds = new[] { MessageId } };
        using HttpResponseMessage first = await admin.PostAsJsonAsync(path, action, token).ConfigureAwait(false);
        first.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        AdminOperationResult pending = (await first.Content.ReadFromJsonAsync<AdminOperationResult>(token).ConfigureAwait(false)).ShouldNotBeNull();
        pending.State.ShouldBe("pending");
        string auditKey = OperationsState + "action:" + pending.OperationId;
        await WaitAsync(async ct => (await ReadStateAsync(database, auditKey, ct).ConfigureAwait(false)) is { } audit
            && audit.GetProperty("result").GetProperty("state").GetString() == "completed",
            "The restored Operations action did not reach durable completion.", token).ConfigureAwait(false);

        JsonElement completed = (await ReadStateAsync(database, auditKey, token).ConfigureAwait(false)).ShouldNotBeNull();
        completed.GetProperty("subject").GetString().ShouldBe(subject);
        completed.GetProperty("tenantId").GetString().ShouldBe(tenant);
        completed.GetProperty("messageIds").EnumerateArray().ShouldHaveSingleItem().GetString().ShouldBe(MessageId);
        using HttpResponseMessage repeated = await admin.PostAsJsonAsync(path, action, token).ConfigureAwait(false);
        repeated.StatusCode.ShouldBe(HttpStatusCode.OK);
        AdminOperationResult replay = (await repeated.Content.ReadFromJsonAsync<AdminOperationResult>(token).ConfigureAwait(false)).ShouldNotBeNull();
        replay.OperationId.ShouldBe(pending.OperationId);
        replay.State.ShouldBe("completed");
        (await ReadMarkerAsync(works, MessageId, token).ConfigureAwait(false)).ShouldBe(_completion,
            "Retry after restore must acknowledge the existing completion without starting another subscriber dispatch.");
        (await ReadStateAsync(database, itemKey, token).ConfigureAwait(false)).ShouldNotBeNull().GetProperty("bodySha256").GetString().ShouldBe(hash);
        return new { MessageId, replay.OperationId, replay.State, subscriberCompletionUnchanged = true };
    }

    private static Task<EventStoreDomainEventMarkerRecord> ReadMarkerAsync(DaprClient dapr, string messageId, CancellationToken token)
        => dapr.GetStateAsync<EventStoreDomainEventMarkerRecord>("statestore",
            $"eventstore:domain-events:markers:v2:{_scope}:{Uri.EscapeDataString(messageId)}", cancellationToken: token);

    private static async Task<byte[]> FindPublicationAsync(IDatabase database, Func<JsonElement, bool> matches, CancellationToken token)
    {
        byte[]? body = null;
        await WaitAsync(async ct =>
        {
            StreamEntry[] messages = await database.StreamRangeAsync(Topic).WaitAsync(ct).ConfigureAwait(false);
            foreach (StreamEntry message in messages.Reverse())
            {
                byte[]? candidate = (byte[]?)message.Values.Single(field => field.Name == "data").Value;
                if (candidate is null) continue;
                using var cloudEvent = JsonDocument.Parse(candidate);
                if (matches(cloudEvent.RootElement.GetProperty("data")))
                {
                    body = candidate;
                    return true;
                }
            }

            return false;
        }, "The EventStore publication was not found on the isolated Works broker.", token).ConfigureAwait(false);
        return body.ShouldNotBeNull();
    }

    private static async Task<JsonElement?> ReadStateAsync(IDatabase database, string key, CancellationToken token)
    {
        RedisValue value = await database.HashGetAsync(key, "data").WaitAsync(token).ConfigureAwait(false);
        return value.IsNull ? null : JsonSerializer.Deserialize<JsonElement>((byte[])value!);
    }

    private static async Task WaitAsync(Func<CancellationToken, Task<bool>> condition, string message, CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromMinutes(2));
        try
        {
            while (!await condition(deadline.Token).ConfigureAwait(false))
                await Task.Delay(TimeSpan.FromMilliseconds(250), deadline.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new TimeoutException(message);
        }
    }
}

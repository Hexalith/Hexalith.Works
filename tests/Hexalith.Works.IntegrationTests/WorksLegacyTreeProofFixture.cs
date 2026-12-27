using System.Net;
using System.Text.Json;

using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;

using Hexalith.Commons.UniqueIds;
using Hexalith.EventStore.Client.Aggregates;
using Hexalith.EventStore.Client.Attributes;
using Hexalith.EventStore.Client.Effects;
using Hexalith.EventStore.Client.Gateway;
using Hexalith.EventStore.Client.Handlers;
using Hexalith.EventStore.Client.Processes;
using Hexalith.EventStore.Contracts.Commands;
using Hexalith.EventStore.Contracts.Identity;
using Hexalith.EventStore.Contracts.Results;
using Hexalith.EventStore.Contracts.Routing;
using Hexalith.EventStore.DomainService;
using Hexalith.EventStore.ServiceDefaults.Routing;
using Hexalith.Works.Contracts.Commands;
using Hexalith.Works.Contracts.Events.Rejections;
using Hexalith.Works.Contracts.State;
using Hexalith.Works.Contracts.ValueObjects;
using Hexalith.Works.Projections;
using Hexalith.Works.Server.Aggregates;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

using Shouldly;

namespace Hexalith.Works.IntegrationTests;

/// <summary>
/// Test-only aggregate wrapper for historical and rollback parity fixtures that exercise pre-cutover
/// legacy parent-child setup while Registry production and qualification paths keep competing writers closed.
/// </summary>
[EventStoreDomain("work")]
internal sealed class WorksLegacyTreeProofAggregate : EventStoreAggregate<WorkItemState>, IDomainCommandPayloadInventory
{
    private static readonly IReadOnlyList<Type> Payloads = Array.AsReadOnly([
        typeof(CreateWorkItem), typeof(SpawnChild), typeof(AssignWorkItem), typeof(QueueWorkItem),
        typeof(ClaimWorkItem), typeof(SuspendWorkItem), typeof(ResumeWorkItem), typeof(CompleteWorkItem),
        typeof(ReportProgress), typeof(ReEstimate), typeof(RescheduleWorkItem), typeof(LinkConversation),
        typeof(CancelWorkItem), typeof(RejectWorkItem), typeof(ExpireWorkItem), typeof(AdmitChild), typeof(RecordChildConflict),
    ]);

    /// <inheritdoc/>
    public IReadOnlyList<Type> CommandPayloadTypes => Payloads;

    /// <summary>Allows legacy parented CreateWorkItem only for historical/rollback fixture setup.</summary>
    public static DomainResult Handle(CreateWorkItem command, WorkItemState? state, CommandEnvelope envelope)
    {
        if (command.Parent is not null && command.Authorization is null && TrustedEffectOriginScope.Current is null)
        {
            ValidateIdentity(command.TenantId, command.WorkItemId, state, envelope, nameof(CreateWorkItem));
            return WorkItemAggregate.Handle(command, state);
        }

        return WorkItemEventStoreAggregate.Handle(command, state, envelope);
    }

    /// <summary>Allows legacy SpawnChild only for historical/rollback fixture setup.</summary>
    public static DomainResult Handle(SpawnChild command, WorkItemState? state, CommandEnvelope envelope)
    {
        if (command.Authorization is null && TrustedEffectOriginScope.Current is null)
        {
            ValidateIdentity(command.TenantId, command.WorkItemId, state, envelope, nameof(SpawnChild));
            return WorkItemAggregate.Handle(command, state);
        }

        return WorkItemEventStoreAggregate.Handle(command, state, envelope);
    }

    public static DomainResult Handle(RecordChildConflict command, WorkItemState? state, CommandEnvelope envelope)
        => WorkItemEventStoreAggregate.Handle(command, state, envelope);

    public static DomainResult Handle(AdmitChild command, WorkItemState? state, CommandEnvelope envelope)
        => WorkItemEventStoreAggregate.Handle(command, state, envelope);

    public static DomainResult Handle(AssignWorkItem command, WorkItemState? state, CommandEnvelope envelope)
        => WorkItemEventStoreAggregate.Handle(command, state, envelope);

    public static DomainResult Handle(QueueWorkItem command, WorkItemState? state, CommandEnvelope envelope)
        => WorkItemEventStoreAggregate.Handle(command, state, envelope);

    public static DomainResult Handle(ClaimWorkItem command, WorkItemState? state, CommandEnvelope envelope)
        => WorkItemEventStoreAggregate.Handle(command, state, envelope);

    public static DomainResult Handle(SuspendWorkItem command, WorkItemState? state, CommandEnvelope envelope)
        => WorkItemEventStoreAggregate.Handle(command, state, envelope);

    public static DomainResult Handle(ResumeWorkItem command, WorkItemState? state, CommandEnvelope envelope)
        => WorkItemEventStoreAggregate.Handle(command, state, envelope);

    public static DomainResult Handle(CompleteWorkItem command, WorkItemState? state, CommandEnvelope envelope)
        => WorkItemEventStoreAggregate.Handle(command, state, envelope);

    public static DomainResult Handle(ReportProgress command, WorkItemState? state, CommandEnvelope envelope)
        => WorkItemEventStoreAggregate.Handle(command, state, envelope);

    public static DomainResult Handle(ReEstimate command, WorkItemState? state, CommandEnvelope envelope)
        => WorkItemEventStoreAggregate.Handle(command, state, envelope);

    public static DomainResult Handle(RescheduleWorkItem command, WorkItemState? state, CommandEnvelope envelope)
        => WorkItemEventStoreAggregate.Handle(command, state, envelope);

    public static DomainResult Handle(LinkConversation command, WorkItemState? state, CommandEnvelope envelope)
        => WorkItemEventStoreAggregate.Handle(command, state, envelope);

    public static DomainResult Handle(CancelWorkItem command, WorkItemState? state, CommandEnvelope envelope)
        => WorkItemEventStoreAggregate.Handle(command, state, envelope);

    public static DomainResult Handle(RejectWorkItem command, WorkItemState? state, CommandEnvelope envelope)
        => WorkItemEventStoreAggregate.Handle(command, state, envelope);

    public static DomainResult Handle(ExpireWorkItem command, WorkItemState? state, CommandEnvelope envelope)
        => WorkItemEventStoreAggregate.Handle(command, state, envelope);

    private static void ValidateIdentity(
        TenantId? tenant,
        WorkItemId? item,
        WorkItemState? state,
        CommandEnvelope envelope,
        string commandType)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        WorksReadModelKeys.ThrowIfReservedTenantId(tenant?.Value);
        WorksReadModelKeys.ThrowIfReservedTenantId(envelope.TenantId);
        if (tenant is null || item is null || envelope.Domain != "work"
            || !string.Equals(tenant.Value, envelope.TenantId, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(item.Value, envelope.AggregateId, StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"{commandType} payload identity does not match its command envelope.");
        }

        if (state is { Status: not WorkItemStatus.Unknown } && (state.TenantId != tenant || state.WorkItemId != item))
        {
            throw new InvalidOperationException($"{commandType} payload identity does not match the established work-item state.");
        }
    }
}

/// <summary>
/// Request-scoped filter installed only by <see cref="WorksSdkProofHostingStartup"/> for historical/rollback
/// fixtures. Hosting startups execute before <c>WorksHost.Build</c> registers <c>WorksRegistryAdmission</c>
/// and <c>WorkItemEventStoreAggregate</c>, so this filter decorates <c>HttpContext.RequestServices</c> on
/// <c>POST /process</c> without altering production host code or weakening Registry admission.
/// </summary>
internal sealed class WorksLegacyTreeProofStartupFilter(IConfiguration configuration, IHostEnvironment environment) : IStartupFilter
{
    /// <inheritdoc/>
    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        app.Use(async (context, middlewareNext) =>
        {
            bool active = environment.IsDevelopment()
                && configuration["WORKS_SDK_PROOF"] == "1"
                && configuration["WORKS_SDK_PROOF_ROLE"] == "works"
                && configuration[WorksLegacyTreeProofService.FlagKey] == "1"
                && !string.Equals(configuration["Platform:Works:RegistryAdmission"], "true", StringComparison.OrdinalIgnoreCase)
                && HttpMethods.IsPost(context.Request.Method)
                && context.Request.Path.Equals("/process", StringComparison.OrdinalIgnoreCase);
            if (!active)
            {
                await middlewareNext().ConfigureAwait(false);
                return;
            }

            IServiceProvider original = context.RequestServices;
            context.RequestServices = new LegacyTreeRequestServiceProvider(original);
            try
            {
                await middlewareNext().ConfigureAwait(false);
            }
            finally
            {
                context.RequestServices = original;
            }
        });
        next(app);
    };

    private sealed class LegacyTreeRequestServiceProvider(IServiceProvider inner) : IServiceProvider, IKeyedServiceProvider
    {
        public object? GetService(Type serviceType)
        {
            if (serviceType == typeof(IServiceProvider) || serviceType == typeof(IKeyedServiceProvider))
                return this;

            if (serviceType == typeof(IEnumerable<IDomainServiceAdmissionStage>))
            {
                IEnumerable<IDomainServiceAdmissionStage>? stages = inner.GetService<IEnumerable<IDomainServiceAdmissionStage>>();
                return stages is null
                    ? null
                    : stages.Where(static stage => !string.Equals(stage.GetType().FullName, "Hexalith.Works.Runtime.WorksRegistryAdmission", StringComparison.Ordinal)).ToArray();
            }

            return inner.GetService(serviceType);
        }

        public object? GetKeyedService(Type serviceType, object? serviceKey)
        {
            if (Equals(serviceKey, "work") && (serviceType == typeof(IDomainProcessor) || serviceType == typeof(IAsyncDomainProcessor)))
                return inner.GetRequiredService<WorksLegacyTreeProofAggregate>();
            return inner is IKeyedServiceProvider keyed
                ? keyed.GetKeyedService(serviceType, serviceKey)
                : null;
        }

        public object GetRequiredKeyedService(Type serviceType, object? serviceKey)
            => GetKeyedService(serviceType, serviceKey)
                ?? throw new InvalidOperationException($"No keyed service for type '{serviceType}' and key '{serviceKey}' has been registered.");
    }
}

/// <summary>Submits internal SpawnChild commands through the real Works workload channel for legacy/rollback fixtures.</summary>
internal sealed class WorksLegacyTreeProofService(
    IServiceScopeFactory scopes,
    IConfiguration configuration,
    IHostEnvironment environment,
    IRouteCatalogAuthority? authority = null) : BackgroundService
{
    internal const string FlagKey = "WORKS_SDK_LEGACY_TREE_FIXTURE";
    internal const string DirectoryKey = "WORKS_SDK_PROOF_LEGACY_TREE_DIRECTORY";
    internal const string SessionKey = "WORKS_SDK_PROOF_LEGACY_TREE_SESSION";

    /// <inheritdoc/>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        string directory = configuration[DirectoryKey]!;
        string session = configuration[SessionKey]!;
        if (!environment.IsDevelopment() || configuration["WORKS_SDK_PROOF"] != "1"
            || configuration["WORKS_SDK_PROOF_ROLE"] != "works"
            || configuration[FlagKey] != "1"
            || configuration.GetValue<bool>("Platform:Works:RegistryAdmission")
            || !Guid.TryParseExact(session, "N", out _))
        {
            throw new InvalidOperationException("The legacy-tree proof driver requires an isolated Development proof Works host.");
        }

        WorksProofCallerProtocol.RequireDirectory(directory);
        while (!stoppingToken.IsCancellationRequested)
        {
            foreach (string file in Directory.EnumerateFiles(directory, "*.request.json"))
            {
                string nonce = Path.GetFileName(file)[..^".request.json".Length];
                if (!Guid.TryParseExact(nonce, "N", out _))
                    throw new InvalidOperationException("A legacy-tree nonce cannot select a path.");
                string cancel = Path.Combine(directory, nonce + ".cancel");
                using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                Task watcher = WatchCancellationAsync(cancel, cancellation);
                WorksProofCallerResponse response;
                try
                {
                    var request = JsonSerializer.Deserialize<WorksProofCallerRequest>(
                        await WorksProofCallerProtocol.ReadAsync(file, stoppingToken).ConfigureAwait(false))!;
                    if (File.Exists(cancel)) cancellation.Cancel();
                    response = await DispatchAsync(request, nonce, session, cancellation.Token).ConfigureAwait(false);
                }
                catch (Exception exception) when (exception is not OutOfMemoryException)
                {
                    response = new(nonce, session, 0,
                        JsonSerializer.SerializeToUtf8Bytes(WorksReminderPhaseDiagnostics.ExceptionShape(exception)),
                        "application/json", null, exception is OperationCanceledException ? "cancelled" : "caller-refused");
                }
                finally
                {
                    cancellation.Cancel();
                    await watcher.ConfigureAwait(false);
                }

                File.Delete(file);
                await WorksProofCallerProtocol.WriteNewAsync(Path.Combine(directory, nonce + ".response.json"), response, stoppingToken)
                    .ConfigureAwait(false);
            }

            await Task.Delay(25, stoppingToken).ConfigureAwait(false);
        }
    }

    private async Task<WorksProofCallerResponse> DispatchAsync(
        WorksProofCallerRequest request,
        string nonce,
        string session,
        CancellationToken token)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        if (request.Nonce != nonce || request.Session != session || request.Command != "legacy-spawn-child"
            || request.ExpiresAt <= now || request.ExpiresAt > now.AddSeconds(60))
        {
            throw new InvalidOperationException("The legacy-tree proof request is stale or malformed.");
        }

        SubmitCommandRequest submit = request.Payload.Deserialize<SubmitCommandRequest>(JsonSerializerOptions.Web)
            ?? throw new InvalidOperationException("A legacy SpawnChild submission is required.");
        if (submit.Domain != "work" || submit.CommandType != nameof(SpawnChild) || submit.Extensions is not null
            || !submit.Tenant.StartsWith("sdk415-", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("The legacy-tree proof accepts only fixture SpawnChild commands.");
        }

        ProcessSource[] grants = JsonSerializer.Deserialize<ProcessSource[]>(configuration["WORKS_PLATFORM_RECOVERY_GRANTS"] ?? "[]")!;
        if (grants.Length > 0 && !grants.Contains(new ProcessSource(submit.Tenant, "work", submit.AggregateId)))
        {
            throw new InvalidOperationException("The legacy-tree target is outside the fixture grants.");
        }

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(request.ExpiresAt - now);

        RouteCatalogDispatchLease? lease = authority is null
            ? null
            : await authority.AcquireAsync(deadline.Token).ConfigureAwait(false);
        await using var release = lease is null ? default : lease.ConfigureAwait(false);
        using IDisposable? remoteScope = lease is null ? null : RouteCatalogRemoteCall.Enter(lease);

        using IServiceScope scope = scopes.CreateScope();
        IEventStoreGatewayClient gateway = scope.ServiceProvider.GetRequiredService<IEventStoreGatewayClient>();
        int status = (int)HttpStatusCode.Accepted;
        byte[] body;
        try
        {
            Task<SubmitCommandResponse> SubmitCall() => gateway.SubmitWorkloadCommandAsync(submit, deadline.Token);
            SubmitCommandResponse receipt = lease is null
                ? await SubmitCall().ConfigureAwait(false)
                : await lease.InvokeRemoteAsync(SubmitCall, deadline.Token).ConfigureAwait(false);
            body = JsonSerializer.SerializeToUtf8Bytes(receipt, JsonSerializerOptions.Web);
        }
        catch (EventStoreGatewayException exception)
        {
            status = exception.StatusCode;
            string? rejectionType = exception.Extensions.TryGetValue("rejectionType", out JsonElement element)
                && element.ValueKind == JsonValueKind.String ? element.GetString() : null;
            body = JsonSerializer.SerializeToUtf8Bytes(new
            {
                status = exception.StatusCode,
                title = exception.Title,
                detail = exception.Detail,
                tenantId = exception.TenantId,
                rejectionType,
            });
        }

        RouteCatalogGenerationReadback? generation = authority is null
            ? null
            : await authority.ReadbackAsync(deadline.Token).ConfigureAwait(false);
        return new(nonce, session, status, body, "application/json", generation, null);
    }

    private static async Task WatchCancellationAsync(string path, CancellationTokenSource cancellation)
    {
        try
        {
            while (!cancellation.IsCancellationRequested)
            {
                if (File.Exists(path)) { cancellation.Cancel(); return; }
                await Task.Delay(25, cancellation.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) { }
    }
}

/// <summary>Client helper for submitting SpawnChild through the fixture Works workload channel.</summary>
internal static class WorksLegacyTreeProofRequests
{
    internal static async Task SubmitSpawnChildToTerminalAsync(
        DistributedApplication app,
        HttpClient client,
        string tenant,
        string parentId,
        SpawnChild command,
        CancellationToken token)
    {
        string terminal = await SubmitSpawnChildAsync(app, client, tenant, parentId, command, allowCycleRejection: false, token)
            .ConfigureAwait(false);
        terminal.ShouldBe("Completed", "SpawnChild must persist and publish to a Completed terminal status.");
    }

    internal static async Task<string> SubmitSpawnChildAsync(
        DistributedApplication app,
        HttpClient client,
        string tenant,
        string parentId,
        SpawnChild command,
        bool allowCycleRejection,
        CancellationToken token)
    {
        ResourceEvent works = await WorksAppHostTestReadiness.WaitForResourceHealthyAsync(app, "works", token, token)
            .ConfigureAwait(false);
        string Value(string name) => works.Snapshot.EnvironmentVariables.Single(variable => variable.Name == name).Value!;
        string directory = Value(WorksLegacyTreeProofService.DirectoryKey);
        string session = Value(WorksLegacyTreeProofService.SessionKey);
        WorksProofCallerProtocol.RequireDirectory(directory);

        string messageId = UniqueIdHelper.GenerateSortableUniqueStringId();
        var submission = new SubmitCommandRequest(messageId, tenant, "work", parentId, nameof(SpawnChild),
            JsonSerializer.SerializeToElement(command));
        string nonce = Guid.NewGuid().ToString("N");
        string path = Path.Combine(directory, nonce);
        var request = new WorksProofCallerRequest(nonce, session, "legacy-spawn-child",
            JsonSerializer.SerializeToElement(submission, JsonSerializerOptions.Web), DateTimeOffset.UtcNow.AddSeconds(55));
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(60));
        await WorksProofCallerProtocol.WriteNewAsync(path + ".request.json", request, deadline.Token).ConfigureAwait(false);
        bool received = false;
        WorksProofCallerResponse response;
        try
        {
            while (!File.Exists(path + ".response.json")) await Task.Delay(25, deadline.Token).ConfigureAwait(false);
            response = JsonSerializer.Deserialize<WorksProofCallerResponse>(
                await WorksProofCallerProtocol.ReadAsync(path + ".response.json", deadline.Token).ConfigureAwait(false))!;
            received = true;
        }
        finally
        {
            if (!received)
            {
                await WorksProofCallerProtocol.WriteNewAsync(path + ".cancel", new { nonce }, CancellationToken.None).ConfigureAwait(false);
                var elapsed = System.Diagnostics.Stopwatch.StartNew();
                while (!File.Exists(path + ".response.json") && elapsed.Elapsed < TimeSpan.FromSeconds(5))
                    await Task.Delay(25, CancellationToken.None).ConfigureAwait(false);
                received = File.Exists(path + ".response.json");
            }

            if (received)
            {
                foreach (string suffix in new[] { ".request.json", ".response.json", ".cancel" })
                    File.Delete(path + suffix);
            }
        }

        if (response.Nonce != nonce || response.Session != session || response.Failure is not null)
        {
            throw new InvalidOperationException("Legacy SpawnChild driver failed: " + response.Failure
                + "; body=" + WorksReminderProofRequests.DescribeFailure(response.Body));
        }

        string bodyText = System.Text.Encoding.UTF8.GetString(response.Body);
        bool rejected = response.Status == (int)HttpStatusCode.UnprocessableEntity;
        if (rejected)
        {
            allowCycleRejection.ShouldBeTrue($"Unexpected SpawnChild rejection: {bodyText}");
            using JsonDocument problem = JsonDocument.Parse(bodyText);
            problem.RootElement.GetProperty("rejectionType").GetString()!.Split(',')[0]
                .ShouldBe(typeof(WorkItemTreeCycleRejected).FullName);
            problem.RootElement.GetProperty("tenantId").GetString().ShouldBe(tenant);
        }
        else
        {
            response.Status.ShouldBe((int)HttpStatusCode.Accepted, $"SpawnChild expected 202, got {response.Status}; body={bodyText}");
            SubmitCommandResponse accepted = JsonSerializer.Deserialize<SubmitCommandResponse>(bodyText, JsonSerializerOptions.Web)
                .ShouldNotBeNull();
            messageId = accepted.MessageId ?? messageId;
        }

        string terminal = await WorksAppHostSmokeHarness.PollToTerminalAsync(
            client, new AggregateIdentity(tenant, "work", parentId), messageId, token).ConfigureAwait(false);
        if (rejected) terminal.ShouldBe("Rejected");
        return terminal;
    }
}

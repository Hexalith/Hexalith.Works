using System.ComponentModel;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Runtime.Loader;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Web;

using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Testing;

using CommunityToolkit.Aspire.Hosting.Dapr;

using Hexalith.Builds.Tooling.Runtime;
using Hexalith.EventStore.Contracts.Commands;
using Hexalith.EventStore.Contracts.Identity;
using Hexalith.EventStore.Contracts.Streams;
using Hexalith.Works.Contracts.Commands;
using Hexalith.Works.Contracts.Events;
using Hexalith.Works.Contracts.ValueObjects;
using Hexalith.Works.Reminders;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

using Shouldly;

namespace Hexalith.Works.IntegrationTests;

/// <summary>
/// The shared Tier-3 harness for the live Works AppHost lanes: prerequisite gating, AppHost start/dispose,
/// dev-JWT command submission, and per-aggregate stream observation. Every fact that needs the full topology
/// drives it through here so the lanes cannot drift apart.
/// </summary>
internal static class WorksAppHostSmokeHarness
{
    internal const string DevSigningKey = "DevOnlySigningKey-AtLeast32Chars!";

    private const int MaxEvidencePages = 100;

    /// <summary>PKCS#8 RSA key the Platform proof hosting startup validates on the EventStore gateway.</summary>
    private static readonly AsyncLocal<string?> PlatformCommandSigningKey = new();

    /// <summary>Live per-start RS256 bearer issued by the Development Keycloak realm for the synthetic Registry UI caller.</summary>
    private static readonly AsyncLocal<(string Tenant, string Token)?> RegistrySyntheticBearer = new();

    /// <summary>Binds the live Platform command JWT to the proof RSA key installed on EventStore.</summary>
    internal static void BindPlatformCommandSigningKey(string pkcs8PrivateKey)
        => PlatformCommandSigningKey.Value = pkcs8PrivateKey;

    /// <summary>Signs Platform proof assertions with the bound RSA key; consumer lane stays HMAC.</summary>
    internal static SigningCredentials CreateAssertionSigning(out string issuer)
    {
        if (PlatformCommandSigningKey.Value is { Length: > 0 } pkcs8)
        {
            RSAParameters parameters;
            using (RSA rsa = RSA.Create())
            {
                rsa.ImportPkcs8PrivateKey(Convert.FromBase64String(pkcs8), out _);
                parameters = rsa.ExportParameters(includePrivateParameters: true);
            }

            issuer = WorksSdkProofDelegationProvider.Issuer;
            return new SigningCredentials(
                new RsaSecurityKey(parameters) { KeyId = "story415-ephemeral" },
                SecurityAlgorithms.RsaSha256);
        }

        issuer = "hexalith-dev";
        return new SigningCredentials(
            new SymmetricSecurityKey(Encoding.UTF8.GetBytes(DevSigningKey)),
            SecurityAlgorithms.HmacSha256);
    }

    /// <summary>The Redis instance a <c>dapr init</c> leaves running.</summary>
    private const int DaprInitRedisPort = 6379;

    /// <summary>How long a TCP prerequisite connection may wait before it is unavailable.</summary>
    internal static readonly TimeSpan TcpProbeWait = TimeSpan.FromSeconds(2);

    /// <summary>How long a control-plane resource may still be held by a previous fact's teardown before it counts as foreign.</summary>
    private static readonly TimeSpan ControlPlaneReleaseWait = TimeSpan.FromSeconds(60);

    /// <summary>How long one non-cancelable asynchronous disposer may delay teardown diagnostics.</summary>
    private static readonly TimeSpan DisposalWait = TimeSpan.FromSeconds(30);

    /// <summary>How long one Docker ownership probe may run before it is terminated and classified.</summary>
    private static readonly TimeSpan DockerProbeWait = TimeSpan.FromSeconds(10);

    /// <summary>How long a terminated Docker probe may take to exit before teardown continues.</summary>
    private static readonly TimeSpan DockerProbeTerminationWait = TimeSpan.FromSeconds(5);

    /// <summary>Both loopback address families that must be free before a fixed-port topology starts.</summary>
    private static readonly IPAddress[] ControlPlaneLoopbacks = [IPAddress.Loopback, IPAddress.IPv6Loopback];

    private static object[] RuntimeModules(IDistributedApplicationTestingBuilder builder)
    {
        string configuration = builder.AppHostAssembly?.GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration
            ?? throw new InvalidOperationException("The actual AppHost build configuration is missing.");
        return [.. builder.Resources.OfType<ProjectResource>().Where(resource => resource.Name is "eventstore" or "works" or "works-ha" or "eventstore-operations" or "eventstore-admin")
            .Select(resource =>
            {
                string project = resource.GetProjectMetadata().ProjectPath;
                string directory = WorksPlatformRuntimeArtifacts.DirectoryFor(project, configuration);
                string entry = Path.Combine(directory, Path.GetFileNameWithoutExtension(project) + ".dll");
                return (object)new
                {
                    resource = resource.Name, project, configuration, entry,
                    entrySha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(entry))),
                    sdkAssemblies = Directory.GetFiles(directory, "Hexalith.EventStore.*.dll").Order(StringComparer.Ordinal).Select(path => new
                    {
                        name = Path.GetFileNameWithoutExtension(path), path,
                        version = AssemblyName.GetAssemblyName(path).Version!.ToString(),
                        informationalVersion = FileVersionInfo.GetVersionInfo(path).ProductVersion,
                        sha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path))),
                    }).ToArray(),
                };
            })];
    }

    /// <summary>Isolates every sidecar's discovery, application endpoints and selected Platform control plane.</summary>
    /// <param name="builder">The composed topology; no resources are started by this rewrite.</param>
    /// <param name="discovery">The private discovery directory owned by this start.</param>
    /// <param name="platform">Whether the selected topology uses the Platform control plane.</param>
    /// <param name="controlPlanePorts">The selected Sentry, Placement and Scheduler host ports.</param>
    /// <param name="runtimePath">The qualified runtime directory, or null to retain each sidecar's runtime.</param>
    /// <param name="preserveGatewayHttpPort">Retains the selected native owner-read listener for an enrolled retained host.</param>
    internal static void IsolateApplicationPorts(
        IDistributedApplicationBuilder builder,
        string discovery,
        bool platform,
        (int Sentry, int Placement, int Scheduler) controlPlanePorts,
        string? runtimePath,
        bool preserveGatewayHttpPort = false)
    {
        ArgumentNullException.ThrowIfNull(builder);
        (int sentryPort, int placementPort, int schedulerPort) = controlPlanePorts;
        if (platform)
        {
            foreach ((string name, int port) in new[] { ("dapr-sentry", sentryPort), ("dapr-placement-mtls", placementPort), ("dapr-scheduler-mtls", schedulerPort) })
                builder.Resources.OfType<ContainerResource>().Single(resource => resource.Name == name)
                    .Annotations.OfType<EndpointAnnotation>().Single(endpoint => endpoint.Name == "grpc").Port = port;
            ContainerResource scheduler = builder.Resources.OfType<ContainerResource>().Single(resource => resource.Name == "dapr-scheduler-mtls");
            builder.CreateResourceBuilder(scheduler).WithArgs(context =>
            {
                for (int index = 0; index < context.Args.Count; index++)
                    if (context.Args[index] is string value && value.StartsWith("--override-broadcast-host-port=localhost:", StringComparison.Ordinal))
                        context.Args[index] = "--override-broadcast-host-port=localhost:" + schedulerPort.ToString(System.Globalization.CultureInfo.InvariantCulture);
            });
        }
        // Control-plane endpoints remain fixed and ownership-checked. Application and sidecar
        // proxies are disposable: never route synthetic proof traffic to another local AppHost.
        // The catalog already captured the gateway's run-owned native-read HTTP listener; retain that identity.
        // Name resolution is isolated too: default mDNS discovery would round-robin this start's
        // app IDs with any unrelated local sidecar that shares them.
        string registry = Path.Combine(discovery, WorksAppHostDiscoveryIsolation.RegistryFileName);
        var isolatedConfigurations = new Dictionary<string, string>(StringComparer.Ordinal);
        var configurationProvenance = new List<object>();
        string Isolated(string? configuration)
        {
            if (string.IsNullOrWhiteSpace(configuration))
                throw new InvalidOperationException("Every live sidecar needs a Dapr configuration to isolate its name resolution.");
            if (!isolatedConfigurations.TryGetValue(configuration, out string? isolated))
            {
                var file = new FileInfo(configuration);
                bool sdkOwned = platform && file.Directory?.Name.StartsWith("hexalith-route-catalog-", StringComparison.Ordinal) == true
                    && file.Name.EndsWith(".configuration.json", StringComparison.Ordinal)
                    && file.Directory.Parent?.FullName == Path.GetTempPath().TrimEnd(Path.DirectorySeparatorChar)
                    && file.LinkTarget is null && file.Directory.LinkTarget is null
                    && (OperatingSystem.IsWindows() || File.GetUnixFileMode(configuration) == (UnixFileMode.UserRead | UnixFileMode.UserWrite));
                isolated = sdkOwned ? configuration : Path.Combine(discovery, isolatedConfigurations.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "-" + Path.GetFileName(configuration));
                byte[] original = File.ReadAllBytes(configuration);
                File.WriteAllText(isolated, WorksAppHostDiscoveryIsolation.Render(System.Text.Encoding.UTF8.GetString(original), registry,
                    platform ? sentryPort : null));
                configurationProvenance.Add(new { source = configuration, actual = isolated, sdkOwned,
                    sourceSha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(original)),
                    actualSha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(isolated))) });
                isolatedConfigurations[configuration] = isolated;
            }

            return isolated;
        }

        ProjectResource[] projects = [.. builder.Resources.OfType<ProjectResource>()];
        var sidecars = projects.SelectMany(project => project.Annotations.OfType<DaprSidecarAnnotation>()).ToArray();
        HashSet<int> excludedPorts = [sentryPort, placementPort, schedulerPort];
        foreach (IResource resource in builder.Resources)
            foreach (EndpointAnnotation endpoint in resource.Annotations.OfType<EndpointAnnotation>())
            {
                if (endpoint.Port is int port) excludedPorts.Add(port);
                if (resource is not ContainerResource && endpoint.TargetPort is int targetPort) excludedPorts.Add(targetPort);
            }
        foreach (DaprSidecarAnnotation sidecar in sidecars)
            if (sidecar.Sidecar.Annotations.OfType<DaprSidecarOptionsAnnotation>().Single().Options.DaprHttpPort is int httpPort)
                excludedPorts.Add(httpPort);

        Queue<int> internalGrpcPorts = AllocateInternalGrpcPorts(sidecars.Length, excludedPorts);
        foreach (ProjectResource project in projects)
        {
            foreach (EndpointAnnotation endpoint in project.Annotations.OfType<EndpointAnnotation>())
                endpoint.Port = null;
            DaprSidecarAnnotation? dapr = project.Annotations.OfType<DaprSidecarAnnotation>().SingleOrDefault();
            if (dapr is null) continue;
            DaprSidecarOptionsAnnotation annotation = dapr.Sidecar.Annotations.OfType<DaprSidecarOptionsAnnotation>().Single();
            dapr.Sidecar.Annotations.Remove(annotation);
            dapr.Sidecar.Annotations.Add(new DaprSidecarOptionsAnnotation(annotation.Options with
            {
                AppPort = null,
                DaprHttpPort = (platform || preserveGatewayHttpPort) && project.Name == "eventstore" ? annotation.Options.DaprHttpPort : null,
                DaprGrpcPort = null,
                DaprInternalGrpcPort = internalGrpcPorts.Dequeue(),
                MetricsPort = null,
                Config = Isolated(annotation.Options.Config),
                RuntimePath = platform ? runtimePath ?? annotation.Options.RuntimePath : annotation.Options.RuntimePath,
                PlacementHostAddress = platform ? "localhost:" + placementPort.ToString(System.Globalization.CultureInfo.InvariantCulture) : annotation.Options.PlacementHostAddress,
                SchedulerHostAddress = platform ? "localhost:" + schedulerPort.ToString(System.Globalization.CultureInfo.InvariantCulture) : annotation.Options.SchedulerHostAddress,
            }));
            string cliName = dapr.Sidecar.Name + "-cli";
            builder.CreateResourceBuilder(project).WithEnvironment(context =>
            {
                ExecutableResource cli = builder.Resources.OfType<ExecutableResource>().Single(resource => resource.Name == cliName);
                var http = new EndpointReference(cli, "http");
                var grpc = new EndpointReference(cli, "grpc");
                context.EnvironmentVariables["DAPR_HTTP_ENDPOINT"] = http;
                context.EnvironmentVariables["DAPR_GRPC_ENDPOINT"] = grpc;
                context.EnvironmentVariables["DAPR_HTTP_PORT"] = http.Property(EndpointProperty.Port);
                context.EnvironmentVariables["DAPR_GRPC_PORT"] = grpc.Property(EndpointProperty.Port);
                if (project.Name == "eventstore-admin")
                {
                    ExecutableResource gateway = builder.Resources.OfType<ExecutableResource>().Single(resource => resource.Name == "eventstore-dapr-cli");
                    context.EnvironmentVariables["AdminServer__EventStoreDaprHttpEndpoint"] = new EndpointReference(gateway, "http");
                }
            });
        }
        File.WriteAllText(Path.Combine(discovery, "derived-configurations.json"), JsonSerializer.Serialize(configurationProvenance));
    }

    private static Queue<int> AllocateInternalGrpcPorts(int count, HashSet<int> excludedPorts)
    {
        if (count == 0) return [];
        // Native daprd probes localhost, then binds a wildcard listener. An outbound connection
        // can own its default ephemeral port on another interface during both operations.
        for (int attempt = 0; attempt < 8; attempt++)
        {
            var allocation = CompositionPortAllocator.Allocate(count, includeSecondEventStore: false, excludedPorts);
            var ports = new Queue<int>(allocation.ModuleDapr.Select(sidecar => sidecar.InternalGrpc));
            if (ports.All(IsInternalGrpcPortAvailable)) return ports;
        }
        throw new InvalidOperationException("No free non-ephemeral internal gRPC ports are available for the Works sidecars.");
    }

    internal static bool IsInternalGrpcPortAvailable(int port)
        => IsPortAvailableForExclusiveBind(IPAddress.Any, port)
            && (!Socket.OSSupportsIPv6 || IsPortAvailableForExclusiveBind(IPAddress.IPv6Any, port));

    private static Dictionary<string, string> AssignHostingEvidence(IDistributedApplicationTestingBuilder builder, string directory)
    {
        // Each proof host records, from inside its own process, the hosting startups that actually loaded.
        var assigned = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (ProjectResource project in builder.Resources.OfType<ProjectResource>()
            .Where(resource => resource.Name is "eventstore" or "works" or "works-ha"))
        {
            string path = Path.Combine(directory, "hosting-" + project.Name + ".json");
            assigned[project.Name] = path;
            builder.CreateResourceBuilder(project).WithEnvironment(WorksSdkProofHostingEvidence.PathVariable, path);
        }

        return assigned;
    }

    private static async Task<Dictionary<string, JsonElement?>> ReadHostingEvidenceAsync(
        IReadOnlyDictionary<string, string> assigned, CancellationToken cancellationToken)
    {
        // Every host has passed its startup probes, so its hosting startups ran long ago. A short bound only
        // covers a slow file flush; a missing record stays null and refuses verification. Each resource has its
        // own bound, so one missing record cannot consume another resource's wait and misattribute the absence.
        var records = new Dictionary<string, JsonElement?>(StringComparer.Ordinal);
        foreach ((string resource, string path) in assigned.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            deadline.CancelAfter(TimeSpan.FromSeconds(30));
            JsonElement? record = null;
            try
            {
                while (record is null)
                {
                    if (File.Exists(path))
                    {
                        try
                        {
                            record = JsonSerializer.Deserialize<JsonElement>(await File.ReadAllTextAsync(path, deadline.Token).ConfigureAwait(false));
                            break;
                        }
                        catch (JsonException)
                        {
                            // The host may still be writing its record.
                        }
                    }

                    await Task.Delay(100, deadline.Token).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                // Leave the record absent so the verifier refuses the start.
            }

            records[resource] = record;
        }

        return records;
    }

    /// <summary>Reads each runtime module's effective tracked environment from its launched resource snapshot.</summary>
    private static Dictionary<string, Dictionary<string, string?>> EffectiveEnvironment(DistributedApplication app)
    {
        var effective = new Dictionary<string, Dictionary<string, string?>>(StringComparer.Ordinal);
        foreach (string resource in new[] { "eventstore", "works", "works-ha", "eventstore-operations", "eventstore-admin" })
        {
            if (!app.ResourceNotifications.TryGetCurrentState(resource, out ResourceEvent? current)) continue;
            effective[resource] = current.Snapshot.EnvironmentVariables
                .Where(variable => WorksPlatformTrackedEnvironment.IsTracked(variable.Name))
                .GroupBy(variable => variable.Name, StringComparer.Ordinal)
                .OrderBy(group => group.Key, StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => (group.FirstOrDefault(variable => variable.IsFromSpec) ?? group.First()).Value, StringComparer.Ordinal);
        }

        return effective;
    }

    /// <summary>
    /// Returns why this lane cannot run, or <see langword="null"/> when every prerequisite is satisfied.
    /// </summary>
    public static async Task<string?> PrerequisiteGapAsync(CancellationToken cancellationToken)
    {
        if (!WorksAppHostSelection.IsPlatform) return "Select the actual Platform host through Platform eng/verify-works-host.sh for live hosting proofs.";
        if (!await IsPortReachableAsync(DaprInitRedisPort, cancellationToken).ConfigureAwait(false))
        {
            string gap = $"the dapr-init Redis on :{DaprInitRedisPort} is not reachable. Start Docker and run `dapr init`";
            throw new InvalidOperationException("Platform parity cannot skip: " + gap);
        }

        try
        {
            await WaitForControlPlaneResourcesReleasedAsync("prerequisite", cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is TimeoutException or InvalidOperationException)
        {
            throw new InvalidOperationException("Platform parity cannot skip: " + exception.Message, exception);
        }

        return null;
    }

    private static async Task<string> StartupLogsAsync(DistributedApplication app)
    {
        using var budget = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var output = new StringBuilder();
        try
        {
            ResourceLoggerService logs = app.Services.GetRequiredService<ResourceLoggerService>();
            string[] sidecars = app.Services.GetRequiredService<DistributedApplicationModel>().Resources.OfType<ProjectResource>()
                .Where(project => project.Name is "works" or "eventstore")
                .SelectMany(project => project.Annotations.OfType<DaprSidecarAnnotation>().Select(annotation => annotation.Sidecar.Name + "-cli")).ToArray();
            foreach (string resource in new[] { "dapr-sentry", "dapr-placement-mtls", "dapr-scheduler-mtls", "eventstore", "works" }
                .Concat(sidecars).Concat(["works-ha", "eventstore-operations", "eventstore-admin"]).Distinct(StringComparer.Ordinal))
            {
                var lines = new List<LogLine>();
                using var resourceBudget = CancellationTokenSource.CreateLinkedTokenSource(budget.Token);
                resourceBudget.CancelAfter(TimeSpan.FromMilliseconds(500));
                try
                {
                    string resourceId = app.ResourceNotifications.TryGetCurrentState(resource, out ResourceEvent? current)
                        ? current.ResourceId : resource;
                    if (current is not null)
                    {
                        _ = output.AppendLine().Append(resource).Append(" endpoints: ")
                            .AppendLine(string.Join(", ", current.Snapshot.Urls.Select(url => url.Name + "=" + url.Url)));
                        foreach (var report in current.Snapshot.HealthReports)
                            _ = output.Append(resource).Append(" health: ").Append(report.Name).Append('=').Append(report.Status)
                                .Append(' ').AppendLine(report.Description);
                        try
                        {
                            if (resource is "works" or "works-ha")
                            {
                                try
                                {
                                    _ = output.Append(resource).Append(" actual reminder readiness: ").AppendLine(
                                        await WorksReminderHealthProjection.CaptureStartupAsync(app, resource, resourceBudget.Token).ConfigureAwait(false));
                                }
                                catch (Exception exception) when (exception is not OutOfMemoryException)
                                { _ = output.Append(resource).Append(" actual reminder readiness capture failed: ").AppendLine(exception.GetType().Name); }
                            }
                            string? catalog = await WorksCatalogStartupDiagnostics.CaptureAsync(current, resourceBudget.Token).ConfigureAwait(false);
                            if (catalog is not null) _ = output.Append(resource).Append(" catalog structure: ").AppendLine(catalog);
                            if (resource is "works" or "works-ha")
                                _ = output.Append(resource).Append(" recovery state: ").AppendLine(
                                    await WorksRecoveryStartupDiagnostics.CaptureAsync(app, current, resourceBudget.Token).ConfigureAwait(false));
                        }
                        catch (Exception exception) when (exception is not OutOfMemoryException)
                        { _ = output.Append(resource).Append(" catalog structure capture failed: ").AppendLine(exception.GetType().Name); }
                    }
                    if (resource == "dapr-sentry" && current is not null)
                    {
                        try
                        {
                            using var client = app.CreateHttpClient(resource, "health");
                            using var response = await client.GetAsync("/healthz", resourceBudget.Token).ConfigureAwait(false);
                            string body = await response.Content.ReadAsStringAsync(resourceBudget.Token).ConfigureAwait(false);
                            _ = output.Append(resource).Append(" actual health probe: ").Append((int)response.StatusCode)
                                .Append(' ').AppendLine(body.Length > 512 ? body[..512] : body);
                        }
                        catch (Exception exception) when (exception is HttpRequestException or OperationCanceledException)
                        { _ = output.Append(resource).Append(" actual health probe: ").AppendLine(exception.GetType().Name); }
                    }
                    await foreach (IReadOnlyList<LogLine> batch in logs.GetAllAsync(resourceId)
                        .WithCancellation(resourceBudget.Token).ConfigureAwait(false)) lines.AddRange(batch);
                }
                catch (OperationCanceledException) when (resourceBudget.IsCancellationRequested)
                {
                    // Capture the backlog already observed; a live stream cannot consume another resource's slice.
                }
                catch (Exception exception)
                {
                    _ = output.AppendLine().Append(resource).Append(" log read failed: ").AppendLine(exception.GetType().Name);
                }
                if (app.ResourceNotifications.TryGetCurrentState(resource, out ResourceEvent? observed)
                    && observed.Snapshot.EnvironmentVariables.SingleOrDefault(variable => variable.Name == WorksReminderPhaseDiagnostics.PathKey)?.Value is { Length: > 0 } reminderPath)
                {
                    if (File.Exists(reminderPath))
                    {
                        byte[] phases = await WorksProofCallerProtocol.ReadAsync(reminderPath, CancellationToken.None).ConfigureAwait(false);
                        _ = output.AppendLine().Append(resource).Append(" actual reminder phases: ").AppendLine(System.Text.Encoding.UTF8.GetString(phases));
                    }
                    if (File.Exists(reminderPath + ".translations.json"))
                    {
                        byte[] translations = await WorksProofCallerProtocol.ReadAsync(reminderPath + ".translations.json", CancellationToken.None).ConfigureAwait(false);
                        _ = output.AppendLine().Append(resource).Append(" actual process translations: ").AppendLine(System.Text.Encoding.UTF8.GetString(translations));
                    }
                    if (File.Exists(reminderPath + ".passes.json"))
                    {
                        byte[] passes = await WorksProofCallerProtocol.ReadAsync(reminderPath + ".passes.json", CancellationToken.None).ConfigureAwait(false);
                        _ = output.AppendLine().Append(resource).Append(" actual reminder pass counts: ").AppendLine(System.Text.Encoding.UTF8.GetString(passes));
                    }
                }
                if (app.ResourceNotifications.TryGetCurrentState(resource, out ResourceEvent? catalogObserved)
                    && catalogObserved.Snapshot.EnvironmentVariables.SingleOrDefault(variable => variable.Name == WorksCatalogFirstChanceObserver.PathKey)?.Value is { Length: > 0 } catalogPath
                    && File.Exists(catalogPath))
                {
                    byte[] refusals = await WorksProofCallerProtocol.ReadAsync(catalogPath, CancellationToken.None).ConfigureAwait(false);
                    _ = output.AppendLine().Append(resource).Append(" passive SDK refusals: ").AppendLine(System.Text.Encoding.UTF8.GetString(refusals));
                }
                _ = output.AppendLine().Append(resource).AppendLine(" startup output:");
                var firstFailures = lines.Where(line => line.Content.Contains("BackgroundService failed", StringComparison.Ordinal)
                    || line.Content.Contains("Unhandled exception", StringComparison.Ordinal)).Take(4);
                var discoveryFailures = lines.Where(line => line.Content.Contains("\"EventId\":4511,", StringComparison.Ordinal)
                    || line.Content.Contains("\"EventId\":200211,", StringComparison.Ordinal)
                    || line.Content.Contains("\"EventId\":200212,", StringComparison.Ordinal)
                    || line.Content.Contains("\"EventId\":5130,", StringComparison.Ordinal));
                var actorFailures = lines.Where(line => line.Content.Contains("\"LogLevel\":\"Error\"", StringComparison.Ordinal)
                    || line.Content.Contains("level=error", StringComparison.Ordinal));
                foreach (LogLine line in firstFailures.Concat(discoveryFailures.Take(4)).Concat(discoveryFailures.TakeLast(8))
                    .Concat(actorFailures.Take(4)).Concat(actorFailures.TakeLast(4)).Concat(lines.TakeLast(40)).Distinct())
                    _ = output.AppendLine(WorksSdkProofDiagnostics.Redact(line.Content.Length > 6500 ? line.Content[..6500] : line.Content));
            }
        }
        catch (Exception exception)
        {
            _ = output.AppendLine().Append("Startup output unavailable: ").Append(exception.GetType().Name);
        }
        return output.ToString();
    }

    /// <summary>Scopes retained-runtime launch overrides to the exact owned qualification services.</summary>
    internal static void ConfigureQualificationProjectLaunches(IDistributedApplicationBuilder builder, bool useRetainedHost)
    {
        if (!useRetainedHost) return;
        foreach (ProjectResource project in builder.Resources.OfType<ProjectResource>()
            .Where(project => WorksManagedRuntimeEvidence.IsRuntimeResource(project.Name)))
        {
            builder.CreateResourceBuilder(project)
                .WithEnvironment("DOTNET_ROLL_FORWARD", "LatestMajor")
                .WithEnvironment("UseSharedCompilation", "false")
                .WithEnvironment("DOTNET_CLI_USE_MSBUILD_SERVER", "0")
                .WithEnvironment("MSBUILDDISABLENODEREUSE", "1");
        }
    }

    /// <summary>Refuses the shared default providers before any live resource can start.</summary>
    internal static void RequireOwnedPlatformFixture(bool platform, bool configured, string? schedulerVolume, string? certificates)
    {
        if (platform && (!configured || schedulerVolume is null || !schedulerVolume.StartsWith("works-sdk416-", StringComparison.Ordinal)
            || string.IsNullOrWhiteSpace(certificates) || !Path.IsPathFullyQualified(certificates)))
            throw new InvalidOperationException("Platform live proofs require explicit owned SDK configuration, Scheduler volume and certificates.");
    }

    // Check both the explicit entry point and independent harness callers before preparing resources.
    internal static void RequireRegistryServer() =>
        throw new InvalidOperationException("Registry access requires the confidential Platform server.");

    /// <summary>Allows the live Development Registry race only under the Platform host verifier with an isolated synthetic tenant.</summary>
    internal static void RequireRegistryCallerAuthority(string? tenant = null)
    {
        string? configured = Environment.GetEnvironmentVariable("WORKS_REGISTRY_TENANT");
        if (!WorksAppHostSelection.IsPlatform
            || string.IsNullOrWhiteSpace(configured)
            || !configured.StartsWith("sdk415-tree-", StringComparison.Ordinal)
            || configured.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-')
            || (tenant is not null && !string.Equals(configured, tenant, StringComparison.Ordinal))
            || Environment.GetEnvironmentVariable("WORKS_REGISTRY_BEARER_FILE") is not null)
        {
            RequireRegistryServer();
        }
    }

    private static string ResolveBearerToken(string tenantId, string domain = "work")
    {
        if (RegistrySyntheticBearer.Value is { } active
            && string.Equals(active.Tenant, tenantId, StringComparison.Ordinal))
        {
            return active.Token;
        }

        return MintToken(tenantId, domain);
    }

    private static async Task<string> AcquireRegistrySyntheticTokenAsync(
        DistributedApplication app,
        string expectedTenant,
        CancellationToken cancellationToken)
    {
        if (!app.ResourceNotifications.TryGetCurrentState("works", out ResourceEvent? current)
            || current.Snapshot.EnvironmentVariables.Single(v => v.Name == "Platform__Works__DelegationDirectory").Value
                is not { Length: > 0 } directory)
        {
            throw new InvalidOperationException("Missing Platform Registry caller workspace.");
        }

        string callerPath = Path.Combine(directory, "registry-synthetic-caller.json");
        JsonElement metadata = JsonSerializer.Deserialize<JsonElement>(
            await File.ReadAllBytesAsync(callerPath, cancellationToken).ConfigureAwait(false));
        string authority = metadata.GetProperty("authority").GetString()
            ?? throw new InvalidOperationException("Registry synthetic caller metadata lacks authority.");
        string clientId = metadata.GetProperty("clientId").GetString()
            ?? throw new InvalidOperationException("Registry synthetic caller metadata lacks clientId.");
        string clientSecret = metadata.GetProperty("clientSecret").GetString()
            ?? throw new InvalidOperationException("Registry synthetic caller metadata lacks clientSecret.");
        string redirectUri = metadata.GetProperty("redirectUri").GetString()
            ?? throw new InvalidOperationException("Registry synthetic caller metadata lacks redirectUri.");
        string username = metadata.GetProperty("username").GetString()
            ?? throw new InvalidOperationException("Registry synthetic caller metadata lacks username.");
        string password = metadata.GetProperty("password").GetString()
            ?? throw new InvalidOperationException("Registry synthetic caller metadata lacks password.");
        string tenant = metadata.GetProperty("tenant").GetString()
            ?? throw new InvalidOperationException("Registry synthetic caller metadata lacks tenant.");

        if (!string.Equals(tenant, expectedTenant, StringComparison.Ordinal)
            || !string.Equals(clientId, "works-registry-ui", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Registry synthetic caller metadata does not match the selected tenant or client.");
        }

        string verifier = Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(32));
        string challenge = Base64UrlEncoder.Encode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        string state = Guid.NewGuid().ToString("N");
        string authQuery = "auth?client_id=" + Uri.EscapeDataString(clientId)
            + "&redirect_uri=" + Uri.EscapeDataString(redirectUri)
            + "&response_type=code&scope=openid"
            + "&state=" + Uri.EscapeDataString(state)
            + "&code_challenge=" + Uri.EscapeDataString(challenge)
            + "&code_challenge_method=S256";

        using var handler = new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false };
        using var oidc = new HttpClient(handler)
        {
            BaseAddress = new Uri(authority.TrimEnd('/') + "/protocol/openid-connect/"),
            Timeout = TimeSpan.FromSeconds(30),
        };

        using HttpResponseMessage pageResponse = await oidc.GetAsync(authQuery, cancellationToken).ConfigureAwait(false);
        if (pageResponse.StatusCode != HttpStatusCode.OK)
        {
            throw new InvalidOperationException($"Registry realm authorization form failed with {(int)pageResponse.StatusCode}.");
        }

        string page = await pageResponse.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        Match action = Regex.Match(page, "<form[^>]+id=\"kc-form-login\"[^>]+action=\"([^\"]+)\"", RegexOptions.CultureInvariant);
        if (!action.Success)
        {
            throw new InvalidOperationException("Registry realm did not return a login form.");
        }

        string loginUrl = WebUtility.HtmlDecode(action.Groups[1].Value);
        string cookies = string.Join("; ", pageResponse.Headers.GetValues("Set-Cookie").Select(v => v.Split(';', 2)[0]));
        using var loginRequest = new HttpRequestMessage(HttpMethod.Post, loginUrl);
        loginRequest.Headers.TryAddWithoutValidation("Cookie", cookies);
        loginRequest.Content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["username"] = username,
            ["password"] = password,
        });

        using HttpResponseMessage loginResponse = await oidc.SendAsync(loginRequest, cancellationToken).ConfigureAwait(false);
        if (loginResponse.StatusCode != HttpStatusCode.Redirect || loginResponse.Headers.Location is null)
        {
            throw new InvalidOperationException($"Registry realm login failed with {(int)loginResponse.StatusCode}.");
        }

        Uri redirect = loginResponse.Headers.Location;
        if (!string.Equals(redirect.GetLeftPart(UriPartial.Path), redirectUri, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Registry realm redirected to an unexpected callback.");
        }

        var parsed = HttpUtility.ParseQueryString(redirect.Query);
        string? returnedState = parsed["state"];
        string? code = parsed["code"];
        if (!string.Equals(returnedState, state, StringComparison.Ordinal) || string.IsNullOrWhiteSpace(code))
        {
            throw new InvalidOperationException("Registry realm callback lacked a valid authorization code.");
        }

        using var tokenContent = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["client_id"] = clientId,
            ["client_secret"] = clientSecret,
            ["redirect_uri"] = redirectUri,
            ["code"] = code,
            ["code_verifier"] = verifier,
        });
        using HttpResponseMessage tokenResponse = await oidc.PostAsync("token", tokenContent, cancellationToken).ConfigureAwait(false);
        if (tokenResponse.StatusCode != HttpStatusCode.OK)
        {
            throw new InvalidOperationException($"Registry realm token exchange failed with {(int)tokenResponse.StatusCode}.");
        }

        JsonElement tokenBody = await tokenResponse.Content.ReadFromJsonAsync<JsonElement>(cancellationToken).ConfigureAwait(false);
        string accessToken = tokenBody.GetProperty("access_token").GetString()
            ?? throw new InvalidOperationException("Registry realm token exchange did not return an access token.");
        JsonWebToken jwt = new(accessToken);
        if (!string.Equals(jwt.Alg, "RS256", StringComparison.Ordinal)
            || !string.Equals(jwt.Issuer, authority, StringComparison.Ordinal)
            || !jwt.Audiences.Contains("hexalith-eventstore", StringComparer.Ordinal)
            || !string.Equals(jwt.GetClaim("azp").Value, clientId, StringComparison.Ordinal)
            || !string.Equals(jwt.GetClaim("eventstore:surface").Value, "ui", StringComparison.Ordinal)
            || !string.Equals(jwt.GetClaim("eventstore:tenant").Value, expectedTenant, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Registry realm token failed expected ordinary UI claim verification.");
        }

        return accessToken;
    }

    private static void VerifyRegistryComposition(IDistributedApplicationTestingBuilder builder)
    {
        if (builder.Configuration["Platform:Works:RegistryAdmission"] != "true"
            || builder.Configuration["Platform:Works:ProofRuntimeManifest"] is not null
            || builder.Configuration["Works:Authentication:DevSigningKey"] is not null
            || builder.Resources.OfType<ProjectResource>().Count(p => p.Name == "works") != 1
            || builder.Resources.Any(p => p.Name == "works-ha"))
            throw new InvalidOperationException("Registry requires a single Platform writer without proof injection.");
    }

    private static async Task<Dictionary<string, JsonElement?>> RegistryHostingEvidenceAsync(
        DistributedApplication app, string tenant, CancellationToken token)
    {
        var records = new Dictionary<string, JsonElement?>(StringComparer.Ordinal);
        foreach (string resource in new[] { "works", "eventstore" })
        {
            if (!app.ResourceNotifications.TryGetCurrentState(resource, out ResourceEvent? current)
                || current.Snapshot.EnvironmentVariables.Single(v => v.Name == "Platform__Works__DelegationDirectory").Value
                    is not { Length: > 0 } directory)
                throw new InvalidOperationException("Missing Platform Registry observation directory.");
            string path = Path.Combine(directory, "registry-" + resource + ".json");
            JsonElement record = JsonSerializer.Deserialize<JsonElement>(await File.ReadAllBytesAsync(path, token).ConfigureAwait(false));
            if (record.GetProperty("resource").GetString() != resource || record.GetProperty("tenant").GetString() != tenant)
                throw new InvalidOperationException("Registry startup does not match the selected resource and tenant.");
            records.Add(resource, record);
        }

        return records;
    }

    /// <summary>Starts the owned SDK topology, verifies readiness, runs the proof and disposes it for a genuine restart.</summary>
    public static Task WithAppHostAsync(
        CancellationToken cancellationToken,
        Func<DistributedApplication, HttpClient, HttpClient, CancellationToken, Task> body,
        Action<IDistributedApplicationTestingBuilder>? configure = null,
        string actorTypeName = "WorksSdkReminderActor",
        bool expectWorksReadinessDegraded = false,
        string? schedulerVolumeName = null,
        string? certificateDirectory = null,
        bool useRetainedHost = false,
        string? developmentCatalogProfilePath = null,
        string? registryTenant = null)
        => WithAppHostCoreAsync(cancellationToken, body, configure, actorTypeName, expectWorksReadinessDegraded,
            schedulerVolumeName, certificateDirectory, useRetainedHost, developmentCatalogProfilePath, registryTenant,
            beforeWorksHealthy: null);

    /// <summary>Starts the owned SDK topology with an optional barrier hook executed before awaiting healthy Works readiness.</summary>
    internal static async Task WithAppHostCoreAsync(
        CancellationToken cancellationToken,
        Func<DistributedApplication, HttpClient, HttpClient, CancellationToken, Task> body,
        Action<IDistributedApplicationTestingBuilder>? configure = null,
        string actorTypeName = "WorksSdkReminderActor",
        bool expectWorksReadinessDegraded = false,
        string? schedulerVolumeName = null,
        string? certificateDirectory = null,
        bool useRetainedHost = false,
        string? developmentCatalogProfilePath = null,
        string? registryTenant = null,
        Func<DistributedApplication, HttpClient, CancellationToken, Task>? beforeWorksHealthy = null)
    {
        ArgumentNullException.ThrowIfNull(body);
        if (registryTenant is not null && (useRetainedHost || !WorksAppHostSelection.IsPlatform || configure is not null
            || registryTenant != Environment.GetEnvironmentVariable("WORKS_REGISTRY_TENANT")
            || !registryTenant.StartsWith("sdk415-tree-", StringComparison.Ordinal)
            || registryTenant.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-')))
            throw new InvalidOperationException("The Registry proof requires an isolated Platform tenant.");
        if (registryTenant is not null) RequireRegistryCallerAuthority(registryTenant);
        RequireOwnedPlatformFixture(WorksAppHostSelection.IsPlatform, configure is not null || registryTenant is not null, schedulerVolumeName, certificateDirectory);
        if (WorksAppHostSelection.IsPlatform && !useRetainedHost && string.IsNullOrWhiteSpace(developmentCatalogProfilePath))
            throw new InvalidOperationException("The canonical Platform proof requires its owned catalog profile before composition.");

        // A restart fact calls this method twice after only one prerequisite probe. Recheck immediately before
        // every start so teardown lag from the first run cannot race the second scheduler/placement bind. Once
        // the explicit prerequisite probe has passed, a later occupied resource is a restart-boundary failure: it
        // must never turn the acceptance fact into a successful skip.
        await WaitForControlPlaneResourcesReleasedAsync("startup boundary", cancellationToken, schedulerVolumeName).ConfigureAwait(false);

        using var startupCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        // A clean checkout now builds the runtime-only EventStore Operations project during the first live start.
        // Keep that cold-build path inside the readiness gate without borrowing from the acceptance-body budget.
        string? configuredStartupSeconds = Environment.GetEnvironmentVariable("WORKS_APPHOST_TEST_STARTUP_TIMEOUT_SECONDS");
        int startupSeconds = configuredStartupSeconds is null ? 600
            : int.TryParse(configuredStartupSeconds, out int seconds) && seconds is > 0 and <= 600 ? seconds
            : throw new InvalidOperationException("WORKS_APPHOST_TEST_STARTUP_TIMEOUT_SECONDS must be from 1 through 600.");
        startupCts.CancelAfter(TimeSpan.FromSeconds(startupSeconds));

        IDistributedApplicationTestingBuilder builder = await DistributedApplicationTestingBuilder
            .CreateAsync(useRetainedHost ? WorksAppHostSelection.RetainedEntryPoint() : WorksAppHostSelection.EntryPoint(),
                [
                    .. (registryTenant is null ? new[] { "--EnableKeycloak=false" } : Array.Empty<string>()),
                    .. (registryTenant is null ? Array.Empty<string>()
                        : new[] { "--Platform:Works:RegistryAdmission=true", "--Platform:Works:RegistrySyntheticCaller=true",
                            $"--Platform:Works:SyntheticTenantId={registryTenant}",
                            $"--Platform:Works:WorkTree:Tenants:{registryTenant}:TopologyQuota=1" }),
                    "--environment=Development",
                    $"--Platform:Works:Enabled={(WorksAppHostSelection.IsPlatform && !useRetainedHost).ToString().ToLowerInvariant()}",
                    .. (certificateDirectory is null ? Array.Empty<string>() : new[] { $"--Dapr:Mtls:CertificateDirectory={certificateDirectory}" }),
                    .. (developmentCatalogProfilePath is null || useRetainedHost ? Array.Empty<string>()
                        : new[] { $"--Platform:Works:DevelopmentCatalogProfile={developmentCatalogProfilePath}" }),
                    .. (registryTenant is null ? new[] { $"--Works:Authentication:DevSigningKey={DevSigningKey}" } : Array.Empty<string>()),
                    // These acceptance facts share fixed localhost control-plane addresses and are serialized by
                    // WorksAppHostTestCollection. Preserve those ports instead of the testing builder's default
                    // randomization so daprd reaches the AppHost-owned placement and scheduler proxies.
                    "--DcpPublisher:RandomizePorts=false",
                ],
                (options, _) =>
                {
                    if (!useRetainedHost)
                        WorksPlatformRuntimeArtifacts.BindLaunchArtifacts(options);
                },
                startupCts.Token)
            .ConfigureAwait(true);

        await WithCreatedAppHostAsync(builder, cancellationToken, startupCts.Token, body, configure,
            actorTypeName, expectWorksReadinessDegraded, schedulerVolumeName, useRetainedHost,
            registryTenant: registryTenant, beforeWorksHealthy: beforeWorksHealthy).ConfigureAwait(true);
    }

    /// <summary>Owns a created testing builder through configuration, execution and bounded cleanup.</summary>
    internal static async Task WithCreatedAppHostAsync(
        IDistributedApplicationTestingBuilder builder,
        CancellationToken cancellationToken,
        CancellationToken startupToken,
        Func<DistributedApplication, HttpClient, HttpClient, CancellationToken, Task> body,
        Action<IDistributedApplicationTestingBuilder>? configure = null,
        string actorTypeName = "WorksSdkReminderActor",
        bool expectWorksReadinessDegraded = false,
        string? schedulerVolumeName = null,
        bool useRetainedHost = false,
        Func<CancellationToken, Task>? waitForRelease = null,
        Action<Exception>? reportCleanupFailure = null,
        string? registryTenant = null,
        Func<DistributedApplication, HttpClient, CancellationToken, Task>? beforeWorksHealthy = null)
    {
        DistributedApplication? app = null;
        Exception? primaryException = null;
        string? discoveryDirectory = null;
        bool retainDiscoveryWithFleet = false;
        WorksFleetScope? fleetScope = null;
        string? fleetOwnerPath = null;
        try
        {
            if (registryTenant is not null)
            {
                VerifyRegistryComposition(builder);
                RequireRegistryCallerAuthority(registryTenant);
            }
            // On an actual Platform start, capture Platform's own composition before the fixture configures the builder,
            // and the fixture's additions immediately after, before the harness adds its isolation and evidence wiring.
            Dictionary<ProjectResource, EnvironmentCallbackAnnotation[]>? platformComposition = WorksAppHostSelection.IsPlatform && !useRetainedHost
                ? WorksPlatformCompositionGuard.Capture(builder) : null;
            configure?.Invoke(builder);
            if (WorksAppHostSelection.IsPlatform && Environment.GetEnvironmentVariable("WORKS_CATALOG_SOURCE_SENTRY_DIAGNOSTICS") == "1")
                builder.CreateResourceBuilder(builder.Resources.OfType<ContainerResource>().Single(resource => resource.Name == "dapr-sentry"))
                    .WithArgs("--log-level=debug").WithEnvironment("FSNOTIFY_DEBUG", "1");
            Dictionary<ProjectResource, EnvironmentCallbackAnnotation[]>? fixtureComposition = platformComposition is null
                ? null : WorksPlatformCompositionGuard.Capture(builder);
            WorksAppHostTestReadiness.ConfigureHarnessLogging(builder);
            // Refuses, before any resource is built, a fixture that set a key Platform composed for that resource.
            Dictionary<string, object>? compositionGuard = platformComposition is null ? null
                : await WorksPlatformCompositionGuard.VerifyAsync(builder, platformComposition, fixtureComposition!, startupToken).ConfigureAwait(true);
            if (schedulerVolumeName is not null)
            {
                if (!schedulerVolumeName.StartsWith("works-sdk416-", StringComparison.Ordinal))
                    throw new InvalidOperationException("A proof Scheduler must use an owned synthetic volume.");
                ContainerResource scheduler = builder.Resources.OfType<ContainerResource>().Single(resource => resource.Name == "dapr-scheduler-mtls");
                ContainerMountAnnotation mount = scheduler.Annotations.OfType<ContainerMountAnnotation>().Single(item => item.Target == "/var/lock");
                scheduler.Annotations.Remove(mount);
                builder.CreateResourceBuilder(scheduler).WithVolume(schedulerVolumeName, "/var/lock");
            }

            // Created only inside this try, so the cleanup below always removes it.
            if (WorksAppHostSelection.IsPlatform && !useRetainedHost)
            {
                string owner = Path.GetDirectoryName(builder.Configuration["Platform:Works:DevelopmentCatalogProfile"]
                    ?? throw new InvalidOperationException("The canonical discovery registry requires the preselected owner profile."))!;
                discoveryDirectory = Path.Combine(owner, WorksAppHostDiscoveryIsolation.DirectoryPrefix + Guid.NewGuid().ToString("N"));
                if (OperatingSystem.IsWindows()) Directory.CreateDirectory(discoveryDirectory);
                else Directory.CreateDirectory(discoveryDirectory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                retainDiscoveryWithFleet = true;
            }
            else discoveryDirectory = Directory.CreateTempSubdirectory(WorksAppHostDiscoveryIsolation.DirectoryPrefix).FullName;
            IsolateApplicationPorts(builder, discoveryDirectory, WorksAppHostSelection.IsPlatform,
                WorksAppHostSelection.ControlPlanePorts, Environment.GetEnvironmentVariable("WORKS_PLATFORM_DAPRD_RUNTIME_PATH"),
                preserveGatewayHttpPort: useRetainedHost);
            Dictionary<string, string> hostingEvidence = WorksAppHostSelection.IsPlatform && registryTenant is null
                ? AssignHostingEvidence(builder, discoveryDirectory) : [];
            if (WorksAppHostSelection.IsPlatform)
            {
                _ = WorksPlatformRuntimeArtifacts.RequireMatchingConfigurations(
                    typeof(WorksAppHostSmokeHarness).Assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration,
                    builder.AppHostAssembly?.GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration,
                    WorksAppHostSelection.RetainedEntryPoint().Assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration);
            }
            if (WorksAppHostSelection.IsPlatform)
            {
                // The retained topology needs explicit managed-runtime compatibility. Current Platform
                // already froze its selected launch environment during SDK owner preparation.
                ConfigureQualificationProjectLaunches(builder, useRetainedHost);
                if (!useRetainedHost)
                    WorksPlatformRuntimeArtifacts.BindPrebuiltLaunch(builder);
            }
            app = await builder.BuildAsync(startupToken).ConfigureAwait(true);
            try
            {
                await app.StartAsync(startupToken).ConfigureAwait(true);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                throw new InvalidOperationException(
                    "[startup/readiness] The Aspire AppHost could not start the live Works topology. "
                    + WorksAppHostTestReadiness.DescribeResourceStates(
                        app,
                        [
                            "dapr-sentry",
                            "dapr-placement-mtls",
                            "dapr-scheduler-mtls",
                            "eventstore",
                            "works",
                            "eventstore-operations",
                            "eventstore-admin",
                        ]),
                    ex);
            }

            _ = await WorksAppHostTestReadiness
                .WaitForResourceHealthyAsync(app, "dapr-sentry", startupToken, cancellationToken)
                .ConfigureAwait(true);
            _ = await WorksAppHostTestReadiness
                .WaitForResourceHealthyAsync(app, "dapr-placement-mtls", startupToken, cancellationToken)
                .ConfigureAwait(true);
            _ = await WorksAppHostTestReadiness
                .WaitForResourceHealthyAsync(app, "dapr-scheduler-mtls", startupToken, cancellationToken)
                .ConfigureAwait(true);
            _ = await WorksAppHostTestReadiness
                .WaitForResourceHealthyAsync(app, "eventstore", startupToken, cancellationToken)
                .ConfigureAwait(true);
            if (beforeWorksHealthy is not null)
            {
                await app.ResourceNotifications.WaitForResourceAsync("works", KnownResourceStates.Running, startupToken).ConfigureAwait(true);
                app.ResourceNotifications.TryGetCurrentState("works", out ResourceEvent? runningWorks).ShouldBeTrue();
                using HttpClient preClient = app.CreateHttpClient("eventstore");
                preClient.Timeout = TimeSpan.FromSeconds(60);
                await WorksAppHostTestReadiness
                    .WaitForEventStoreCommandRuntimeAsync(preClient, startupToken)
                    .ConfigureAwait(true);
                using HttpClient preSidecar = await WorksAppHostTestReadiness.CreateWorksDaprClientAsync(app, runningWorks.ShouldNotBeNull(), startupToken).ConfigureAwait(true);
                await WorksAppHostTestReadiness
                    .WaitForWorksActorRuntimeAsync(preSidecar, startupToken, actorTypeName)
                    .ConfigureAwait(true);
                if (registryTenant is not null)
                {
                    _ = await WorksAppHostTestReadiness
                        .WaitForResourceHealthyAsync(app, "platform-local-realm", startupToken, cancellationToken)
                        .ConfigureAwait(true);
                    string bearer = await AcquireRegistrySyntheticTokenAsync(app, registryTenant, startupToken).ConfigureAwait(true);
                    RegistrySyntheticBearer.Value = (registryTenant, bearer);
                }

                await beforeWorksHealthy(app, preClient, startupToken).ConfigureAwait(true);
            }

            ResourceEvent worksResource;
            if (expectWorksReadinessDegraded)
            {
                // A fault fixture deliberately disables periodic writers and must assert Degraded itself.
                // Preserve the target readiness annotation; its status is never replaced with liveness.
                await app.ResourceNotifications.WaitForResourceAsync("works", KnownResourceStates.Running, startupToken).ConfigureAwait(true);
                app.ResourceNotifications.TryGetCurrentState("works", out ResourceEvent? running).ShouldBeTrue();
                worksResource = running.ShouldNotBeNull();
            }
            else
            {
                worksResource = await WorksAppHostTestReadiness
                    .WaitForResourceHealthyAsync(app, "works", startupToken, cancellationToken)
                    .ConfigureAwait(true);
            }

            if (WorksAppHostSelection.IsPlatform && useRetainedHost && !expectWorksReadinessDegraded)
            {
                using HttpClient retainedWorks = app.CreateHttpClient("works");
                await WorksAppHostTestReadiness.WaitForRetainedWorksReadinessAsync(retainedWorks, startupToken).ConfigureAwait(true);
            }

            using HttpClient client = app.CreateHttpClient("eventstore");
            client.Timeout = TimeSpan.FromSeconds(60);
            await WorksAppHostTestReadiness
                .WaitForEventStoreCommandRuntimeAsync(client, startupToken)
                .ConfigureAwait(true);
            using HttpClient sidecarClient = await WorksAppHostTestReadiness.CreateWorksDaprClientAsync(app, worksResource, startupToken).ConfigureAwait(true);
            await WorksAppHostTestReadiness
                .WaitForWorksActorRuntimeAsync(sidecarClient, startupToken,
                    actorTypeName)
                .ConfigureAwait(true);
            if (WorksAppHostSelection.IsPlatform && Environment.GetEnvironmentVariable("WORKS_PLATFORM_HOST_EVIDENCE") is { Length: > 0 } hostEvidence)
            {
                string hostAssembly = builder.AppHostAssembly?.Location
                    ?? throw new InvalidOperationException("Platform proof did not capture the actual AppHost assembly.");
                await File.AppendAllTextAsync(hostEvidence, JsonSerializer.Serialize(new
                {
                    assembly = hostAssembly,
                    sha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(hostAssembly))),
                    directory = builder.AppHostDirectory,
                    role = useRetainedHost ? "retained-rollback" : registryTenant is null ? "platform-target" : "platform-registry",
                    schedulerVolume = schedulerVolumeName,
                    controlPlanePorts = new
                    {
                        sentry = WorksAppHostSelection.ControlPlanePorts.Sentry,
                        placement = WorksAppHostSelection.ControlPlanePorts.Placement,
                        scheduler = WorksAppHostSelection.ControlPlanePorts.Scheduler
                    },
                    dependencyBuildsSuppressed = Environment.GetEnvironmentVariable("BuildProjectReferences") == "false",
                    daprdRuntimePath = Environment.GetEnvironmentVariable("WORKS_PLATFORM_DAPRD_RUNTIME_PATH"),
                    sidecarLaunches = builder.Resources.OfType<ProjectResource>().SelectMany(project =>
                        project.Annotations.OfType<DaprSidecarAnnotation>().Select(annotation =>
                        {
                            DaprSidecarOptions options = annotation.Sidecar.Annotations.OfType<DaprSidecarOptionsAnnotation>().Single().Options;
                            return new
                            {
                                appId = options.AppId ?? project.Name,
                                config = options.Config,
                                configSha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(options.Config!))).ToLowerInvariant()
                            };
                        })).ToArray(),
                    // Written only after every startup probe above passed. An expectWorksReadinessDegraded start
                    // waited for Works to reach Running, not Healthy, so its readiness did not pass; that fixture
                    // records its own Degraded observation.
                    readinessPassed = !expectWorksReadinessDegraded,
                    worksReadinessExpectation = expectWorksReadinessDegraded ? "Degraded" : "Healthy",
                    runtimeModules = RuntimeModules(builder),
                    managedRuntime = WorksManagedRuntimeEvidence.Capture(app, builder.Resources.OfType<ProjectResource>(),
                        builder.AppHostAssembly!.GetCustomAttribute<AssemblyConfigurationAttribute>()!.Configuration),
                    hostingStartups = registryTenant is null
                        ? await ReadHostingEvidenceAsync(hostingEvidence, cancellationToken).ConfigureAwait(false)
                        : await RegistryHostingEvidenceAsync(app, registryTenant, startupToken).ConfigureAwait(false),
                    // Platform's composed values (evaluated from its own callbacks before the fixture ran), the keys the
                    // fixture wrote, and each module's effective launched environment, for independent comparison.
                    compositionGuard,
                    effectiveEnvironment = EffectiveEnvironment(app),
                    actorType = actorTypeName,
                    // The test runner's loaded SDK assemblies; each host's deployed SDK assemblies are bound per
                    // module in runtimeModules.
                    sdkAssemblies = RuntimeSdkAssemblies()
                        .Select(assembly => new
                        {
                            name = assembly.GetName().Name,
                            version = assembly.GetName().Version?.ToString(),
                            path = assembly.Location,
                            sha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(assembly.Location)))
                        })
                        .ToArray(),
                }) + Environment.NewLine, startupToken).ConfigureAwait(false);
            }
            try
            {
                // The bounded token is a startup/readiness budget, not a lifetime budget for the acceptance
                // body. Operations is now built as a runtime-only project resource, so consuming build/start time
                // from reminder deadlines can cancel an otherwise healthy future-reminder fact before it fires.
                // Body helpers carry their own bounded polling deadlines and remain linked to the test runner's
                // cancellation token.
                string? selectedProfile = builder.Configuration["Platform:Works:DevelopmentCatalogProfile"];
                if (selectedProfile is not null)
                {
                    string selectedOwner = Path.Combine(Path.GetDirectoryName(selectedProfile)!, WorksFleetQuiescence.OwnerName);
                    if (File.Exists(selectedOwner))
                    {
                        fleetOwnerPath = selectedOwner;
                        fleetScope = await WorksFleetQuiescence.CaptureAsync(app, selectedOwner, cancellationToken).ConfigureAwait(true);
                    }
                }
                if (registryTenant is not null && RegistrySyntheticBearer.Value is null)
                {
                    _ = await WorksAppHostTestReadiness
                        .WaitForResourceHealthyAsync(app, "platform-local-realm", startupToken, cancellationToken)
                        .ConfigureAwait(true);
                    string bearer = await AcquireRegistrySyntheticTokenAsync(app, registryTenant, startupToken).ConfigureAwait(true);
                    RegistrySyntheticBearer.Value = (registryTenant, bearer);
                }

                await body(app, client, sidecarClient, cancellationToken).ConfigureAwait(true);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                // Preserve the body's own phase tag ([registration], [delivery], [submission], …) instead of
                // relabelling every failure as [runtime]: the phase is the first thing a triage read needs.
                throw new InvalidOperationException(
                    $"Live AppHost body failed after startup/readiness probes passed. {DescribePhase(ex)}",
                    ex);
            }
        }
        catch (Exception exception)
        {
            primaryException = app is null || exception is OperationCanceledException && cancellationToken.IsCancellationRequested
                ? exception : new InvalidOperationException(
                exception.Message + await StartupLogsAsync(app).ConfigureAwait(true), exception);
        }
        finally
        {
            RegistrySyntheticBearer.Value = null;
        }

        var cleanupFailures = new List<Exception>();
        if (app is not null)
        {
            // DistributedApplication.DisposeAsync disposes services; StopAsync runs hosted-service
            // shutdown before disposal, including DCP's owned process/session lifecycle.
            using var stopDeadline = new CancellationTokenSource(DisposalWait);
            try
            {
                await app.StopAsync(stopDeadline.Token).WaitAsync(DisposalWait).ConfigureAwait(true);
            }
            catch (Exception exception)
            {
                cleanupFailures.Add(new InvalidOperationException("[teardown] Distributed application stop failed.", exception));
            }

            try
            {
                await app.DisposeAsync().AsTask().WaitAsync(DisposalWait).ConfigureAwait(true);
            }
            catch (Exception exception)
            {
                cleanupFailures.Add(new InvalidOperationException("[teardown] Distributed application disposal failed.", exception));
            }
        }

        try
        {
            await builder.DisposeAsync().AsTask().WaitAsync(DisposalWait).ConfigureAwait(true);
        }
        catch (Exception exception)
        {
            cleanupFailures.Add(new InvalidOperationException("[teardown] AppHost testing builder disposal failed.", exception));
        }

        // Dispose returning does not guarantee DCP has released its fixed sockets or removed the Scheduler
        // container that owns the persistent volume. Settle both with an independent token so cancellation of
        // the test body cannot prevent cleanup. A clean body must fail when cleanup remains occupied; when the
        // body already failed, retain that primary exception and emit every cleanup failure as diagnostics.
        using (var teardownCts = new CancellationTokenSource(ControlPlaneReleaseWait + TimeSpan.FromSeconds(15)))
        {
            try
            {
                if (waitForRelease is null)
                    await WaitForControlPlaneResourcesReleasedAsync("teardown boundary", teardownCts.Token, schedulerVolumeName).ConfigureAwait(true);
                else
                    await waitForRelease(teardownCts.Token).ConfigureAwait(true);
            }
            catch (Exception exception)
            {
                cleanupFailures.Add(new InvalidOperationException(
                    "[teardown] AppHost control-plane resources did not settle.",
                    exception));
            }
        }

        if (fleetScope is not null && fleetOwnerPath is not null && cleanupFailures.Count == 0)
        {
            using var ownerDeadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            try { await WorksFleetQuiescence.CompleteAsync(fleetScope, fleetOwnerPath, ownerDeadline.Token).ConfigureAwait(true); }
            catch (Exception exception) { cleanupFailures.Add(new InvalidOperationException("[teardown] The complete stopped-fleet owner proof could not be established.", exception)); }
        }

        try
        {
            if (discoveryDirectory is not null && !retainDiscoveryWithFleet) Directory.Delete(discoveryDirectory, recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            cleanupFailures.Add(new InvalidOperationException("[teardown] The owned Dapr discovery registry could not be removed.", exception));
        }

        if (primaryException is not null)
        {
            foreach (Exception cleanupFailure in cleanupFailures)
            {
                if (reportCleanupFailure is null)
                    TestContext.Current.SendDiagnosticMessage(
                        "Live AppHost cleanup also failed after the primary acceptance failure: {0}", cleanupFailure);
                else
                    reportCleanupFailure(cleanupFailure);
            }

            ExceptionDispatchInfo.Capture(primaryException).Throw();
        }

        if (cleanupFailures.Count > 0)
        {
            throw new AggregateException(
                "[teardown] The live AppHost body passed, but cleanup did not settle completely.",
                cleanupFailures);
        }
    }

    // Metadata preparation uses disposable collectible contexts. Inventory the actual
    // runtime context, and keep mandatory file reads/hashes for every selected assembly.
    internal static Assembly[] RuntimeSdkAssemblies() => AssemblyLoadContext.Default.Assemblies
        .Where(assembly => !assembly.IsDynamic && !string.IsNullOrEmpty(assembly.Location)
            && assembly.GetName().Name!.StartsWith("Hexalith.EventStore.", StringComparison.Ordinal))
        .OrderBy(assembly => assembly.GetName().Name, StringComparer.Ordinal).ToArray();

    /// <summary>
    /// Create → Assign → Claim → Suspend(DateReached instant): drives the work item to Suspended parked on the
    /// deterministic date await.
    /// </summary>
    public static async Task ParkSuspendedOnDateAsync(
        HttpClient client,
        string tenantId,
        string workItemId,
        DateTimeOffset instant,
        CancellationToken cancellationToken)
    {
        var tenant = new TenantId(tenantId);
        var workItem = new WorkItemId(workItemId);
        var binding = new ExecutorBinding(new PartyId("recovery-worker"), Channel.Cli, AuthorityLevel.Contribute);

        await SubmitToTerminalAsync(client, tenantId, workItemId, nameof(CreateWorkItem), new CreateWorkItem(tenant, workItem, "Reminder-recovery obligation"), cancellationToken).ConfigureAwait(false);
        await SubmitToTerminalAsync(client, tenantId, workItemId, nameof(AssignWorkItem), new AssignWorkItem(tenant, workItem, binding), cancellationToken).ConfigureAwait(false);
        await SubmitToTerminalAsync(client, tenantId, workItemId, nameof(ClaimWorkItem), new ClaimWorkItem(tenant, workItem, binding), cancellationToken).ConfigureAwait(false);
        await SubmitToTerminalAsync(
            client,
            tenantId,
            workItemId,
            nameof(SuspendWorkItem),
            new SuspendWorkItem(tenant, workItem, [AwaitCondition.DateReached(instant)]),
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Submits one command and asserts it reaches the Completed terminal status.</summary>
    public static async Task SubmitToTerminalAsync<TCommand>(
        HttpClient client,
        string tenantId,
        string workItemId,
        string commandType,
        TCommand command,
        CancellationToken cancellationToken)
    {
        var target = new AggregateIdentity(tenantId, "work", workItemId);
        var request = new SubmitCommandRequest(Guid.NewGuid().ToString(), target.TenantId, target.Domain,
            target.AggregateId, commandType, JsonSerializer.SerializeToElement(command));
        string acceptedMessageId = await SubmitCommandAsync(client, request, cancellationToken).ConfigureAwait(false);
        string status = await PollToTerminalAsync(client, target, acceptedMessageId, cancellationToken).ConfigureAwait(false);
        status.ShouldBe("Completed", $"{commandType} must persist and publish to a Completed terminal status while parking the item.");
    }

    /// <summary>The deterministic pending await for one parked work item.</summary>
    public static PendingDateAwait PendingAwait(string tenantId, string workItemId, DateTimeOffset instant)
        => new(tenantId, workItemId, instant, AwaitCondition.DateReached(instant).CorrelationKey);

    /// <summary>Polls the per-aggregate stream until the accepted resume count is reached, or times out.</summary>
    public static async Task<int> WaitForResumedCountAsync(
        HttpClient client,
        string tenantId,
        string workItemId,
        int atLeast,
        CancellationToken cancellationToken,
        DateTimeOffset? deadline = null)
    {
        int count = 0;
        DateTimeOffset effectiveDeadline = deadline ?? DateTimeOffset.UtcNow.AddSeconds(90);

        while (DateTimeOffset.UtcNow < effectiveDeadline)
        {
            count = await CountResumedAsync(client, tenantId, workItemId, cancellationToken).ConfigureAwait(false);
            if (count >= atLeast)
            {
                return count;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(500), cancellationToken).ConfigureAwait(false);
        }

        throw new TimeoutException(
            $"[delivery] Work item '{workItemId}' did not reach {atLeast} accepted {nameof(WorkItemResumed)} "
            + $"event(s) by {effectiveDeadline:O}; observed {count}.");
    }

    /// <summary>Counts accepted <c>WorkItemResumed</c> events in the item's re-readable per-aggregate stream.</summary>
    public static async Task<int> CountResumedAsync(
        HttpClient client,
        string tenantId,
        string workItemId,
        CancellationToken cancellationToken)
    {
        var target = new AggregateIdentity(tenantId, "work", workItemId);
        var (_, events) = await ReadStreamAsync(client, target, cancellationToken).ConfigureAwait(false);
        return events.Count(streamEvent => SimpleTypeName(streamEvent.EventTypeName) == nameof(WorkItemResumed));
    }

    /// <summary>Requires the scoped gateway's explicit missing-stream response for a never-created target.</summary>
    internal static async Task RequireMissingStreamAsync(HttpClient client, AggregateIdentity target, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/streams/read")
        {
            Content = JsonContent.Create(new StreamReadRequest(target.TenantId, target.Domain, target.AggregateId, 0, PageSize: 1)),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ResolveBearerToken(target.TenantId, target.Domain));
        using var response = await client.SendAsync(request, token).ConfigureAwait(false);
        if (response.StatusCode != HttpStatusCode.NotFound)
            throw new InvalidOperationException("The denied target must have no stream.");
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: token).ConfigureAwait(false);
        if (!problem.TryGetProperty("reasonCode", out var reason) || reason.GetString() != StreamReplayReasonCodes.MissingStream)
            throw new InvalidOperationException("Missing stream evidence is unavailable.");
    }

    /// <summary>Reads a complete ordered stream and its observed head without treating partial pages as durable evidence.</summary>
    internal static async Task<(long Head, IReadOnlyList<StreamReadEvent> Events)> ReadStreamAsync(
        HttpClient client,
        AggregateIdentity target,
        CancellationToken cancellationToken,
        int pageSize = 100)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pageSize);
        var events = new List<StreamReadEvent>();
        string token = ResolveBearerToken(target.TenantId, target.Domain);
        long cursor = 0;
        long observedHead = 0;
        for (int pageIndex = 0; pageIndex < MaxEvidencePages; pageIndex++)
        {
            var read = new StreamReadRequest(target.TenantId, target.Domain, target.AggregateId, cursor, PageSize: pageSize);
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/streams/read")
            {
                Content = JsonContent.Create(read),
            };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using HttpResponseMessage response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            StreamReadPage page = await response.Content.ReadFromJsonAsync<StreamReadPage>(cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidOperationException("[stream] Evidence response did not contain a page.");

            long next = StreamReadPageValidator.ValidateAndGetNextSequence(read, page);
            if (page.Metadata.LatestSequence < observedHead)
                throw new InvalidOperationException("[stream] Evidence regressed below an already observed head.");
            observedHead = page.Metadata.LatestSequence;
            foreach (StreamReadEvent streamEvent in page.Events)
            {
                if (streamEvent.SequenceNumber != checked(cursor + 1))
                    throw new InvalidOperationException("[stream] Evidence has a gap in its envelope sequences.");
                events.Add(streamEvent);
                cursor = streamEvent.SequenceNumber;
            }

            if (!page.Metadata.IsTruncated)
            {
                if (next != observedHead)
                    throw new InvalidOperationException("[stream] Evidence did not reach the advertised head.");
                return (observedHead, events.AsReadOnly());
            }

            // The SDK validates next against LastSequenceReturned, which is already exclusive.
            cursor = next;
        }

        throw new InvalidOperationException("[stream] Evidence exceeded the proof harness page limit.");
    }

    /// <summary>Mints a development bearer token scoped to one tenant and domain.</summary>
    public static string MintToken(string tenantId, string domain = "work")
    {
        if (tenantId.Trim().StartsWith("sdk415-tree-", StringComparison.OrdinalIgnoreCase)
            || Environment.GetEnvironmentVariable("WORKS_REGISTRY_TENANT") is not null
            || Environment.GetEnvironmentVariable("WORKS_REGISTRY_BEARER_FILE") is not null)
            throw new InvalidOperationException("Registry access requires the confidential Platform server.");

        ClaimsIdentity subject = new(
        [
            new Claim("sub", "works-reminder-recovery-user"),
            new Claim("eventstore:surface", "ui"),
            new Claim("tenants", JsonSerializer.Serialize(new[] { tenantId })),
            new Claim("domains", JsonSerializer.Serialize(new[] { domain })),
            new Claim("permissions", JsonSerializer.Serialize(new[] { "command:submit", "command:query", "command:replay" })),
        ]);
        if (WorksAppHostSelection.IsPlatform && PlatformCommandSigningKey.Value is { Length: > 0 } pkcs8)
        {
            RSAParameters parameters;
            using (RSA rsa = RSA.Create())
            {
                rsa.ImportPkcs8PrivateKey(Convert.FromBase64String(pkcs8), out _);
                parameters = rsa.ExportParameters(includePrivateParameters: true);
            }

            var descriptor = new SecurityTokenDescriptor
            {
                Subject = subject,
                Issuer = WorksSdkProofDelegationProvider.Issuer,
                Audience = "hexalith-eventstore",
                Expires = DateTime.UtcNow.AddHours(1),
                SigningCredentials = new SigningCredentials(
                    new RsaSecurityKey(parameters) { KeyId = "story415-ephemeral" },
                    SecurityAlgorithms.RsaSha256),
            };
            return new JsonWebTokenHandler().CreateToken(descriptor);
        }

        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Subject = subject,
            Issuer = "hexalith-dev",
            Audience = "hexalith-eventstore",
            Expires = DateTime.UtcNow.AddHours(1),
            SigningCredentials = new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(DevSigningKey)),
                SecurityAlgorithms.HmacSha256),
        });
    }

    /// <summary>Requires an authenticated refusal, never a transport error or an unknown command.</summary>
    internal static async Task RequireDeniedAsync<T>(HttpClient client, AggregateIdentity target, T command, CancellationToken token)
    {
        var submission = new SubmitCommandRequest(Guid.NewGuid().ToString(), target.TenantId, target.Domain,
            target.AggregateId, typeof(T).Name, JsonSerializer.SerializeToElement(command));
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/commands") { Content = JsonContent.Create(submission) };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ResolveBearerToken(target.TenantId, target.Domain));
        using var response = await client.SendAsync(request, token).ConfigureAwait(false);
        if (response.StatusCode != HttpStatusCode.Forbidden)
            throw new InvalidOperationException($"Expected pre-admission denial, got {(int)response.StatusCode}.");
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: token).ConfigureAwait(false);
        if (!problem.TryGetProperty("code", out var code) || code.GetString() != "authorization_denied")
            throw new InvalidOperationException("Expected a domain authorization denial.");
    }

    /// <summary>Submits the exact caller-supplied request so retries can reuse its message, correlation and idempotency identities.</summary>
    internal static async Task<string> SubmitCommandAsync(
        HttpClient client,
        SubmitCommandRequest command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(command);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/commands")
        {
            Content = JsonContent.Create(command),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ResolveBearerToken(command.Tenant, command.Domain));

        using HttpResponseMessage response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
        response.StatusCode.ShouldBe(HttpStatusCode.Accepted, $"[submission] {command.CommandType} must return 202 Accepted.");
        SubmitCommandResponse? result = await response.Content.ReadFromJsonAsync<SubmitCommandResponse>(cancellationToken).ConfigureAwait(false);
        return !string.IsNullOrWhiteSpace(result?.MessageId) ? result.MessageId
            : throw new InvalidOperationException("[submission] Accepted command did not return a message ID.");
    }

    /// <summary>Polls advisory command status using the accepted message ID. Read the streams separately to prove durable outcomes.</summary>
    internal static async Task<string> PollToTerminalAsync(
        HttpClient client,
        AggregateIdentity target,
        string messageId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentException.ThrowIfNullOrWhiteSpace(messageId);
        string status = "unknown";
        DateTime deadline = DateTime.UtcNow.AddSeconds(60);

        while (DateTime.UtcNow < deadline)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/commands/status/{Uri.EscapeDataString(messageId)}");
            request.Headers.Add("X-Hexalith-Tenant", target.TenantId);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ResolveBearerToken(target.TenantId, target.Domain));

            using HttpResponseMessage response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.OK)
            {
                JsonElement body = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken).ConfigureAwait(false);
                // Older status records may omit scope fields. Any supplied scope must match exactly.
                if (StatusFieldDiffers(body, "tenantId", target.TenantId)
                    || StatusFieldDiffers(body, "domain", target.Domain)
                    || StatusFieldDiffers(body, "aggregateId", target.AggregateId)
                    || StatusFieldDiffers(body, "messageId", messageId))
                {
                    throw new InvalidOperationException("[status] Command status scope differs from the accepted command.");
                }

                status = body.GetProperty("status").GetString() ?? "unknown";
                if (status is "Completed" or "Rejected" or "PublishFailed" or "TimedOut")
                {
                    return status;
                }
            }

            await Task.Delay(TimeSpan.FromMilliseconds(500), cancellationToken).ConfigureAwait(false);
        }

        return status;
    }

    private static bool StatusFieldDiffers(JsonElement status, string name, string expected)
        => status.TryGetProperty(name, out JsonElement actual) && actual.ValueKind != JsonValueKind.Null
            && !string.Equals(actual.GetString(), expected, StringComparison.Ordinal);

    /// <summary>Extracts the innermost phase tag a live helper attached, or reports that none was carried.</summary>
    private static string DescribePhase(Exception exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            string message = current.Message;
            int close = message.IndexOf(']');
            if (message.StartsWith('[') && close > 0)
            {
                return $"Phase={message[..(close + 1)]}";
            }
        }

        return "Phase=[runtime] (the failure carried no phase tag).";
    }

    private static string SimpleTypeName(string typeName)
    {
        int lastDot = typeName.LastIndexOf('.');
        return lastDot >= 0 ? typeName[(lastDot + 1)..] : typeName;
    }

    /// <summary>
    /// Waits until every fixed control-plane port is free and no container still owns the persistent Scheduler
    /// volume at a start or teardown boundary.
    /// </summary>
    private static async Task WaitForControlPlaneResourcesReleasedAsync(
        string boundary,
        CancellationToken cancellationToken,
        string? schedulerVolumeName = null)
        => await WaitForControlPlaneResourcesReleasedAsync(
            boundary,
            WorksAppHostSelection.ControlPlanePorts,
            schedulerVolumeName,
            ControlPlaneReleaseWait,
            TimeSpan.FromSeconds(1),
            IsPortAvailableForExclusiveBind,
            static (volume, token) => SchedulerVolumeOwnersAsync(token, volume),
            static (delay, token) => Task.Delay(delay, token),
            cancellationToken).ConfigureAwait(false);

    /// <summary>
    /// Waits for the fixed control-plane resources using the supplied probes and bounded retry policy.
    /// </summary>
    /// <param name="boundary">The diagnostic name for the start or teardown boundary.</param>
    /// <param name="controlPlanePorts">The selected Sentry, Placement and Scheduler host ports.</param>
    /// <param name="schedulerVolumeName">The owned proof volume, or null when no volume is selected.</param>
    /// <param name="releaseWait">The total time allowed for resources to settle.</param>
    /// <param name="retryDelay">The delay between observations.</param>
    /// <param name="portAvailable">Returns whether one address and port can be bound exclusively.</param>
    /// <param name="schedulerVolumeOwners">Returns every container owning the persistent Scheduler volume.</param>
    /// <param name="delayAsync">Applies the retry delay.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    internal static async Task WaitForControlPlaneResourcesReleasedAsync(
        string boundary,
        (int Sentry, int Placement, int Scheduler) controlPlanePorts,
        string? schedulerVolumeName,
        TimeSpan releaseWait,
        TimeSpan retryDelay,
        Func<IPAddress, int, bool> portAvailable,
        Func<string, CancellationToken, Task<IReadOnlyList<string>>> schedulerVolumeOwners,
        Func<TimeSpan, CancellationToken, Task> delayAsync,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(boundary);
        ArgumentOutOfRangeException.ThrowIfLessThan(releaseWait, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThan(retryDelay, TimeSpan.Zero);
        ArgumentNullException.ThrowIfNull(portAvailable);
        ArgumentNullException.ThrowIfNull(schedulerVolumeOwners);
        ArgumentNullException.ThrowIfNull(delayAsync);

        var elapsed = Stopwatch.StartNew();
        while (true)
        {
            var occupied = new List<string>();
            foreach ((int port, string name) in new[]
            {
                (controlPlanePorts.Sentry, "dapr-sentry"),
                (controlPlanePorts.Placement, "dapr-placement-mtls"),
                (controlPlanePorts.Scheduler, "dapr-scheduler-mtls"),
            })
            {
                foreach (IPAddress address in ControlPlaneLoopbacks)
                {
                    if (!portAvailable(address, port))
                    {
                        occupied.Add($"{name} on {address}:{port}");
                    }
                }
            }

            try
            {
                IReadOnlyList<string> owners = schedulerVolumeName is null ? []
                    : await schedulerVolumeOwners(schedulerVolumeName, cancellationToken).ConfigureAwait(false);
                occupied.AddRange(owners.Select(static owner => $"scheduler volume owner {owner}"));
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (SchedulerVolumeProbeCleanupException)
            {
                // Starting another Docker probe after adapter cleanup could not confirm child termination would
                // accumulate children. Surface the actionable cleanup diagnostic immediately.
                throw;
            }
            catch (Exception exception) when (exception is TimeoutException or InvalidOperationException)
            {
                occupied.Add($"scheduler volume ownership probe unavailable ({exception.Message})");
            }

            if (occupied.Count == 0)
            {
                return;
            }

            if (elapsed.Elapsed >= releaseWait)
            {
                throw new TimeoutException(
                    $"[{boundary}] Fixed AppHost control-plane resources were still occupied after "
                    + $"{releaseWait.TotalSeconds:0} seconds: {string.Join(", ", occupied)}. "
                    + "Stop leaked DCP controllers/containers or another AppHost using this Works control plane before retrying.");
            }

            await delayAsync(retryDelay, cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task<IReadOnlyList<string>> SchedulerVolumeOwnersAsync(CancellationToken cancellationToken, string schedulerVolumeName)
    {
        ProcessStartInfo startInfo = CreateSchedulerVolumeProbeStartInfo(schedulerVolumeName);

        ISchedulerVolumeProbe probe;
        try
        {
            Process process = Process.Start(startInfo)
                ?? throw new InvalidOperationException("Could not start Docker to inspect the Scheduler volume owner.");
            probe = new ProcessSchedulerVolumeProbe(process);
        }
        catch (Win32Exception exception)
        {
            throw new InvalidOperationException(
                "Could not start Docker to inspect the Scheduler volume owner.",
                exception);
        }

        return await RunAndDisposeSchedulerVolumeProbeAsync(
            probe,
            DockerProbeWait,
            DockerProbeTerminationWait,
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Runs and disposes one Scheduler-volume probe with production exception precedence.</summary>
    internal static async Task<IReadOnlyList<string>> RunAndDisposeSchedulerVolumeProbeAsync(
        ISchedulerVolumeProbe probe,
        TimeSpan probeWait,
        TimeSpan terminationWait,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(probe);

        IReadOnlyList<string>? owners = null;
        Exception? probeFailure = null;
        try
        {
            owners = await RunSchedulerVolumeProbeAsync(
                probe,
                probeWait,
                terminationWait,
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            probeFailure = exception;
        }

        Exception? disposalFailure = null;
        try
        {
            probe.Dispose();
        }
        catch (Exception exception)
        {
            disposalFailure = exception;
        }

        if (cancellationToken.IsCancellationRequested)
        {
            cancellationToken.ThrowIfCancellationRequested();
        }

        if (disposalFailure is not null)
        {
            Exception classifiedFailure = probeFailure is null
                ? disposalFailure
                : new AggregateException(probeFailure, disposalFailure);
            if (disposalFailure is SchedulerVolumeProbeCleanupException)
            {
                throw new SchedulerVolumeProbeCleanupException(
                    "Docker Scheduler-volume probe disposal could not confirm child termination.",
                    classifiedFailure);
            }

            throw new InvalidOperationException(
                "Docker Scheduler-volume probe disposal encountered a classified cleanup failure.",
                classifiedFailure);
        }

        if (probeFailure is not null)
        {
            ExceptionDispatchInfo.Capture(probeFailure).Throw();
        }

        return owners!;
    }

    /// <summary>Runs one Scheduler-volume ownership probe with bounded execution and termination.</summary>
    /// <param name="probe">The process abstraction to execute.</param>
    /// <param name="probeWait">The maximum probe execution time.</param>
    /// <param name="terminationWait">The maximum wait after requesting termination.</param>
    /// <param name="cancellationToken">Cancels the probe.</param>
    internal static async Task<IReadOnlyList<string>> RunSchedulerVolumeProbeAsync(
        ISchedulerVolumeProbe probe,
        TimeSpan probeWait,
        TimeSpan terminationWait,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(probe);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(probeWait, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(terminationWait, TimeSpan.Zero);

        using var probeCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        probeCts.CancelAfter(probeWait);
        Task<string> outputTask = StartProbeRead(
            () => probe.ReadStandardOutputAsync(probeCts.Token));
        Task<string> errorTask = StartProbeRead(
            () => probe.ReadStandardErrorAsync(probeCts.Token));
        bool waitingForExit = true;
        string error;
        int exitCode;
        string output;
        try
        {
            await probe.WaitForExitAsync(probeCts.Token).ConfigureAwait(false);
            waitingForExit = false;
            cancellationToken.ThrowIfCancellationRequested();
            string[] redirectedOutput = await Task.WhenAll(outputTask, errorTask).ConfigureAwait(false);
            output = redirectedOutput[0];
            error = redirectedOutput[1];
            exitCode = probe.ExitCode;
        }
        catch (OperationCanceledException exception) when (probeCts.IsCancellationRequested)
        {
            probeCts.Cancel();
            Exception? cleanupFailure = await TerminateAndObserveProbeAsync(
                probe,
                outputTask,
                errorTask,
                terminationWait).ConfigureAwait(false);

            if (cancellationToken.IsCancellationRequested)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            if (cleanupFailure is not null)
            {
                throw new InvalidOperationException(
                    "Docker Scheduler-volume probe cleanup failed after the bounded execution window.",
                    cleanupFailure);
            }

            throw new TimeoutException(
                $"Docker did not inspect the Scheduler volume owner within {probeWait.TotalSeconds:0} seconds.",
                exception);
        }
        catch (Exception exception) when (
            waitingForExit
            && exception is AggregateException or InvalidOperationException or Win32Exception or NotSupportedException)
        {
            probeCts.Cancel();
            Exception? cleanupFailure = await TerminateAndObserveProbeAsync(
                probe,
                outputTask,
                errorTask,
                terminationWait).ConfigureAwait(false);

            if (cancellationToken.IsCancellationRequested)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            Exception classifiedFailure = cleanupFailure is null
                ? exception
                : new AggregateException(exception, cleanupFailure);
            throw new InvalidOperationException(
                $"Docker Scheduler-volume probe process observation failed: {exception.Message}",
                classifiedFailure);
        }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            throw new InvalidOperationException(
                $"Docker Scheduler-volume probe redirected stream observation failed: {exception.Message}",
                exception);
        }
        catch (Exception exception) when (
            exception is AggregateException or InvalidOperationException or Win32Exception or NotSupportedException)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            throw new InvalidOperationException(
                $"Docker Scheduler-volume probe process observation failed: {exception.Message}",
                exception);
        }

        if (exitCode != 0)
        {
            string errorDetail = string.IsNullOrWhiteSpace(error) ? "no standard-error detail" : error.Trim();
            throw new InvalidOperationException(
                $"Docker could not inspect the Scheduler volume owner (exit {exitCode}): {errorDetail}.");
        }

        return output
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    /// <summary>Builds the Docker command that includes running and stopped Scheduler-volume owners.</summary>
    /// <param name="schedulerVolumeName">The exact owned proof volume to inspect.</param>
    internal static ProcessStartInfo CreateSchedulerVolumeProbeStartInfo(string schedulerVolumeName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(schedulerVolumeName);
        var startInfo = new ProcessStartInfo("docker")
        {
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
        };
        startInfo.ArgumentList.Add("ps");
        startInfo.ArgumentList.Add("--all");
        startInfo.ArgumentList.Add("--filter");
        startInfo.ArgumentList.Add($"volume={schedulerVolumeName}");
        startInfo.ArgumentList.Add("--format");
        startInfo.ArgumentList.Add("{{.ID}} {{.Names}}");
        return startInfo;
    }

    /// <summary>Classifies whether the production exclusive-bind probe succeeds for one address and port.</summary>
    /// <param name="address">The loopback address to probe.</param>
    /// <param name="port">The fixed control-plane port to probe.</param>
    /// <returns><see langword="true"/> when the address is bindable or inapplicable on this host.</returns>
    internal static bool IsPortAvailableForExclusiveBind(IPAddress address, int port)
        => IsPortAvailableForExclusiveBind(
            address,
            port,
            static (candidateAddress, candidatePort) =>
                _ = BindPortExclusively(candidateAddress, candidatePort));

    /// <summary>Classifies whether an exclusive bind succeeds or is inapplicable on this host.</summary>
    /// <param name="address">The loopback address to probe.</param>
    /// <param name="port">The fixed control-plane port to probe.</param>
    /// <param name="bindExclusively">Attempts the exclusive bind.</param>
    internal static bool IsPortAvailableForExclusiveBind(
        IPAddress address,
        int port,
        Action<IPAddress, int> bindExclusively)
    {
        ArgumentNullException.ThrowIfNull(address);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(port);
        ArgumentNullException.ThrowIfNull(bindExclusively);

        try
        {
            bindExclusively(address, port);
            return true;
        }
        catch (SocketException exception) when (IsUnavailableLoopbackAddress(address, exception.SocketErrorCode))
        {
            // IPv6 can be disabled at the host/kernel level. That makes ::1 inapplicable, not occupied; the
            // IPv4 loopback still proves whether the fixed control-plane port is available on this host.
            return true;
        }
        catch (SocketException)
        {
            return false;
        }
    }

    /// <summary>Creates, configures, and starts the listener used by the production exclusive-bind probe.</summary>
    /// <param name="address">The loopback address to bind.</param>
    /// <param name="port">The port to bind, or zero to let the operating system select one.</param>
    /// <returns>The socket settings observed on the listener that was started.</returns>
    internal static (bool ExclusiveAddressUse, bool? DualMode) BindPortExclusively(
        IPAddress address,
        int port)
    {
        ArgumentNullException.ThrowIfNull(address);
        ArgumentOutOfRangeException.ThrowIfNegative(port);

        var listener = new TcpListener(address, port);
        try
        {
            BindPortExclusively(listener, address);
            return (
                listener.Server.ExclusiveAddressUse,
                address.AddressFamily == AddressFamily.InterNetworkV6
                    ? listener.Server.DualMode
                    : null);
        }
        finally
        {
            listener.Stop();
        }
    }

    /// <summary>Configures and starts one listener through the production exclusive-bind operation.</summary>
    /// <param name="listener">The listener to configure and start.</param>
    /// <param name="address">The loopback address the listener will probe.</param>
    internal static void BindPortExclusively(TcpListener listener, IPAddress address)
    {
        ConfigureExclusiveBindListener(listener, address);
        listener.Start();
    }

    /// <summary>Applies the production exclusive-bind settings to one control-plane listener.</summary>
    /// <param name="listener">The listener to configure.</param>
    /// <param name="address">The loopback address the listener will probe.</param>
    private static void ConfigureExclusiveBindListener(TcpListener listener, IPAddress address)
    {
        ArgumentNullException.ThrowIfNull(listener);
        ArgumentNullException.ThrowIfNull(address);

        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            listener.Server.DualMode = false;
        }

        listener.Server.ExclusiveAddressUse = true;
    }

    /// <summary>Returns whether a bind failure means the loopback address family is unavailable on this host.</summary>
    /// <param name="address">The loopback address that was probed.</param>
    /// <param name="socketError">The bind failure reported by the socket API.</param>
    internal static bool IsUnavailableLoopbackAddress(IPAddress address, SocketError socketError)
        => address.AddressFamily == AddressFamily.InterNetworkV6
            && socketError is SocketError.AddressFamilyNotSupported
                or SocketError.AddressNotAvailable
                or SocketError.ProtocolNotSupported
                or SocketError.ProtocolFamilyNotSupported;

    private static async Task<Exception?> TerminateAndObserveProbeAsync(
        ISchedulerVolumeProbe probe,
        Task<string> outputTask,
        Task<string> errorTask,
        TimeSpan terminationWait)
    {
        var cleanupFailures = new List<Exception>();
        TimeSpan redirectedReadWait = terminationWait + terminationWait;
        Task<Exception?> outputObservation = ObserveProbeTaskAsync(
            outputTask,
            "standard output",
            redirectedReadWait);
        Task<Exception?> errorObservation = ObserveProbeTaskAsync(
            errorTask,
            "standard error",
            redirectedReadWait);

        bool exited = ProbeHasExited(probe, cleanupFailures);
        if (!exited)
        {
            TryTerminateProbe(probe, cleanupFailures);
            exited = await WaitForProbeExitAsync(probe, terminationWait, cleanupFailures).ConfigureAwait(false);
        }

        if (!exited)
        {
            TryTerminateProbe(probe, cleanupFailures);
            exited = await WaitForProbeExitAsync(probe, terminationWait, cleanupFailures).ConfigureAwait(false);
        }

        if (!exited)
        {
            exited = ProbeHasExited(probe, cleanupFailures);
        }

        Exception?[] redirectedReadFailures = await Task.WhenAll(outputObservation, errorObservation).ConfigureAwait(false);
        cleanupFailures.AddRange(redirectedReadFailures.OfType<Exception>());

        if (!exited)
        {
            cleanupFailures.Add(
                new TimeoutException(
                    $"Docker Scheduler-volume probe did not exit after two bounded termination attempts of "
                    + $"{terminationWait.TotalSeconds:0.###} seconds each."));
        }

        return cleanupFailures.Count switch
        {
            0 => null,
            1 => cleanupFailures[0],
            _ => new AggregateException(cleanupFailures),
        };
    }

    private static bool ProbeHasExited(ISchedulerVolumeProbe probe, List<Exception> cleanupFailures)
    {
        try
        {
            return probe.HasExited;
        }
        catch (Exception exception) when (exception is InvalidOperationException or Win32Exception or NotSupportedException)
        {
            cleanupFailures.Add(exception);
            return false;
        }
    }

    private static void TryTerminateProbe(ISchedulerVolumeProbe probe, List<Exception> cleanupFailures)
    {
        try
        {
            probe.Kill();
        }
        catch (InvalidOperationException) when (ProbeHasExited(probe, cleanupFailures))
        {
            // The process exited between the HasExited observation and Kill.
        }
        catch (Exception exception) when (
            exception is AggregateException or InvalidOperationException or Win32Exception or NotSupportedException)
        {
            cleanupFailures.Add(exception);
        }
    }

    private static async Task<bool> WaitForProbeExitAsync(
        ISchedulerVolumeProbe probe,
        TimeSpan terminationWait,
        List<Exception> cleanupFailures)
    {
        using var terminationCts = new CancellationTokenSource(terminationWait);
        try
        {
            await probe.WaitForExitAsync(terminationCts.Token).ConfigureAwait(false);
            return true;
        }
        catch (OperationCanceledException) when (terminationCts.IsCancellationRequested)
        {
            return false;
        }
        catch (Exception exception) when (
            exception is AggregateException or InvalidOperationException or Win32Exception or NotSupportedException)
        {
            cleanupFailures.Add(exception);
            return ProbeHasExited(probe, cleanupFailures);
        }
    }

    private static async Task<Exception?> ObserveProbeTaskAsync(
        Task<string> probeTask,
        string streamName,
        TimeSpan observationWait)
    {
        try
        {
            _ = await probeTask.WaitAsync(observationWait).ConfigureAwait(false);
            return null;
        }
        catch (Exception exception) when (
            exception is OperationCanceledException or IOException or ObjectDisposedException)
        {
            // Cancellation and pipe closure are expected after terminating the timed-out child. Observing both
            // redirected reads prevents either cleanup fault from masking the classified probe timeout.
            return null;
        }
        catch (TimeoutException exception)
        {
            return new TimeoutException(
                $"Docker Scheduler-volume probe {streamName} did not settle within the bounded cleanup window.",
                exception);
        }
        catch (Exception exception)
        {
            return new InvalidOperationException(
                $"Docker Scheduler-volume probe {streamName} failed during cleanup: {exception.Message}",
                exception);
        }
    }

    private static Task<string> StartProbeRead(Func<Task<string>> startRead)
    {
        try
        {
            return startRead()
                ?? Task.FromException<string>(
                    new InvalidOperationException("Docker Scheduler-volume probe returned a null redirected-read task."));
        }
        catch (Exception exception)
        {
            return Task.FromException<string>(exception);
        }
    }

    /// <summary>Checks the TCP prerequisite without converting caller cancellation into an unavailable result.</summary>
    /// <param name="port">The local prerequisite port.</param>
    /// <param name="cancellationToken">Cancels the caller's prerequisite check.</param>
    /// <returns>Whether the local port accepts a connection within the probe budget.</returns>
    internal static async Task<bool> IsPortReachableAsync(int port, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var client = new TcpClient();
        return await IsPortReachableAsync(
            port,
            (selectedPort, token) => client.ConnectAsync("localhost", selectedPort, token).AsTask(),
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Applies the production deadline mechanism to a prerequisite connection.</summary>
    /// <param name="port">The local prerequisite port.</param>
    /// <param name="connectAsync">The connection operation receiving the selected port and linked cancellation token.</param>
    /// <param name="cancellationToken">The caller's original cancellation token.</param>
    /// <returns>Whether the connection succeeds before the probe deadline.</returns>
    internal static async Task<bool> IsPortReachableAsync(
        int port,
        Func<int, CancellationToken, Task> connectAsync,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var timeout = new CancellationTokenSource(TcpProbeWait);
        return await IsPortReachableAsync(token => connectAsync(port, token), cancellationToken, timeout.Token).ConfigureAwait(false);
    }

    /// <summary>Preserves caller cancellation across connection completion, socket failure and probe timeout races.</summary>
    /// <param name="connectAsync">The connection operation receiving the linked cancellation token.</param>
    /// <param name="cancellationToken">The caller's original cancellation token.</param>
    /// <param name="probeTimeoutToken">The independently controlled probe deadline.</param>
    /// <returns>Whether the connection succeeds before the probe deadline.</returns>
    internal static async Task<bool> IsPortReachableAsync(
        Func<CancellationToken, Task> connectAsync,
        CancellationToken cancellationToken,
        CancellationToken probeTimeoutToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var probeCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, probeTimeoutToken);
        try
        {
            await connectAsync(probeCts.Token).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            return !probeTimeoutToken.IsCancellationRequested;
        }
        catch (SocketException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return false;
        }
        catch (OperationCanceledException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (probeTimeoutToken.IsCancellationRequested)
            {
                return false;
            }

            throw;
        }
    }
}

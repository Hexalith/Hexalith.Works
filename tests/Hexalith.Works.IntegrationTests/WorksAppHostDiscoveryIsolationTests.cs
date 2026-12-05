using System.Net;
using System.Net.Sockets;
using System.Reflection;

using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Eventing;
using Aspire.Hosting.Lifecycle;

using CommunityToolkit.Aspire.Hosting.Dapr;
using System.Text.Json.Nodes;

using Hexalith.EventStore.Aspire;

using Microsoft.Extensions.DependencyInjection;

using Shouldly;

using YamlDotNet.RepresentationModel;

namespace Hexalith.Works.IntegrationTests;

/// <summary>Proves that live-start discovery isolation adds only an owned SQLite registry to each committed policy.</summary>
public sealed class WorksAppHostDiscoveryIsolationTests
{
    /// <summary>The actual harness keeps the SDK's private receiver path and permissions for its later independent capture.</summary>
    [Fact]
    public void SdkOwnedJsonKeepsItsCapturedPathAndRecordsDerivationHashes()
    {
        string owned = Directory.CreateTempSubdirectory("hexalith-route-catalog-").FullName;
        string discovery = Directory.CreateTempSubdirectory(WorksAppHostDiscoveryIsolation.DirectoryPrefix).FullName;
        try
        {
            string path = Path.Combine(owned, "works.configuration.json");
            File.WriteAllText(path, """{"kind":"Configuration","metadata":{"name":"actual-sdk"},"spec":{"accessControl":{"defaultAction":"deny","policies":[]},"mtls":{"enabled":true,"sentryAddress":"localhost:50001"}}}""");
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            var before = JsonNode.Parse(File.ReadAllText(path))!;
            string project = Path.Combine(discovery, "ModelOnly.csproj"); File.WriteAllText(project, "<Project />");
            var builder = DistributedApplication.CreateBuilder(new DistributedApplicationOptions { DisableDashboard = true });
            foreach (string name in new[] { "dapr-sentry", "dapr-placement-mtls", "dapr-scheduler-mtls" })
                builder.AddContainer(name, "synthetic-never-started").WithEndpoint(targetPort: 50001, name: "grpc");
            var receiver = builder.AddProject("works", project).WithDaprSidecar(sidecar => sidecar.WithOptions(new DaprSidecarOptions { AppId = "works", Config = path }));
            WorksAppHostSmokeHarness.IsolateApplicationPorts(builder, discovery, true, (61001, 61005, 61006), null);
            receiver.Resource.Annotations.OfType<DaprSidecarAnnotation>().Single().Sidecar.Annotations.OfType<DaprSidecarOptionsAnnotation>().Single().Options.Config.ShouldBe(path);
            var after = JsonNode.Parse(File.ReadAllText(path))!;
            JsonNode.DeepEquals(before["spec"]!["accessControl"], after["spec"]!["accessControl"]).ShouldBeTrue();
            after["spec"]!["mtls"]!["enabled"]!.GetValue<bool>().ShouldBeTrue();
            after["spec"]!["mtls"]!["sentryAddress"]!.GetValue<string>().ShouldBe("127.0.0.1:61001");
            if (!OperatingSystem.IsWindows()) File.GetUnixFileMode(path).ShouldBe(UnixFileMode.UserRead | UnixFileMode.UserWrite);
            var provenance = JsonNode.Parse(File.ReadAllText(Path.Combine(discovery, "derived-configurations.json")))!.AsArray().ShouldHaveSingleItem()!;
            provenance["sdkOwned"]!.GetValue<bool>().ShouldBeTrue();
            provenance["source"]!.GetValue<string>().ShouldBe(path); provenance["actual"]!.GetValue<string>().ShouldBe(path);
            provenance["sourceSha256"]!.GetValue<string>().ShouldNotBe(provenance["actualSha256"]!.GetValue<string>());
        }
        finally { Directory.Delete(owned, true); Directory.Delete(discovery, true); }
    }

    /// <summary>SDK-owned JSON changes only discovery and the actual Sentry address, retaining every policy and owner field.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData(61001)]
    public void SdkJsonIsolationPreservesExactAclAndAuthenticationSemantics(int? port)
    {
        var original = JsonNode.Parse("""
            {"apiVersion":"dapr.io/v1alpha1","kind":"Configuration","metadata":{"name":"sdk-owned"},"spec":{
              "accessControl":{"defaultAction":"deny","trustDomain":"public","policies":[{"appId":"eventstore","operations":[{"name":"process","httpVerb":["POST"],"action":"allow"}]}]},
              "mtls":{"enabled":true,"sentryAddress":"127.0.0.1:50001","allowedClockSkew":"15m"},"otherOwnerSetting":{"retained":true}}}
            """)!;
        var rendered = JsonNode.Parse(WorksAppHostDiscoveryIsolation.Render(original.ToJsonString(), Registry, port))!;
        rendered["spec"]!["nameResolution"]!["configuration"]!["connectionString"]!.GetValue<string>().ShouldBe(Registry);
        rendered["spec"]!.AsObject().Remove("nameResolution");
        if (port is not null) original["spec"]!["mtls"]!["sentryAddress"] = "127.0.0.1:61001";
        JsonNode.DeepEquals(original, rendered).ShouldBeTrue();
        foreach (string fault in new[] { "existing-discovery", "disabled-mtls", "missing-acl" })
        {
            var changed = original.DeepClone();
            if (fault == "existing-discovery") changed["spec"]!["nameResolution"] = new JsonObject();
            if (fault == "disabled-mtls") changed["spec"]!["mtls"]!["enabled"] = false;
            if (fault == "missing-acl") changed["spec"]!.AsObject().Remove("accessControl");
            Should.Throw<InvalidOperationException>(() => WorksAppHostDiscoveryIsolation.Render(changed.ToJsonString(), Registry, 61001));
        }
    }

    /// <summary>An isolated host port changes only the Sentry endpoint alongside the owned discovery block.</summary>
    [Fact]
    public void IsolatedSentryPortPreservesEveryTrustAndAccessPolicyLine()
    {
        string rendered = WorksAppHostDiscoveryIsolation.Render(Policy.ReplaceLineEndings("\n"), Registry, 61001);
        string expected = Policy.ReplaceLineEndings("\n").Replace("127.0.0.1:50001", "127.0.0.1:61001", StringComparison.Ordinal);
        rendered.Split('\n').Where(line => !IsDiscoveryLine(line)).ShouldBe(expected.Split('\n'));
        rendered.ShouldContain("enabled: true");
        rendered.ShouldContain("defaultAction: deny");
        rendered.ShouldContain("trustDomain: \"public\"");
    }

    /// <summary>Unsafe ports and an endpoint outside mTLS cannot be silently admitted.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1023)]
    [InlineData(65535)]
    [InlineData(65536)]
    public void UnsafeSentryPortsAreRefused(int port)
        => Should.Throw<InvalidOperationException>(() => WorksAppHostDiscoveryIsolation.Render(Policy, Registry, port));

    /// <summary>The address must remain in the mTLS mapping, rather than a same-shaped unrelated policy.</summary>
    [Fact]
    public void ForeignSentryAddressMappingIsRefused()
        => Should.Throw<InvalidOperationException>(() => WorksAppHostDiscoveryIsolation.Render(
            Policy.Replace("  mtls:", "  unrelated:", StringComparison.Ordinal), Registry, 61001));

    /// <summary>The sidecar needs the port on every interface accepted by its wildcard listener.</summary>
    [Fact]
    public void InternalGrpcPortRefusesAnExistingListenerOnAnotherLoopbackAddress()
    {
        IPAddress address = OperatingSystem.IsLinux() ? IPAddress.Parse("127.0.0.2") : IPAddress.Loopback;
        using var listener = new TcpListener(address, 0);
        listener.Start();
        WorksAppHostSmokeHarness.IsInternalGrpcPortAvailable(((IPEndPoint)listener.LocalEndpoint).Port).ShouldBeFalse();
    }

    /// <summary>The actual sidecar rewrite selects one owned registry and the explicit control plane for every application.</summary>
    /// <param name="runtimePath">The selected runtime override, or null to preserve the composed runtime.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("/qualified/runtime")]
    public async Task SidecarRewriteIsolatesEveryConfigurationAndSelectsTheOwnedControlPlane(string? runtimePath)
    {
        string fixture = Directory.CreateTempSubdirectory("works-sdk416-isolation-fixture-").FullName;
        string discovery = Directory.CreateTempSubdirectory(WorksAppHostDiscoveryIsolation.DirectoryPrefix).FullName;
        try
        {
            string firstPolicy = Path.Combine(fixture, "eventstore.yaml");
            string secondPolicy = Path.Combine(fixture, "works.yaml");
            File.WriteAllText(firstPolicy, Policy);
            File.WriteAllText(secondPolicy, Policy.Replace("accesscontrol-works", "accesscontrol-eventstore", StringComparison.Ordinal));
            string projectPath = Path.Combine(fixture, "Proof.csproj");
            File.WriteAllText(projectPath, "<Project />");
            IDistributedApplicationBuilder builder = DistributedApplication.CreateBuilder(new DistributedApplicationOptions
            {
                Args = ["--environment=Development"], DisableDashboard = true,
                AssemblyName = typeof(WorksAppHostDiscoveryIsolationTests).Assembly.GetName().Name,
            });
            var ports = (Sentry: 61001, Placement: 61005, Scheduler: 61006);
            foreach ((string name, int port) in new[]
            {
                ("dapr-sentry", 50001), ("dapr-placement-mtls", 51005), ("dapr-scheduler-mtls", 51006),
            })
                builder.AddContainer(name, "synthetic-never-launched")
                    .WithEndpoint(port: port, targetPort: port, name: "grpc");
            ContainerResource scheduler = builder.Resources.OfType<ContainerResource>().Single(resource => resource.Name == "dapr-scheduler-mtls");
            builder.CreateResourceBuilder(scheduler).WithArgs("--preserved", "--override-broadcast-host-port=localhost:51006");
            string[] applications = ["eventstore", "works", "eventstore-operations", "eventstore-admin"];
            foreach (string application in applications)
                builder.AddProject(application, projectPath).WithHttpEndpoint(port: 42000)
                    .WithDaprSidecar(sidecar => sidecar.WithOptions(new DaprSidecarOptions
                    {
                        AppId = application, Config = application is "eventstore" or "eventstore-admin" ? firstPolicy : secondPolicy,
                        AppPort = 42000, DaprHttpPort = 42001, DaprGrpcPort = 42002,
                        DaprInternalGrpcPort = 42003, MetricsPort = 42004, RuntimePath = "/composed/runtime",
                        PlacementHostAddress = "localhost:51005", SchedulerHostAddress = "localhost:51006",
                        EnableAppHealthCheck = true, AppHealthCheckPath = "/alive",
                    }));
            builder.AddProject("without-sidecar", projectPath).WithHttpEndpoint(port: 42000);

            WorksAppHostSmokeHarness.IsolateApplicationPorts(builder, discovery, true, ports, runtimePath);

            var configurations = new Dictionary<string, string>(StringComparer.Ordinal);
            var internalGrpcPorts = new HashSet<int>();
            foreach (ProjectResource project in builder.Resources.OfType<ProjectResource>())
            {
                project.Annotations.OfType<EndpointAnnotation>().ShouldAllBe(endpoint => endpoint.Port == null);
                DaprSidecarAnnotation? sidecar = project.Annotations.OfType<DaprSidecarAnnotation>().SingleOrDefault();
                if (sidecar is null) continue;
                DaprSidecarOptions options = sidecar.Sidecar.Annotations.OfType<DaprSidecarOptionsAnnotation>().Single().Options;
                options.AppId.ShouldBe(project.Name);
                options.AppPort.ShouldBeNull();
                options.DaprHttpPort.ShouldBe(project.Name == "eventstore" ? 42001 : (int?)null);
                options.DaprGrpcPort.ShouldBeNull();
                int internalPort = options.DaprInternalGrpcPort.ShouldNotBeNull();
                internalPort.ShouldBeInRange(1024, 65535);
                internalGrpcPorts.Add(internalPort).ShouldBeTrue();
                new[] { ports.Sentry, ports.Placement, ports.Scheduler, 42001 }.ShouldNotContain(internalPort);
                options.MetricsPort.ShouldBeNull();
                options.EnableAppHealthCheck.ShouldBe(true);
                options.AppHealthCheckPath.ShouldBe("/alive");
                options.RuntimePath.ShouldBe(runtimePath ?? "/composed/runtime");
                options.PlacementHostAddress.ShouldBe("localhost:61005");
                options.SchedulerHostAddress.ShouldBe("localhost:61006");
                string configurationPath = options.Config.ShouldNotBeNull();
                Path.GetDirectoryName(configurationPath).ShouldBe(discovery);
                Path.GetFileName(discovery).ShouldStartWith(WorksAppHostDiscoveryIsolation.DirectoryPrefix);
                configurations.Add(project.Name, configurationPath);
                var yaml = new YamlStream();
                yaml.Load(new StringReader(File.ReadAllText(configurationPath)));
                var document = (YamlMappingNode)yaml.Documents.Single().RootNode;
                var spec = (YamlMappingNode)document.Children[new YamlScalarNode("spec")];
                var resolution = (YamlMappingNode)spec.Children[new YamlScalarNode("nameResolution")];
                ((YamlScalarNode)resolution.Children[new YamlScalarNode("component")]).Value.ShouldBe("sqlite");
                ((YamlScalarNode)resolution.Children[new YamlScalarNode("version")]).Value.ShouldBe("v1");
                var configuration = (YamlMappingNode)resolution.Children[new YamlScalarNode("configuration")];
                ((YamlScalarNode)configuration.Children[new YamlScalarNode("connectionString")]).Value
                    .ShouldBe(Path.Combine(discovery, WorksAppHostDiscoveryIsolation.RegistryFileName));
                var mtls = (YamlMappingNode)spec.Children[new YamlScalarNode("mtls")];
                ((YamlScalarNode)mtls.Children[new YamlScalarNode("sentryAddress")]).Value.ShouldBe("127.0.0.1:61001");
            }
            if (OperatingSystem.IsLinux())
            {
                string[] bounds = File.ReadAllText("/proc/sys/net/ipv4/ip_local_port_range")
                    .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                int lower = int.Parse(bounds[0], System.Globalization.CultureInfo.InvariantCulture);
                int upper = int.Parse(bounds[1], System.Globalization.CultureInfo.InvariantCulture);
                internalGrpcPorts.ShouldAllBe(port => port < lower || port > upper);
            }
            configurations.Keys.Order().ShouldBe(applications.Order());
            configurations["eventstore"].ShouldBe(configurations["eventstore-admin"]);
            configurations["works"].ShouldBe(configurations["eventstore-operations"]);
            configurations.Values.Distinct().Count().ShouldBe(2);
            File.ReadAllText(firstPolicy).ShouldBe(Policy);
            File.ReadAllText(secondPolicy).ShouldBe(Policy.Replace("accesscontrol-works", "accesscontrol-eventstore", StringComparison.Ordinal));
            foreach ((string name, int port) in new[]
            {
                ("dapr-sentry", ports.Sentry), ("dapr-placement-mtls", ports.Placement), ("dapr-scheduler-mtls", ports.Scheduler),
            })
                builder.Resources.OfType<ContainerResource>().Single(resource => resource.Name == name)
                    .Annotations.OfType<EndpointAnnotation>().Single(endpoint => endpoint.Name == "grpc").Port.ShouldBe(port);
            List<object> arguments = [];
            foreach (CommandLineArgsCallbackAnnotation callback in scheduler.Annotations.OfType<CommandLineArgsCallbackAnnotation>())
                await callback.Callback(new CommandLineArgsCallbackContext(arguments, TestContext.Current.CancellationToken));
            arguments.ShouldBe(["--preserved", "--override-broadcast-host-port=localhost:61006"]);
        }
        finally
        {
            Directory.Delete(discovery, recursive: true);
            Directory.Delete(fixture, recursive: true);
        }
    }

    /// <summary>The real SDK owner guard observes the same selected listener after the actual harness rewrite and toolkit rendering.</summary>
    /// <param name="changeCapturedListener">Whether to reproduce the old rewrite that discarded the captured listener.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NativeOwnerListenerSurvivesIsolationThroughTheActualSdkBeforeStartGuard(bool changeCapturedListener)
    {
        string fixture = Directory.CreateTempSubdirectory("works-native-owner-listener-").FullName;
        try
        {
            string discovery = Directory.CreateDirectory(Path.Combine(fixture, "discovery")).FullName;
            string policy = Path.Combine(fixture, "configuration.yaml"); File.WriteAllText(policy, Policy);
            string project = Path.Combine(fixture, "ModelOnly.csproj"); File.WriteAllText(project, "<Project />");
            var builder = DistributedApplication.CreateBuilder(new DistributedApplicationOptions { DisableDashboard = true });
            builder.Configuration["DcpPublisher:CliPath"] = Path.Combine(fixture, "model-only-dcp-not-started");
            builder.Configuration["DcpPublisher:DashboardPath"] = Path.Combine(fixture, "model-only-dashboard-not-started");
            builder.AddDapr(options => options.DaprPath = Path.Combine(fixture, "model-only-dapr-not-started"));
            foreach (string name in new[] { "dapr-sentry", "dapr-placement-mtls", "dapr-scheduler-mtls" })
                builder.AddContainer(name, "model-only-image-not-started").WithEndpoint(targetPort: 50001, name: "grpc");
            var gateway = builder.AddProject("eventstore", project).WithHttpEndpoint(port: 42000)
                .WithDaprSidecar(sidecar => sidecar.WithOptions(new DaprSidecarOptions
                { AppId = "eventstore", Config = policy, DaprHttpPort = 48123, DaprGrpcPort = 48124 }));
            var admin = builder.AddProject("eventstore-admin", project).WithDaprSidecar(sidecar => sidecar.WithOptions(new DaprSidecarOptions
                { AppId = "eventstore-admin", Config = policy }));
            DevelopmentRouteCatalogReceiver<ProjectResource>[] receivers = [new(gateway, []) { TechnicalHttp = true },
                new(admin, []) { TechnicalHttp = true, ActorStateOwners = [gateway] }];
            // Use the selected SDK's own observer. The source graph widened the application key
            // from IDotnetProgramResource in the published SDK to IResource.
            Type observerType = typeof(DevelopmentRouteCatalogReceiver).Assembly.GetType(
                "Hexalith.EventStore.Aspire.DevelopmentRouteCatalogOwnerReadObserver`1", throwOnError: true)!
                .MakeGenericType(typeof(ProjectResource));
            ConstructorInfo constructor = observerType.GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic)
                .ShouldHaveSingleItem();
            ParameterInfo[] parameters = constructor.GetParameters();
            parameters.Length.ShouldBe(4);
            ProjectResource[] projects = [gateway.Resource, admin.Resource];
            Type applicationMapType = parameters[2].ParameterType;
            object applications = applicationMapType switch
            {
                _ when applicationMapType == typeof(IReadOnlyDictionary<IResource, string>) =>
                    projects.ToDictionary(static resource => (IResource)resource, static resource => resource.Name),
                _ when applicationMapType == typeof(IReadOnlyDictionary<IDotnetProgramResource, string>) =>
                    projects.ToDictionary(static resource => (IDotnetProgramResource)resource, static resource => resource.Name),
                _ => throw new InvalidOperationException($"Unexpected SDK observer application map type: {applicationMapType}."),
            };
            var observer = (IDistributedApplicationEventingSubscriber)constructor.Invoke([builder, receivers, applications, fixture]);
            IDaprSidecarResource sidecar = gateway.Resource.Annotations.OfType<DaprSidecarAnnotation>().Single().Sidecar;
            var captured = sidecar.Annotations.OfType<DaprSidecarOptionsAnnotation>().Single().Options;
            WorksAppHostSmokeHarness.IsolateApplicationPorts(builder, discovery, true, (61001, 61005, 61006), null);
            var selected = sidecar.Annotations.OfType<DaprSidecarOptionsAnnotation>().Single();
            if (changeCapturedListener)
            {
                sidecar.Annotations.Remove(selected);
                sidecar.Annotations.Add(new DaprSidecarOptionsAnnotation(selected.Options with { DaprHttpPort = null }));
            }
            await using var application = builder.Build();
            var eventing = application.Services.GetRequiredService<IDistributedApplicationEventing>();
            foreach (var renderer in application.Services.GetServices<IDistributedApplicationEventingSubscriber>()
                .Where(subscriber => subscriber.GetType().Name == "DaprDistributedApplicationLifecycleHook"))
                await renderer.SubscribeAsync(eventing, builder.ExecutionContext, TestContext.Current.CancellationToken);
            await observer.SubscribeAsync(eventing, builder.ExecutionContext, TestContext.Current.CancellationToken);
            var model = application.Services.GetRequiredService<DistributedApplicationModel>();
            Task Render() => eventing.PublishAsync(new BeforeStartEvent(application.Services, model), TestContext.Current.CancellationToken);
            if (changeCapturedListener)
                (await Should.ThrowAsync<InvalidOperationException>(Render)).Message.ShouldContain("actual rendered owner sidecar identity or HTTP listener changed");
            else await Render();
            var executable = model.Resources.OfType<ExecutableResource>().Single(resource => resource.Name == "eventstore-dapr-cli");
            var listener = executable.Annotations.OfType<EndpointAnnotation>().Single(endpoint => endpoint.Name == "http");
            listener.Port.ShouldBe(changeCapturedListener ? null : captured.DaprHttpPort);
            int nextPort = 48200;
            foreach (var resource in model.Resources)
                foreach (var endpoint in resource.Annotations.OfType<EndpointAnnotation>())
                    endpoint.AllocatedEndpoint = new AllocatedEndpoint(endpoint, "127.0.0.1", endpoint.Port ?? nextPort++,
                        targetPortExpression: (endpoint.TargetPort ?? nextPort++).ToString(System.Globalization.CultureInfo.InvariantCulture));
            List<object> arguments = [];
            foreach (var callback in executable.Annotations.OfType<CommandLineArgsCallbackAnnotation>())
                await callback.Callback(new CommandLineArgsCallbackContext(arguments, executable, TestContext.Current.CancellationToken));
            List<string?> rendered = [];
            foreach (object argument in arguments)
                rendered.Add(argument is IValueProvider provider ? await provider.GetValueAsync(TestContext.Current.CancellationToken) : argument.ToString());
            rendered.Count(argument => argument == "--dapr-internal-grpc-port").ShouldBe(1);
            rendered[rendered.IndexOf("--dapr-internal-grpc-port") + 1].ShouldBe(
                selected.Options.DaprInternalGrpcPort.ShouldNotBeNull().ToString(System.Globalization.CultureInfo.InvariantCulture));
            TestContext.Current.TestOutputHelper!.WriteLine(System.Text.Json.JsonSerializer.Serialize(new
            {
                changeCapturedListener, sdk = observerType.Assembly.FullName,
                capturedAppId = captured.AppId, capturedHttpPort = captured.DaprHttpPort,
                actualHttpPort = listener.Port, allocatedHttpPort = listener.AllocatedEndpoint!.Port,
                renderedArguments = rendered,
            }));
            File.Exists(Path.Combine(fixture, "eventstore-admin.actor-state-owners.json")).ShouldBeFalse();
        }
        finally { Directory.Delete(fixture, recursive: true); }
    }

    private const string Registry = "/tmp/works-sdk416-discovery-fixture/name-resolution.db";

    private const string Policy = """
        # Local development policy.
        apiVersion: dapr.io/v1alpha1
        kind: Configuration
        metadata:
          name: accesscontrol-works
        spec:
          mtls:
            enabled: true
            sentryAddress: "127.0.0.1:50001"
          accessControl:
            defaultAction: deny
            trustDomain: "public"
            policies:
              - appId: eventstore
                defaultAction: deny
                operations:
                  - name: /process
                    httpVerb: ['POST']
                    action: allow
        """;

    /// <summary>Every committed line survives in order, and the spec gains exactly the owned SQLite resolver.</summary>
    /// <param name="newline">The committed document's line ending.</param>
    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public void RenderPreservesThePolicyAndSelectsTheOwnedRegistry(string newline)
    {
        string committed = Policy.ReplaceLineEndings(newline) + newline;
        string rendered = WorksAppHostDiscoveryIsolation.Render(committed, Registry);

        string[] committedLines = committed.Split(newline);
        string[] renderedLines = rendered.Split(newline);
        renderedLines.Length.ShouldBe(committedLines.Length + 8);
        renderedLines.Where(line => !IsDiscoveryLine(line)).ShouldBe(committedLines);
        if (newline == "\n") rendered.ShouldNotContain("\r");

        var yaml = new YamlStream();
        yaml.Load(new StringReader(rendered));
        var spec = (YamlMappingNode)((YamlMappingNode)yaml.Documents.Single().RootNode).Children[new YamlScalarNode("spec")];
        spec.Children.Keys.Select(key => ((YamlScalarNode)key).Value).ShouldBe(["nameResolution", "mtls", "accessControl"]);
        var resolution = (YamlMappingNode)spec.Children[new YamlScalarNode("nameResolution")];
        ((YamlScalarNode)resolution.Children[new YamlScalarNode("component")]).Value.ShouldBe("sqlite");
        ((YamlScalarNode)resolution.Children[new YamlScalarNode("version")]).Value.ShouldBe("v1");
        var configuration = (YamlMappingNode)resolution.Children[new YamlScalarNode("configuration")];
        ((YamlScalarNode)configuration.Children[new YamlScalarNode("connectionString")]).Value.ShouldBe(Registry);
        ((YamlScalarNode)configuration.Children[new YamlScalarNode("busyTimeout")]).Value.ShouldBe("5s");
        ((YamlScalarNode)configuration.Children[new YamlScalarNode("timeout")]).Value.ShouldBe("2s");
        ((YamlScalarNode)configuration.Children[new YamlScalarNode("disableWAL")]).Value.ShouldBe("true");
        configuration.Children.Count.ShouldBe(4);
        var access = (YamlMappingNode)spec.Children[new YamlScalarNode("accessControl")];
        ((YamlScalarNode)access.Children[new YamlScalarNode("defaultAction")]).Value.ShouldBe("deny");
    }

    /// <summary>Existing discovery, ambiguous or missing specs and unexpected indentation fail closed.</summary>
    /// <param name="document">A configuration the isolation must refuse.</param>
    [Theory]
    [InlineData("apiVersion: dapr.io/v1alpha1\nkind: Configuration\nspec:\n  nameResolution:\n    component: \"mdns\"\n")]
    [InlineData("apiVersion: dapr.io/v1alpha1\nkind: Configuration\nmetadata:\n  name: none\n")]
    [InlineData("spec:\n  mtls:\n    enabled: true\nspec:\n  mtls:\n    enabled: true\n")]
    [InlineData("spec:\n    mtls:\n      enabled: true\n")]
    [InlineData("spec:\nmtls:\n  enabled: true\n")]
    [InlineData("spec:\n")]
    public void UnexpectedConfigurationShapesAreRefused(string document)
        => Should.Throw<InvalidOperationException>(() => WorksAppHostDiscoveryIsolation.Render(document, Registry));

    /// <summary>Only a plain absolute registry path can be embedded in the generated YAML scalar.</summary>
    /// <param name="registry">An unsafe or relative registry path.</param>
    [Theory]
    [InlineData("name-resolution.db")]
    [InlineData("/tmp/works\"injected/name-resolution.db")]
    [InlineData("/tmp/works\\name-resolution.db")]
    [InlineData("/tmp/works\nname-resolution.db")]
    public void UnsafeRegistryPathsAreRefused(string registry)
        => Should.Throw<InvalidOperationException>(() => WorksAppHostDiscoveryIsolation.Render(Policy, registry));

    private static bool IsDiscoveryLine(string line)
        => line is "  nameResolution:" or "    component: \"sqlite\"" or "    version: \"v1\"" or "    configuration:"
            or "      busyTimeout: \"5s\"" or "      timeout: \"2s\"" or "      disableWAL: \"true\""
            || line == "      connectionString: \"" + Registry + "\"";
}

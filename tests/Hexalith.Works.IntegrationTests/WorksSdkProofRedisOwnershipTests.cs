using Shouldly;

namespace Hexalith.Works.IntegrationTests;

/// <summary>Partial Docker creation cleans only this fixture's independently verified resources.</summary>
public sealed class WorksSdkProofRedisOwnershipTests
{
    /// <summary>A lost creation acknowledgement still removes owned resources, including a partially created volume.</summary>
    [Theory]
    [InlineData("created-container")]
    [InlineData("missing-container")]
    [InlineData("created-volume")]
    [InlineData("complete")]
    public async Task CreationAndCleanupAreBoundToTheExactFixtureLabel(string scenario)
    {
        List<string[]> commands = [];
        string name = string.Empty;
        string volume = string.Empty;
        bool containerExists = false;
        bool volumeExists = false;
        Task<string> DockerAsync(string[] arguments, CancellationToken token)
        {
            commands.Add(arguments);
            if (arguments[0] == "run")
            {
                name = arguments[Array.IndexOf(arguments, "--name") + 1];
                arguments[Array.IndexOf(arguments, "--label") + 1].ShouldBe("hexalith.works.sdk-fixture=" + name);
                containerExists = scenario != "missing-container";
                if (scenario is "created-container" or "missing-container")
                    throw new OperationCanceledException("Synthetic lost container creation acknowledgement", token);
                return Task.FromResult("owned-id");
            }
            if (arguments[0] == "port") return Task.FromResult("127.0.0.1:47321");
            if (arguments[0] == "exec") return Task.FromResult("PONG");
            if (arguments[0] == "ps")
            {
                arguments.ShouldBe(["ps", "--all", "--filter", "label=hexalith.works.sdk-fixture=" + name, "--format", "{{.Names}}"]);
                token.CanBeCanceled.ShouldBeFalse();
                return Task.FromResult(containerExists ? name : string.Empty);
            }
            if (arguments[0] == "rm")
            {
                arguments.ShouldBe(["rm", "-f", name]);
                containerExists.ShouldBeTrue();
                containerExists = false;
                return Task.FromResult(name);
            }
            if (arguments[0] == "volume" && arguments[1] == "create")
            {
                volume = arguments[^1];
                arguments.ShouldBe(["volume", "create", "--label", "hexalith.works.sdk-fixture=" + name, volume]);
                volumeExists = true;
                if (scenario == "created-volume")
                    throw new OperationCanceledException("Synthetic lost volume creation acknowledgement", token);
                return Task.FromResult(volume);
            }
            if (arguments[0] == "volume" && arguments[1] == "ls")
            {
                arguments.ShouldBe(["volume", "ls", "--filter", "label=hexalith.works.sdk-fixture=" + name, "--format", "{{.Name}}"]);
                token.CanBeCanceled.ShouldBeFalse();
                return Task.FromResult(volumeExists ? volume : string.Empty);
            }
            arguments.ShouldBe(["volume", "rm", volume]);
            volumeExists.ShouldBeTrue();
            volumeExists = false;
            return Task.FromResult(volume);
        }

        try
        {
            if (scenario == "complete")
            {
                WorksSdkProofRedis fixture = await WorksSdkProofRedis.StartAsync(TestContext.Current.CancellationToken,
                    activateSdkWriter: true, dockerCommand: DockerAsync).ConfigureAwait(true);
                fixture.RedisEndpoint.ShouldBe("127.0.0.1:47321");
                await fixture.DisposeAsync().ConfigureAwait(true);
            }
            else
            {
                await Should.ThrowAsync<OperationCanceledException>(() => WorksSdkProofRedis.StartAsync(
                    TestContext.Current.CancellationToken, activateSdkWriter: true, dockerCommand: DockerAsync)).ConfigureAwait(true);
            }

            containerExists.ShouldBeFalse();
            volumeExists.ShouldBeFalse();
            commands.Count(command => command[0] == "rm").ShouldBe(scenario == "missing-container" ? 0 : 1);
            commands.Count(command => command[0] == "volume" && command[1] == "rm")
                .ShouldBe(scenario is "complete" or "created-volume" ? 1 : 0);
            Directory.Exists(Path.Combine(Path.GetTempPath(), name)).ShouldBeFalse();
        }
        finally
        {
            string directory = Path.Combine(Path.GetTempPath(), name);
            if (name.Length > 0 && Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    /// <summary>A substituted owner observation fails closed before any foreign removal.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AmbiguousResourceOwnerIsRefused(bool volumeIsForeign)
    {
        List<string[]> commands = [];
        string name = string.Empty;
        string volume = string.Empty;
        Task<string> DockerAsync(string[] arguments, CancellationToken token)
        {
            commands.Add(arguments);
            if (arguments[0] == "run")
            {
                name = arguments[Array.IndexOf(arguments, "--name") + 1];
                return Task.FromResult("owned-id");
            }
            if (arguments[0] == "port") return Task.FromResult("127.0.0.1:47321");
            if (arguments[0] == "exec") return Task.FromResult("PONG");
            if (arguments[0] == "volume" && arguments[1] == "create")
            {
                volume = arguments[^1];
                return Task.FromResult(volume);
            }
            if (arguments[0] == "ps") return Task.FromResult(volumeIsForeign ? name : "foreign-container");
            if (arguments[0] == "volume" && arguments[1] == "ls") return Task.FromResult(volumeIsForeign ? "foreign-volume" : volume);
            return Task.FromResult("removed-owned-resource");
        }

        WorksSdkProofRedis fixture = await WorksSdkProofRedis.StartAsync(TestContext.Current.CancellationToken,
            activateSdkWriter: true, dockerCommand: DockerAsync).ConfigureAwait(true);
        try
        {
            InvalidOperationException failure = await Should.ThrowAsync<InvalidOperationException>(
                () => fixture.DisposeAsync().AsTask()).ConfigureAwait(true);
            failure.Message.ShouldContain("ownership is ambiguous");
            commands.Where(command => command[0] == "rm" || command[0] == "volume" && command[1] == "rm")
                .SelectMany(command => command).ShouldNotContain(value => value.StartsWith("foreign-", StringComparison.Ordinal));
            commands.Any(command => command[0] == "rm").ShouldBe(volumeIsForeign);
            commands.Any(command => command[0] == "volume" && command[1] == "rm").ShouldBe(!volumeIsForeign);
            Directory.Exists(Path.GetDirectoryName(fixture.ComponentPath)).ShouldBeFalse("temporary authority material must be removed even when Docker cleanup fails");
        }
        finally
        {
            string directory = Path.GetDirectoryName(fixture.ComponentPath)!;
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    /// <summary>Unreachable host bindings are replaced once, after cleanup and before configuration.</summary>
    [Theory]
    [InlineData("replacement-ready")]
    [InlineData("replacement-unavailable")]
    [InlineData("caller-cancelled")]
    public async Task PublishedPortReplacementRequiresHostReadinessAndExactCleanup(string scenario)
    {
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        List<string> names = [];
        List<string> removed = [];
        List<string> probed = [];
        string? owned = null;
        Task<string> DockerAsync(string[] arguments, CancellationToken _)
        {
            switch (arguments[0])
            {
                case "run":
                    owned.ShouldBeNull();
                    owned = arguments[Array.IndexOf(arguments, "--name") + 1];
                    arguments[Array.IndexOf(arguments, "--label") + 1].ShouldBe("hexalith.works.sdk-fixture=" + owned);
                    names.Add(owned);
                    return Task.FromResult("owned-id");
                case "port":
                    return Task.FromResult("127.0.0.1:" + (47320 + names.Count));
                case "exec":
                    arguments.ShouldBe(["exec", owned!, "redis-cli", "PING"]);
                    return Task.FromResult("PONG");
                case "ps":
                    arguments.ShouldContain("label=hexalith.works.sdk-fixture=" + owned);
                    return Task.FromResult(owned!);
                case "rm":
                    arguments.ShouldBe(["rm", "-f", owned!]);
                    removed.Add(owned!);
                    owned = null;
                    return Task.FromResult(string.Empty);
                default:
                    throw new InvalidOperationException("Unexpected Docker command.");
            }
        }

        Task<bool> WaitForPublishedPortAsync(string binding, TimeSpan? window, CancellationToken token)
        {
            probed.Add(binding);
            window.ShouldBe(probed.Count == 1 ? TimeSpan.FromSeconds(10) : null);
            if (scenario == "caller-cancelled")
            {
                caller.Cancel();
                token.ThrowIfCancellationRequested();
            }

            return Task.FromResult(probed.Count == 2 && scenario == "replacement-ready");
        }

        Task<WorksSdkProofRedis> StartAsync() =>
            WorksSdkProofRedis.StartAsync(caller.Token, dockerCommand: DockerAsync, waitForPublishedPort: WaitForPublishedPortAsync);

        if (scenario == "replacement-ready")
        {
            WorksSdkProofRedis fixture = await StartAsync().ConfigureAwait(true);
            await using var cleanup = fixture.ConfigureAwait(true);
            fixture.RedisEndpoint.ShouldBe("127.0.0.1:47322");
            string configuration = await File.ReadAllTextAsync(fixture.ComponentPath, TestContext.Current.CancellationToken).ConfigureAwait(true);
            configuration.ShouldContain(fixture.RedisEndpoint);
        }
        else if (scenario == "caller-cancelled")
        {
            OperationCanceledException failure = await Should.ThrowAsync<OperationCanceledException>(StartAsync).ConfigureAwait(true);
            failure.CancellationToken.ShouldBe(caller.Token);
        }
        else
        {
            await Should.ThrowAsync<InvalidOperationException>(StartAsync).ConfigureAwait(true);
        }

        int attempts = scenario == "caller-cancelled" ? 1 : 2;
        names.Count.ShouldBe(attempts);
        names.Distinct(StringComparer.Ordinal).Count().ShouldBe(attempts);
        probed.ShouldBe(attempts == 1 ? ["127.0.0.1:47321"] : ["127.0.0.1:47321", "127.0.0.1:47322"]);
        removed.ShouldBe(names);
        names.ShouldAllBe(name => !Directory.Exists(Path.Combine(Path.GetTempPath(), name)));
    }

}

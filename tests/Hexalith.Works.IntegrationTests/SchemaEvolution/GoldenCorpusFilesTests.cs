using System.ComponentModel;
using System.Diagnostics;
using System.IO;

using Hexalith.Works.Contracts.Commands;
using Hexalith.Works.Contracts.Events;

using Shouldly;

namespace Hexalith.Works.IntegrationTests.SchemaEvolution;

/// <summary>Exercises stale copied fixtures and ambiguous checkout discovery in isolated directories.</summary>
public sealed class GoldenCorpusFilesTests
{
    /// <summary>A fixture missing from either side cannot be satisfied by its counterpart.</summary>
    [Theory]
    [InlineData("Golden", true)]
    [InlineData("Golden", false)]
    [InlineData("EventPersisterGolden", true)]
    [InlineData("EventPersisterGolden", false)]
    [InlineData("CommandGolden", true)]
    [InlineData("CommandGolden", false)]
    public void MissingFixtureFailsEvenWhenItsCounterpartExists(string corpusName, bool missingFromSource)
    {
        DirectoryInfo temporary = Directory.CreateTempSubdirectory("works-golden-membership-");
        try
        {
            string source = Directory.CreateDirectory(Path.Combine(temporary.FullName, "source", corpusName)).FullName;
            string output = Directory.CreateDirectory(Path.Combine(temporary.FullName, "output", corpusName)).FullName;
            bool commandCorpus = corpusName == "CommandGolden";
            IReadOnlyList<Type> contracts = commandCorpus ? WorkItemDurableCatalog.ExactCommands : WorkItemDurableCatalog.Events;
            string[] expected = [.. contracts.Select(WorkItemDurableCatalog.FixtureName)];
            string fileName = WorkItemDurableCatalog.FixtureName(commandCorpus ? typeof(LinkConversation) : typeof(WorkItemCreated));
            foreach (string fixture in expected)
            {
                File.WriteAllText(Path.Combine(source, fixture), "{}");
                File.WriteAllText(Path.Combine(output, fixture), "{}");
            }

            GoldenCorpusFiles.AssertMatches(expected, source, output);

            File.Delete(Path.Combine(missingFromSource ? source : output, fileName));

            File.Exists(Path.Combine(missingFromSource ? output : source, fileName)).ShouldBeTrue();
            Should.Throw<ShouldAssertException>(() => GoldenCorpusFiles.AssertMatches(expected, source, output))
                .Message.ShouldContain(missingFromSource ? "source filenames must match" : "Copied corpus filenames must match");
        }
        finally
        {
            temporary.Delete(recursive: true);
        }
    }

    /// <summary>Two empty directories cannot satisfy an empty corpus policy.</summary>
    [Fact]
    public void EmptyExpectedCorpusCannotPassVacuously()
    {
        DirectoryInfo temporary = Directory.CreateTempSubdirectory("works-golden-empty-");
        try
        {
            string source = Directory.CreateDirectory(Path.Combine(temporary.FullName, "source")).FullName;
            string output = Directory.CreateDirectory(Path.Combine(temporary.FullName, "output")).FullName;

            Should.Throw<ShouldAssertException>(() => GoldenCorpusFiles.AssertMatches([], source, output))
                .Message.ShouldContain("required golden fixture inventory must not be empty");
        }
        finally
        {
            temporary.Delete(recursive: true);
        }
    }

    /// <summary>Source additions and stale extra output are independently refused.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void UnexpectedFixtureCannotEscapeBidirectionalMembership(bool extraInSource)
    {
        DirectoryInfo temporary = Directory.CreateTempSubdirectory("works-golden-extra-");
        try
        {
            string source = Directory.CreateDirectory(Path.Combine(temporary.FullName, "source")).FullName;
            string output = Directory.CreateDirectory(Path.Combine(temporary.FullName, "output")).FullName;
            const string fileName = "WorkItemCreated.v1.json";
            File.WriteAllText(Path.Combine(source, fileName), "{}");
            File.WriteAllText(Path.Combine(output, fileName), "{}");
            File.WriteAllText(Path.Combine(extraInSource ? source : output, "Unexpected.v1.json"), "{}");

            Should.Throw<ShouldAssertException>(() => GoldenCorpusFiles.AssertMatches([fileName], source, output));
        }
        finally
        {
            temporary.Delete(recursive: true);
        }
    }

    /// <summary>A stale file with the correct name cannot stand in for changed source bytes.</summary>
    [Fact]
    public void StaleCopiedFixtureCannotHideChangedSourceBytes()
    {
        DirectoryInfo temporary = Directory.CreateTempSubdirectory("works-golden-stale-");
        try
        {
            string source = Directory.CreateDirectory(Path.Combine(temporary.FullName, "source")).FullName;
            string output = Directory.CreateDirectory(Path.Combine(temporary.FullName, "output")).FullName;
            string fileName = WorkItemDurableCatalog.FixtureName(typeof(LinkConversation));
            File.WriteAllText(Path.Combine(source, fileName), "{}");
            File.WriteAllText(Path.Combine(output, fileName), """{"WorkItemId":{"Value":"work-001"}}""");

            Should.Throw<ShouldAssertException>(() => GoldenCorpusFiles.AssertMatches([fileName], source, output))
                .Message.ShouldContain($"'{fileName}' must match its source bytes");
        }
        finally
        {
            temporary.Delete(recursive: true);
        }
    }

    /// <summary>A custom output directory under another checkout must not silently select that checkout.</summary>
    [Fact]
    public void SourceDiscoveryRejectsConflictingCheckouts()
    {
        DirectoryInfo temporary = Directory.CreateTempSubdirectory("works-golden-conflict-");
        try
        {
            string first = CreateCheckout(Path.Combine(temporary.FullName, "first"));
            string second = CreateCheckout(Path.Combine(temporary.FullName, "second"));

            Should.Throw<InvalidOperationException>(() => GoldenCorpusFiles.SourceDirectory("Golden", null, first, second))
                .Message.ShouldContain("Conflicting Works source checkouts");
            Should.Throw<InvalidOperationException>(() => GoldenCorpusFiles.SourceDirectory("Golden", second, first))
                .Message.ShouldContain("WORKS_GOLDEN_SOURCE_ROOT");
        }
        finally
        {
            temporary.Delete(recursive: true);
        }
    }

    /// <summary>Output outside a checkout can use the working directory, while missing source fails closed.</summary>
    [Fact]
    public void SourceDiscoverySupportsExternalOutputAndRequiresACheckout()
    {
        DirectoryInfo temporary = Directory.CreateTempSubdirectory("works-golden-external-");
        try
        {
            string output = Directory.CreateDirectory(Path.Combine(temporary.FullName, "output")).FullName;
            Should.Throw<DirectoryNotFoundException>(() => GoldenCorpusFiles.SourceDirectory("Golden", null, output));
            string checkout = CreateCheckout(Path.Combine(temporary.FullName, "checkout"));

            string corpus = Path.Combine(checkout, "tests", "Hexalith.Works.IntegrationTests", "SchemaEvolution", "Golden");
            GoldenCorpusFiles.SourceDirectory("Golden", null, output, checkout).ShouldBe(corpus);
            GoldenCorpusFiles.SourceDirectory("Golden", checkout, output).ShouldBe(corpus);
            GoldenCorpusFiles.SourceDirectory("Golden", checkout, checkout).ShouldBe(corpus);
        }
        finally
        {
            temporary.Delete(recursive: true);
        }
    }

    /// <summary>Invalid explicit overrides fail even when ordinary search would find valid source.</summary>
    [Fact]
    public void InvalidOverrideCannotFallBackToDiscoveredCheckout()
    {
        DirectoryInfo temporary = Directory.CreateTempSubdirectory("works-golden-override-");
        try
        {
            string checkout = CreateCheckout(Path.Combine(temporary.FullName, "checkout"));
            string descendant = Directory.CreateDirectory(Path.Combine(checkout, "descendant")).FullName;
            string missingCorpus = CreateCheckout(Path.Combine(temporary.FullName, "missing-corpus"));
            Directory.Delete(Path.Combine(missingCorpus, "tests", "Hexalith.Works.IntegrationTests", "SchemaEvolution", "Golden"));
            Should.Throw<DirectoryNotFoundException>(() => GoldenCorpusFiles.SourceDirectory("Golden", null, missingCorpus))
                .Message.ShouldContain(missingCorpus);
            Should.Throw<DirectoryNotFoundException>(() => GoldenCorpusFiles.SourceDirectory("Golden", checkout, missingCorpus))
                .Message.ShouldContain(missingCorpus);
            string[] invalidRoots = ["", "  ", temporary.FullName, descendant, Path.Combine(temporary.FullName, "missing"), missingCorpus];
            foreach (string invalidRoot in invalidRoots)
            {
                Should.Throw<InvalidOperationException>(() => GoldenCorpusFiles.SourceDirectory("Golden", invalidRoot, checkout))
                    .Message.ShouldContain("WORKS_GOLDEN_SOURCE_ROOT must point to the root of a Works checkout");
            }
        }
        finally
        {
            temporary.Delete(recursive: true);
        }
    }

    /// <summary>A nested checkout missing its corpus fails closed instead of adopting an enclosing parent checkout.</summary>
    [Fact]
    public void NestedCheckoutMissingCorpusFailsClosedInsteadOfClimbingToParentCheckout()
    {
        DirectoryInfo temporary = Directory.CreateTempSubdirectory("works-golden-nested-");
        try
        {
            string parent = CreateCheckout(Path.Combine(temporary.FullName, "parent"));
            string nested = CreateCheckout(Path.Combine(parent, ".worktrees", "feature"));
            Directory.Delete(Path.Combine(nested, "tests", "Hexalith.Works.IntegrationTests", "SchemaEvolution", "Golden"));
            string nestedBin = Directory.CreateDirectory(Path.Combine(nested, "tests", "Hexalith.Works.IntegrationTests", "bin", "Debug")).FullName;

            Should.Throw<DirectoryNotFoundException>(() => GoldenCorpusFiles.SourceDirectory("Golden", null, nestedBin))
                .Message.ShouldContain(nested);
        }
        finally
        {
            temporary.Delete(recursive: true);
        }
    }

    /// <summary>The normal test runner entry point honors an invalid environment override.</summary>
    [Fact]
    public async Task RunnerRejectsInvalidSourceRootEnvironmentOverrideAsync()
    {
        var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        start.ArgumentList.Add(typeof(GoldenCorpusFilesTests).Assembly.Location);
        start.ArgumentList.Add("-method");
        start.ArgumentList.Add($"*{nameof(CommandGoldenCorpusTests)}.{nameof(CommandGoldenCorpusTests.ExactCommandCorpusMatchesPolicyBidirectionally)}");
        start.Environment["WORKS_GOLDEN_SOURCE_ROOT"] = " ";

        using Process child = Process.Start(start).ShouldNotBeNull();
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(60));
        CancellationToken cancellationToken = timeoutCts.Token;
        try
        {
            Task<string> stdout = child.StandardOutput.ReadToEndAsync(cancellationToken);
            Task<string> stderr = child.StandardError.ReadToEndAsync(cancellationToken);
            await child.WaitForExitAsync(cancellationToken).ConfigureAwait(true);

            string diagnostic = await stdout.ConfigureAwait(true) + await stderr.ConfigureAwait(true);
            child.ExitCode.ShouldNotBe(0, diagnostic);
            diagnostic.ShouldContain("WORKS_GOLDEN_SOURCE_ROOT must point to the root of a Works checkout");
        }
        finally
        {
            try
            {
                if (!child.HasExited)
                {
                    child.Kill(entireProcessTree: true);
                    _ = child.WaitForExit(TimeSpan.FromSeconds(5));
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or AggregateException)
            {
            }
        }
    }

    private static string CreateCheckout(string root)
    {
        string project = Directory.CreateDirectory(Path.Combine(root, "tests", "Hexalith.Works.IntegrationTests")).FullName;
        File.WriteAllText(Path.Combine(root, "Hexalith.Works.slnx"), "<Solution />");
        File.WriteAllText(Path.Combine(project, "Hexalith.Works.IntegrationTests.csproj"), "<Project />");
        Directory.CreateDirectory(Path.Combine(project, "SchemaEvolution", "Golden"));
        return root;
    }
}

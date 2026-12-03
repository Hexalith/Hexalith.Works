using System.IO;

using Shouldly;

namespace Hexalith.Works.IntegrationTests.SchemaEvolution;

/// <summary>Checks corpus membership and copied bytes against source so incremental output cannot conceal drift.</summary>
internal static class GoldenCorpusFiles
{
    private const string SourceRootVariable = "WORKS_GOLDEN_SOURCE_ROOT";

    /// <summary>Requires source and copied fixture membership to equal the catalog, with identical copied bytes.</summary>
    internal static void AssertMatches(IEnumerable<string> catalogFileNames, string sourceDirectory, string outputDirectory)
    {
        string[] expected = [.. catalogFileNames.Order(StringComparer.Ordinal)];
        expected.ShouldNotBeEmpty("The required golden fixture inventory must not be empty.");
        FileNames(sourceDirectory).ShouldBe(expected, ignoreOrder: false,
            customMessage: "Corpus source filenames must match the catalog even when stale copied fixtures remain.");
        FileNames(outputDirectory).ShouldBe(expected, ignoreOrder: false,
            customMessage: "Copied corpus filenames must match the catalog in both directions.");
        foreach (string fileName in expected)
        {
            byte[] source = File.ReadAllBytes(Path.Combine(sourceDirectory, fileName));
            byte[] copied = File.ReadAllBytes(Path.Combine(outputDirectory, fileName));
            copied.AsSpan().SequenceEqual(source).ShouldBeTrue($"Copied corpus fixture '{fileName}' must match its source bytes.");
        }
    }

    /// <summary>Locates one unambiguous checkout using the runner directories and the optional environment override.</summary>
    internal static string SourceDirectory(string corpusName)
        => SourceDirectory(corpusName, Environment.GetEnvironmentVariable(SourceRootVariable),
            AppContext.BaseDirectory, Directory.GetCurrentDirectory());

    /// <summary>Locates the corpus using explicit discovery inputs without mutating process environment.</summary>
    internal static string SourceDirectory(string corpusName, string? sourceRoot, params string[] searchRoots)
    {
        var candidates = new HashSet<string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        if (sourceRoot is not null)
        {
            if (string.IsNullOrWhiteSpace(sourceRoot) || !Directory.Exists(sourceRoot) ||
                FindCorpus(new DirectoryInfo(sourceRoot).FullName, corpusName) is not string explicitCorpus)
            {
                throw new InvalidOperationException($"{SourceRootVariable} must point to the root of a Works checkout containing the '{corpusName}' source corpus.");
            }

            candidates.Add(explicitCorpus);
        }

        // A runner can reset the working directory to the binary path before tests start.
        foreach (string start in searchRoots)
        {
            for (DirectoryInfo? current = new(start); current is not null; current = current.Parent)
            {
                if (IsCheckoutRoot(current.FullName))
                {
                    string corpus = CorpusPath(current.FullName, corpusName);
                    if (!Directory.Exists(corpus))
                    {
                        throw new DirectoryNotFoundException($"Works checkout '{current.FullName}' is missing the '{corpusName}' source corpus.");
                    }

                    candidates.Add(corpus);
                    break;
                }
            }
        }

        return candidates.Count switch
        {
            0 => throw new DirectoryNotFoundException("Could not locate the Works source corpus; copied output cannot prove source membership."),
            1 => candidates.Single(),
            _ => throw new InvalidOperationException($"Conflicting Works source checkouts were found via the output directory, working directory, or {SourceRootVariable}."),
        };
    }

    private static bool IsCheckoutRoot(string root)
    {
        string project = Path.Combine(root, "tests", "Hexalith.Works.IntegrationTests");
        return File.Exists(Path.Combine(root, "Hexalith.Works.slnx")) &&
            File.Exists(Path.Combine(project, "Hexalith.Works.IntegrationTests.csproj"));
    }

    private static string CorpusPath(string root, string corpusName)
        => Path.Combine(root, "tests", "Hexalith.Works.IntegrationTests", "SchemaEvolution", corpusName);

    private static string? FindCorpus(string root, string corpusName)
    {
        if (!IsCheckoutRoot(root))
        {
            return null;
        }

        string corpus = CorpusPath(root, corpusName);
        return Directory.Exists(corpus) ? corpus : null;
    }

    private static string[] FileNames(string directory)
        => Directory.GetFiles(directory, "*.json", SearchOption.AllDirectories)
            .Select(path => Path.GetRelativePath(directory, path).Replace('\\', '/'))
            .Order(StringComparer.Ordinal)
            .ToArray();
}

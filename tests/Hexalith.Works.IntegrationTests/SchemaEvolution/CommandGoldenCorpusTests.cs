using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

using Hexalith.EventStore.Contracts.Serialization;
using Hexalith.Works.Contracts.Commands;

using Shouldly;

namespace Hexalith.Works.IntegrationTests.SchemaEvolution;

/// <summary>Checks every durable command's representative sample and the policy-required exact goldens.</summary>
public sealed class CommandGoldenCorpusTests
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);
    private static readonly string GoldenDirectory = Path.Combine(AppContext.BaseDirectory, "SchemaEvolution", "CommandGolden");

    /// <summary>Checks both concrete wire forms of every reflected command with the actual shared reader.</summary>
    [Fact]
    public void EveryDurableCommandHasRepresentativeWriterAndReaderEvidence()
    {
        var samples = WorkItemDurableCatalog.IndexSamples(WorkItemV1Catalog.All);
        foreach (Type command in WorkItemDurableCatalog.Commands)
        {
            var sample = samples[command];
            byte[] written = JsonSerializer.SerializeToUtf8Bytes(sample, command);
            using JsonDocument writer = JsonDocument.Parse(written);
            GoldenPayloadJson.AssertPropertyCasing(writer.RootElement, char.IsUpper, "concrete PascalCase", command.Name);
            JsonSerializer.Deserialize(written, command, EventStorePayloadSerialization.Options).ShouldBe(sample, command.Name);

            JsonObject web = JsonSerializer.SerializeToNode(sample, command, Web).ShouldNotBeNull().AsObject();
            web.ShouldNotBeEmpty($"{command.Name} must exercise concrete payload fields.");
            using JsonDocument webDocument = JsonDocument.Parse(web.ToJsonString());
            GoldenPayloadJson.AssertPropertyCasing(webDocument.RootElement, char.IsLower, "Web camelCase", command.Name);
            GoldenPayloadJson.InjectFutureField(web);
            web.Deserialize(command, EventStorePayloadSerialization.Options).ShouldBe(sample, command.Name);
        }
    }

    /// <summary>Requires exact fixture names to match the explicit policy in both source and output.</summary>
    [Fact]
    public void ExactCommandCorpusMatchesPolicyBidirectionally()
    {
        WorkItemDurableCatalog.ExactCommands.Except(WorkItemDurableCatalog.Commands).ShouldBeEmpty(
            "An exact command fixture must correspond to a concrete decorated command.");
        GoldenCorpusFiles.AssertMatches(WorkItemDurableCatalog.ExactCommands.Select(WorkItemDurableCatalog.FixtureName),
            GoldenCorpusFiles.SourceDirectory("CommandGolden"), GoldenDirectory);
    }

    /// <summary>Exercises the historical exact bytes and shared reader for each specifically covered command.</summary>
    [Fact]
    public async Task ExactFixturesMatchCommandWriterBytesAndSharedReaderAsync()
    {
        var samples = WorkItemDurableCatalog.IndexSamples(WorkItemV1Catalog.All);
        WorkItemDurableCatalog.ExactCommands.ShouldNotBeEmpty("The exact command corpus policy must cover at least one command.");
        foreach (Type command in WorkItemDurableCatalog.ExactCommands)
        {
            string path = Path.Combine(GoldenDirectory, WorkItemDurableCatalog.FixtureName(command));
            File.Exists(path).ShouldBeTrue(path);
            byte[] fixture = await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken);
            fixture.Length.ShouldBeGreaterThan(3, path);
            (fixture[0] == 0xEF && fixture[1] == 0xBB && fixture[2] == 0xBF).ShouldBeFalse(path);
            fixture[^1].ShouldNotBe((byte)'\n', path);
            fixture[^1].ShouldNotBe((byte)'\r', path);
            Encoding.UTF8.GetString(fixture).ShouldNotContain("$type", Case.Sensitive);

            var expected = samples[command];
            JsonSerializer.SerializeToUtf8Bytes(expected, command).ShouldBe(fixture, path);
            JsonSerializer.Deserialize(fixture, command, EventStorePayloadSerialization.Options).ShouldBe(expected, path);
        }
    }

    /// <summary>Preserves the special LinkConversation boundary: correlation only, not conversation contents.</summary>
    [Fact]
    public void LinkConversationHistoricalFixtureCarriesNoConversationContent()
    {
        string json = File.ReadAllText(Path.Combine(GoldenDirectory, WorkItemDurableCatalog.FixtureName(typeof(LinkConversation))));
        json.ShouldNotContain("message", Case.Insensitive);
        json.ShouldNotContain("participant", Case.Insensitive);
    }
}

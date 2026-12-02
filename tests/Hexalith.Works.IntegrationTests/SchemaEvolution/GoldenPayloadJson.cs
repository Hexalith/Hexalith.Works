using System.Text.Json;
using System.Text.Json.Nodes;

using Shouldly;

namespace Hexalith.Works.IntegrationTests.SchemaEvolution;

/// <summary>Checks encoding and additive reader tolerance for complete payloads, including nested values.</summary>
internal static class GoldenPayloadJson
{
    /// <summary>Checks property names in the root, nested objects, and objects inside arrays.</summary>
    internal static void AssertPropertyCasing(JsonElement element, Func<char, bool> matches, string casing, string evidence)
    {
        ArgumentNullException.ThrowIfNull(matches);
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (JsonProperty property in element.EnumerateObject())
            {
                (property.Name.Length > 0 && matches(property.Name[0])).ShouldBeTrue(
                    $"{evidence} property '{property.Name}' must use the {casing} form.");
                AssertPropertyCasing(property.Value, matches, casing, evidence);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement item in element.EnumerateArray())
            {
                AssertPropertyCasing(item, matches, casing, evidence);
            }
        }
    }

    /// <summary>Adds an unknown field to every object in a payload.</summary>
    internal static void InjectFutureField(JsonNode node)
    {
        switch (node)
        {
            case JsonObject jsonObject:
                foreach (JsonNode child in jsonObject.Select(pair => pair.Value).OfType<JsonNode>().ToArray())
                {
                    InjectFutureField(child);
                }

                jsonObject["futureField"] = "ignored";
                break;
            case JsonArray jsonArray:
                foreach (JsonNode item in jsonArray.OfType<JsonNode>())
                {
                    InjectFutureField(item);
                }

                break;
        }
    }
}

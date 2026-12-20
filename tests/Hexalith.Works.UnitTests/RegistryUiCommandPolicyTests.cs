using System.Text.Json;

using Hexalith.Works.Contracts.Commands;
using Hexalith.Works.Contracts.ValueObjects;
using Hexalith.Works.Server.Aggregates;

using Shouldly;

namespace Hexalith.Works.UnitTests;

public sealed class RegistryUiCommandPolicyTests
{
    private static readonly TenantId Scope = new("sdk415-tree-probe");
    private static readonly WorkItemId Root = new("root");
    private static readonly CreateWorkItem Create = new(Scope, Root, "Synthetic root", new WorkItemEffort(3, new Unit("point")));

    [Theory]
    [InlineData("work", "root", "CreateWorkItem", true)]
    [InlineData("work-tree", "registry", "RequestChild", true)]
    [InlineData("work-tree", "other", "RequestChild", false)]
    [InlineData("work", "root", "RequestChild", false)]
    [InlineData("work", "root", "SpawnChild", false)]
    [InlineData("work", "invalid:target", "ClaimWorkItem", false)]
    [InlineData("work", "root\n", "AssignWorkItem", false)]
    public void ChecksAddressBeforePayload(string domain, string aggregate, string type, bool allowed) =>
        RegistryUiCommandPolicy.AllowsAddress(domain, aggregate, type).ShouldBe(allowed);

    [Fact]
    public void AllowsOnlyPublicShapesOnTheirExactTargets()
    {
        var binding = new ExecutorBinding(new PartyId("operator"), Channel.Cli, AuthorityLevel.Contribute);
        Allows(Create).ShouldBeTrue();
        Allows(new AssignWorkItem(Scope, Root, binding)).ShouldBeTrue();
        Allows(new ClaimWorkItem(Scope, Root, binding)).ShouldBeTrue();
        var request = new RequestChild("req", new ChildRequest(Scope, Root, new WorkItemId("child"), new Obligation("Synthetic child")));
        Allows(request, "work-tree", "registry").ShouldBeTrue();
        Allows(request, "work-tree", "root").ShouldBeFalse();
        Allows(request, "work", "registry").ShouldBeFalse();
        Allows(request with { Request = request.Request with { Child = Root } }, "work-tree", "registry").ShouldBeFalse();
        Allows(Create with { Parent = new ParentWorkItemReference(Scope, new WorkItemId("other")) }).ShouldBeFalse();
        Allows(Create with { ProposedParentDepth = 2 }).ShouldBeFalse();
        Allows(Create with { TenantId = new TenantId("other") }).ShouldBeFalse();
        Allows(Create, "work", "other").ShouldBeFalse();
    }

    [Theory]
    [InlineData("\"Parent\":null")]
    [InlineData("\"parent\":null")]
    [InlineData("\"$type\":\"other\"")]
    [InlineData("\"Authorization\":{}")]
    public void RejectsAmbiguousOrUnknownMembers(string extra)
    {
        string json = JsonSerializer.Serialize(Create);
        JsonElement payload = JsonSerializer.Deserialize<JsonElement>(json.Insert(1, extra + ","));
        RegistryUiCommandPolicy.Allows(Scope.Value, "work", Root.Value, nameof(CreateWorkItem), payload).ShouldBeFalse();
    }

    private static bool Allows(object command, string domain = "work", string target = "root") =>
        RegistryUiCommandPolicy.Allows(Scope.Value, domain, target, command.GetType().Name, JsonSerializer.SerializeToElement(command));
}

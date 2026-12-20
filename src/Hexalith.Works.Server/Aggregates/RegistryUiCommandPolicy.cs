using System.Text.Json;
using System.Text.Json.Serialization;

using Hexalith.Works.Contracts.Commands;
using Hexalith.Works.Contracts.State;
using Hexalith.Works.Contracts.ValueObjects;

namespace Hexalith.Works.Server.Aggregates;

/// <summary>Restricts the Registry UI to public command shapes before admission.</summary>
public static class RegistryUiCommandPolicy
{
    private static readonly JsonSerializerOptions Strict = new()
    {
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    /// <summary>Checks the protected status address before loading an enrolled command.</summary>
    public static bool AllowsAddress(string domain, string aggregateId, string commandType)
    {
        if (domain == "work-tree")
            return aggregateId == WorkTreeState.Registry && commandType == nameof(RequestChild);
        if (domain != "work" || commandType is not (nameof(CreateWorkItem) or nameof(AssignWorkItem) or nameof(ClaimWorkItem))
            || string.IsNullOrWhiteSpace(aggregateId) || aggregateId.Any(char.IsControl))
            return false;
        try
        {
            return new WorkItemId(aggregateId).Value == aggregateId;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    /// <summary>Checks an authenticated envelope against the exact options-free Works wire contract.</summary>
    public static bool Allows(string tenant, string domain, string aggregateId, string commandType, JsonElement payload)
    {
        if (payload.ValueKind != JsonValueKind.Object || string.IsNullOrWhiteSpace(tenant)
            || !AllowsAddress(domain, aggregateId, commandType))
        {
            return false;
        }

        try
        {
            return (domain, commandType) switch
            {
                ("work", nameof(CreateWorkItem)) => payload.Deserialize<CreateWorkItem>(Strict) is
                    { Parent: null, Authorization: null, ProposedParentAncestors: null, ProposedParentDepth: 1, MaxDepth: 32 } create
                    && Matches(create.TenantId, create.WorkItemId),
                ("work", nameof(AssignWorkItem)) => payload.Deserialize<AssignWorkItem>(Strict) is { Binding: not null } assign
                    && Matches(assign.TenantId, assign.WorkItemId),
                ("work", nameof(ClaimWorkItem)) => payload.Deserialize<ClaimWorkItem>(Strict) is { Binding: not null } claim
                    && Matches(claim.TenantId, claim.WorkItemId),
                ("work-tree", nameof(RequestChild)) => aggregateId == WorkTreeState.Registry
                    && payload.Deserialize<RequestChild>(Strict) is { Request: { } child } request
                    && !string.IsNullOrWhiteSpace(request.RequestId) && child.TenantId?.Value == tenant && child.IsValid(),
                _ => false,
            };
        }
        catch (Exception exception) when (exception is JsonException or ArgumentException or FormatException or InvalidOperationException)
        {
            return false;
        }

        bool Matches(TenantId? scope, WorkItemId? work) => scope?.Value == tenant && work?.Value == aggregateId;
    }
}

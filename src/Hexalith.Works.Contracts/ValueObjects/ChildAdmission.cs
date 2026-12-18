using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

using Hexalith.EventStore.Contracts.Effects;

namespace Hexalith.Works.Contracts.ValueObjects;

/// <summary>The parent freezes a single unit choice, including for an unestimated child.</summary>
/// <param name="RequestId">Stable caller key scoped by tenant and parent.</param>
/// <param name="Request">Unmodified caller input.</param>
/// <param name="ResolvedUnit">Explicit unit or the parent unit at admission, possibly absent.</param>
/// <param name="Digest">Version-one digest of the request identity, payload and captured unit.</param>
public sealed record ChildAdmission(string RequestId, ChildRequest Request, [property: JsonRequired] Unit? ResolvedUnit, string Digest)
{
    /// <summary>Computes the AD-26 digest over the concrete version-one PascalCase bytes.</summary>
    public static string ComputeDigest(string requestId, ChildRequest request, Unit? resolvedUnit)
        => EffectIdentityCodec.RenderDigest(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(
            new { Version = 1, RequestId = requestId, Request = request, ResolvedUnit = resolvedUnit })));

    /// <summary>Checks complete evidence without consulting potentially changed parent effort.</summary>
    public bool IsValid() => !string.IsNullOrWhiteSpace(RequestId) && Request is not null && Request.IsValid()
        && (Request.Unit is null || Request.Unit == ResolvedUnit)
        && (Request.Estimated is null || ResolvedUnit is not null)
        && Digest == ComputeDigest(RequestId, Request, ResolvedUnit);

    /// <summary>Returns no effort at all when an estimate was omitted.</summary>
    public WorkItemEffort? InitialEffort() => Request.Estimated is { } amount ? new(amount, ResolvedUnit!) : null;
}

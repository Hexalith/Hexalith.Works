using System.Text;
using System.Text.Json;

using Hexalith.EventStore.Contracts.Effects;
using Hexalith.EventStore.Contracts.Events;
using Hexalith.EventStore.Contracts.Processes;
using Hexalith.EventStore.Contracts.Security;
using Hexalith.EventStore.Contracts.Serialization;
using Hexalith.EventStore.Contracts.Streams;
using Hexalith.Works.Contracts.Commands;
using Hexalith.Works.Contracts.Events;
using Hexalith.Works.Contracts.State;
using Hexalith.Works.Contracts.ValueObjects;

namespace Hexalith.Works.Server.Aggregates;

/// <summary>Reconstructs the only Registry command allowed by one committed source occurrence.</summary>
public static class RegistryEffectEvidence
{
    /// <summary>
    /// Checks the exact effect against an envelope read by the issuer from the scoped, gap-free
    /// authoritative history. The caller must establish commitment before invoking this pure check.
    /// </summary>
    public static bool Matches(StreamReadEvent occurrence, TrustedEffectSubmission submission, string causationId)
    {
        if (occurrence is null || submission is null || submission.Identity is not { EffectKind: EffectKindCatalog.Registry, Ordinal: EffectKindCatalog.PrimaryTargetOrdinal } identity
            || occurrence is not { SequenceNumber: > 0, MetadataVersion: 1, PayloadVersion: null or 1, Payload: not null }
            || !string.Equals(occurrence.SerializationFormat, "json", StringComparison.OrdinalIgnoreCase)
            || string.IsNullOrWhiteSpace(causationId) || occurrence.MessageId != causationId
            || occurrence.SequenceNumber != identity.SourceEnvelopeSequence
            || submission.MessageId != submission.IdempotencyKey
            || (occurrence.ProtectionMetadata is not null
                && !EventStorePayloadProtectionMetadataCarrier.TryValidate(occurrence.ProtectionMetadata, out _)))
            return false;

        try
        {
            if (submission.MessageId != EffectIdentityCodec.ComputeMessageId(identity)) return false;
            Type? type = occurrence.EventTypeName?.Split('.').Last() switch
            {
                nameof(EdgeRefused) => typeof(EdgeRefused),
                nameof(ChildRequested) => typeof(ChildRequested),
                nameof(ChildAdmitted) => typeof(ChildAdmitted),
                nameof(EdgeReserved) => typeof(EdgeReserved),
                nameof(ChildCreateAuthorized) => typeof(ChildCreateAuthorized),
                nameof(WorkItemCreated) => typeof(WorkItemCreated),
                nameof(EdgeAttached) => typeof(EdgeAttached),
                _ => null,
            };
            if (type is null || (occurrence.EventTypeName != type.Name && occurrence.EventTypeName != type.FullName)
                || JsonSerializer.Deserialize(occurrence.Payload, type, EventStorePayloadSerialization.Options) is not IEventPayload fact
                || !MatchesSource(fact, identity)) return false;

            ProcessEffect expected = Translate(fact, occurrence.SequenceNumber).Single();
            return expected.TargetDomain == identity.TargetDomain && expected.TargetAggregate == identity.TargetAggregate
                && expected.CommandType == submission.CommandType
                && expected.CommandPayload.AsSpan().SequenceEqual(submission.CommandPayload);
        }
        catch (Exception exception) when (exception is JsonException or ArgumentException or InvalidOperationException)
        {
            return false;
        }
    }

    private static bool MatchesSource(IEventPayload fact, EffectIdentity identity) => fact switch
    {
        IWorkTreeEvent tree => identity.SourceDomain == "work-tree" && identity.SourceAggregate == WorkTreeState.Registry
            && WorkTreeState.IsValid(tree) && tree.TenantId.Value == identity.Tenant,
        ChildAdmitted admitted => identity.SourceDomain == "work" && admitted.Sequence > 0
            && admitted.AggregateId == identity.SourceAggregate && admitted.WorkItemId?.Value == identity.SourceAggregate
            && admitted.TenantId?.Value == identity.Tenant && admitted.Admission?.IsValid() == true
            && admitted.Admission.Request.TenantId == admitted.TenantId && admitted.Admission.Request.Parent == admitted.WorkItemId,
        WorkItemCreated created => identity.SourceDomain == "work" && created.Authorization?.Matches(created) == true
            && created.TenantId.Value == identity.Tenant && created.AggregateId == identity.SourceAggregate,
        _ => false,
    };

    /// <summary>Translates a validated source fact using its envelope position for every causal reference.</summary>
    public static IReadOnlyList<ProcessEffect> Translate(IEventPayload payload, long occurrence)
    {
        ArgumentNullException.ThrowIfNull(payload);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(occurrence);
        return payload switch
        {
            ChildRequested request => [Tree("work", request.Request.Parent.Value, new AdmitChild(request.RequestId, request.Request))],
            ChildAdmitted admitted => [Tree("work-tree", "registry", new ReserveWorkTreeEdge(admitted.Admission, occurrence))],
            EdgeReserved reserved => [Tree("work-tree", "registry", new AuthorizeChildCreation(reserved.Admission, occurrence))],
            ChildCreateAuthorized authorized => [Create(authorized.Authorization)],
            WorkItemCreated { Authorization: { } proof } created when proof.Matches(created)
                => [Tree("work-tree", "registry", new AttachWorkTreeEdge(proof, occurrence))],
            EdgeAttached attached => [Bookkeeping(attached.Authorization)],
            EdgeRefused { Reason: "conflict", OriginalDigest: { } original } conflict =>
                [Tree("work", conflict.Parent.Value, new RecordChildConflict(conflict.TenantId, conflict.Parent,
                    conflict.RequestId, original, conflict.RequestDigest))],
            EdgeRefused => [],
            _ => throw new InvalidOperationException("Unsupported work-tree effect source."),
        };
    }

    /// <summary>Maximum command bytes including the command type in the qualified SDK profile.</summary>
    public const int CommandLimit = 256 * 1024;

    // A Registry turn cannot read a held parent. Reserve 256 encoded string bytes for an
    // unknown inherited Unit. Parent admission repeats the exact check with the captured value.
    private static readonly Unit _inheritedBudget = new(new string('x', 256));

    internal static bool FitsIntake(string requestId, ChildRequest request)
        => Fits(requestId, request, request.Unit ?? _inheritedBudget);

    internal static bool FitsConflict(string requestId, ChildRequest request)
    {
        string digest = ChildAdmission.ComputeDigest(requestId, request, null);
        return Fits(Tree("work", request.Parent.Value, new RecordChildConflict(request.TenantId,
            request.Parent, requestId, digest, digest)));
    }

    /// <summary>Sizes the actual commands, reserving the widest future envelope positions and fence.</summary>
    public static bool Fits(string requestId, ChildRequest request, Unit? unit)
    {
        ArgumentNullException.ThrowIfNull(request);
        var admission = new ChildAdmission(requestId, request, unit, ChildAdmission.ComputeDigest(requestId, request, unit));
        // Reservation IDs use the fixed-width SDK effect digest. The value never leaves this sizing pass.
        var proof = new ChildAuthorization(admission, admission.Digest, long.MaxValue);
        return Fits(Tree("work", request.Parent.Value, new AdmitChild(requestId, request)))
            && Fits(Tree("work-tree", "registry", new ReserveWorkTreeEdge(admission, long.MaxValue)))
            && Fits(Tree("work-tree", "registry", new AuthorizeChildCreation(admission, long.MaxValue)))
            && Fits(Create(proof))
            && Fits(Tree("work-tree", "registry", new AttachWorkTreeEdge(proof, long.MaxValue)))
            && Fits(Bookkeeping(proof));
    }

    /// <summary>Uses the same payload plus UTF-8 type accounting as the SDK process runner.</summary>
    public static bool Fits(ProcessEffect effect)
    {
        ArgumentNullException.ThrowIfNull(effect);
        return effect.CommandPayload.Length <= CommandLimit - Encoding.UTF8.GetByteCount(effect.CommandType);
    }

    private static ProcessEffect Tree<T>(string domain, string target, T command)
        => new(EffectKindCatalog.Registry, domain, target, EffectKindCatalog.PrimaryTargetOrdinal,
            typeof(T).Name, JsonSerializer.SerializeToUtf8Bytes(command));

    private static ProcessEffect Create(ChildAuthorization authorization)
    {
        ChildRequest request = authorization.Admission.Request;
        return Tree("work", request.Child.Value, new CreateWorkItem(request.TenantId, request.Child,
            request.Obligation.Description, authorization.Admission.InitialEffort(), request.Schedule,
            new ParentWorkItemReference(request.TenantId, request.Parent), request.ExecutorBinding,
            request.ConversationCorrelationId) { Authorization = authorization });
    }

    private static ProcessEffect Bookkeeping(ChildAuthorization authorization)
    {
        ChildRequest request = authorization.Admission.Request;
        return Tree("work", request.Parent.Value, new SpawnChild(request.TenantId, request.Parent,
            request.Child, request.Obligation.Description, authorization.Admission.InitialEffort(), request.Schedule,
            request.ExecutorBinding, request.ConversationCorrelationId, request.SuspendParentUntilChildCompletes)
            { Authorization = authorization });
    }
}

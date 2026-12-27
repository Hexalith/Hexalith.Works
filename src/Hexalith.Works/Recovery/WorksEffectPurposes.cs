using Hexalith.EventStore.Contracts.Effects;
using Hexalith.Works.Contracts.Commands;

namespace Hexalith.Works.Recovery;

/// <summary>Named, closed delegated Works effect purposes; no caller can select a more privileged purpose.</summary>
internal static class WorksEffectPurposes
{
    /// <summary>The attested Works effect workload.</summary>
    internal const string Workload = "works";

    /// <summary>Restricts each Registry leg to its Platform-owned command, direction and purpose.</summary>
    internal static string ForCommand(EffectIdentity identity, string commandType)
    {
        if (identity.EffectKind != EffectKindCatalog.Registry)
        {
            if (identity.SourceDomain == "work-tree" || identity.TargetDomain == "work-tree"
                || commandType is nameof(AdmitChild) or nameof(RecordChildConflict) or nameof(CreateWorkItem) or nameof(SpawnChild))
                throw new InvalidOperationException("Registry commands require the Registry effect family.");
            return ForKind(identity.EffectKind);
        }
        if (identity.SourceEnvelopeSequence <= 0 || identity.Ordinal != EffectKindCatalog.PrimaryTargetOrdinal)
            throw new InvalidOperationException("Invalid Registry effect occurrence.");
        return (identity.SourceDomain, identity.SourceAggregate, identity.TargetDomain, identity.TargetAggregate, commandType) switch
        {
            ("work", _, "work-tree", "registry", nameof(ReserveWorkTreeEdge)) => "works.registry-reserve",
            ("work-tree", "registry", "work-tree", "registry", nameof(AuthorizeChildCreation)) => "works.registry-authorize",
            ("work-tree", "registry", "work", _, nameof(CreateWorkItem)) => "works.registry-child-create",
            ("work", _, "work-tree", "registry", nameof(AttachWorkTreeEdge)) => "works.registry-attach",
            ("work-tree", "registry", "work", _, nameof(SpawnChild)) => "works.registry-bookkeeping",
            ("work-tree", "registry", "work", _, nameof(RecordChildConflict)) => "works.registry-conflict",
            ("work-tree", "registry", "work", _, nameof(AdmitChild)) => "works.registry-admit",
            _ => throw new InvalidOperationException("Registry command has no authorized Platform purpose."),
        };
    }

    /// <summary>Maps an immutable effect family to its independently authorized purpose.</summary>
    internal static string ForKind(string kind) => kind switch
    {
        EffectKindCatalog.DateResume => "works.date-resume",
        EffectKindCatalog.Expiry => "works.expiry",
        EffectKindCatalog.CascadeCancel => "works.cascade-cancel",
        EffectKindCatalog.CascadeExpire => "works.cascade-expire",
        EffectKindCatalog.ChildCompletionResume => "works.child-completion-resume",
        _ => throw new InvalidOperationException("Works effect family is not authorized."),
    };
}

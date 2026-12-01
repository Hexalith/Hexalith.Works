# Re-Estimate Overrun Migration Runbook

## Purpose and Scope

This runbook governs the coordinated rollout and recovery procedure for overrun-preserving downward
`ReEstimate` semantics (Story 5.3 / AD-17 / G3).

Under the overrun-preserving contract (`WorkItemEffort.ReEstimate`):

- `ReEstimate` replaces only the non-negative `Estimated` target.
- Cumulative `Done`, `Unit`, and `Status` are preserved verbatim — downward re-estimation never
  clamps `Done` down to `Estimated` and never emits `WorkItemCompleted` or reopens closed work.
- `Remaining` is always derived on read as `max(Estimated - Done, 0)` and is never persisted as an
  independent writable truth.
- Historical persisted streams require **zero event rewriting**. The durable polymorphic catalog
  stays frozen at 40 v1 types and existing `WorkItemCreated`, `ProgressReported`, and `ReEstimated`
  event bytes remain valid verbatim.

If an environment previously persisted aggregate snapshots or disposable read models built by a
pre-change build that clamped `Done` to `Estimated` on downward `ReEstimate` (for example,
`Est=10, Done=7 -> ReEstimate(4)` snapshotted as `Est=4, Done=4`), those snapshots and projections
must be invalidated and rebuilt from raw source event streams before resuming normal traffic.

> **Confidentiality invariant:** Never log, export into tickets, or copy `Obligation`, act `Note`,
> or raw event payload text during detection, replay verification, or rebuild triage. Restrict
> diagnostics to tenant id, work item id, sequence numbers, status, and numeric effort fields.

## Reference Evidence

The checked-in pre-change migration fixture at
`tests/Hexalith.Works.IntegrationTests/MigrationFixtures/ReEstimateOverrunPreChangeStream.v1.json`
records:

- A parent (`parent-overrun-001`, `Assigned`, `Est=5`) and child (`work-overrun-001`, `InProgress`,
  `Est=10 -> Done=7 -> ReEstimate(4) -> ReEstimate(10)`).
- A legacy clamped snapshot at sequence 5 (`Estimated=4, Done=4`) that demonstrates why replaying
  tail event 6 (`ReEstimate(10)`) on top of a clamped snapshot silently loses 3 units of progress
  (`Done=4, Remaining=6` instead of `Done=7, Remaining=3`).
- A post-migration overrun snapshot at sequence 5 (`Estimated=4, Done=7, Remaining=0`) proving
  that overrun snapshots rehydrate intact through `WorkItemEventStoreAggregate` and recover
  `Done=7, Remaining=3` when event 6 is applied.

## Pre-Cutover Checklist

1. **Coordinated binary deployment:** Package and deploy write-side (`Hexalith.Works`,
   `Hexalith.Works.Server`, `Hexalith.Works.Contracts`) and read-side (`Hexalith.Works.Projections`)
   builds together. Never run an overrun-preserving writer alongside a clamping reader or
   projection, or vice versa.
2. **Confirm zero schema drift:** Verify no changes to `WorksReadModelKeys.RuntimeFamily`
   (`works-runtime-v3`) or durable event discriminators are required; the migration operates by
   rebuilding into a fresh SDK generation within `works-runtime-v3`.
3. **Confirm maintenance/quiescence window:** Identify tenants containing work items with
   historical `ReEstimated` events (or run across all active Works tenants when exact per-tenant
   scoping is not available).

## Step 1: Detect Clamped Snapshots and Stale Read Models

Detect snapshot clamping and read-model drift at their respective matching stream positions so tail
events after a snapshot never produce false positives:

1. **Snapshot clamping check (at `LastSnapshotSequence`):** For each candidate
   `(TenantId, WorkItemId)` stream in domain `work` that holds a persisted snapshot at
   `LastSnapshotSequence`:
   - Read the raw committed event stream from sequence `1` through `LastSnapshotSequence`
     (bypassing the snapshot).
   - Fold those events (`1..LastSnapshotSequence`) through `WorkItemState.Apply` to compute
     `rawAtSnapshot`.
   - Compare `snapshot.InitialEffort.Done` against `rawAtSnapshot.InitialEffort.Done`. Any stream
     where `snapshot.InitialEffort.Done < rawAtSnapshot.InitialEffort.Done` (typically at a
     `ReEstimated` position where `snapshot.InitialEffort.Done == snapshot.InitialEffort.Estimated`)
     is a **clamped snapshot** requiring raw-stream rehydration.
2. **Read-model parity check (at `CurrentSequence`, across all statuses):** For every work item in
   the tenant — both **active** (`Created`, `Assigned`, `Queued`, `InProgress`, `Suspended`) and
   **terminal** (`Completed`, `Cancelled`, `Rejected`, `Expired`):
   - Fold the full raw committed event stream from sequence `1` through `CurrentSequence` through
     `WorkItemState.Apply` to compute `rawAtHead`.
   - Flag any work item whose persisted read model (`WorkItemRollUp` / `WorkItemView` /
     `WhatsNextItem`) disagrees with `rawAtHead` on `Estimated`, `Done`, `Remaining`, `Unit`, or
     `Status`, or any parent whose `RolledRemaining` reflects negative or clamped child effort.
     Terminal items must be included because historical completed/cancelled/rejected/expired items
     retain `OwnEffort.Done` in `WorkItemRollUp` and `WorkItemView`.

## Step 2: Raw-Stream Rehydration and Snapshot Invalidation

EventStore snapshots are acceleration artifacts; the raw committed event stream is the sole source
of truth.

1. Pause command ingress (or drain actor activations) for affected tenants so no concurrent write
   races with snapshot removal or generation cutover.
2. Delete/invalidate the stale clamped snapshot records for every affected `(TenantId, WorkItemId)`
   in the EventStore actor state store (and evict any in-memory actor activation cache).
3. Do **not** edit, delete, or rewrite any committed event envelopes in the stream.
4. Re-activate or verify rehydration from sequence `1` with `snapshot: null`:
   - Confirm `WorkItemEventStoreAggregate` rehydrates `InitialEffort.Done` from the raw stream
     (e.g., `Est=4, Done=7, Remaining=0` at sequence 5, and `Est=10, Done=7, Remaining=3` at
     sequence 6) while keeping `Status = InProgress` and emitting zero spurious lifecycle events.
5. Once rehydrated on the new binaries, subsequent snapshots taken by EventStore naturally persist
   the overrun-preserving `WorkItemState` (`Done > Estimated` with derived `Remaining = 0`).

## Step 3: Rebuild `works-runtime-v3` Shared Projections (Stage Only)

Drive an authoritative shared-projection rebuild through `WorkItemSharedProjectionRebuildHandler`
for the `works-runtime-v3` family (`WorksReadModelKeys.RuntimeFamily`). Keep write traffic paused
and do not invalidate downstream caches yet (invalidating before `Commit` would allow caches to
repopulate from the old active generation).

1. **Inventory capture (`Begin` / `Accumulate` / `Finalize`, or partitioned capture):**
   - For single-pass tenant rebuilds, submit `Begin` (authoritative inventory fingerprint and
     source high-watermarks), `Accumulate` for every tenant work item from sequence `1` in
     canonical envelope order, and `Finalize`.
   - For large partitioned tenant rebuilds, drive `BeginPart`, `AccumulatePart`, and
     `AccumulateComplete` per partition before `Finalize`.
   - Use `Inspect` and `Verify` as needed to confirm accepted aggregate counts, inventory
     fingerprints, and capture completeness before staging.
   - Ensure parents and descendants are both included in the authoritative tenant inventory so
     roll-up edges (`Parent` / `ChildSpawned`) materialize completely.
2. **Complete staged key set:** `Finalize` produces the full generation plan covering:
   - Per-item roll-ups: `works-runtime-v3:rollup:{id}`
   - Sharded what's-next queue index: root manifest `works-runtime-v3:queue` plus shard documents
     `works-runtime-v3:queue:shards:v{version}:{bucket}:{page}`
   - Sharded pending-date-await index: root manifest `works-runtime-v3:pending-date` plus shard
     documents `works-runtime-v3:pending-date:shards:v{version}:{bucket}:{page}`
   - Parent-child topology: `works-runtime-v3:topology`
   - Paged retained source history: root manifest `works-runtime-v3:history:{id}` plus pages
     `works-runtime-v3:history:{id}:page:{ordinal}`
   - Per-item parking records: `works-runtime-v3:parking:{id}`
3. **`Stage`:** Execute `DomainSharedProjectionRebuildAction.Stage` to write every rebuilt document
   into the new inactive generation (`IsBuilding = true`) without modifying the currently served
   active generation or legacy rollback documents.

If any stream fails validation or a discrepancy is found prior to commit, issue **`Abort`** to
discard the staged generation cleanly with zero impact on served traffic.

## Step 4: Pre-Commit Staged Generation Parity Verification

At quiescence (no in-flight writes and `PendingDeliveryCount == 0`), verify exact parity on the
**staged generation documents directly** before calling `Commit`. Do not call
`GetWorkItemQueryHandler` or `WhatsNextQueryHandler` for this pre-commit check — those query
handlers read only `ActiveGeneration` and continue serving the previous generation until `Commit`.

1. **Raw stream (`1..CurrentSequence`) vs. staged `works-runtime-v3:rollup:{id}`:**
   - For sampled and affected items across both active and terminal statuses:
     - `OwnEffort.Estimated == rawAtHead.InitialEffort.Estimated`
     - `OwnEffort.Done == rawAtHead.InitialEffort.Done`
     - `OwnRemaining.Value == rawAtHead.Remaining` (`max(Estimated - Done, 0)`, never negative;
       `0` for terminal items)
     - `OwnEffort.Unit == rawAtHead.InitialEffort.Unit`
     - `Status == rawAtHead.Status`
     - `Degraded == false` and `ProjectionDiagnostics` is empty for healthy streams.
2. **Staged parent roll-up and sharded queue parity:**
   - For any parent with an overrun active child (`Done > Estimated`), confirm the child
     contributes `0` (non-negative) to `Parent.RolledRemaining`, and when the child's estimate is
     later raised above `Done`, the parent's `RolledRemaining` increases by `Estimated - Done`.
   - Inspect the staged sharded `works-runtime-v3:queue` manifest and shard documents to confirm
     active `InProgress` overrun items are absent from the claimable `Queued`/`Assigned` pool and
     eligible items/parents carry the matching `OwnRemaining`, `RolledRemaining`, and ordering.
3. If any parity check fails, issue **`Abort`** and investigate before retrying.

## Step 5: Atomic Cutover, Cache Invalidation, and Post-Cutover Verification

Execute cutover, cache invalidation, and query verification in this strict order while write
traffic remains paused:

1. **`Commit`:** Execute `DomainSharedProjectionRebuildAction.Commit` on the staged
   `works-runtime-v3` generation. The SDK epoch coordinator atomically advances `ActiveGeneration`
   and fences stale ordinary-writer leases.
2. **Verify `SharedProjectionEpochStatus`:**
   - `IsBuilding == false`
   - `IsAborting == false`
   - `IsDegraded == false`
   - `PendingDeliveryCount == 0`
   - `ActiveGeneration` incremented past the pre-cutover generation.
3. **Invalidate downstream caches:** Immediately after `Commit`, invalidate any downstream response
   caches, API gateway query caches, or client-side read-model caches holding `get-work-item`
   (`WorkItemView`) or `whats-next` (`WhatsNextItem`) payloads for the affected tenants. Performing
   invalidation after `Commit` ensures caches repopulate exclusively from the newly activated
   generation.
4. **Verify serialized query handlers (`get-work-item` and `whats-next`):**
   - Invoke `GetWorkItemQueryHandler` (`get-work-item`) for verified overrun and terminal items and
     confirm the serialized `WorkItemView` matches the raw-stream fold on `Estimated`, `Done`,
     `Remaining`, `Unit`, `Status`, and `LatestAcceptedSourceSequence`, with
     `QueryResult.Metadata.Lifecycle == ProjectionLifecycleState.Current`, `IsDegraded == false`,
     and `WarningCodes == null`.
   - Invoke `WhatsNextQueryHandler` (`whats-next`) and confirm active `InProgress` overrun items do
     not appear in the claimable pool, eligible items and parents of overrun children report exact
     `OwnRemaining`, `RolledRemaining`, `Status`, and ordering, and `QueryResult.Metadata` reports
     `Lifecycle == ProjectionLifecycleState.Current`, `IsDegraded == false`, and
     `WarningCodes == null`.
5. **Reopen command traffic:** Resume write ingress for the tenant and monitor command rejection
   telemetry for unexpected spikes in `WorkItemProgressRejected`, `WorkItemReEstimateRejected`, or
   `WorkItemTransitionRejected` (note that newly enforced 1,000 UTF-16 character act-note bounds on
   `ReportProgress`, `ReEstimate`, and `RescheduleWorkItem` intentionally reject over-limit notes
   without mutating state or logging note text).

## Rollback Considerations

- Because no committed events are rewritten and no durable contracts change, issuing `Abort` before
  `Commit` leaves the previous generation and retained rollback documents untouched.
- After `Commit`, any `WorkItemState` snapshots written with `Done > Estimated` remain valid JSON
  for the overrun-preserving release. Do not roll back to a pre-change clamping binary while
  overrun snapshots or `works-runtime-v3` generations are active without repeating snapshot
  invalidation, projection rebuild, and post-commit cache invalidation for the target release.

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

Works v1.0.0 through v1.0.2 clamped `Done` to `Estimated` on downward `ReEstimate` (introduced in
`1814301`). The fix in `5287e18` first shipped in v2.0.0. Use this procedure if those releases wrote
aggregate snapshots or disposable read models that are still present. For example, a stream with
`Estimated=10, Done=7` followed by `ReEstimate(4)` could have been snapshotted as
`Estimated=4, Done=4`. Clamped snapshots and projections must be rebuilt from raw source streams
before resuming normal traffic.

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

1. **Coordinated binary deployment.** Prepare matching write-side (`Hexalith.Works`,
   `Hexalith.Works.Server`, `Hexalith.Works.Contracts`) and read-side (`Hexalith.Works.Projections`)
   builds for deployment during the quiescence window.
2. **Confirm zero schema drift:** Verify no changes to `WorksReadModelKeys.RuntimeFamily`
   (`works-runtime-v3`) or durable event discriminators are required; the migration operates by
   rebuilding into a fresh SDK generation within `works-runtime-v3`.
3. **Confirm maintenance/quiescence window:** Identify tenants containing work items with
   historical `ReEstimated` events (or run across all active Works tenants when exact per-tenant
   scoping is not available).
4. **Back up and rehearse.** Preserve a matched pre-change fleet, configuration, and point-in-time
   store backup, including raw event streams, aggregate snapshots, and projection state. Restore
   the matched backup into a disposable environment. With writes quiesced there, have the
   EventStore operator identify affected snapshots and demonstrate supported rehydration from
   the complete raw event stream. Rehearse the full rebuild and cutover below. Compare aggregate,
   roll-up, and eligible and ineligible What's Next results at matching positions before the
   downward estimate, after it, and after raising the estimate again. Confirm status, unit, and
   stream positions. Hold production rollout if complete raw replay cannot be demonstrated.

## Step 1: Quiesce Affected Tenants

1. Pause command ingress for affected tenants, including scheduled or delegated commands. Drain
   in-flight commands and their actor activations before deploying the new fleet or recording the
   source heads.
2. Drain projection delivery through the recorded committed stream heads. For SDK tenants,
   verify `PendingDeliveryCount == 0` and record the serving generation and checkpoints. For
   legacy tenants without epoch state, drain the legacy writer and verify its checkpoint evidence
   against those same heads. Record that the serving baseline is legacy. Keep command ingress
   and ordinary projection delivery paused through cutover.
3. Capture the numeric effort, status, and sequences of the serving roll-ups and the results and
   ordering of uncached `GetWorkItemQueryHandler` and `WhatsNextQueryHandler` reads. For SDK queries,
   use an authenticated, non-delegated workload in `Works:Query:PermittedCoordinatorWorkloads`
   with no original actor ID. `WorksQueryPolicy` grants this workload `AllWork`, which allows detail
   reads for items outside the claimable queue, including in-progress and terminal items. Use the
   same authority for Step 6. Capture legacy results through the serving legacy reader when
   applicable. Use the results in Step 5 and retain a matched pre-change backup at the production
   fence for rollback.

## Step 2: Detect Clamped Snapshots and Stale Read Models

Compare snapshots and read models at their respective stream positions.

1. **Snapshot clamping check at `LastSnapshotSequence`.** For each candidate
   `(TenantId, WorkItemId)` stream in domain `work` that holds a persisted snapshot at
   `LastSnapshotSequence`:
   - Read the raw committed event stream from sequence `1` through `LastSnapshotSequence`
     (bypassing the snapshot).
   - Fold those events (`1..LastSnapshotSequence`) through `WorkItemState.Apply` to compute
     `rawAtSnapshot`.
   - When both states have an estimate, compare `snapshot.InitialEffort.Done` against
     `rawAtSnapshot.InitialEffort.Done`. A lower snapshot value identifies a **clamped snapshot**
     requiring raw-stream rehydration. At the downward `ReEstimated` position the clamped
     value typically equals the snapshot estimate.
2. **Read-model parity check at `CurrentSequence`.** For every work item in
   the tenant — both **active** (`Created`, `Assigned`, `Queued`, `InProgress`, `Suspended`) and
   **terminal** (`Completed`, `Cancelled`, `Rejected`, `Expired`):
   - Fold the full raw committed event stream from sequence `1` through `CurrentSequence` through
     `WorkItemState.Apply` to compute `rawAtHead`.
   - Record discrepancies in the serving roll-ups and query results using the field rules below.
     Include terminal items, which retain their estimated and completed effort, and record any
     parent totals affected by clamped child effort.
3. **Possible missed completion.** Identify the earliest historical `ReEstimated` that a clamping
   release could have applied with a new estimate below the raw cumulative `Done` immediately
   before it. For each affected stream that still has an active raw head, replay the full history.
   Use the earliest of that clamping point and any known clamped snapshot sequence as the
   cutoff. After each `ProgressReported` past the cutoff, check whether the raw fold is
   `InProgress` with `Remaining == 0`. Flag the report if the same command outcome lacks
   `WorkItemCompleted`. A later snapshot can include the report and a later upward `ReEstimated`
   can make remaining effort positive again. Record matching items for owner review with their
   identifiers, clamping, snapshot and progress sequences, status, and numeric effort. Leave the
   recorded status in place. Migration never emits `WorkItemCompleted`. While a flagged item stays
   `InProgress` with `Remaining == 0`, its next accepted positive `ReportProgress` emits
   `ProgressReported` followed by `WorkItemCompleted`. The owner resolves the item after cutover:
   complete it with an explicit `CompleteWorkItem`, raise the estimate with `ReEstimate` if work
   remains, or let the next progress report complete it.

Apply these field rules when checking either the serving or staged data against the raw fold:

- `WorkItemRollUp.OwnEffort` matches `rawAtHead.InitialEffort`, including `Estimated`, `Done`,
  and `Unit`, or is null for an unestimated item. Roll-up and detail status match `rawAtHead.Status`.
- `WorkItemRollUp.OwnRemaining` is zero with the effort unit (or null unit if unestimated) for
  terminal items, null for active unestimated items, and `max(Estimated - Done, 0)` with the effort
  unit for active estimated items.
- `WorkItemView.Estimated`, `Done`, `Unit`, and `Remaining` follow the raw effort, or are null
  for unestimated items. An estimated terminal item can still have positive `Remaining`.
- Compare `WhatsNextItem` membership and ordering for eligible `Queued` and `Assigned` items under
  the same query scope. For eligible items, compare `Status`, `OwnRemaining`, and rolled totals
  with the corresponding roll-ups. Parents' rolled totals include their active descendants'
  non-negative remaining effort by unit.

## Step 3: Coordinated Deployment and Raw-Stream Rehydration

EventStore snapshots are acceleration artifacts; the raw committed event stream is the sole source
of truth.

1. Keep the existing read routes on the serving generation and fence old command and projection
   writers. Bring up the prepared writer, reader, and projection builds together behind the
   fence for operator-only replay and staging. Switch production traffic in Step 6.
2. Delete/invalidate the stale clamped snapshot records for every affected `(TenantId, WorkItemId)`
   in the EventStore actor state store (and evict any in-memory actor activation cache).
3. Do **not** edit, delete, or rewrite any committed event envelopes in the stream.
4. Verify rehydration from sequence `1` with `snapshot: null`:
   - Confirm `WorkItemEventStoreAggregate` rehydrates `InitialEffort.Done` from the raw stream
     (e.g., `Est=4, Done=7, Remaining=0` at sequence 5, and `Est=10, Done=7, Remaining=3` at
     sequence 6) while keeping `Status = InProgress` and emitting zero spurious lifecycle events.
5. Once rehydrated on the new binaries, subsequent snapshots taken by EventStore naturally persist
   the overrun-preserving `WorkItemState` (`Done > Estimated` with derived `Remaining = 0`).

## Step 4: Rebuild `works-runtime-v3` Shared Projections (Stage Only)

Use authorized EventStore operator tooling to send individual phase requests to the protected SDK
`POST /project/rebuild/shared/v1` endpoint for the tenant, domain `work`, and family
`works-runtime-v3` (`WorksReadModelKeys.RuntimeFamily`). This invokes
`WorkItemSharedProjectionRebuildHandler`. Use phase control to stop after `Stage` for the
comparison in Step 5. A rebuild operation that also commits cannot provide that checkpoint.
Keep writes paused and retain the downstream caches through staging.

1. **Register the ordinary writer before capture.** Obtain the tenant's `SharedProjectionScope`
   from `WorkItemSharedProjectionRebuildHandler.CreateScope(tenantId)`. Its `RequiredWriters`
   contains `works-runtime-v3-writer`. While ordinary delivery is paused, call
   `SharedProjectionEpochCoordinator.RegisterWriterAsync(scope, handler.OrdinaryWriterId)` from
   the prepared fleet's authorized operator tooling. Registration initializes epoch state for a
   legacy tenant and is idempotent for an SDK tenant with the same writer. Confirm the coordinator
   returns its lease and the scope has no pending delivery or active rebuild before beginning
   capture. Keep legacy reads on the serving legacy route.
2. **Inventory capture (`Begin` / `Accumulate` / `Finalize`, or partitioned capture):**
   - For single-pass tenant rebuilds, submit `Begin` with the authoritative inventory fingerprint
     and source high-watermarks, then `Accumulate` every work item from sequence `1` in canonical
     envelope order.
   - For partitioned rebuilds, submit every `BeginPart` inventory page in order. Send the
     sealed `Begin` with the inventory part count, expected aggregate count, and capture
     inventory fingerprint. Then send each owner's bounded history pages through
     `AccumulatePart` and seal that owner's part count and history fingerprint with
     `AccumulateComplete`.
   - Send `Finalize` with the expected aggregate count and the rolling `InventoryFingerprint`
     from the final accumulation response. Retain the `CaptureInventoryFingerprint` sealed at
     `Begin` for Step 5.
   - Ensure parents and descendants are both included in the authoritative tenant inventory so
     roll-up edges (`Parent` / `ChildSpawned`) materialize completely.
3. **Complete staged key set.** `Finalize` produces the full generation plan covering:
   - Per-item roll-ups: `works-runtime-v3:rollup:{id}`
   - Sharded what's-next queue index: root manifest `works-runtime-v3:queue` plus shard documents
     `works-runtime-v3:queue:shards:v{version}:{bucket}:{page}`
   - Sharded pending-date-await index: root manifest `works-runtime-v3:pending-date` plus shard
     documents `works-runtime-v3:pending-date:shards:v{version}:{bucket}:{page}`
   - Parent-child topology: `works-runtime-v3:topology`
   - Paged retained source history: root manifest `works-runtime-v3:history:{id}` plus pages
     `works-runtime-v3:history:{id}:page:{ordinal}`
   - Per-item parking records: `works-runtime-v3:parking:{id}`
4. **`Stage`.** Execute `DomainSharedProjectionRebuildAction.Stage` to write every rebuilt document
   into the new inactive generation (`IsBuilding = true`) without modifying the currently served
   active generation or legacy rollback documents.

If any stream fails validation, issue **`Abort`** to discard the staged generation.

## Step 5: Compare Serving and Staged Generations at Quiescence

Before `Commit`, confirm the source heads still match the capture in Step 1, no writes are in
flight, and `PendingDeliveryCount == 0`. Send `Inspect` with the same rebuild identity and
`CaptureInventoryFingerprint` sealed at `Begin`. Require `Status == Completed` and
`Phase == Prepared`, and confirm `AcceptedAggregateCount` and `InventoryFingerprint` match
the values sealed at `Finalize`. Require a non-empty `BatchFingerprint` that matches the
`SharedProjectionEpochStatus.StageFingerprint` for the same operation ID. Confirm that
`IsBuilding` is true and the staged `Epoch` differs from `ActiveGeneration`.

Use the scope from Step 4, including `RequiredWriters = ["works-runtime-v3-writer"]`, and read
each logical key with `SharedProjectionEpochCoordinator.ReadGenerationAsync<WorksRuntimeDocument>`
at the staged `Epoch`. Unwrap the returned entry's `Value` with `WorksRuntimeDocument.As<TValue>()`
using the type for that key, such as `WorkItemRollUp` for a roll-up. Compare the staged documents
with the serving results captured at the same heads. Existing SDK reads may be marked stale
during the rebuild, and legacy tenants retain their prior serving route until cutover.

1. **Raw stream and staged roll-ups.** For affected and sampled items across all statuses, apply
   the Step 2 field rules to the staged `works-runtime-v3:rollup:{id}` documents. Check
   `LatestAcceptedSourceSequence` against the latest event envelope accepted by the projection
   at the captured head. Later rejection envelopes can advance `CurrentSequence` without
   advancing that watermark. Healthy streams have `Degraded == false` and empty
   `ProjectionDiagnostics`.
2. **Staged parent roll-up and sharded queue parity.**
   - For any parent with an overrun active child (`Done > Estimated`), confirm the child
     contributes `0` (non-negative) to `Parent.RolledRemaining`, and when the child's estimate is
     later raised above `Done`, the parent's `RolledRemaining` increases by `Estimated - Done`.
   - Inspect the staged sharded `works-runtime-v3:queue` manifest and shard documents to confirm
     active `InProgress` overrun items are absent from the claimable `Queued`/`Assigned` pool and
     eligible items/parents carry the matching `OwnRemaining`, `RolledRemaining`, and ordering.
3. **Serving and staged comparison.** Compare serving roll-ups and detail results with the
   corresponding staged roll-ups, and compare the serving queue membership, order, and effort
   with what the staged queue and roll-ups will serve for the same query scope. Correcting recorded
   clamping can change effort and parent totals. Queue membership and relative order must agree.
   Queue order depends on priority, due date, and work item ID. If the staged data differs from the
   raw fold or the serving comparison has unexplained differences, issue **`Abort`** and
   investigate before retrying.

## Step 6: Atomic Cutover, Cache Invalidation, and Post-Cutover Verification

Keep write traffic paused. Pause query ingress, including cached reads, and drain in-flight
responses from the previous generation before committing.

1. **`Commit`:** Execute `DomainSharedProjectionRebuildAction.Commit` on the staged
   `works-runtime-v3` generation. The SDK epoch coordinator atomically advances `ActiveGeneration`
   and fences stale ordinary-writer leases.
2. **Drain catch-up and run fenced `Verify`.** Keep ordinary delivery paused while draining
   SDK catch-up for the promoted epoch. Call `Verify` on the same rebuild operation and require
   `Committed`. Check `SharedProjectionEpochStatus` for every tenant, including newly initialized
   legacy tenants:
   - `IsBuilding == false`
   - `IsAborting == false`
   - `IsDegraded == false`
   - `PendingDeliveryCount == 0`
   - `ActiveGeneration` equals the verified epoch and, for an existing SDK tenant, advanced
     past its pre-cutover generation.
3. **Switch routes and invalidate downstream caches.** Point production read, command, and
   delivery routes to the new fleet while admission remains paused. Invalidate downstream response
   caches, API gateway query caches, or client-side read-model caches holding `get-work-item`
   (`WorkItemView`) or `whats-next` (`WhatsNextItem`) payloads for the affected tenants. Performing
   invalidation after `Commit` ensures caches repopulate exclusively from the newly activated
   generation.
4. **Verify serialized query handlers (`get-work-item` and `whats-next`):**
   - Use the authenticated coordinator workload with `AllWork` from Step 1 to invoke
     `GetWorkItemQueryHandler` (`get-work-item`) for verified overrun, unestimated, and terminal
     items. Confirm the serialized `WorkItemView` matches the raw-stream fold on
     `Estimated`, `Done`, `Remaining`, `Unit`, and `Status`, and reports the verified
     `LatestAcceptedSourceSequence` from Step 5. Check that `QueryResult.Metadata` reports
     `Lifecycle == ProjectionLifecycleState.Current`, `IsDegraded == false`, and
     `WarningCodes == null`.
   - Invoke `WhatsNextQueryHandler` (`whats-next`) under the same query scope as the serving
     capture and confirm active `InProgress` overrun items do
     not appear in the claimable pool, eligible items and parents of overrun children report exact
     `OwnRemaining`, `RolledRemaining`, `Status`, and ordering, and `QueryResult.Metadata` reports
     `Lifecycle == ProjectionLifecycleState.Current`, `IsDegraded == false`, and
     `WarningCodes == null`.
5. **Reopen traffic.** Resume query ingress, ordinary delivery, and command ingress for the tenant.
   Monitor command rejection telemetry for unexpected spikes in `WorkItemProgressRejected`,
   `WorkItemReEstimateRejected`, or `WorkItemTransitionRejected`. The 1,000 UTF-16 code unit
   limit applies to new notes submitted through `ReportProgress`, `ReEstimate`, and
   `RescheduleWorkItem`.

## Rollback Considerations

- Before promotion, use `Abort` to discard the staged generation. Verify the prior generation
  and retained rollback documents with the ordinary delivery fence still in place. Reads may
  report stale data while the rebuild or abort is in progress.
- After `Commit`, any `WorkItemState` snapshots written with `Done > Estimated` remain valid JSON
  for the overrun-preserving release. Do not roll back to a pre-change clamping binary while
  overrun snapshots or `works-runtime-v3` generations are active without repeating snapshot
  invalidation, projection rebuild, and post-commit cache invalidation for the target release.
  Use the rehearsed, matched fleet/store backup as the rollback baseline and preserve all
  committed event streams.

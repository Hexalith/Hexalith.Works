---
ticket: 1
status: done
type: bugfix
---

# Story 5.1: Make Progress and Event Ordinals Overflow-Safe

Status: done

As a Hexalith maintainer,
I want progress arithmetic and event ordinal allocation to fail safely at their numeric limits,
So that valid work never wraps, partially succeeds, or corrupts durable replay.

## Dependencies and scope

Can start independently of Story 5.4. Covers PRD FR-7 and FR-8 and architecture decision AD-17.

## Acceptance criteria

**Given** an estimated `InProgress` Work Item with positive Remaining
**When** a valid progress delta equals or exceeds Remaining
**Then** Done reaches Estimated without an overflowing addition
**And** `ProgressReported` records the entire submitted delta before `WorkItemCompleted`.

**Given** an `InProgress` item with 7 hours Done whose estimate has been lowered to 4 hours
**When** the executor reports 1 more hour
**Then** the recorded delta is 1, Done stays at 7 and Remaining stays at zero
**And** replay of `ProgressReported` followed by `WorkItemCompleted` reproduces those values and the completed status.

**Given** the process restarts after a lower estimate left a Work Item `InProgress` with zero Remaining
**When** the aggregate recovers
**Then** the recorded Status, Unit, Estimated and Done are restored. Remaining is zero.

**Given** a valid positive progress delta below Remaining
**When** progress is handled
**Then** the delta is added exactly
**And** arithmetic cannot overflow by construction.

**Given** a command requires one success-event ordinal while the current Sequence is `long.MaxValue`
**When** ordinal headroom is preflighted
**Then** handling fails with the AD-17 infrastructure integrity fault (`System.OverflowException`) before result construction
**And** no success event is returned, appended, or published.

**Given** progress would produce both `ProgressReported` and `WorkItemCompleted`
**When** fewer than two event ordinals remain, including current Sequence `long.MaxValue - 1`
**Then** handling fails before constructing either event
**And** no partial result, state mutation, append, or publication occurs.
**And** the same whole-result preflight applies when a spawn also suspends its parent.

**Given** focused numeric-boundary tests
**When** they exercise `decimal.MaxValue`, `long.MaxValue`, and `long.MaxValue - 1`
**Then** saturating progress, exact sub-Remaining progress, one-event exhaustion, and two-event exhaustion produce their specified deterministic outcomes
**And** replay remains unchanged for accepted histories below the limits.

## Implementation tasks

- [ ] Preserve the existing compare-before-add behavior in `WorkItemEffort.Report`. For (Estimated 4, Done 7), reporting 1 records the submitted delta and leaves Done at 7. Replaying the following completion must reproduce the original result.
- [ ] In `WorkItemAggregate`, establish the successful result size before creating payloads. Cover every use of `NextSequence`, including the second event in progress-to-completion and spawn-with-suspension. A domain rejection or no-op allocates zero Works ordinals.
- [ ] Exercise one-event success at max−1 and failure at max. For both two-event paths, prove success at max−2 and failure at max−1. On exhaustion assert `System.OverflowException` at the handler and verify the stream, publication and aggregate state at the dispatch boundary.

## Compatibility and verification

Use the existing maximum-decimal, re-estimation and completion-order cases as regression coverage. Add the missing ordinal boundaries to the unit suite and a dispatch/persistence check for failure before append. The Works payload ordinal and the canonical EventStore envelope position can differ after a rejection. This story owns only the former.

## Source and test entry points

- [WorkItemAggregate.cs](../../../../../src/Hexalith.Works.Server/Aggregates/WorkItemAggregate.cs)
- [WorkItemEffort.cs](../../../../../src/Hexalith.Works.Contracts/ValueObjects/WorkItemEffort.cs)
- [WorkItemEffortTests.cs](../../../../../tests/Hexalith.Works.UnitTests/WorkItemEffortTests.cs)
- [WorkItemProgressTests.cs](../../../../../tests/Hexalith.Works.UnitTests/WorkItemProgressTests.cs)
- [WorkItemProgressContractFlowTests.cs](../../../../../tests/Hexalith.Works.IntegrationTests/WorkItemProgressContractFlowTests.cs)

[Product requirements](../../../prd-works-2026-06-14/prd-works-2026-06-14.md) · [Architecture decisions](../../../architecture-works/architecture-works.md) · [Epic 5 acceptance criteria](../../../archive-v6/epics.md#story-51-make-progress-and-event-ordinals-overflow-safe) · [September handoff and retrospective gates](../../../sprint-change-proposal-2026-09-14/sprint-change-proposal-2026-09-14.md)

## Migrated requirement trace

This maps the original acceptance record to the v7 tree. It does not change delivery status or add acceptance evidence.

- R4 in this epic → R8 (FR-8) in the initiative.

## Original epic acceptance criteria

**Given** an estimated `InProgress` Work Item with positive Remaining
**When** a valid progress delta equals or exceeds Remaining
**Then** Done reaches Estimated without an overflowing addition
**And** `ProgressReported` records the entire submitted delta before `WorkItemCompleted`.

**Given** an `InProgress` item with 7 hours Done whose estimate has been lowered to 4 hours
**When** the executor reports 1 more hour
**Then** the recorded delta is 1, Done stays at 7 and Remaining stays at zero
**And** replay of `ProgressReported` followed by `WorkItemCompleted` reproduces those values and the completed status.

**Given** the process restarts after a lower estimate left a Work Item `InProgress` with zero Remaining
**When** the aggregate recovers
**Then** the recorded Status, Unit, Estimated and Done are restored. Remaining is zero.

**Given** a valid positive progress delta below Remaining
**When** progress is handled
**Then** the delta is added exactly
**And** arithmetic cannot overflow by construction.

**Given** a command requires one success-event ordinal while the current Sequence is `long.MaxValue`
**When** ordinal headroom is preflighted
**Then** handling fails with the AD-17 infrastructure integrity fault (`System.OverflowException`) before result construction
**And** no success event is returned, appended, or published.

**Given** progress would produce both `ProgressReported` and `WorkItemCompleted`
**When** fewer than two event ordinals remain, including current Sequence `long.MaxValue - 1`
**Then** handling fails before constructing either event
**And** no partial result, state mutation, append, or publication occurs.
**And** the same whole-result preflight applies when a spawn also suspends its parent.

**Given** focused numeric-boundary tests
**When** they exercise `decimal.MaxValue`, `long.MaxValue`, and `long.MaxValue - 1`
**Then** saturating progress, exact sub-Remaining progress, one-event exhaustion, and two-event exhaustion produce their specified deterministic outcomes
**And** replay remains unchanged for accepted histories below the limits.

## Prior builds

### spec-5-1-make-progress-and-event-ordinals-overflow-safe.md

Archived original — `_bmad-output/initiative-works/archive-v6/spec-5-1-make-progress-and-event-ordinals-overflow-safe.md`

```yaml
title: 'Story 5.1: Make Progress and Event Ordinals Overflow-Safe'
type: bugfix
created: '2026-12-01'
status: done
baseline_commit: 58f8ae78757bd709d804981c6d73590da400a350
route: dispatch
review_loop_iteration: 0
context:
- '{project-root}/_bmad-output/initiative-works/archive-v6/epic-5-context.md'
```

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

#### Intent

**Problem:** `WorkItemAggregate` uses unchecked `long` addition for Works payload ordinals (`NextSequence` and `sequence + 1` on two-event paths), so `long.MaxValue` and `long.MaxValue - 1` silently wrap to `long.MinValue` or construct a first event before failing. Progress saturation, overrun replay, restart recovery on zero-Remaining active items, and dispatch-boundary exhaustion also lack full boundary test coverage.

**Approach:** Preflight whole-result ordinal headroom (`s <= long.MaxValue - n`, `s = state?.Sequence ?? 0`) in `WorkItemAggregate` before constructing any success event across all 16 handlers, while preserving `WorkItemEffort.Report` compare-before-add saturation and overrun semantics. Add focused unit and in-process EventStore dispatch/persistence boundary tests.

#### Boundaries & Constraints

**Always:**
- Preserve `WorkItemEffort.Report`: `doneDelta >= Remaining` saturates to `Math.Max(Done, Estimated)` without overflowing addition, preserves `Done > Estimated`, and records `ProgressReported.DoneDelta` verbatim.
- Compute the full success event count (`n = 1` or `2`) and preflight `s <= long.MaxValue - n` before constructing the first event in every handler.
- Throw `System.OverflowException` with a static, non-confidential message (no tenant data, IDs, obligations, notes, or payloads) when headroom is exhausted, returning no `DomainResult`.
- Allocate zero Works ordinals on domain rejections and `NoOp` paths so they still succeed at `Sequence == long.MaxValue`.
- Keep all wire contracts, discriminators, `WorkItemState`, and `WorkItemEventStoreAggregate` delegation unchanged.

**Never:**
- Alter `WorkItemEffort.cs` arithmetic or replay for accepted histories below numeric limits.
- Modify `references/Hexalith.EventStore` or couple Works payload ordinals to EventStore envelope `SequenceNumber` after rejections.
- Pull Story 5.2, 5.3, 5.4, or 5.5 scope into this change.

#### I/O & Edge-Case Matrix

| Scenario | Input / State | Expected Output / Behavior | Error Handling |
|----------|--------------|---------------------------|----------------|
| Saturating progress | `InProgress`, `Est=10`, `Done=7`, `ReportProgress(decimal.MaxValue)` | `[ProgressReported(decimal.MaxValue, s+1), WorkItemCompleted(s+2)]`; replay: `Done=10`, `Rem=0`, `Completed` | N/A |
| Sub-Remaining progress | `InProgress`, `Est=decimal.MaxValue`, `Done=7`, `ReportProgress(decimal.MaxValue - 8)` | `[ProgressReported(s+1)]`; exact `Done=decimal.MaxValue - 1`, `Rem=1`, stays `InProgress` | N/A |
| Overrun progress | `InProgress`, `Est=4`, `Done=7`, `ReportProgress(1)` or `decimal.MaxValue` | `[ProgressReported(delta, s+1), WorkItemCompleted(s+2)]`; replay: `Done=7`, `Rem=0`, `Completed` | N/A |
| Restart on zero-Remaining | Replay `Created(8)` → `Assigned` → `Claimed` → `ProgressReported(7)` → `ReEstimated(4)` | Restores `InProgress`, `Unit`, `Est=4`, `Done=7`, `Rem=0`; no lifecycle event emitted | N/A |
| 1-event fit | Any 1-event command (incl. non-completing `ReportProgress`, non-suspending `SpawnChild`) at `s = long.MaxValue - 1` | 1 event with `Sequence = long.MaxValue` | N/A |
| 1-event exhaustion | Any 1-event command at `s = long.MaxValue` | No event constructed, returned, appended, or published | Throws `System.OverflowException` |
| 2-event fit | Completing `ReportProgress` or suspending `SpawnChild` at `s = long.MaxValue - 2` | 2 events with `Sequence = long.MaxValue - 1` and `long.MaxValue` | N/A |
| 2-event exhaustion | Completing `ReportProgress` or suspending `SpawnChild` at `s = long.MaxValue - 1` or `long.MaxValue` | Atomic failure before constructing either event; no partial result, append, or publish | Throws `System.OverflowException` |
| Rejection / NoOp at limit | Rejected command or `NoOp` at `s = long.MaxValue` | `DomainResult.Rejection` or `DomainResult.NoOp`; 0 ordinals consumed | No exception |

</frozen-after-approval>

#### Code Map

- `src/Hexalith.Works.Server/Aggregates/WorkItemAggregate.cs` -- Only production edit. Replace `NextSequence(WorkItemState?)` (L526–527) with `NextSequence(WorkItemState? state, int eventCount = 1)` checking `current <= long.MaxValue - eventCount` and `checked(current + 1)`. In `Handle(SpawnChild)` (L130–157) and `Handle(ReportProgress)` (L311–331), determine `eventCount` (calling `effort.Report(command.DoneDelta)` first in `ReportProgress`) before calling `NextSequence`, and use `checked(sequence + 1)` for the 2nd event.
- `src/Hexalith.Works.Contracts/ValueObjects/WorkItemEffort.cs` -- Already overflow-safe (`L22`, `L31–32`); do not change.
- `src/Hexalith.Works/WorkItemEventStoreAggregate.cs` -- Thin adapter; do not change. `EventStoreAggregate.ProcessAsync` wraps `OverflowException` in `TargetInvocationException`; `WorkItemEventStoreAggregate.Handle` throws `OverflowException` directly; `AggregateActor.ProcessCommandAsync` routes it to `HandleInfrastructureFailureAsync` (`Accepted=false`, `EventCount=0`, zero appends/publishes).
- `src/Hexalith.Works.Contracts/State/WorkItemState.cs` -- `Apply` sets `Sequence = e.Sequence` verbatim; reuse to seed high-sequence states in tests. Do not change.
- `tests/Hexalith.Works.UnitTests/WorkItemEffortTests.cs` -- Existing effort tests; extend boundary coverage.
- `tests/Hexalith.Works.UnitTests/WorkItemProgressTests.cs` -- Existing progress tests; extend `decimal.MaxValue`, overrun, and ordinal boundary coverage.
- `tests/Hexalith.Works.UnitTests/WorkItemSpawnChildTests.cs` -- Existing spawn tests; extend 1-event and 2-event ordinal boundary coverage.
- `tests/Hexalith.Works.UnitTests/WorkItemOrdinalOverflowTests.cs` -- New file (1 type/file) covering all other single-event handlers plus rejection/`NoOp` zero-ordinal paths at `long.MaxValue`.
- `tests/Hexalith.Works.IntegrationTests/WorkItemProgressContractFlowTests.cs` -- Existing round-trip replay tests; extend with restart recovery and overrun replay.
- `tests/Hexalith.Works.IntegrationTests/WorkItemOrdinalOverflowDispatchTests.cs` -- New file reusing `WorkItemClaimPersistenceConflictTests` / `EnvelopeCanonicalSequencingTests` (`AggregateActor`, `InMemoryStateManager`, `EventPersister`, `FakeEventPublisher`) to verify dispatch/persistence failure before append/publish.

#### Tasks & Acceptance

**Execution:**
- [x] `src/Hexalith.Works.Server/Aggregates/WorkItemAggregate.cs` -- Add `NextSequence(state, eventCount)` preflight, reorder `SpawnChild` and `ReportProgress` ahead of event construction, and use `checked` increments -- Prevents wrap and partial-event construction (AD-17).
- [x] `tests/Hexalith.Works.UnitTests/WorkItemEffortTests.cs` -- Add `Done > Estimated` small-delta, `Estimated=decimal.MaxValue`, `Done=decimal.MaxValue`, and `Remaining == 0` tests -- Guards `WorkItemEffort.Report`.
- [x] `tests/Hexalith.Works.UnitTests/WorkItemProgressTests.cs` -- Add `decimal.MaxValue`, overrun completion replay, and 1-event/2-event ordinal boundary tests -- Proves FR-7/FR-8 and AD-17 on `ReportProgress`.
- [x] `tests/Hexalith.Works.UnitTests/WorkItemSpawnChildTests.cs` -- Add 1-event (`max-1`/`max`) and 2-event suspending (`max-2`/`max-1`) ordinal tests -- Proves spawn-with-suspension preflight.
- [x] `tests/Hexalith.Works.UnitTests/WorkItemOrdinalOverflowTests.cs` -- Test all remaining single-event handlers at `max-1`/`max` and rejection/`NoOp` at `max` -- Covers every `NextSequence` call site.
- [x] `tests/Hexalith.Works.IntegrationTests/WorkItemProgressContractFlowTests.cs` -- Add restart-recovery test for `InProgress` with `Remaining == 0` after downward `ReEstimate`, plus overrun and `decimal.MaxValue` replay -- Proves durable replay parity.
- [x] `tests/Hexalith.Works.IntegrationTests/WorkItemOrdinalOverflowDispatchTests.cs` -- Add `WorkItemEventStoreAggregate.ProcessAsync` and `AggregateActor` dispatch tests for 1-event and both 2-event exhaustions -- Proves `OverflowException` faults before append/publish with unchanged committed state.

**Acceptance Criteria:**
- Given an in-process `AggregateActor` hosting a Work Item seeded at `Sequence = long.MaxValue` (1-event command) or `long.MaxValue - 1` (completing `ReportProgress` or suspending `SpawnChild`), when dispatched, then `WorkItemEventStoreAggregate.ProcessAsync` surfaces `OverflowException` (via `TargetInvocationException`), the actor returns `Accepted=false` with `EventCount=0`, zero new events are persisted or published, and stream replay retains the prior state.
- Given all Works test projects built under `TreatWarningsAsErrors=true` (`-c Debug`), when executed, then all existing and new tests pass with zero warnings or skips.

##### Review Findings

- [x] [Review][Patch] Format appended deferred-work entry as `DW-89` with `origin`, `location`, `severity: medium`, `reason`, and `status: open` so `bmad-loop-sweep` recognizes it as an open entry [`_bmad-output/initiative-works/deferred-work.md:2575`]

###### Rejected

- `[acceptance-auditor]` Broad Debug AC #2 unmet while spec marked `done` (`low` — rejected): Pre-existing baseline blockers (`CS0618` warnings, 3 baseline integration failures, 24 explicit tests, checkout drift) were explicitly waived by the human under Option 1b (`Spec Change Log`), no functional AC violation exists, and modifying the spec under review is out of scope.
- `[edge-case-hunter]` Negative `current` (`current < 0`) in `NextSequence` (`false` — rejected): `WorkItemState.Sequence` has a `private set`, initializes to `0`, and `WorkItemAggregate` is the sole writer advancing it monotonically by `+1` with preflight before `long.MaxValue`; `current < 0` is unreachable without externally corrupted storage.
- `[edge-case-hunter]` Non-positive `eventCount` (`eventCount <= 0`) in `NextSequence` (`false` — rejected): `NextSequence` is `private static` and all 16 call sites in `WorkItemAggregate` pass only `1` (default) or `2`; `eventCount <= 0` is unreachable.
- `[blind-hunter]` `NextSequence` lacks `eventCount >= 1` and `current >= 0` guards (`false` — rejected): Duplicate of the two unreachable conditions above (`private static` helper with 16 sites passing `1`/`2`, and `WorkItemState.Sequence` monotonically driven from `0` by `WorkItemAggregate`).
- `[blind-hunter]` Split `eventCount` and `checked(sequence + 1)` in two-event handlers (`false` — rejected): Both `Handle(SpawnChild)` and `Handle(ReportProgress)` derive `eventCount` and the 2-event return branch from the exact same local boolean; no divergence or defect occurs.
- `[blind-hunter]` No new architecture-fitness test added in `Hexalith.Works.ArchitectureTests` (`false` — rejected): `../../../archive-v6/epic-5-context.md` requires architecture-fitness tests to pass under warnings-as-errors (386/386 passed), and neither Story 5.1 nor its frozen spec requests a new source-scanning fitness test for `NextSequence`.
- `[blind-hunter]` `WorkItemOrdinalOverflowDispatchTests` omits non-throwing actor boundary cases (`low` — rejected): Exact-fit 1-event/2-event, rejection, and `NoOp` ordinal boundaries are proven in unit tests, envelope-vs-payload divergence after rejections is already proven in `EnvelopeCanonicalSequencingTests`, and `AggregateActor` exhaustion satisfies AC #1; adding extra actor scenarios adds complexity without an uncovered defect.
- `[blind-hunter]` `WorkItemOrdinalOverflowDispatchTests` omits confidentiality assertions on `FailureReason`/`ErrorMessage` (`false` — rejected): `WorkItemAggregate.NextSequence` throws a static non-confidential message asserted verbatim on line 393, and `AggregateActor` / `DeadLetterMessage.FromException` redact exceptions via `ProtectedDataDiagnosticRedactor.RedactException`; no confidential data can leak.
- `[blind-hunter]` `WorkItemOrdinalOverflowDispatchTests` never calls `WorkItemEventStoreAggregate.Handle` directly and omits 1-event/overrun actor rows (`false` — rejected): `EventStoreAggregate.ProcessAsync` invokes `WorkItemEventStoreAggregate.Handle` via reflection, so observing `TargetInvocationException.InnerException == OverflowException` directly proves `Handle` throws `OverflowException`; 1-event and overrun permutations are covered in unit tests.
- `[blind-hunter]` `WorkItemProgressContractFlowTests` uses `JsonSerializerDefaults.Web`, local `Apply` switch, and omits sub-Remaining JSON / post-restart / projection parity (`false` — rejected): Matches existing file convention, `System.Text.Json` `decimal` precision is identical between default and Web options (`decimal.MaxValue` round-trips on `ProgressReported.DoneDelta`), post-`ReEstimated(4m)` `ReportProgress(1m)` is covered in `CompletingProgressRoundTripsRawDeltaAndPreservesEffort`, and Roll-Up / What's Next projection parity is Story 5.3 scope.
- `[blind-hunter]` `WorkItemOrdinalOverflowTests` uses synthetic `Unknown` seeding, omits `state: null`, does not fold emitted `long.MaxValue` events, and tests 3 rejections (`false` — rejected): `AtSequence` intentionally seeds `Unknown` to test `CreateWorkItem` at the limit, `state: null` (`Sequence == 1`) is covered by creation tests, every `WorkItemState.Apply` overload assigns `Sequence = e.Sequence` without arithmetic, and all rejection paths in `WorkItemAggregate` return before `NextSequence`.
- `[blind-hunter]` `WorkItemEffortTests` and `WorkItemProgressTests` omit `doneDelta == Remaining` at `decimal.MaxValue`, zero-estimate, `ReEstimate(0m)` at `Done = decimal.MaxValue`, and extra overrun/max-decimal ordinal permutations (`false` — rejected): C# `decimal` is symmetric so `0m - decimal.MaxValue` cannot overflow, `doneDelta >= Remaining` avoids addition at exact equality and zero estimates, and `Handle(ReportProgress)` routes all completing cases identically through `eventCount = 2` → `NextSequence(state, 2)`.
- `[blind-hunter]` `WorkItemSpawnChildTests` covers only `InProgress` parents and omits invalid `SpawnChild` rejections at `long.MaxValue - 1`/`long.MaxValue` (`false` — rejected): Every `SpawnChild` validation/rejection check in `WorkItemAggregate.Handle(SpawnChild)` executes strictly before `NextSequence`, and invalid `SpawnChild` at `long.MaxValue` is already covered in `WorkItemOrdinalOverflowTests`.
- `[blind-hunter]` `spec-5-1` contains 6 dead links to gitignored `.artifacts/`, `done` vs `review`, and `644/644` vs `642` (`low` — rejected): The fix edits the spec under review (rejected per review rules); furthermore `642` → `644` reflects pre-patch vs post-patch runs and spec `done` / sprint `review` is the standard pre-review handoff state.

#### Implementation Notes

The shared ordinal check runs only on success paths. Progress and child spawning determine the batch size before the first event constructor. The dispatch regression seeds the Works payload ordinal independently of the three EventStore envelope positions and verifies that the committed stream and replay state survive exhaustion.

#### Spec Change Log

2026-12-01 — Completed all implementation tasks. The broad Debug acceptance criterion remains open on baseline integration failures, warnings, and explicit test exclusions. Story status remains `in-progress`.
2026-12-01 — Completed 3-layer review (`blind-hunter`, `edge-case-hunter`, `verification-gap`), triaged 11 findings (8 rejected, 1 deferred to `../../../deferred-work.md`, 2 test-strengthening patches applied and verified: 644/644 unit tests including 109/109 Story 5.1 focused unit tests, 3/3 property tests, 12/12 Story 5.1 focused integration tests). Halted at `in-review` to escalate pre-existing broad Debug verification blockers (workspace submodule/gitlink drift, `Hexalith.Commons.UniqueIds` duplicate assembly on solution build, and baseline integration failures/warnings).
2026-12-01 — Human approved Option 1b: accepted focused verification with documented pre-existing baseline blockers; marked spec `done` and synced `../../../archive-v6/sprint-status.yaml` to `review` without committing.

#### Review Triage Log

| Layer | Location | Verdict | Route | Evidence |
| --- | --- | --- | --- | --- |
| `edge-case-hunter` | `src/Hexalith.Works.Server/Aggregates/WorkItemAggregate.cs:529-538` | `false` | reject | `NextSequence` is `private static`, and all 16 call sites pass only `1` or `2`; `eventCount <= 0` is unreachable. |
| `blind-hunter` | `src/Hexalith.Works.Server/Aggregates/WorkItemAggregate.cs:529-538` | `false` | reject | All 16 private call sites pass `1` or `2`, and `WorkItemAggregate` is the sole writer advancing `WorkItemState.Sequence` monotonically from `0` by `+1`; neither `eventCount <= 0` nor negative `state.Sequence` is reachable. |
| `blind-hunter` | `tests/Hexalith.Works.IntegrationTests/WorkItemOrdinalOverflowDispatchTests.cs:49-142` | `low` | patch | `CreateActor` discards `InMemoryCommandStatusStore` and `FakeDeadLetterPublisher`, leaving `result.FailureReason`, recorded `CommandStatus`, and dead-letter publication unasserted. Trivial test-only strengthening in the new file. |
| `blind-hunter` | `tests/Hexalith.Works.IntegrationTests/WorkItemOrdinalOverflowDispatchTests.cs:44-152` | `low` | reject | 1-event dispatch exhaustion is covered via `CancelWorkItem`, and 1-event/2-event fit and exhaustion for `ReportProgress` and `SpawnChild` are verified in unit tests; adding extra actor permutations adds complexity without an uncovered defect. |
| `blind-hunter` | `tests/Hexalith.Works.UnitTests/WorkItemOrdinalOverflowTests.cs:24-59,112-118` | `false` | reject | `WorkItemState.Apply` assigns `Sequence = e.Sequence` without arithmetic on every event overload (`long.MaxValue` folding is already exercised in progress, spawn, and `AtSequence`), and `AtSequence` setting `InitialEffort` does not alter `CreateWorkItem` or `ReEstimate` ordinal preflight. |
| `blind-hunter` | `tests/Hexalith.Works.UnitTests/WorkItemOrdinalOverflowTests.cs:24-138` | `false` | reject | `RejectWorkItem(Requeue: true)` and witnessed `ExpireWorkItem` share the single tested `NextSequence(state)` call site in their handlers, and all rejection paths return before calling `NextSequence`. |
| `blind-hunter` | `tests/Hexalith.Works.UnitTests/WorkItemProgressTests.cs:135-150` | `low` | patch | `ProgressWithInsufficientOrdinalsThrowsWithoutChangingState` omits an already-overrun item (`Est=4, Done=7, Rem=0`) with `delta=1m` and `delta=decimal.MaxValue` at `long.MaxValue - 1`. Direct test addition guards the overrun/saturation + 2-event exhaustion interaction. |
| `blind-hunter` | `tests/Hexalith.Works.IntegrationTests/WorkItemProgressContractFlowTests.cs:123-178` | `false` | reject | Restart recovery verifies `Status`, `InitialEffort`, `Remaining`, and `Sequence`; `decimal.MaxValue` JSON round-trip is covered on `ProgressReported.DoneDelta`; upward `ReEstimate` is covered in `WorkItemEffortTests`; `WorkItemState.IsCompletedByRemaining` is an unchanged pre-existing property with zero production callers excluded from Story 5.1. |
| `blind-hunter` | `tests/Hexalith.Works.UnitTests/WorkItemEffortTests.cs:53-95` | `low` | reject | At `doneDelta == Remaining` (`decimal.MaxValue - 7m`), both branches of `WorkItemEffort.Report` yield `decimal.MaxValue` without overflow, and zero-`Remaining` saturation is already tested at `decimal.MaxValue`. |
| `blind-hunter` | `src/Hexalith.Works.Projections/Strategies/WorkItemRollUpProjection.cs:403-411` | `medium` | defer | Verified pre-existing overflow risk: `RemainingBuckets.Add` performs `_byUnit.GetValueOrDefault(unit) + value`, which throws `OverflowException` if active items in the same unit sum past `decimal.MaxValue`. Pre-existing and outside Story 5.1 scope. |
| `blind-hunter` | `tests/Hexalith.Works.IntegrationTests/WorkItemProgressContractFlowTests.cs` and 3 unit test files | `false` | reject | `references/Hexalith.AI.Tools/hexalith-llm-instructions.md:286` requires `PascalCase` test method names; the new tests follow the standard without renaming legacy `snake_case` tests. |

#### Verification

**Commands:**
- `dotnet build Hexalith.Works.slnx -c Debug` -- expected: exit 0, zero warnings/errors.
- `dotnet test --project tests/Hexalith.Works.UnitTests/Hexalith.Works.UnitTests.csproj -c Debug` -- expected: all pass, 0 skipped.
- `dotnet test --project tests/Hexalith.Works.IntegrationTests/Hexalith.Works.IntegrationTests.csproj -c Debug` -- expected: all pass, 0 skipped.
- `dotnet test --project tests/Hexalith.Works.ArchitectureTests/Hexalith.Works.ArchitectureTests.csproj -c Debug` -- expected: all pass, 0 skipped.
- `dotnet test --project tests/Hexalith.Works.PropertyTests/Hexalith.Works.PropertyTests.csproj -c Debug` -- expected: all pass, 0 skipped.

**Matrix audit**

Post-review-patch focused runs passed all 109 unit cases (644/644 full `Hexalith.Works.UnitTests`, 0 warnings, 0 skips), 3/3 `Hexalith.Works.PropertyTests`, and all 12 Story 5.1 integration cases (`WorkItemOrdinalOverflowDispatchTests` + `WorkItemProgressContractFlowTests`, 0 skips). Each matrix row has passing coverage. [Pinned focused integration log](../../../../../.artifacts/story-5-1-verification/pinned-IntegrationTests-story-5-1.log)

| Matrix row | Passing coverage |
| --- | --- |
| Saturating progress | `CompletingProgressPreservesRawDeltaAndSaturatesOnReplay` and `CompletingProgressRoundTripsRawDeltaAndPreservesEffort` |
| Sub-Remaining progress | `ProgressBelowRemainingUsesLastOrdinalAndPreservesExactDoneAtMaximumEstimate` |
| Overrun progress | Both delta cases in `CompletingProgressPreservesRawDeltaAndSaturatesOnReplay` and `CompletingProgressRoundTripsRawDeltaAndPreservesEffort` |
| Restart on zero-Remaining | `RestartReplaysDownwardEstimateWithZeroRemainingAndKeepsItemInProgress` |
| 1-event fit | `SingleEventHandlersUseLastOrdinalAndThrowWhenExhausted`, `ProgressBelowRemainingUsesLastOrdinalAndPreservesExactDoneAtMaximumEstimate`, and `SpawnWithoutSuspensionUsesLastOrdinal` |
| 1-event exhaustion | `SingleEventHandlersUseLastOrdinalAndThrowWhenExhausted`, `ProgressWithInsufficientOrdinalsThrowsWithoutChangingState`, `SpawnWithInsufficientOrdinalsThrowsWithoutChangingParent`, and the `CancelWorkItem` dispatch case |
| 2-event fit | `CompletingProgressUsesBothRemainingOrdinals` and `SpawnWithSuspensionUsesBothRemainingOrdinals` |
| 2-event exhaustion | Progress and spawn exhaustion theories plus both dispatch thresholds for each command |
| Rejection and NoOp at limit | `RejectionsConsumeNoOrdinalAtTheLimit` and the duplicate terminal, resume, and conversation link cases |

**Debug results**

- `run-with-temp dotnet build Hexalith.Works.slnx -c Debug` exited 1 in the working checkout. The first run reported `NETSDK1004` for the missing Commons.UniqueIds assets file. The retry after focused restore reported `CS1704` and `MSB3243` for duplicate Commons.UniqueIds package and project assemblies.
- The documented `python3 scripts/verify-source-debug.py --artifacts-path .artifacts/source-debug` passed in a disposable copy using the Git-pinned dependencies. The solution build reported 17 `CS0618` warnings for existing Aspire `AddProject` calls and zero errors. [Pinned build log](../../../../../.artifacts/story-5-1-verification/command-79.log)
- The ordinary Debug project commands passed 642 unit tests and 3 property tests with zero skips. Architecture passed 385 and failed one checkout-versus-gitlink assertion in the working checkout. All 386 passed with zero skips using the pinned checkout and the standard build layout. [Pinned architecture log](../../../../../.artifacts/story-5-1-verification/pinned-ArchitectureTests-normal-layout.log)
- The ordinary integration command exited 2 with 1,595 passed, 3 failed, and 24 explicit cases excluded by the default runner. The pinned full xUnit run exited 1 with the same counts. [Pinned full integration log](../../../../../.artifacts/story-5-1-verification/pinned-IntegrationTests.log)
- A clean pinned baseline rerun of the two failing methods reproduced all three failures. `ProjectionKeepsRetryAndPlanFactsWithoutPrivateSourcePayloadOrCursors` reported a diagnostic read `InvalidOperationException`. Both rows of `AuthorizedProcessDispositionAuditsBeforeImmediateOrDeferredRevalidation` observed `.Applied == false`. The baseline integration build reproduced all 17 warnings. [Baseline test log](../../../../../.artifacts/story-5-1-verification/baseline-IntegrationTests-failure-control.log) · [Baseline build log](../../../../../.artifacts/story-5-1-verification/baseline-IntegrationTests-build.log)
- `run-with-temp aspire start --non-interactive --isolated --apphost references/Hexalith.Platform/apphost.cs` exited 2 before resource readiness. The host exited 134 because the executing Builds Tooling identity differed from the owned producer.

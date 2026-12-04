---
ticket: 3
status: done
type: bugfix
---

# Story 5.3: Preserve Re-Estimate Overrun and Enforce Bounded Act Notes

Status: done

As a Hexalith maintainer,
I want re-estimation to preserve audited progress and all act notes to follow one bounded policy,
So that planning changes remain truthful, replayable, and safe to diagnose.

## Dependencies and scope

Integrate after Story 5.2. Story 5.4 gates changed durable evidence. Covers PRD FR-3 and FR-7 through FR-9, AD-17 and AD-29.

## Acceptance criteria

**Given** a Work Item whose cumulative Done exceeds a proposed non-negative replacement estimate in the established Unit
**When** `ReEstimate` is accepted from an eligible Status
**Then** the replacement Estimated value is recorded while cumulative Done remains unchanged and Remaining derives as `max(Estimated - Done, 0)`
**And** Unit and Status remain unchanged and no completion or reopen event is emitted.

**Given** accepted re-estimation evidence is consumed by aggregate replay, projection folds, serialized queries, or rebuild
**When** each path reaches quiescence
**Then** every path reports the same Estimated, cumulative Done, Remaining, Unit, and Status
**And** visible `Done > Estimated` overrun is not clamped, hidden, or treated as corruption.

**Given** representative pre-change streams that previously rebuilt with clamped Done
**When** the semantic migration is validated
**Then** checked-in migration fixtures prove the new aggregate and read-side interpretation atomically preserves Done
**And** affected disposable projections are rebuilt with documented snapshot and cache invalidation before rollout.

**Given** the inventory of every currently note-bearing lifecycle and planning command
**When** a note is `null` or contains from zero through 1,000 characters
**Then** the command accepts and preserves the supplied note verbatim when its other rules pass
**And** every inventoried command uses the same common policy.

**Given** any inventoried note contains more than 1,000 characters
**When** its command validator or aggregate handler evaluates it
**Then** the defined domain rejection is returned with no success event or state mutation
**And** logs and ProblemDetails do not echo the submitted note.

**Given** note-bearing durable contracts and tests
**When** compatibility verification runs
**Then** command validators, aggregate handling, catalog samples, golden payloads, and boundary tests all enforce the same limit
**And** any changed durable evidence is introduced only after Story 5.4's catalog-completeness gate is available.

## Implementation tasks

- [x] Reuse the shipped preserve-Done arithmetic. Replay estimate 10, Done 7, then estimates 4 and 10. Compare the live and rebuilt values at each position across aggregate, roll-up and serialized query. Re-estimation alone preserves Unit and Status.
- [x] Inventory command contracts with a Note at the implementation revision. The current commands are `ReportProgress`, `ReEstimate` and `RescheduleWorkItem`. Share admission checks across their validation and handling paths. Exercise null, empty, 1,000 and 1,001 characters, including whitespace. Accepted notes retain their exact text. Refusals carry a bounded reason and exclude the input from diagnostics.
- [x] Provide a representative pre-change replay fixture. Record how to find affected snapshots, rebuild from the original stream when Done was lost, invalidate caches and rebuild the selected projections. Compare the served and rebuilt result at quiescence before switching the deployed readers and writers.

### Review Findings

- [x] [Review][Patch] Runbook Step 4.1 fails on legacy tenants without prior epoch initialization / writer registration (`RegisterWriterAsync` required before `Begin`) [docs/operations/re-estimate-overrun-migration.md:161-164]
- [x] [Review][Patch] Runbook Step 2.3 misses streams whose missed completion was followed by an upward `ReEstimated` [docs/operations/re-estimate-overrun-migration.md:103-109]
- [x] [Review][Patch] Runbook Step 5 gives wrong `ReadGenerationAsync<TValue>` type (`WorksRuntimeDocument` wrapper required) and omits `Inspect` (`CaptureInventoryFingerprint`/`BatchFingerprint`) and `SharedProjectionScope.RequiredWriters` requirements [docs/operations/re-estimate-overrun-migration.md:184-194]
- [x] [Review][Patch] Runbook Steps 1.3 and 6.4 omit the `AllWork` query-authority prerequisite for `GetWorkItemQueryHandler` [docs/operations/re-estimate-overrun-migration.md:75-78,238-249]
- [x] [Review][Patch] `_notePlaceholderName` regex misses lowercase/PascalCase compound note placeholders (`{Notetext}`, `{progressnotevalue}`, `{myNotetext}`) and false-positives on `{noteligible}`/`{notenabled}` [tests/Hexalith.Works.ArchitectureTests/FitnessTests/RuntimeAdapterGovernanceTests.cs:35-36,740-760]
- [x] [Review][Patch] `_logPlaceholder` regex misses dotted or hyphenated structured log placeholders (`{command.Note}`, `{act-note}`) [tests/Hexalith.Works.ArchitectureTests/FitnessTests/RuntimeAdapterGovernanceTests.cs:31-32]
- [x] [Review][Patch] `WorkItemProgressTests` has a vacuous `WorkItemCompleted` assertion (`DoneDelta = 1m` against `8m/0m`) and omits a valid-`Unit` over-limit note row [tests/Hexalith.Works.UnitTests/WorkItemProgressTests.cs:388-422]
- [x] [Review][Patch] Golden-corpus note policy test inspects only exact property `"Note"` instead of matching `Contains("Note", OrdinalIgnoreCase)` [tests/Hexalith.Works.IntegrationTests/SchemaEvolution/SchemaEvolutionGoldenCorpusTests.cs:35-38]
- [x] [Review][Patch] `WorkItemReEstimateRejected` and `WorkItemTransitionRejected` XML summaries omit over-limit act notes [src/Hexalith.Works.Contracts/Events/Rejections/WorkItemReEstimateRejected.cs:8-9]
- [x] [Review][Patch] Newly added `async Task` integration test methods omit `Async` suffix and mix `snake_case` with `PascalCase` [tests/Hexalith.Works.IntegrationTests/WorkItemReEstimateRescheduleContractFlowTests.cs:129,246]

**Rejected:**

- `low` `WorksSdkProtectedHttpTests.cs:77-143` (`ProblemDetails`, `BeginScope`, `IncludePostCommandState`, accepted note) — `src/Hexalith.Works` does not emit `ProblemDetails` (EventStore Gateway owns `DomainRejectionProblemDetails`) and has zero `BeginScope` calls; adding scope-stack tracking to `WorksReminderRecoveryLogCapture` and snapshot-profile wiring for `IncludePostCommandState` adds test-harness complexity for low everyday impact.
- `low` `WorkItemSharedProjectionRebuildHandlerTests.cs:1207-1302` (camelCase, `FoldCatchUpAsync`, `eligibleAssignedItem` detail query, persisted documents) — `WorkItemProjectionEventDecoder` uses case-insensitive `JsonSerializerDefaults.Web`, camelCase historical long-note replay is already tested in `WorkItemReEstimateRescheduleContractFlowTests`, and `WorkItemRollUp`/`WhatsNextItem` structurally have no `Note` property; adding a second catch-up harness adds complexity for low risk.
- `low` `RuntimeAdapterGovernanceTests.cs:763-868` (nested value-object note fields, `WorkItemEventStoreAggregate.ProcessAsync`) — `ArchitectureTests` is intentionally kernel-pure (`ProcessAsync` is covered in `IntegrationTests`), no command carries a nested note object, and recursive reflection with cycle detection exceeds a direct fix.
- `false` `WorkItemAggregate.cs:307,371,414` (null-guard ordering) — evaluating `WorkItemLifecycle.Decide` before note and payload validation on `ReportProgress`, `ReEstimate`, and `RescheduleWorkItem` is explicitly required by the frozen Story 5.3 spec and already documented in `docs/lifecycle-transition-matrix.md`; the other four handlers are pre-existing and out of scope.
- `spec-edit` `spec-5-3-preserve-re-estimate-overrun-and-enforce-bounded-act-notes.md:5,8,54,59-60,183` — rejected because the fix edits the spec under review.

## Compatibility and verification

The November re-estimation fix already preserves Done in the aggregate and roll-up test. Its presence alone does not qualify a snapshot migration or note enforcement. Read existing event payloads, including historical long notes. Introducing the future correction, reopen or handoff commands is outside this story.

The ten follow-up review patches passed the Debug source solution build and all selected tests. The build reported 17 existing Aspire obsolescence warnings. Unit tests (760), architecture tests (438), property tests (3), and focused integration tests (84) passed with zero skips.

## Source and test entry points

- [WorkItemEffort.cs](../../../../../src/Hexalith.Works.Contracts/ValueObjects/WorkItemEffort.cs)
- [Commands](../../../../../src/Hexalith.Works.Contracts/Commands)
- [WorkItemState.cs](../../../../../src/Hexalith.Works.Contracts/State/WorkItemState.cs)
- [WorkItemAggregate.cs](../../../../../src/Hexalith.Works.Server/Aggregates/WorkItemAggregate.cs)
- [WorkItemRollUpProjection.cs](../../../../../src/Hexalith.Works.Projections/Strategies/WorkItemRollUpProjection.cs)
- [WorkItemReEstimateTests.cs](../../../../../tests/Hexalith.Works.UnitTests/WorkItemReEstimateTests.cs)
- [WorkItemReEstimateRescheduleContractFlowTests.cs](../../../../../tests/Hexalith.Works.IntegrationTests/WorkItemReEstimateRescheduleContractFlowTests.cs)
- [WorkItemSharedProjectionRebuildHandlerTests.cs](../../../../../tests/Hexalith.Works.IntegrationTests/WorkItemSharedProjectionRebuildHandlerTests.cs)

[Product requirements](../../../prd-works-2026-06-14/prd-works-2026-06-14.md) · [Architecture decisions](../../../architecture-works/architecture-works.md) · [Epic 5 acceptance criteria](../../../archive-v6/epics.md#story-53-preserve-re-estimate-overrun-and-enforce-bounded-act-notes) · [September handoff and retrospective gates](../../../sprint-change-proposal-2026-09-14/sprint-change-proposal-2026-09-14.md)

## Migrated requirement trace

This maps the original acceptance record to the v7 tree. It does not change delivery status or add acceptance evidence.

- R3 in this epic → R7 (FR-7) in the initiative.
- R5 in this epic → R9 (FR-9) in the initiative.

## Original epic acceptance criteria

**Given** a Work Item whose cumulative Done exceeds a proposed non-negative replacement estimate in the established Unit
**When** `ReEstimate` is accepted from an eligible Status
**Then** the replacement Estimated value is recorded while cumulative Done remains unchanged and Remaining derives as `max(Estimated - Done, 0)`
**And** Unit and Status remain unchanged and no completion or reopen event is emitted.

**Given** accepted re-estimation evidence is consumed by aggregate replay, projection folds, serialized queries, or rebuild
**When** each path reaches quiescence
**Then** every path reports the same Estimated, cumulative Done, Remaining, Unit, and Status
**And** visible `Done > Estimated` overrun is not clamped, hidden, or treated as corruption.

**Given** representative pre-change streams that previously rebuilt with clamped Done
**When** the semantic migration is validated
**Then** checked-in migration fixtures prove the new aggregate and read-side interpretation atomically preserves Done
**And** affected disposable projections are rebuilt with documented snapshot and cache invalidation before rollout.

**Given** the inventory of every currently note-bearing lifecycle and planning command
**When** a note is `null` or contains from zero through 1,000 characters
**Then** the command accepts and preserves the supplied note verbatim when its other rules pass
**And** every inventoried command uses the same common policy.

**Given** any inventoried note contains more than 1,000 characters
**When** its command validator or aggregate handler evaluates it
**Then** the defined domain rejection is returned with no success event or state mutation
**And** logs and ProblemDetails do not echo the submitted note.

**Given** note-bearing durable contracts and tests
**When** compatibility verification runs
**Then** command validators, aggregate handling, catalog samples, golden payloads, and boundary tests all enforce the same limit
**And** any changed durable evidence is introduced only after Story 5.4's catalog-completeness gate is available.

## Prior builds

### spec-5-3-preserve-re-estimate-overrun-and-enforce-bounded-act-notes.md

Archived original — `_bmad-output/initiative-works/archive-v6/spec-5-3-preserve-re-estimate-overrun-and-enforce-bounded-act-notes.md`

```yaml
title: 'Story 5.3: Preserve Re-Estimate Overrun and Enforce Bounded Act Notes'
type: feature
created: '2026-12-01'
status: done
baseline_commit: f70a521b3e7220c9d984951316f067e0333dedef
route: dispatch
review_loop_iteration: 0
context:
- '{project-root}/_bmad-output/initiative-works/archive-v6/epic-5-context.md'
```

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

#### Intent

**Problem:** Downward `ReEstimate` already preserves `Done` in `WorkItemEffort`, but lacks checked-in pre-change migration fixtures, full aggregate/projection/serialized-query/rebuild parity proofs, and a rollout runbook; meanwhile, all three note-bearing commands (`ReportProgress`, `ReEstimate`, `RescheduleWorkItem`) accept unbounded notes with no shared admission policy or `{Note` log-placeholder guard.

**Approach:** Enforce one shared pure act-note policy (`null` or `0..1,000` chars verbatim) across all note-bearing commands using existing v1 rejection types (zero durable schema expansion), preserve historical long-note replay, tighten logging-redaction architecture guards, and ship checked-in pre-change re-estimation migration fixtures, end-to-end parity tests, and an operator rollout runbook.

#### Boundaries & Constraints

**Always:**
- Enforce one shared pure act-note policy (`null` or `note.Length <= 1_000`, no trimming) across all note-bearing commands (`ReportProgress`, `ReEstimate`, `RescheduleWorkItem`), preserving accepted notes verbatim.
- Reject `note.Length > 1_000` by reusing existing v1 rejection events (keeping the durable catalog at 40 with zero golden changes): `ReportProgress` → `WorkItemProgressRejected(tenant, item, WorkItemActNotePolicy.TooLongReason)`, `ReEstimate` → `WorkItemReEstimateRejected(tenant, item, WorkItemActNotePolicy.TooLongReason)`, and `RescheduleWorkItem` → `WorkItemTransitionRejected(tenant, item, from, outcome.AttemptedAct)`. Emit zero success events, mutate zero state, consume zero Works payload ordinals, and never echo the submitted note in rejection reasons, logs, or `ProblemDetails`.
- Evaluate `WorkItemLifecycle.Decide` before note and payload validation on all three commands.
- Keep deserialization and replay (`ProgressReported`, `ReEstimated`, `WorkItemRescheduled`) tolerant of historical notes `> 1,000` chars; never validate note length in `WorkItemState.Apply`, decoders, or projections.
- Preserve `WorkItemEffort.ReEstimate` (`Done`, `Unit`, `Status` unchanged; `Remaining = max(Estimated - Done, 0)`; no completion/reopen event) and prove live/rebuild/query parity at every step of `10 -> Done 7 -> ReEstimate 4 -> ReEstimate 10`.
- Keep kernel projects pure (`Server -> Contracts` inward-only, no logging/IO/clocks/EventStore runtime), one C# type per file, XML docs, and `TreatWarningsAsErrors=true`.

**Never:**
- Alter existing command/event shapes, `Deconstruct` signatures, frozen discriminators, catalog count (40), or existing `Golden/*.v1.json` / `EventPersisterGolden/*.v1.json` bytes.
- Turn `string? Note` into a throwing contract value object or reject historical long notes on replay.
- Add `CorrectProgress`, `WorkItemReopened`, `HandoffWorkItem`, new rejection types, Story 5.4 completeness rewrite, or Story 5.5 Obligation bounds.
- Clamp `Done` on downward `ReEstimate` or change `WorkItemProjectionBoundarySanitizer` / `WorksReadModelKeys` versions.

#### I/O & Edge-Case Matrix

| Scenario | Input / State | Expected Output / Behavior | Error Handling |
|----------|--------------|---------------------------|----------------|
| Overrun & restore | `Est=10, Done=7` (`InProgress`) → `ReEstimate(4)` → `ReEstimate(10)` | `4/7/Rem=0` then `10/7/Rem=3`, `InProgress`; live & rebuilt aggregate, Roll-Up, What's Next, serialized queries match | N/A |
| Overrun child roll-up | Parent + child `Est=4, Done=7` → child `ReEstimate(10)` | Child `OwnEffort.Done=7`, `OwnRemaining=0`; parent `RolledRemaining` adds `0` (non-negative), then `+3` | N/A |
| Pre-change snapshot vs replay | Checked-in stream (`10/7 -> 4 -> 10`) vs clamped snapshot (`4/4`) | Raw-stream replay recovers `Done=7, Rem=3`; post-migration overrun snapshot (`4/7`) rehydrates intact | N/A |
| Valid act note | 3 commands with `null`, `""`, `"   "`, 1,000 chars (incl. whitespace) | Accepted when other rules pass; emitted event preserves `Note` verbatim | N/A |
| Over-limit act note | `ReportProgress` / `ReEstimate` / `RescheduleWorkItem` with 1,001 chars (plain/whitespace) on eligible state | 0 success events, 0 state/ordinal change; submitted note absent from rejection/logs/diagnostics | `WorkItemProgressRejected(TooLongReason)` / `WorkItemReEstimateRejected(TooLongReason)` / `WorkItemTransitionRejected(from, "RescheduleWorkItem")` |
| Status precedence | Terminal/`Unknown` (or non-`InProgress` `ReportProgress`) + 1,001-char note | Lifecycle rejection takes precedence | `WorkItemTransitionRejected(from, act)` |
| Historical long note | Persisted `ProgressReported`, `ReEstimated`, `WorkItemRescheduled` with 1,001+ char `Note` | Decoders, `WorkItemState.Apply`, projections, rebuild succeed verbatim | N/A |

</frozen-after-approval>

#### Code Map

- `src/Hexalith.Works.Contracts/ValueObjects/WorkItemActNotePolicy.cs` (new) -- Shared pure policy (`MaxLength = 1_000`, `TooLongReason`, `IsValid`, `TryValidate`), mirroring `WorkItemExpirySchedule.cs`.
- `src/Hexalith.Works.Server/Aggregates/WorkItemAggregate.cs` (L289-416, L599-603) -- Enforce `WorkItemActNotePolicy` in `ReportProgress`, `ReEstimate`, `RescheduleWorkItem` right after `WorkItemLifecycle.Decide`, mapping refusals to `WorkItemProgressRejected`, `WorkItemReEstimateRejected`, and `WorkItemTransitionRejected(from, outcome.AttemptedAct)`.
- `docs/lifecycle-transition-matrix.md` (L117-184) -- Document bounded act-note refusal rules in Progress/Re-estimate/Reschedule prose (keep parsed tables 1:1 with `WorkItemLifecycle`).
- `docs/operations/re-estimate-overrun-migration.md` (new) -- Runbook: detecting clamped snapshots, raw-stream rehydration, cache invalidation, `works-runtime-v3` rebuild, quiescence parity check, atomic cutover.
- `tests/Hexalith.Works.ArchitectureTests/FitnessTests/RuntimeAdapterGovernanceTests.cs` (L688-698) -- Add `"{Note"` to `forbiddenLogPlaceholders`; add reflection guard pinning note-bearing commands to `{ReportProgress, ReEstimate, RescheduleWorkItem}`.
- `tests/Hexalith.Works.IntegrationTests/MigrationFixtures/ReEstimateOverrunPreChangeStream.v1.json` (new) -- Pre-change stream (`10/7 -> 4 -> 10`) + legacy clamped snapshot fixture.
- `tests/Hexalith.Works.UnitTests/{WorkItemActNotePolicyTests.cs (new), WorkItemProgressTests.cs, WorkItemReEstimateTests.cs, WorkItemRescheduleTests.cs, WorkItemRollUpProjectionTests.cs, WhatsNextQueueProjectionTests.cs}` -- Note boundary/precedence/no-echo tests, overrun child roll-up, What's Next overrun.
- `tests/Hexalith.Works.IntegrationTests/{WorkItemReEstimateRescheduleContractFlowTests.cs, WorkItemSharedProjectionRebuildHandlerTests.cs}` -- Overrun round-trip, >1,000-char historical note replay, snapshot rehydration vs raw replay, live/rebuild/query parity (`GetWorkItemQueryHandler`, `WhatsNextQueryHandler`).
- Do not change: existing `Golden/*.v1.json`, `EventPersisterGolden/*.v1.json`, `WorkItemV1Catalog.cs` (count stays 40), `WorkItemEffort.cs`, `WorkItemLifecycle.cs`, `WorkItemEventStoreAggregate.cs`, `WorksReadModelKeys.cs`, `WorkItemProjectionBoundarySanitizer.cs`.

#### Tasks & Acceptance

**Execution:**
- [x] `src/Hexalith.Works.Contracts/ValueObjects/WorkItemActNotePolicy.cs` -- Add pure shared policy (`MaxLength = 1_000`, `TooLongReason`, `IsValid`, `TryValidate`) -- Single source of truth for admission/tests.
- [x] `src/Hexalith.Works.Server/Aggregates/WorkItemAggregate.cs` -- Enforce `WorkItemActNotePolicy` after `WorkItemLifecycle.Decide` in `ReportProgress`, `ReEstimate`, and `RescheduleWorkItem` using existing v1 rejection types -- Uniform bounded-note refusal with zero catalog expansion, mutation, or echoing.
- [x] `docs/lifecycle-transition-matrix.md`, `docs/operations/re-estimate-overrun-migration.md` -- Update prose refusal notes and author re-estimate migration runbook -- Satisfies AD-17/G3 rollout guidance without breaking matrix parser.
- [x] `tests/Hexalith.Works.ArchitectureTests/FitnessTests/RuntimeAdapterGovernanceTests.cs` -- Guard `"{Note"` log placeholder and pin note-bearing command inventory via reflection -- Prevents unguarded note commands or note logging.
- [x] `tests/Hexalith.Works.UnitTests/WorkItemActNotePolicyTests.cs`, `WorkItemProgressTests.cs`, `WorkItemReEstimateTests.cs`, `WorkItemRescheduleTests.cs` -- Test `null`/`""`/whitespace/1,000/1,001, status precedence, 0 ordinals, no note echoing -- Proves shared policy across all 3 commands.
- [x] `tests/Hexalith.Works.UnitTests/WorkItemRollUpProjectionTests.cs`, `WhatsNextQueueProjectionTests.cs` -- Add overrun child roll-up and What's Next overrun/restore tests -- Closes projection unit gaps.
- [x] `tests/Hexalith.Works.IntegrationTests/MigrationFixtures/ReEstimateOverrunPreChangeStream.v1.json`, `WorkItemReEstimateRescheduleContractFlowTests.cs`, `WorkItemSharedProjectionRebuildHandlerTests.cs` -- Add migration fixture, snapshot-vs-replay contrast, full live/rebuild/serialized-query parity, and historical >1,000-char note replay -- Proves AD-17/G3 migration & backward compatibility.

**Acceptance Criteria:**
- Given unit, architecture, property, and targeted integration suites (`-c Debug`, `TreatWarningsAsErrors=true`), when run, then all pass with 0 new warnings and 0 skips.
- Given every `Hexalith.Works.Contracts` command with a `Note` property, when reflected by the architecture test, then the set equals `{ReportProgress, ReEstimate, RescheduleWorkItem}` and all enforce `WorkItemActNotePolicy`.
- Given the checked-in pre-change stream at each position (`10/7`, `4/7`, `10/7`), when evaluated through live replay, `WorkItemSharedProjectionRebuildHandler`, and `GetWorkItemQueryHandler`, then the child has identical `Estimated`, `Done`, `Remaining`, `Unit`, and `Status`. Live and rebuilt `WhatsNextQueryHandler` results exclude the in-progress child and agree on the eligible parent's own remaining effort, rolled remaining effort, and status.

##### Review Findings

Code review of commit `2604069` (2026-12-01; Blind Hunter, Edge Case Hunter, Verification Gap, Acceptance Auditor).

- [x] [Review][Patch] Runbook does not flag items whose completion was missed while a clamped snapshot was live [docs/operations/re-estimate-overrun-migration.md:58-81] — An affected stream that received a `ReportProgress` large enough to complete from raw `Done` emitted only `ProgressReported` (fixture section 1). After rehydration the item is `InProgress` with `Remaining == 0`, a legal state nothing completes. Decision (2026-12-01): flag only — list active items with raw `Remaining == 0` and a `ProgressReported` after the clamped snapshot sequence for owner review; never auto-complete.
- [x] [Review][Patch] Runbook parity predicate contradicts read-model semantics for terminal and unestimated items [docs/operations/re-estimate-overrun-migration.md:72-81,141-149] — Roll-up `ToOwnRemaining` returns `0` for terminal nodes and `null` when `OwnEffort` is null, while `rawAtHead.Remaining` is `max(Estimated - Done, 0)` regardless of status (and `WorkItemView.Remaining` follows the raw value). A `Cancelled` 10/3 item fails Step 4.1 and is flagged in Step 1.2, and `OwnRemaining.Value` is undefined for unestimated items.
- [x] [Review][Patch] Runbook deploys and detects before pausing ingress, and never compares served versus rebuilt before cutover [docs/operations/re-estimate-overrun-migration.md:45-48,87-89,136-139] — Ingress pauses only at Step 2.1, so commands keep being decided on clamped snapshots after deployment and detection; story task 3 requires comparing the served and rebuilt results at quiescence before switching readers and writers, but the runbook only compares raw versus staged and then queries after `Commit`.
- [x] [Review][Patch] Runbook does not name the releases that clamped `Done` [docs/operations/re-estimate-overrun-migration.md:19-22] — Clamping shipped in v1.0.0–v1.0.2 (from `1814301`) and was removed by `5287e18`, first released in v2.0.0; operators cannot tell whether the migration applies.
- [x] [Review][Patch] Note-placeholder regex matches non-template text [tests/Hexalith.Works.ArchitectureTests/FitnessTests/RuntimeAdapterGovernanceTests.cs:717] — `\{[@$]?[^}\r\n]*Note` with `IgnoreCase` runs over whole host files and matches `{NotEligible…}`, `new { Notes = … }`, or JSON text, so harmless future host code fails the gate. Restrict it to placeholder-shaped tokens.
- [x] [Review][Patch] No test ties catalog samples and golden notes to `WorkItemActNotePolicy` [tests/Hexalith.Works.IntegrationTests/WorkItemV1Catalog.cs:61-63,78-80] — Story AC 6 requires catalog samples and golden payloads to enforce the same limit; current notes comply only by chance.
- [x] [Review][Patch] Clamped-snapshot contrast does not prove the lost progress [tests/Hexalith.Works.IntegrationTests/WorkItemReEstimateRescheduleContractFlowTests.cs:279-291] — Section 1 asserts only a single `ProgressReported`; it never shows the clamped rehydration yields `Done=4, Remaining=6` (or that the event is sequence 7).
- [x] [Review][Patch] camelCase historical long-note bytes never pass through `WorksRecoveryEventDecoder` [tests/Hexalith.Works.IntegrationTests/WorkItemReEstimateRescheduleContractFlowTests.cs:140-160] — The comment claims both encodings replay through the production decoder, but only the PascalCase bytes are decoded.
- [x] [Review][Defer] Over-limit notes are fully deserialized before the aggregate rejects them [src/Hexalith.Works.Server/Aggregates/WorkItemAggregate.cs:303,367,410] — deferred: pre-existing; notes were unbounded before this story and transport/request size caps belong to the host and Platform boundary (DW-90).
- [x] [Review][Defer] Runbook detection and snapshot invalidation have no executable tooling [docs/operations/re-estimate-overrun-migration.md:58-99] — deferred: only environments that ran v1.0.0–v1.0.2 with snapshots need it; build tooling when such an environment is identified (DW-91).
- [x] [Review][Defer] Note-bearing command contracts carry no XML documentation of the 1,000-character limit [src/Hexalith.Works.Contracts/Commands/ReportProgress.cs:7] — deferred: pre-existing; these command records have no XML documentation at all, and caller-facing schemas arrive with McpCli enrollment (DW-92).

**Rejected:**

- `low` Story, spec, and sprint status disagree (`backlog` / `done` / `review`) — the fix edits the spec and tracking artifacts; this review sets the sprint status.
- `low` Spec Verification section expects 0 warnings and omits `check.py` — the fix edits the spec under review.
- `low` Review Triage Log has no `verification-gap` rows — the fix edits the spec under review.
- `low` `CHANGELOG.md` lacks an entry — Stories 5.1 and 5.2 did not maintain it either; release notes derive from the `feat` Conventional Commit.
- `low` Over-limit `RescheduleWorkItem` refusal is indistinguishable from other reschedule refusals — the frozen spec chose `WorkItemTransitionRejected` and forbids new rejection types; changing it means renegotiating the spec.
- `false` Re-run detection after pausing ingress — once the new binaries run, no new clamping occurs; any later snapshot can only descend from an already-flagged stream, whose snapshot records Step 2 deletes.
- `low` Rollback after `Commit` is undocumented — whether the SDK can re-activate a prior generation is unverified, and the runbook already forbids rolling back to a clamping binary without repeating the procedure.
- `low` Runbook has no documentation guard test and no inbound link — adding a new governance test class is more than a direct correction for a rarely used runbook.
- `false` Architecture guard is weak (`ShouldContain(nameof(...))`, name-based inventory) — the same test dispatches every inventoried command and asserts acceptance at 1,000 and rejection at 1,001; the inventory matches the spec's definition of a note-bearing command.
- `false` `TooLongReason` says "characters" while counting UTF-16 units — consistent with the spec's "1,000 characters" and the policy's documented UTF-16 definition; a `const` cannot interpolate `MaxLength`.
- `false` Rebuild parity bypasses the production decoder — the rebuild handler decodes the DTO bytes itself; the test helper feeds only the live side, using production `EventStorePayloadSerialization.Options`.
- `low` Precedence between note and other payload refusals is untested — all paths emit the same rejection type and only `Reason` differs.
- `low` What's Next unit test feeds `ProgressReported` to a `Queued` item — no named harm; projections must fold arbitrary delivery deterministically.
- `low` What's Next does not report `Estimated`/`Done` as the spec AC states — `WhatsNextItem` has no such fields and progressed items cannot re-enter the pool; fixing the wording edits the spec.

##### Review Findings (code review, 2026-12-01 18:45)

- [x] [Review][Patch] Over-limit note precedence over other payload refusals is unpinned: the lifecycle matrix promises `TooLongReason` unconditionally, yet every test pairs the over-limit note with an otherwise valid payload. Add rows for `ReportProgress` (`DoneDelta = 0`, unestimated item, mismatched non-null unit) and `ReEstimate` (`Estimated = -1`, mismatched non-null unit) asserting `TooLongReason` [tests/Hexalith.Works.UnitTests/WorkItemProgressTests.cs:415, tests/Hexalith.Works.UnitTests/WorkItemReEstimateTests.cs:415]
- [x] [Review][Patch] Raw-stream rehydration through `DomainStateReplay` is never asserted to equal `Done=7, Remaining=3` before `clampedProgress` is applied (I/O row "Pre-change snapshot vs replay"); completion at sequence 8 only proves `Done >= 7` [tests/Hexalith.Works.IntegrationTests/WorkItemReEstimateRescheduleContractFlowTests.cs:308]
- [x] [Review][Patch] `WorkItemTransitionRejected` summary now enumerates refusal causes (status, reschedule note) but omits the reschedule expiry-witness refusal it also carries [src/Hexalith.Works.Contracts/Events/Rejections/WorkItemTransitionRejected.cs:8-9]
- [x] [Review][Patch] Catalog-sample note check uses exact property `Note` while the golden and inventory guards use `Contains("Note", OrdinalIgnoreCase)`, so a future `ActNote` sample escapes the shared-policy check [tests/Hexalith.Works.IntegrationTests/SchemaEvolution/SchemaEvolutionGoldenCorpusTests.cs:35-37]
- [x] [Review][Patch] Note-bearing command inventory filters on `type.IsPublic`, which excludes nested public command types; use `type.IsPublic || type.IsNestedPublic` [tests/Hexalith.Works.ArchitectureTests/FitnessTests/RuntimeAdapterGovernanceTests.cs:782]
- [x] [Review][Patch] Runbook "Possible missed completion" records items for owner review but does not tell the owner that the next positive `ReportProgress` on an `InProgress`, `Remaining == 0` item completes it, nor how to resolve a flagged item [docs/operations/re-estimate-overrun-migration.md:107-116]
- [x] [Review][Defer] Destructured `{@Command}` / `{@Payload}` log placeholders evade the case-insensitive `"{Command"` / `"{Payload"` substring guard and would leak notes without matching the note-name regex [tests/Hexalith.Works.ArchitectureTests/FitnessTests/RuntimeAdapterGovernanceTests.cs:705-720] — deferred: pre-existing `forbiddenLogPlaceholders` guard not introduced by this story (DW-93).

All six patches were applied. The Debug builds of the unit, architecture, and integration test projects passed with 0 errors; the integration project kept its 17 existing Aspire `CS0618` warnings. Unit 766/766, architecture 438/438, focused integration 79/79 (five classes), and `OverLimitActNotesReturnBoundedRejectionsWithoutExposingNotesAsync` 1/1 passed with zero skips.

**Rejected:**

- `low` Over-limit `RescheduleWorkItem` refusal carries no reason (edge-case-hunter, blind-hunter) — the frozen spec mandates `WorkItemTransitionRejected(from, outcome.AttemptedAct)` and forbids new rejection types; the fix edits the spec.
- `low` Note-name regex false positives on mid-segment `{IsNotEligible}`, `{CannotEdit}`, `{Denoted}` — the guard is deliberately conservative and fails loudly; catching lowercase compounds such as `{progressnotevalue}` (required by an earlier round) makes substring false positives inherent, and a boundary-aware matcher exceeds a direct correction.
- `low` Golden-corpus note check is root-only and `GetString()` throws on a non-string `Note`-named property — `Golden/` and `EventPersisterGolden/` bytes are frozen and contain only root-level string notes.
- `low` Protected HTTP log capture uses `ToString()` for structured values — the host logs only bounded metadata (guarded), records render their properties, and serializing arbitrary captured objects adds branches.
- `false` `CreateEventEnvelope` builds an invalid 27-character ULID when `sequence >= 100` — every call site uses sequences 1–6.
- `false` `ThrowIfNull(Unit/Schedule)` moved below the lifecycle and note checks — required by the spec ("Decide before note and payload validation") and patched deliberately in an earlier round.
- `low` Limit is enforced only inside the aggregate; no ingress size cap — already deferred as DW-90.
- `false` `TooLongReason` hard-codes "1000 characters" / "characters" vs "UTF-16 code units" — pinned by a literal-equality test and previously triaged; a `const` cannot interpolate `MaxLength`.
- `false` "No state mutation" assertions are vacuous (blind-hunter, acceptance-auditor) — `WorkItemState` is mutable through `Apply`, so `state.Sequence.ShouldBe(sequenceBefore)` catches a handler that applies events to the supplied state.
- `false` Log-placeholder guard skips `Hexalith.Works.Server`, `Projections`, and `Reactor` — no `ILogger` or `LoggerMessage` usage exists outside the runnable host, and kernel purity forbids logging there.
- `false` Name-based inventory and `ShouldContain(nameof(...))` are weak — previously triaged; the same test dispatches every inventoried command at 1,000 and 1,001 characters.
- `false` `CommandGolden` fixtures are not checked for notes — the only fixture is `LinkConversation.v1.json`, which has no note.
- `false` Runbook says cumulative `Done` is "preserved verbatim" — the sentence describes `ReEstimate`, which does preserve `Done`; it makes no claim about `Report` capping.
- `low` Runbook depends on unshipped tooling and does not name a target release — tooling is deferred as DW-91, and the clamping and fixing releases are already named.
- `false` Fixture provenance is misleading ("re-scoped downward before Story 5.3") — that string is the sample `Note` value of a `ReEstimated` event, not a provenance claim; the hand-authored snapshot shape matches v1.0.2 `WorkItemState`.
- `low` No persisted-path test for a `Queued`/`Assigned` overrun item or a stale clamped read model — overrun requires progress, which requires `InProgress`, and the runbook rebuilds into a fresh generation, so a stale read model is never folded into staged data.
- `low` `CHANGELOG.md` and breaking-change marker missing — previously triaged; release notes derive from the Conventional Commit, and `2604069` is already on `origin/main`.
- `low` Code map's literal `"{Note"` entry was implemented as a regex guard instead — the regex is a strict superset; no harm.

#### Implementation Notes

- Added `WorkItemActNotePolicy` in `Hexalith.Works.Contracts.ValueObjects` (`MaxLength = 1_000`, `TooLongReason`, `IsValid`, `TryValidate`, no trimming) and enforced it in `WorkItemAggregate.Handle` for `ReportProgress`, `ReEstimate`, and `RescheduleWorkItem` immediately after `WorkItemLifecycle.Decide`, reusing existing v1 rejection events (`WorkItemProgressRejected`, `WorkItemReEstimateRejected`, `WorkItemTransitionRejected`) with zero catalog expansion (40 types unchanged) and zero golden changes.
- Added `<None Include="MigrationFixtures\**\*.json" CopyToOutputDirectory="PreserveNewest" />` to `tests/Hexalith.Works.IntegrationTests/Hexalith.Works.IntegrationTests.csproj` so `ReEstimateOverrunPreChangeStream.v1.json` is copied to test output alongside golden fixtures.
- Verified with static-graph Debug restore + `-m:1` Debug build (0 errors, 0 new warnings; only 17 pre-existing Aspire `CS0618` warnings in untouched host/platform test files), `Hexalith.Works.UnitTests` (754/754), `Hexalith.Works.ArchitectureTests` (415/415), `Hexalith.Works.PropertyTests` (3/3), and focused `Hexalith.Works.IntegrationTests` classes (77/77, 0 skips).
- Completed 3-layer independent review (`blind-hunter`, `edge-case-hunter`, `verification-gap`): triaged 17 findings (0 intent gaps, 0 spec defects, 0 deferred, 4 rejected low-impact, 13 consolidated into 5 surgical patches covering runbook sequencing/keys, zero-Remaining snapshot & `FoldCatchUpAsync`/metadata/non-empty `WhatsNext`/adapter-edge coverage, `{...Note` regex + `Polymorphic` reflection + fail-closed `else` guard, UTF-16 boundary tests, and CRLF/PascalCase). Re-verified full solution build (`-m:1`), UnitTests (759/759), ArchitectureTests (415/415), PropertyTests (3/3), and focused IntegrationTests (77/77, 0 skips).

- Closed the eight follow-up review patches. The runbook covers impacted releases, quiescence, owner review of possible missed completions, and serving-versus-staged validation before cutover. The tests now exercise actual placeholder shapes, bounded notes in catalog samples and both golden corpora, both historical JSON encodings in the production recovery decoder, and effort and event sequencing after clamped snapshot rehydration.

- Closed the independent review patches. Lifecycle and note admission now precede malformed payload field checks. Ordinary SDK dispatch, exact snapshot rehydration, lowercase log placeholders, and protected HTTP responses and captured logs have direct regression coverage. The runbook records the restored-copy rehearsal, exact phased rebuild protocol, and pre-promotion parity checks.

#### Spec Change Log

- Clarified the parity criterion to match the existing query contracts. The detail query exposes the child's full effort, and What's Next exposes remaining effort for the eligible parent. The overrun, membership, and exhaustive per-position checks are preserved.

#### Review Triage Log

| Layer | Location | Verdict | Route | Evidence |
| --- | --- | --- | --- | --- |
| `blind-hunter` | `docs/operations/re-estimate-overrun-migration.md:61-73` | `high` | patch | Step 1 folds `1..CurrentSequence` and compares to snapshot at `LastSnapshotSequence`, causing false positives whenever `ProgressReported` follows the snapshot, and omits terminal items whose legacy read models may retain clamped `Done`. |
| `blind-hunter` | `docs/operations/re-estimate-overrun-migration.md:102-119` | `medium` | patch | Step 4 lists flat queue/pending-date/history keys whereas `WorkItemSharedRebuildManifestBuilder.BuildEpoch` defaults to `useShardedIndexes: true` (`WorksRuntimeIndexShards`) and `WorkItemRuntimeHistoryStore` writes paged history keys; also omits partitioned rebuild actions and `Inspect`/`Verify`. |
| `blind-hunter` | `tests/Hexalith.Works.IntegrationTests/WorkItemReEstimateRescheduleContractFlowTests.cs:479-495` | `medium` | patch | Section 4 only dispatches completing `ReportProgress(1m)` against `postMigrationOverrunSnapshot` (seq 5), never verifying that a non-completing act on the active zero-`Remaining` snapshot preserves `InProgress` and `Done == 7` with zero `WorkItemCompleted` events, nor applying `overrunComplete.Events[0]` to assert `Done == 7`. |
| `blind-hunter` | `tests/Hexalith.Works.IntegrationTests/WorkItemSharedProjectionRebuildHandlerTests.cs:580-696` | `medium` | patch | Overrun parity test only calls full `RebuildAsync` at prefixes 4/5/6 and never drives `ReEstimated(4)`/`ReEstimated(10)` through incremental `FoldCatchUpAsync` or asserts `QueryResult.Metadata` (`Lifecycle == Current`, `IsDegraded == false`, `WarningCodes is null`). |
| `blind-hunter` | `tests/Hexalith.Works.IntegrationTests/WorkItemSharedProjectionRebuildHandlerTests.cs:700-748`, `WorkItemReEstimateRescheduleContractFlowTests.cs:341-402` | `medium` | patch | Historical long-note rebuild test uses only an `InProgress` item (so `QueryWhatsNextAsync` is empty and never proves non-empty `WhatsNextQueryHandler` JSON redaction), and neither test exercises `WorkItemEventStoreAggregate.ProcessAsync` or `WorksRecoveryEventDecoder.Decode` on historical long notes / over-limit commands. |
| `blind-hunter` | `tests/Hexalith.Works.ArchitectureTests/FitnessTests/RuntimeAdapterGovernanceTests.cs:725-800` | `low` | patch | `allCommands` omits `typeof(Polymorphic).IsAssignableFrom(type)` (scanning generated mappers) and exact namespace equality misses sub-namespaces; 2-line direct filter correction. |
| `blind-hunter` | `tests/Hexalith.Works.ArchitectureTests/FitnessTests/RuntimeAdapterGovernanceTests.cs:695-722` | `low` | patch | Literal `"{Note"` misses compound/destructured placeholders like `{ActNote}` or `{@Note}` (shared root cause with `edge-case-hunter`); `src/Hexalith.Works` has no `Activity.SetTag`/`TagList`/command `ProblemDetails` surfaces, so scanning those is unnecessary. |
| `blind-hunter` | `src/Hexalith.Works.Server/Aggregates/WorkItemAggregate.cs`, `docs/lifecycle-transition-matrix.md`, `tests/Hexalith.Works.UnitTests/WorkItem{Progress,ReEstimate,Reschedule}Tests.cs` | `low` | reject | `WorkItemAggregate.Handle` is pure and never mutates `state`, dual-payload-violation failures emit the same rejection type, and pinning internal dual-error precedence adds test complexity with negligible everyday impact. |
| `blind-hunter` | `src/Hexalith.Works.Contracts/ValueObjects/WorkItemActNotePolicy.cs`, `docs/lifecycle-transition-matrix.md`, `tests/Hexalith.Works.UnitTests/WorkItemActNotePolicyTests.cs` | `low` | patch | `WorkItemActNotePolicyTests` only exercises ASCII characters; adding `\r\n`/`\t` and UTF-16 surrogate-pair boundary cases (500 vs 501 emoji) plus noting UTF-16 characters in `docs/lifecycle-transition-matrix.md` is a small direct improvement. |
| `blind-hunter` | `src/Hexalith.Works.Contracts/Events/Rejections/WorkItem{ReEstimate,Transition}Rejected.cs`, `docs/operations/re-estimate-overrun-migration.md`, `MigrationFixtures/` | `low` | reject | Pre-existing rejection XML docs already omit other payload refusals (e.g., expiry witness/await conditions), and adding new ArchitectureTests governance classes for one runbook and one fixture exceeds a direct fix. |
| `blind-hunter` | `tests/Hexalith.Works.PropertyTests/WorkItemRollUpConvergencePropertyTests.cs` | `low` | reject | Pre-existing property generator design not caused by this story; out-of-order/duplicate overrun convergence is already tested directly in `WorkItemRollUpProjectionTests`. |
| `blind-hunter` | `tests/Hexalith.Works.IntegrationTests/MigrationFixtures/ReEstimateOverrunPreChangeStream.v1.json`, `tests/Hexalith.Works.UnitTests/WhatsNextQueueProjectionTests.cs` | `low` | reject | `WorkItemEffort.Remaining` is get-only so `System.Text.Json` structurally ignores stale `"Remaining"`, local 20-line fixture helpers are harmless, and `WhatsNextQueueProjectionTests` pairs its synthetic direct fold with a lifecycle-legal parent-child overrun check. |
| `blind-hunter` | `WorkItemActNotePolicy.cs`, `WorkItemActNotePolicyTests.cs`, `re-estimate-overrun-migration.md`, `ReEstimateOverrunPreChangeStream.v1.json` | `low` | patch | All four newly created files have LF line endings instead of `.editorconfig`'s `end_of_line = crlf`, and new `WorkItemActNotePolicyTests.cs` uses `snake_case` instead of `hexalith-llm-instructions.md` PascalCase; trivial direct correction. |
| `edge-case-hunter` | `docs/operations/re-estimate-overrun-migration.md:137-146` | `high` | patch | `GetWorkItemQueryHandler`/`WhatsNextQueryHandler` read only `ActiveGeneration` (returning stale/pre-cutover data before `Commit`); Step 5 must inspect staged generation docs pre-Commit and run serialized query parity post-Commit before reopening writes. |
| `edge-case-hunter` | `docs/operations/re-estimate-overrun-migration.md:92-100` | `high` | patch | Invalidating downstream query caches in Step 3 before Step 4 `Stage` and Step 6 `Commit` allows reads during staging to repopulate caches from the old clamped generation; cache invalidation must occur after `Commit` before reopening cached reads. |
| `edge-case-hunter` | `tests/Hexalith.Works.ArchitectureTests/FitnessTests/RuntimeAdapterGovernanceTests.cs:695-712` | `low` | patch | Literal `"{Note"` misses `{ActNote}` or `{@Note}`; replacing/supplementing with regex `\{[@$]?[^}\r\n]*Note` (case-insensitive) closes compound/destructured note placeholders cleanly. |
| `edge-case-hunter` | `tests/Hexalith.Works.ArchitectureTests/FitnessTests/RuntimeAdapterGovernanceTests.cs:777-790` | `low` | patch | Rejection assertion `if / else if / else if` chain has no trailing `else` throw, so a future note-bearing command added to inventory + dispatcher could silently skip rejection assertions. |

| `blind-hunter` | `WorkItemAggregate.cs:294,358,401` | `medium` | patch | Missing `Unit` or `Schedule` throws before an ineligible command can return the lifecycle rejection required by the spec. |
| `blind-hunter` | `re-estimate-overrun-migration.md:45` | `high` | patch | G3 and the approved November 20 rollout require rehearsing raw-event recovery on a restored copy, preserving a matched fleet/store backup, and holding rollout when replay is unavailable. |
| `blind-hunter` | `re-estimate-overrun-migration.md:92` | `medium` | patch | A later clamped snapshot can include the progress report that should have completed the item and move the detection cutoff past that report. |
| `blind-hunter` | `re-estimate-overrun-migration.md:137` | `medium` | patch | The SDK source producer finishes inventory paging with `Begin` before accumulating per-owner histories. |
| `blind-hunter` | `re-estimate-overrun-migration.md:143` | `medium` | patch | Fenced `Verify` returns retryable until promotion and drained delivery, so it cannot prove pre-stage capture. |
| `blind-hunter` | `re-estimate-overrun-migration.md:130` | `medium` | patch | The one-call source rebuild promotes directly. The runbook needs the action-controlled endpoint and explicit inactive-epoch inspection. |
| `blind-hunter` | `re-estimate-overrun-migration.md:183` | `medium` | patch | What's Next's priority, due date, and ID comparator makes reordering existing members unexplained drift. |
| `blind-hunter` | `WorkItemSharedProjectionRebuildHandlerTests.cs:998` | `medium` | patch | A delivery or serialized-read regression in the ordinary SDK path can escape both the pure fold and rebuild-seeded catch-up arms. |
| `blind-hunter` | `WorkItemReEstimateRescheduleContractFlowTests.cs:315` | `medium` | patch | The emitted event shape proves a completion threshold, while effort assertions on raw-folded copies do not prove snapshot contents. |
| `blind-hunter` | `RuntimeAdapterGovernanceTests.cs:723` | `medium` | patch | Compound lower-case note names evade the shape guard. Exact placeholder-shaped text in non-template source is considered separately below. |
| `blind-hunter` | `WorkItemReEstimateRescheduleContractFlowTests.cs:213` | `medium` | patch | Kernel rejection serialization leaves the protected HTTP response and captured log surface unverified. |
| `edge-case-hunter` | `re-estimate-overrun-migration.md:92-96` | `medium` | patch | A later clamped snapshot moves the scan cutoff past a possible missed completion, even though the raw head still has zero remaining. |
| `edge-case-hunter` | `re-estimate-overrun-migration.md:137-142` | `medium` | patch | The partitioned inventory must be sealed before accumulation and each paged aggregate history completes individually. |
| `edge-case-hunter` | `re-estimate-overrun-migration.md:62-67` | `medium` | patch | v1.0.0 can serve legacy roll-ups directly. SDK status requires epoch state, so this topology needs a legacy serving capture and a first-generation rebuild path. |
| `edge-case-hunter` | `re-estimate-overrun-migration.md:43-55` | `high` | patch | Snapshot invalidation must follow the approved restored-copy proof and raw replay admission gate. |
| `edge-case-hunter` | `WorkItemSharedProjectionRebuildHandlerTests.cs:1022-1052` | `medium` | patch | The What's Next handler is checked against rebuilt data only in the three-position parity loop. |
| `edge-case-hunter` | `RuntimeAdapterGovernanceTests.cs:723-728` | `low` | reject | An exact shape such as `{Note}` in a comment can match this conservative source guard. An actual template parser would exceed the correction for the demonstrated anonymous object and JSON false positives. |
| `edge-case-hunter` | `RuntimeAdapterGovernanceTests.cs:34-36` | `medium` | patch | The named-segment alternatives miss underscore-delimited lower-case note placeholders. |
| `verification-gap` | `WorkItemReEstimateRescheduleContractFlowTests.cs:315-395` | `medium` | patch | The targeted test still passed when the modern snapshot's `Done` changed to 8. Assert direct snapshot-only and snapshot-plus-tail state. |
| `verification-gap` | `RuntimeAdapterGovernanceTests.cs:34-36,723-756` | `medium` | patch | A source-generated logger emitted a sentinel through `{actnotevalue}` while the source gate and the matcher cases all passed. |

#### Verification

**Commands:**
- Restore `Hexalith.Works.slnx` with `Configuration=Debug`, `RestoreUseStaticGraphEvaluation=true` and the explicit source selectors from `scripts/verify-source-debug.py`. Build with the same selectors using `dotnet build Hexalith.Works.slnx -c Debug --no-restore -m:1` -- expected: 0 errors and 0 new warnings.
- `dotnet test tests/Hexalith.Works.UnitTests/Hexalith.Works.UnitTests.csproj -c Debug --no-build` -- expected: all pass, 0 skips.
- `dotnet test tests/Hexalith.Works.ArchitectureTests/Hexalith.Works.ArchitectureTests.csproj -c Debug --no-build` -- expected: all pass.
- `dotnet test tests/Hexalith.Works.PropertyTests/Hexalith.Works.PropertyTests.csproj -c Debug --no-build` -- expected: all pass.
- Build `Hexalith.Works.IntegrationTests` (`-c Debug`) and run focused classes (`WorkItemReEstimateRescheduleContractFlowTests`, `WorkItemProgressContractFlowTests`, `WorkItemSharedProjectionRebuildHandlerTests`, `SchemaEvolutionGoldenCorpusTests`, `EventPersisterGoldenCorpusTests`) directly via built assembly `-class` -- expected: all pass, 0 skips.

- Run `WorksSdkProtectedHttpTests.OverLimitActNotesReturnBoundedRejectionsWithoutExposingNotesAsync` directly via the built integration test assembly with `-method` to verify all three authenticated command refusals.

**Final verification.** Debug solution build passed with 0 errors and 17 existing Aspire `CS0618` warnings in untouched files. Unit 759/759, architecture 428/428, property 3/3, and focused integration 80/80 passed with zero skips. The unit, architecture, and focused integration runs exercised the full story matrix, including the command inventory, log placeholder shapes, migration replay, and frozen note fixtures. The durable catalog and golden fixture bytes match the baseline.

The plain Debug build encountered `MSB3243` and `CS1704` in EventStore.Contracts from mixed Commons.UniqueIds assemblies. The explicit source graph restore and build resolved that conflict. `run-with-temp python3 references/Hexalith.Builds/check.py` exited 1 because the shared checker requires a clean committed tree. This run verified the local changes with the Story 5.3 Debug suites.

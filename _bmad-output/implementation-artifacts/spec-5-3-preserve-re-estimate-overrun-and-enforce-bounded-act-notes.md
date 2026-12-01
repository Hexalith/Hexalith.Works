---
title: 'Story 5.3: Preserve Re-Estimate Overrun and Enforce Bounded Act Notes'
type: 'feature'
created: '2026-12-01'
status: 'done'
baseline_commit: 'f70a521b3e7220c9d984951316f067e0333dedef'
route: 'dispatch'
review_loop_iteration: 0
context:
  - '{project-root}/_bmad-output/implementation-artifacts/epic-5-context.md'
---

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

**Problem:** Downward `ReEstimate` already preserves `Done` in `WorkItemEffort`, but lacks checked-in pre-change migration fixtures, full aggregate/projection/serialized-query/rebuild parity proofs, and a rollout runbook; meanwhile, all three note-bearing commands (`ReportProgress`, `ReEstimate`, `RescheduleWorkItem`) accept unbounded notes with no shared admission policy or `{Note` log-placeholder guard.

**Approach:** Enforce one shared pure act-note policy (`null` or `0..1,000` chars verbatim) across all note-bearing commands using existing v1 rejection types (zero durable schema expansion), preserve historical long-note replay, tighten logging-redaction architecture guards, and ship checked-in pre-change re-estimation migration fixtures, end-to-end parity tests, and an operator rollout runbook.

## Boundaries & Constraints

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

## I/O & Edge-Case Matrix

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

## Code Map

- `src/Hexalith.Works.Contracts/ValueObjects/WorkItemActNotePolicy.cs` (new) -- Shared pure policy (`MaxLength = 1_000`, `TooLongReason`, `IsValid`, `TryValidate`), mirroring `WorkItemExpirySchedule.cs`.
- `src/Hexalith.Works.Server/Aggregates/WorkItemAggregate.cs` (L289-416, L599-603) -- Enforce `WorkItemActNotePolicy` in `ReportProgress`, `ReEstimate`, `RescheduleWorkItem` right after `WorkItemLifecycle.Decide`, mapping refusals to `WorkItemProgressRejected`, `WorkItemReEstimateRejected`, and `WorkItemTransitionRejected(from, outcome.AttemptedAct)`.
- `docs/lifecycle-transition-matrix.md` (L117-184) -- Document bounded act-note refusal rules in Progress/Re-estimate/Reschedule prose (keep parsed tables 1:1 with `WorkItemLifecycle`).
- `docs/operations/re-estimate-overrun-migration.md` (new) -- Runbook: detecting clamped snapshots, raw-stream rehydration, cache invalidation, `works-runtime-v3` rebuild, quiescence parity check, atomic cutover.
- `tests/Hexalith.Works.ArchitectureTests/FitnessTests/RuntimeAdapterGovernanceTests.cs` (L688-698) -- Add `"{Note"` to `forbiddenLogPlaceholders`; add reflection guard pinning note-bearing commands to `{ReportProgress, ReEstimate, RescheduleWorkItem}`.
- `tests/Hexalith.Works.IntegrationTests/MigrationFixtures/ReEstimateOverrunPreChangeStream.v1.json` (new) -- Pre-change stream (`10/7 -> 4 -> 10`) + legacy clamped snapshot fixture.
- `tests/Hexalith.Works.UnitTests/{WorkItemActNotePolicyTests.cs (new), WorkItemProgressTests.cs, WorkItemReEstimateTests.cs, WorkItemRescheduleTests.cs, WorkItemRollUpProjectionTests.cs, WhatsNextQueueProjectionTests.cs}` -- Note boundary/precedence/no-echo tests, overrun child roll-up, What's Next overrun.
- `tests/Hexalith.Works.IntegrationTests/{WorkItemReEstimateRescheduleContractFlowTests.cs, WorkItemSharedProjectionRebuildHandlerTests.cs}` -- Overrun round-trip, >1,000-char historical note replay, snapshot rehydration vs raw replay, live/rebuild/query parity (`GetWorkItemQueryHandler`, `WhatsNextQueryHandler`).
- Do not change: existing `Golden/*.v1.json`, `EventPersisterGolden/*.v1.json`, `WorkItemV1Catalog.cs` (count stays 40), `WorkItemEffort.cs`, `WorkItemLifecycle.cs`, `WorkItemEventStoreAggregate.cs`, `WorksReadModelKeys.cs`, `WorkItemProjectionBoundarySanitizer.cs`.

## Tasks & Acceptance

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
- Given the checked-in pre-change stream at each position (`10/7`, `4/7`, `10/7`), when evaluated through live replay, `WorkItemSharedProjectionRebuildHandler`, `GetWorkItemQueryHandler`, and `WhatsNextQueryHandler`, then all report identical `Estimated`, `Done`, `Remaining`, `Unit`, and `Status`.

## Implementation Notes

- Added `WorkItemActNotePolicy` in `Hexalith.Works.Contracts.ValueObjects` (`MaxLength = 1_000`, `TooLongReason`, `IsValid`, `TryValidate`, no trimming) and enforced it in `WorkItemAggregate.Handle` for `ReportProgress`, `ReEstimate`, and `RescheduleWorkItem` immediately after `WorkItemLifecycle.Decide`, reusing existing v1 rejection events (`WorkItemProgressRejected`, `WorkItemReEstimateRejected`, `WorkItemTransitionRejected`) with zero catalog expansion (40 types unchanged) and zero golden changes.
- Added `<None Include="MigrationFixtures\**\*.json" CopyToOutputDirectory="PreserveNewest" />` to `tests/Hexalith.Works.IntegrationTests/Hexalith.Works.IntegrationTests.csproj` so `ReEstimateOverrunPreChangeStream.v1.json` is copied to test output alongside golden fixtures.
- Verified with static-graph Debug restore + `-m:1` Debug build (0 errors, 0 new warnings; only 17 pre-existing Aspire `CS0618` warnings in untouched host/platform test files), `Hexalith.Works.UnitTests` (754/754), `Hexalith.Works.ArchitectureTests` (415/415), `Hexalith.Works.PropertyTests` (3/3), and focused `Hexalith.Works.IntegrationTests` classes (77/77, 0 skips).
- Completed 3-layer independent review (`blind-hunter`, `edge-case-hunter`, `verification-gap`): triaged 17 findings (0 intent gaps, 0 spec defects, 0 deferred, 4 rejected low-impact, 13 consolidated into 5 surgical patches covering runbook sequencing/keys, zero-Remaining snapshot & `FoldCatchUpAsync`/metadata/non-empty `WhatsNext`/adapter-edge coverage, `{...Note` regex + `Polymorphic` reflection + fail-closed `else` guard, UTF-16 boundary tests, and CRLF/PascalCase). Re-verified full solution build (`-m:1`), UnitTests (759/759), ArchitectureTests (415/415), PropertyTests (3/3), and focused IntegrationTests (77/77, 0 skips).

## Spec Change Log

## Review Triage Log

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

## Verification

**Commands:**
- `dotnet build Hexalith.Works.slnx -c Debug` -- expected: 0 errors, 0 warnings.
- `dotnet test tests/Hexalith.Works.UnitTests/Hexalith.Works.UnitTests.csproj -c Debug --no-build` -- expected: all pass, 0 skips.
- `dotnet test tests/Hexalith.Works.ArchitectureTests/Hexalith.Works.ArchitectureTests.csproj -c Debug --no-build` -- expected: all pass.
- `dotnet test tests/Hexalith.Works.PropertyTests/Hexalith.Works.PropertyTests.csproj -c Debug --no-build` -- expected: all pass.
- Build `Hexalith.Works.IntegrationTests` (`-c Debug`) and run focused classes (`WorkItemReEstimateRescheduleContractFlowTests`, `WorkItemProgressContractFlowTests`, `WorkItemSharedProjectionRebuildHandlerTests`, `SchemaEvolutionGoldenCorpusTests`, `EventPersisterGoldenCorpusTests`) directly via built assembly `-class` -- expected: all pass, 0 skips.

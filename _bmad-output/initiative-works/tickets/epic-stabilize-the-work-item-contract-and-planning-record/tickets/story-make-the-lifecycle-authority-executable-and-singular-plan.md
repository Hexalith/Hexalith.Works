---
ticket: 2
status: done
type: bugfix
---

# Story 5.2: Make the Lifecycle Authority Executable and Singular

Status: done

As a Hexalith maintainer,
I want every Work Item act governed by one executable lifecycle authority,
So that handlers, documentation, tests, and durable rejection evidence cannot drift apart.

## Dependencies and scope

Supplies the executable lifecycle policy for final Story 5.3 integration. Covers PRD FR-6 through FR-10 and the FR-14/FR-15 preservation rule in AD-13.

## Acceptance criteria

**Given** progress, re-estimation, rescheduling, or any lifecycle command is handled
**When** Status legality is evaluated
**Then** the decision comes from the shared executable lifecycle policy
**And** no handler-local status table or contradictory legality branch remains.

**Given** the executable policy accepts an act
**When** its `LifecycleOutcome` is consumed
**Then** the handler uses or explicitly verifies the policy's target Status
**And** emitted events and applied state produce exactly that target without recomputing it independently.

**Given** the executable policy rejects an act
**When** the domain rejection is produced
**Then** it carries the stable durable `AttemptedAct` defined for that matrix cell
**And** every rejected cell is covered by a focused assertion.

**Given** the human-readable lifecycle Markdown matrix
**When** verification runs
**Then** the document is generated from or mechanically cell-compared with the executable policy
**And** any missing, extra, or contradictory cell fails the test.

**Given** ReEstimate is evaluated across lifecycle state
**When** matrix coverage runs
**Then** all five non-terminal statuses and every terminal or `Unknown` status have an explicit tested outcome
**And** no status falls through to an implicit handler default.

**Given** ordered suspension evidence with duplicate members and two eligible Resume triggers
**When** the lifecycle policy is extracted
**Then** admission still requires a nonempty collection of valid non-null conditions, replay preserves every member in order, and the first matching Resume committed on the Work Item clears the collection.

**Given** existing durable diagnostic act-name values
**When** the singular policy is introduced
**Then** historical values remain readable and retain their meaning
**And** any normalization uses an additive compatibility mapping rather than rewriting durable history.

## Implementation tasks

- [ ] Inventory the implemented acts and their durable rejection labels. Move the local progress, re-estimate and reschedule status checks into the shared decision path. Have handlers consume or verify the returned target and preserve payload shape and rejection precedence.
- [ ] Compare each matrix cell with the executable result, including the accepted target, no-op and rejection label. Cover all five live statuses, four terminal statuses and the pre-creation sentinel for ReEstimate. Demonstrate that changing one cell fails the comparison.
- [ ] Submit a collection of conditions in the order A, B, A. Verify that all three survive serialization and replay. Deliver competing matching Resumes in both committed orders. The winner consumes its condition and clears the entire wait. Retain singular historical readers, consumed-key retries and the rejection for a different later trigger.

## Compatibility and verification

The present documentation fitness test checks names. Extend it to compare outcomes. Exercise status-neutral planning acts through their handlers as well as the policy. Handoff and CorrectProgress are separately recorded targets. This extraction preserves the delivered command surface, durable act names and authorization boundary.

## Source and test entry points

- [WorkItemLifecycle.cs](../../../../../src/Hexalith.Works.Server/Aggregates/WorkItemLifecycle.cs)
- [LifecycleOutcome.cs](../../../../../src/Hexalith.Works.Server/Aggregates/LifecycleOutcome.cs)
- [WorkItemAggregate.cs](../../../../../src/Hexalith.Works.Server/Aggregates/WorkItemAggregate.cs)
- [lifecycle-transition-matrix.md](../../../../../docs/lifecycle-transition-matrix.md)
- [LifecycleTransitionMatrixDocTests.cs](../../../../../tests/Hexalith.Works.ArchitectureTests/FitnessTests/LifecycleTransitionMatrixDocTests.cs)
- [WorkItemLifecycleTests.cs](../../../../../tests/Hexalith.Works.UnitTests/WorkItemLifecycleTests.cs)
- [WorkItemSuspendResumeTests.cs](../../../../../tests/Hexalith.Works.UnitTests/WorkItemSuspendResumeTests.cs)
- [AwaitConditionSerializationContractFlowTests.cs](../../../../../tests/Hexalith.Works.IntegrationTests/AwaitConditionSerializationContractFlowTests.cs)

[Product requirements](../../../prd-works-2026-06-14/prd-works-2026-06-14.md) · [Architecture decisions](../../../architecture-works/architecture-works.md) · [Epic 5 acceptance criteria](../../../archive-v6/epics.md#story-52-make-the-lifecycle-authority-executable-and-singular) · [September handoff and retrospective gates](../../../sprint-change-proposal-2026-09-14/sprint-change-proposal-2026-09-14.md)

## Migrated requirement trace

This maps the original acceptance record to the v7 tree. It does not change delivery status or add acceptance evidence.

- R2 in this epic → R6 (FR-6) in the initiative.

## Original epic acceptance criteria

**Given** progress, re-estimation, rescheduling, or any lifecycle command is handled
**When** Status legality is evaluated
**Then** the decision comes from the shared executable lifecycle policy
**And** no handler-local status table or contradictory legality branch remains.

**Given** the executable policy accepts an act
**When** its `LifecycleOutcome` is consumed
**Then** the handler uses or explicitly verifies the policy's target Status
**And** emitted events and applied state produce exactly that target without recomputing it independently.

**Given** the executable policy rejects an act
**When** the domain rejection is produced
**Then** it carries the stable durable `AttemptedAct` defined for that matrix cell
**And** every rejected cell is covered by a focused assertion.

**Given** the human-readable lifecycle Markdown matrix
**When** verification runs
**Then** the document is generated from or mechanically cell-compared with the executable policy
**And** any missing, extra, or contradictory cell fails the test.

**Given** ReEstimate is evaluated across lifecycle state
**When** matrix coverage runs
**Then** all five non-terminal statuses and every terminal or `Unknown` status have an explicit tested outcome
**And** no status falls through to an implicit handler default.

**Given** ordered suspension evidence with duplicate members and two eligible Resume triggers
**When** the lifecycle policy is extracted
**Then** admission still requires a nonempty collection of valid non-null conditions, replay preserves every member in order, and the first matching Resume committed on the Work Item clears the collection.

**Given** existing durable diagnostic act-name values
**When** the singular policy is introduced
**Then** historical values remain readable and retain their meaning
**And** any normalization uses an additive compatibility mapping rather than rewriting durable history.

## Prior builds

### spec-5-2-make-the-lifecycle-authority-executable-and-singular.md

Archived original — `_bmad-output/initiative-works/archive-v6/spec-5-2-make-the-lifecycle-authority-executable-and-singular.md`

```yaml
title: 'Story 5.2: Make the Lifecycle Authority Executable and Singular'
type: refactor
created: '2026-12-01'
status: done
baseline_commit: 352c23395f2d669b56d8fbcc19e383ef6af0cedc
route: dispatch
review_loop_iteration: 0
context:
- '{project-root}/_bmad-output/initiative-works/archive-v6/epic-5-context.md'
```

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

#### Intent

**Problem:** `WorkItemAggregate` duplicates status legality locally (`IsLive`, `ReportProgress`, `ReEstimate`, `RescheduleWorkItem`, `CreateWorkItem`, `SpawnChild`, `LinkConversation`, `ResumeWorkItem`) and ignores `LifecycleOutcome.Target`, while `docs/lifecycle-transition-matrix.md` is checked only for substrings and `ReEstimate` / duplicate `AwaitConditions` lack full matrix and race coverage.

**Approach:** Unify status legality, target `Status`, durable `AttemptedAct` labels, target verification, and additive historical-label resolution in `WorkItemLifecycle`, consume/verify `LifecycleOutcome.Target` in all 16 handlers, mechanically cell-compare `docs/lifecycle-transition-matrix.md` against `WorkItemLifecycle` (with mutation-failure proofs), and close `ReEstimate`, rejection-label, and ordered duplicate `AwaitConditions` / competing `Resume` test gaps.

#### Boundaries & Constraints

**Always:**
- Route all 15 commands (16 handlers, incl. `HandleDelegatedCascadeExpiry` status rejection) through `WorkItemLifecycle`; delete `WorkItemAggregate.IsLive`.
- Consume `LifecycleOutcome.Target` for target-dependent emission (`ReportProgress` completion, `SpawnChild` suspension, `RejectWorkItem` requeue) and verify every accepted event batch reaches `outcome.Target`.
- Preserve v1 contracts (40 polymorphic types), golden bytes, payload shapes, validation/NoOp/conflict precedence, Story 5.1 ordinal preflight, and durable `AttemptedAct` labels (`Assign`, `Queue`, `Claim`, `Suspend`, `Resume`, `Complete`, `Cancel`, `Reject`, `Expire`; `CreateWorkItem`, `SpawnChild`, `ReportProgress`, `ReEstimate`, `RescheduleWorkItem`, `LinkConversation`; witness rejections remain `ExpireWorkItem`).
- Provide additive `TryResolveAttemptedAct` for canonical labels and historical command-name aliases without rewriting history.
- Keep `WorkItemLifecycle` pure, `Server -> Contracts` inward-only, one C# type per file, and `TreatWarningsAsErrors=true`.

**Never:**
- Add `HandoffWorkItem`, `CorrectProgress`, `WorkItemReopened`, or new polymorphic types.
- Edit `src/Hexalith.Works.Contracts/**`, `WorkItemEventStoreAggregate.cs`, golden JSON files, or pull Story 5.3/5.4/5.5 scope.
- Deduplicate `AwaitConditions`; preserve submitted order including `[A, B, A]`.

#### I/O & Edge-Case Matrix

| Scenario | Input / State | Expected Output / Behavior | Error Handling |
|----------|--------------|---------------------------|----------------|
| Full 10-status matrix | Every `(WorkItemStatus, LifecycleAct)` incl. `Unknown` and `Reject(requeue)` | Handler result, events, replayed `WorkItemState.Status`, and `AttemptedAct` match `WorkItemLifecycle` | `WorkItemTransitionRejected(from, outcome.AttemptedAct)`; 0 ordinals |
| `ReportProgress` | `InProgress` (`Remaining > 0` vs `0`) & 9 non-`InProgress` | `outcome.Target` drives `[ProgressReported]` vs `[ProgressReported, WorkItemCompleted]` | Non-`InProgress` rejects `"ReportProgress"` before delta/effort/unit |
| `ReEstimate` / `RescheduleWorkItem` | 5 live + 4 terminal + `Unknown` | Live returns `Accept(from)`, preserving `Status` | Terminal/`Unknown` rejects `"ReEstimate"`/`"RescheduleWorkItem"` first |
| `Create`, `SpawnChild`, `LinkConversation` | Pre-creation, live, terminal, suspend-parent, existing link | Status legality via `WorkItemLifecycle`; existing identity/NoOp/conflict order intact | Rejects `"CreateWorkItem"`, `"SpawnChild"`, `"LinkConversation"` |
| Historical `AttemptedAct` | Canonical (`"Assign"`, `"Expire"`), aliases (`"AssignWorkItem"`, `"ExpireWorkItem"`), unknown/null | `TryResolveAttemptedAct` maps canonical + aliases; historical JSON readable | Unknown/null returns `false` |
| Duplicate `AwaitConditions` & competing `Resume` | `Suspend([A, B, A])`, empty/null member, competing `Resume(A)`/`Resume(B)` in both orders, legacy singular JSON | Replay preserves `[A, B, A]`; first match clears all 3 to `InProgress`; consumed-key retry `NoOp`; legacy singular = 1 member | Empty/null rejects `"Suspend"`; later other trigger rejects `(InProgress, "Resume")` |
| Matrix drift | Mutated markdown cell (target, `NoOp`↔`R`, `AttemptedAct`, missing/extra row/col) | Comparator fails with offending cell diagnostic | Fails closed |

</frozen-after-approval>

#### Code Map

- `src/Hexalith.Works.Server/Hexalith.Works.Server.csproj` -- Add `InternalsVisibleTo` for `Hexalith.Works.UnitTests` and `Hexalith.Works.ArchitectureTests`.
- `src/Hexalith.Works.Server/Aggregates/LifecycleAct.cs`, `LifecycleDecision.cs` (new), `LifecycleOutcome.cs`, `WorkItemLifecycle.cs` -- Expand to 15 acts; split `LifecycleDecision`; carry `AttemptedAct` in `LifecycleOutcome`; add `Decide`, `DecideResume`, `RejectionLabel`, `VerifyEmittedTarget`, `TryResolveAttemptedAct`.
- `src/Hexalith.Works.Server/Aggregates/WorkItemAggregate.cs` -- Route all 16 handlers through `WorkItemLifecycle`; consume `outcome.Target`; verify via `AcceptTransition`; remove `IsLive`.
- `docs/lifecycle-transition-matrix.md` -- Add `Rejection AttemptedAct` column and explicit `Unknown` rows.
- `tests/Hexalith.Works.ArchitectureTests/FitnessTests/LifecycleTransitionMatrixParser.cs` (new), `LifecycleTransitionMatrixDocTests.cs` -- Parse and cell-compare every table against `WorkItemLifecycle`; add single-cell mutation failure tests.
- `tests/Hexalith.Works.UnitTests/WorkItemLifecycleTests.cs`, `WorkItemReEstimateTests.cs`, `WorkItemSuspendResumeTests.cs` -- Policy-driven 10-status matrix, all rejection `AttemptedAct`, target replay parity, compatibility resolver, all 5 live `ReEstimate` statuses, null-member/`[A, B, A]`/dual-order `Resume`.
- `tests/Hexalith.Works.IntegrationTests/AwaitConditionSerializationContractFlowTests.cs` -- `[A, B, A]` JSON round-trip, legacy singular read, dual-order competing `Resume`.
- Do not change: `src/Hexalith.Works.Contracts/**`, `src/Hexalith.Works/WorkItemEventStoreAggregate.cs`, `tests/Hexalith.Works.IntegrationTests/SchemaEvolution/**`.

#### Tasks & Acceptance

**Execution:**
- [x] `src/Hexalith.Works.Server/Hexalith.Works.Server.csproj` -- Add `InternalsVisibleTo` for unit/architecture tests -- Direct policy testing without changing public API.
- [x] `src/Hexalith.Works.Server/Aggregates/LifecycleAct.cs`, `LifecycleDecision.cs`, `LifecycleOutcome.cs`, `WorkItemLifecycle.cs` -- Implement 15-act policy, `AttemptedAct` labels, target verification, and additive compatibility -- Single executable authority.
- [x] `src/Hexalith.Works.Server/Aggregates/WorkItemAggregate.cs` -- Route all 16 handlers through `WorkItemLifecycle`, consume/verify `Target`, remove `IsLive` -- Zero local status tables; preserves precedence and ordinal safety.
- [x] `docs/lifecycle-transition-matrix.md` -- Add `AttemptedAct` column and `Unknown` rows -- Enables mechanical cell comparison.
- [x] `tests/Hexalith.Works.ArchitectureTests/FitnessTests/LifecycleTransitionMatrixParser.cs`, `LifecycleTransitionMatrixDocTests.cs` -- Mechanically compare all tables to `WorkItemLifecycle` and prove single-cell mutations fail -- Blocks doc/code drift.
- [x] `tests/Hexalith.Works.UnitTests/WorkItemLifecycleTests.cs`, `WorkItemReEstimateTests.cs` -- Verify 10-status matrix, all rejection labels, target replay, compatibility, and all 5 live `ReEstimate` statuses -- Closes lifecycle/regression gaps.
- [x] `tests/Hexalith.Works.UnitTests/WorkItemSuspendResumeTests.cs`, `tests/Hexalith.Works.IntegrationTests/AwaitConditionSerializationContractFlowTests.cs` -- Cover null-member, `[A, B, A]` replay, legacy singular read, and dual-order competing `Resume` -- Proves AD-13 guarantees.

**Acceptance Criteria:**
- Given `Hexalith.Works.UnitTests`, `Hexalith.Works.ArchitectureTests`, and `Hexalith.Works.PropertyTests` (`-c Debug`, `TreatWarningsAsErrors=true`), when run, then all pass with 0 warnings/skips (recording any pre-existing checkout-vs-gitlink baseline issue separately).
- Given Story 5.2 integration suites (`AwaitConditionSerializationContractFlowTests`, `WorkItemLifecycleContractFlowTests`, `WorkItemProgressContractFlowTests`, `WorkItemReEstimateRescheduleContractFlowTests`, `SchemaEvolutionGoldenCorpusTests`), when run (`-c Debug`), then all pass with 0 skips and unchanged golden parity.

##### Review Findings

Code review of commit `75de15e` (2026-12-01; layers: blind-hunter, edge-case-hunter, verification-gap, acceptance-auditor). 25 findings: 0 decision-needed, 3 patch, 0 defer, 21 rejected.

- [x] [Review][Patch] Suspend-path `ChildSpawned.SuspendParentUntilChildCompletes` is never asserted after being re-derived from `outcome.Target` (medium; verification-gap) [tests/Hexalith.Works.UnitTests/WorkItemSpawnChildTests.cs:93]
- [x] [Review][Patch] Matrix doc omits that the expiry-witness guard precedes the status decision, so a witness-less `ExpireWorkItem` on an item with an established expiry rejects `ExpireWorkItem` even from `Expired` (low; blind-hunter+edge-case-hunter) [docs/lifecycle-transition-matrix.md:52]
- [x] [Review][Patch] Matrix doc does not record that `HandleDelegatedCascadeExpiry` status rejections now write `Expire` (formerly `ExpireWorkItem`), and calls the still-emitted witness label `ExpireWorkItem` a historical alias (low; acceptance-auditor) [docs/lifecycle-transition-matrix.md:56-59]

Rejected:

- `false` — Parity test never seeds `Expiry`/existing link: witness paths are covered by `WorkItemExpiryWitnessTests`, same-link/conflict by `WorkItemLinkConversationTests`; the parity test targets `Decide` cells.
- `low` — Resume consumed-key/mismatch rules exist only in prose: AC4 is cell-level; behavior is pinned in `WorkItemSuspendResumeTests`; adding tables plus parser checks exceeds a direct correction.
- `low` — Conversation-link Outcome cells use `Contains`: rows 2-3 are handler rules outside `WorkItemLifecycle`; tightening needs new parser logic.
- `low` — `Success event` column compared to a test-local dictionary: the policy carries no event knowledge, so a test oracle is the only available comparator.
- `false` — `ApplyStatusEffect` duplicates `WorkItemState.Apply`: AC2 permits explicit verification; drift fails the policy parity test, which replays handler output through `WorkItemState.Apply` while the handler runs `VerifyEmittedTarget`.
- `false` — Same duplication claim (acceptance-auditor): same refutation.
- `false` — `VerifyEmittedTarget` throws in production: it guards an unreachable invariant and fails loudly; `DomainResult.Success` needs the array regardless.
- `reject` — `TryResolveAttemptedAct` has no production caller and speculative aliases: the spec mandates an additive internal resolver with these aliases; the fix would edit the spec.
- `reject` — Resolver unusable by consumers (acceptance-auditor): same spec mandate.
- `low` — Witness label `nameof(ExpireWorkItem)` hard-coded in handlers: the spec sanctions it and `WorkItemLifecycleTests` pins it; a constant adds surface with no named harm.
- `low` — Same hard-coded witness label (acceptance-auditor): same reasoning.
- `false` — `Decide` ignores irrelevant flags: every caller passes only its own act's flag; no misuse exists.
- `reject` — Handlers derive intent from `outcome.Target`: the spec mandates consuming `Target`; the observable risk is the verification-gap patch.
- `low` — Mutation tests embed whitespace-padded rows: reformatting fails loudly ("snippet not found"); the fix is a rewrite.
- `low` — Parser fragile to `###`, escaped pipes, English phrases: the doc uses none; failures are fail-closed.
- `low` — Duplicated tests and hard-coded counts: cosmetic.
- `low` — No fitness test banning local status logic: the remaining local checks are witness, identity, and content validation, not status tables; a new analyzer test exceeds a direct fix.
- `low` — Tables before the first `##` heading are ignored: the doc has none; the fix adds a guard.
- `low` — `ExpectedCommandNameByAct[act]` throws `KeyNotFoundException`: the test still fails loudly; only diagnostic quality is affected.
- `low` — Parity test uses the policy as its oracle and skips event types: the policy is pinned by the doc comparator; event types are asserted in per-command tests.
- `low` — Spec, sprint, and story statuses disagree: step 6 of this review syncs them.

#### Implementation Notes

All 16 handlers in `WorkItemAggregate` now delegate status legality and durable `AttemptedAct` labels to `WorkItemLifecycle`, consume `LifecycleOutcome.Target` for target-dependent branches (`ReportProgress`, `SpawnChild`, `RejectWorkItem`), and verify every emitted batch through `WorkItemLifecycle.VerifyEmittedTarget`. `LifecycleTransitionMatrixParser` mechanically compares all 8 Markdown tables in `docs/lifecycle-transition-matrix.md` against `WorkItemLifecycle`. Initial verification passed: 672/672 unit tests, 400/400 architecture tests, 3/3 property tests, and 46/46 focused integration tests (0 skips, 0 new warnings).

#### Spec Change Log

2026-12-01 — Completed 3-layer independent review (`blind-hunter`, `edge-case-hunter`, `verification-gap`), triaged 21 findings (4 rejected as false, 17 grouped into 6 surgical patches, 0 intent gaps, 0 spec defects, 0 deferred items). Applied all 6 patches via the implementation subagent and re-verified: 690/690 unit tests, 414/414 architecture tests, 3/3 property tests, and 46/46 focused integration tests passed (0 warnings in modified files, 0 skips).

#### Review Triage Log

| Layer | Location | Verdict | Route | Evidence |
| --- | --- | --- | --- | --- |
| `blind-hunter` | `src/Hexalith.Works.Server/Aggregates/LifecycleDecision.cs`, `LifecycleOutcome.cs` | `low` | patch | `LifecycleDecision.Accept == 0` causes `default(LifecycleOutcome)` to fail open with `Target == Unknown` and null `AttemptedAct`; making `Reject = 0` and validating factory invariants is a trivial fail-closed fix. |
| `blind-hunter` | `src/Hexalith.Works.Server/Aggregates/WorkItemLifecycle.cs` | `false` | reject | `WorkItemState` resides in `Hexalith.Works.Contracts` (frozen and inward of `Server` by dependency-direction rules); each handler emits its own concrete event type and unit tests verify both concrete event types and `WorkItemState.Apply` parity. |
| `blind-hunter` | `src/Hexalith.Works.Server/Aggregates/WorkItemLifecycle.cs`, `Hexalith.Works.Server.csproj`, `docs/lifecycle-transition-matrix.md` | `false` | reject | `WorksRecoveryEventDecoder` already accepts all historical non-null `AttemptedAct` values, `Projections` is forbidden from referencing `Server`, and keeping `WorkItemLifecycle` internal without changing public NuGet API is explicitly required by the spec. |
| `blind-hunter` | `src/Hexalith.Works.Server/Aggregates/WorkItemAggregate.cs` | `false` | reject | None of the 6 non-terminal/creation acts can return `NoOp` from `WorkItemLifecycle.Decide`, and `ReportProgress`'s second `Decide` runs only after `from == InProgress` is confirmed and immediately passes through `VerifyEmittedTarget`. |
| `blind-hunter` | `src/Hexalith.Works.Server/Aggregates/WorkItemAggregate.cs`, `docs/lifecycle-transition-matrix.md` | `false` | reject | Preserving `LinkConversation` same-link/conflict precedence, `ExpireWorkItem` witness-guard `"ExpireWorkItem"` label, and routing `HandleDelegatedCascadeExpiry` status rejection via `WorkItemLifecycle` (`"Expire"`) match the frozen spec and are documented in `docs/lifecycle-transition-matrix.md:20-21,96,126-127`. |
| `blind-hunter` | `docs/lifecycle-transition-matrix.md:177,228,299`, `src/Hexalith.Works.Server/Aggregates/WorkItemAggregate.cs:556` | `low` | patch | Verified real wording contradictions: line 299 says the 4 terminal duplicates are the only terminal `NoOp`s (contradicting same-link `LinkConversation`), line 228 says `Assigned + Reject` is the only flag-dependent accept cell without scoping to the 9-act table, line 177 omits expiry-witness rejection, and `WorkItemAggregate.cs:556` says `Unknown` rejects every lifecycle command despite `CreateWorkItem`. |
| `blind-hunter` | `tests/Hexalith.Works.ArchitectureTests/FitnessTests/LifecycleTransitionMatrixParser.cs` | `medium` | patch | Verified real parser gaps: `ValidateCommandsTable` ignores `row[2]` (`Success event`), `Command` columns accept short act labels via `TryResolveAttemptedAct`, `ValidateIdempotentNoOpTable` sweeps only `requeue` and accepts `(Requeue: ...)` on non-`Reject` commands. |
| `blind-hunter` | `tests/Hexalith.Works.ArchitectureTests/FitnessTests/LifecycleTransitionMatrixParser.cs` | `medium` | patch | Verified real parser gaps: `ValidateAgainstPolicy` skips the `Conversation-link act` table and ignores extra unexpected tables, and `ParseTablesBySection` does not ignore fenced code blocks. |
| `blind-hunter` | `tests/Hexalith.Works.ArchitectureTests/FitnessTests/LifecycleTransitionMatrixDocTests.cs` | `low` | patch | Full Contracts-assembly durable-catalog reflection belongs to Story 5.4, but asserting that every command type handled by `WorkItemAggregate.Handle(...)` maps 1:1 to `LifecycleAct` is a direct, non-invasive Story 5.2 completeness guard. |
| `blind-hunter` | `tests/Hexalith.Works.UnitTests/WorkItemReEstimateTests.cs`, `WorkItemLifecycleTests.cs` | `low` | patch | Verified: both precedence tests use unestimated states (`InitialEffort == null`) and invalid numeric inputs (`-5m`/`0m`), so they do not independently prove status rejection precedes unit-mismatch rejection. |
| `blind-hunter` | `tests/Hexalith.Works.UnitTests/WorkItemLifecycleTests.cs`, `WorkItemSuspendResumeTests.cs` | `medium` | patch | Verified: missing direct tests for `DecideResume` edge cases, undefined `(WorkItemStatus)999`, `VerifyEmittedTarget` (`NoOp`, `default`, `null` events/element, `SpawnChild` mismatch, valid 2-event batch), and null `SuspendWorkItem.AwaitConditions`. |
| `blind-hunter` | `tests/Hexalith.Works.ArchitectureTests/FitnessTests/LifecycleTransitionMatrixDocTests.cs` | `low` | patch | Verified: `ValidateCancelExpireTable`, `CompareRejectCell` dual-branch cells, missing/duplicate command and no-op rows, and malformed separator/column-count parser paths lack mutation tests. |
| `blind-hunter` | `tests/Hexalith.Works.IntegrationTests/AwaitConditionSerializationContractFlowTests.cs` | `low` | patch | Verified: `Competing_resumes_on_ordered_duplicate_conditions_converge_across_json_round_trip` never advances `write` past `WorkItemSuspended` or asserts post-resume `write`/`replay` convergence. |
| `edge-case-hunter` | `src/Hexalith.Works.Server/Aggregates/WorkItemLifecycle.cs:226-256` | `low` | patch | Verified: `VerifyEmittedTarget` accepts `default(LifecycleOutcome)` or `Unknown` target on a status-preserving event from `Unknown`; grouped with `LifecycleDecision` fail-closed default fix. |
| `edge-case-hunter` | `tests/Hexalith.Works.ArchitectureTests/FitnessTests/LifecycleTransitionMatrixParser.cs:720-735` | `medium` | patch | Verified: `TryParseSimpleCell` strips from the first `(` to a trailing `)`, allowing conflicting transitions between multiple parentheticals to pass silently. |
| `edge-case-hunter` | `tests/Hexalith.Works.ArchitectureTests/FitnessTests/LifecycleTransitionMatrixParser.cs:764-771` | `low` | patch | Verified: `Enum.TryParse` without `Enum.GetName` equality allows numeric enum strings (e.g. `→1` or row `1`) to pass as valid statuses or acts. |
| `edge-case-hunter` | `tests/Hexalith.Works.ArchitectureTests/FitnessTests/LifecycleTransitionMatrixParser.cs:256-260` | `medium` | patch | Verified: `Command` column uses `TryResolveAttemptedAct`, allowing short labels like `Assign` instead of `AssignWorkItem`; grouped with parser `Command`/`Success event` fix. |
| `edge-case-hunter` | `tests/Hexalith.Works.ArchitectureTests/FitnessTests/LifecycleTransitionMatrixParser.cs:438-450` | `low` | patch | Verified: `ValidateIdempotentNoOpTable` sweeps only `requeue` and not `suspendParent`/`completesWork`; grouped with parser `NoOp` fix. |
| `edge-case-hunter` | `tests/Hexalith.Works.ArchitectureTests/FitnessTests/LifecycleTransitionMatrixParser.cs:134-153` | `low` | patch | Verified: `ParseTablesBySection` does not track fenced code blocks; grouped with parser section/fence fix. |
| `edge-case-hunter` | `tests/Hexalith.Works.ArchitectureTests/FitnessTests/LifecycleTransitionMatrixParser.cs:104-121` | `medium` | patch | Verified: `ValidateAgainstPolicy` skips the `Conversation-link act` table and ignores `Success event` cells; grouped with parser table/column completeness fix. |
| `verification-gap` | `src/Hexalith.Works.Server/Aggregates/WorkItemLifecycle.cs:157-186` | `medium` | patch | Pre-verified gap: `WorkItemLifecycle.DecideResume` consumed-key `NoOp` guards lack tests for keyless `ResumeWorkItem` on never-suspended `InProgress` and for late duplicate `ResumeWorkItem` after a resumed item reaches `Completed`, `Cancelled`, or `Expired`. |

#### Verification

**Commands:**
- `dotnet test --project tests/Hexalith.Works.UnitTests/Hexalith.Works.UnitTests.csproj -c Debug` -- all pass, 0 warnings/skips.
- `dotnet test --project tests/Hexalith.Works.ArchitectureTests/Hexalith.Works.ArchitectureTests.csproj -c Debug` -- all pass, 0 skips.
- `dotnet test --project tests/Hexalith.Works.PropertyTests/Hexalith.Works.PropertyTests.csproj -c Debug` -- all pass, 0 warnings/skips.
- Build `tests/Hexalith.Works.IntegrationTests/Hexalith.Works.IntegrationTests.csproj -c Debug` and run the 5 focused integration classes -- all pass, 0 skips.

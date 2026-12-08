---
epic: epic-stabilize-the-work-item-contract-and-planning-record
date: 2026-12-08
verdict: accepted-with-open-items
criteria: declared
headless: false
---

# Retrospective — Stabilize the Work Item Contract and Planning Record

## Epic summary

- **Epic:** [epic-stabilize-the-work-item-contract-and-planning-record.md](epic-stabilize-the-work-item-contract-and-planning-record.md) (`epic-stabilize-the-work-item-contract-and-planning-record`, Epic 5 — *Stabilize the Work Item Contract and Planning Record*).
- **Completion status:** 5 / 5 tickets `done` (`pending_tickets` is empty; 0 tickets remaining at `built`).
- **Going-in concerns:** None raised by the user.

### Tickets (build order from `tickets.py status`)

| Ref | Ticket | Covers | Status / State | Plan & Diff Range(s) |
|---|---|---|---|---|
| 5.1 | Make Progress and Event Ordinals Overflow-Safe | R4 | done / done | [5.1 plan](tickets/story-make-progress-and-event-ordinals-overflow-safe-plan.md) — no frontmatter `baseline_revision` (`legacy_done: true`; archived `baseline_commit: 58f8ae78`); recovered mainline commits `352c2339~1..352c2339` and `337caea9~1..337caea9` (+881 / -21 across 11 / 4 files) |
| 5.2 | Make the Lifecycle Authority Executable and Singular | R2 | done / done | [5.2 plan](tickets/story-make-the-lifecycle-authority-executable-and-singular-plan.md) — no frontmatter `baseline_revision` (`legacy_done: true`; archived `baseline_commit: 352c2339`); recovered mainline commits `75de15eb~1..75de15eb` and `f70a521b~1..f70a521b` (+3,126 / -259 across 15 / 5 files) |
| 5.4 | Derive Durable Catalog Completeness from Contracts | R3 | done / done | [5.4 plan](tickets/story-derive-durable-catalog-completeness-from-contracts-plan.md) — no frontmatter `baseline_revision` (migrated v6 oneshot + review follow-up); recovered mainline commits `cd741823~1..cd741823`, `f6436a55~1..f6436a55`, `c5dbb539~1..e116736b` (+1,375 / -524 across 28 / 2 / 34 files; landed interleaved with 5.5 on 2026-12-03) |
| 5.3 | Preserve Re-Estimate Overrun and Enforce Bounded Act Notes | R3, R5 | done / done | [5.3 plan](tickets/story-preserve-re-estimate-overrun-and-enforce-bounded-act-notes-plan.md) — no frontmatter `baseline_revision` (`legacy_done: true`; archived `baseline_commit: f70a521b`); contiguous range `f70a521b..dfedf27c` (3 commits, +2,844 / -274 across 23 files) |
| 5.5 | Enforce the Obligation Bound Without Rewriting History | R1 | done / done | [5.5 plan](tickets/story-enforce-the-obligation-bound-without-rewriting-history-plan.md) — recorded frontmatter `baseline_revision: dfedf27cec95650fee0b981d32e1ac896868b069`; cut at `46000faa` (`docs(works): record acceptance of the obligation bound`), excluding post-epic commits `a4ba074b..HEAD`. Full span `dfedf27c..46000faa` has 57 commits (1 merge, `merges_measured=1/1`) overlapping Story 5.4's 5 commits plus intervening CiCd, submodule-sync, and v6→v7 BMAD migration commits; Story 5.5's own commits span `7bda2802` through `46000faa`. |

- **Deduplicated epic span:** `58f8ae78..46000faa` (66 commits, `merge_count: 1`, `merges_measured: 1`, `binary_revisions: 0`; 15 `src/` files touched totaling `+878 / -266` net `+612` lines; 7 `docs/` files touched totaling `+787 / -267` net `+520` lines). The single merge commit (`90761b64`) reports `merge_files` containing only `references/Hexalith.Platform` (`+1/-1`).
- **Cut note:** Commits `a4ba074b..844aadaa` landed after Story 5.5's acceptance commit `46000faa` (CiCd delivery, platform hosting migration closeout, Aspire fix, BMAD 7.2.1, TEA story 1.1 migration) and are excluded from the epic diff.

### Trace report (`tickets.py trace`)

- `clean: true`, `refined: true`.
- `declared_ids`: `["R1", "R2", "R3", "R4", "R5"]` — `uncovered_ids: []`, `dangling_covers: []`, `covers_drift: []`.
- `declared_invariants`: `["C1", "C2", "C4"]` — `dangling_invariants: []`.
- `declared_okrs`: `[]` (legacy v6→v7 migrated epic without OKR declarations; `unmapped_okrs: []`).
- `plan_coverage`: all 5 tickets linked to plans with `missing_ids: []`, `missing_context: []` (5.1, 5.2, 5.3 flagged `legacy_done: true`).

### Evidence inventory

- **Available and read:**
  - Epic file (`epic-stabilize-the-work-item-contract-and-planning-record.md`) and `tickets/tickets.toml`.
  - All 5 ticket entries via `tickets.py find` and all 5 plan files in full (including archived `## Prior builds`, `<frozen-after-approval>` blocks, review triage logs, and verification records).
  - Git history and `git_evidence.py` outputs for the full epic span (`58f8ae78..46000faa`) and every ticket range.
  - Previous epic retrospective: [epic-assign-discover-and-operate-work-reliably-retrospective.md](../epic-assign-discover-and-operate-work-reliably/epic-assign-discover-and-operate-work-reliably-retrospective.md) (Epic 4, sibling predecessor in `epics` order).
  - Deferred-work ledger: [deferred-work.md](../../deferred-work.md) (`DW-89`–`DW-102`).
  - Companion architecture document (`_bmad-output/initiative-works/architecture-works/architecture-works.md`) available on demand for cited AD sections (AD-13, AD-17, AD-29).
- **Missing / narrowed:**
  - **Story files:** `story_file: null` for all 5 entries (stories were migrated from v6 into the plan files' `## Prior builds` sections; requirements/ACs are preserved there and in `tickets.toml`).
  - **Run folders:** None present under the epic folder.
  - **Session logs:** No conversation/session logs exist in the repository for Stories 5.1–5.5. Process-lesson analysis from raw session transcripts is skipped/narrowed to what is explicitly recorded in git history, plan review triage logs, and verification sections.
  - **Working-tree state at retro time:** `references/Hexalith.Builds` shows local uncommitted pointer drift (`d4d4ba5d...4335a967`) relative to `HEAD` (`844aadaa`); noted separately and never modified by this run.

## Findings

Every finding below was derived across the epic diff (`58f8ae78..46000faa`) and verified directly against the primary repository sources. All dispositions below were confirmed by the user in Phase 4 (Phase 3 team discussion skipped).

### Cross-story & diff-scope review (`bmad-review`: `adversarial`, `edge-case-hunter`, `verification-gap`)

1. **[F1] Stale pre-Story-5.5 options binder in `WorksSdkRecoveryProfileTests`** *(verification-gap)*
   - **Source:** [WorksSdkRecoveryProfileTests.cs](../../../../../tests/Hexalith.Works.IntegrationTests/WorksSdkRecoveryProfileTests.cs#L23-L46) (`L82-L95`, `L135-L143`) vs [WorksRecoveryExtensions.cs](../../../../../src/Hexalith.Works/Runtime/WorksRecoveryExtensions.cs#L19-L33) (`L53-L72`, `L108-L126`; commits `81b24235`, `bc18398e`).
   - **Evidence:** `BindProcess` duplicates the deleted pre-Story-5.5 `EventStoreProcessOptions` binding (leaving `MaxEventBytes` at 64 KiB instead of Works' 1.5 MiB default and checking `is null` instead of `string.IsNullOrWhiteSpace`). In Platform mode `ComposedProfileFitsTwelveSourcesAndFiveEffects` skips DI `IOptions<EventStoreProcessOptions>` validation, and `ExactFiveEffectQuantumIsAccepted` never builds DI services — validating the composed smoke profile against stale 64 KiB limits.
   - **Disposition:** **Fix now** (instance) · **Upstream lesson:** Search tests for shadow option binders whenever changing DI options registration in a runtime extension.

2. **[F2] `LifecycleTransitionMatrixDocTests` not migrated to Story 5.4's `DurableContractDiscovery.IsCommand`** *(adversarial + verification-gap)*
   - **Source:** [LifecycleTransitionMatrixDocTests.cs](../../../../../tests/Hexalith.Works.ArchitectureTests/FitnessTests/LifecycleTransitionMatrixDocTests.cs#L12-L29) (`L75-L101`, `L415-L426`; Story 5.2 `75de15eb`) vs [DurableContractDiscovery.cs](../../../../../tests/Shared/DurableContractDiscovery.cs#L19-L20) (Story 5.4 `c5dbb539`).
   - **Evidence:** Story 5.2 landed two days before Story 5.4; `LifecycleTransitionMatrixDocTests` still hardcodes the 15-element `RequiredCommands` array and compares `WorkItemAggregate.Handle` only against `Enum.GetValues<LifecycleAct>()` rather than reconciling against `DurableContractDiscovery.IsCommand`. A new durable command added to `Contracts` and handled outside `WorkItemAggregate.Handle` would escape the singular lifecycle authority gate.
   - **Disposition:** **Fix now** (instance; pairs with `DW-98`) · **Upstream lesson:** When a shared discovery utility lands late in an epic, sweep sibling architecture fitness tests in the same pass.

3. **[F3] `docs/development-assurance.md` still states `PolymorphicSerializations` `2.0.5` after `2.0.6` reconciliation** *(adversarial + edge-case-hunter)*
   - **Source:** [development-assurance.md](../../../../../docs/development-assurance.md#L17-L26) vs [source-debug-dependencies.json](../../../../../tools/source-debug-dependencies.json#L9-L13) (commit `d12401a4`).
   - **Evidence:** Prose states Release consumes signed `2.0.5` packages from `v2.0.5` (`dd42b8d0...`), contradicting `tools/source-debug-dependencies.json` (`releaseVersion: "2.0.6"`) and `Hexalith.Builds`.
   - **Disposition:** **Fix now** (instance) · **Upstream lesson:** Avoid duplicating mutable Release version pins in prose outside `tools/source-debug-dependencies.json` unless guarded by a doc-marker check.

4. **[F4] Snapshot-only `AwaitConditions` loss (`DW-96`) omitted from Story 5.3's migration runbook** *(adversarial + edge-case-hunter)*
   - **Source:** [WorkItemState.cs](../../../../../src/Hexalith.Works.Contracts/State/WorkItemState.cs#L49-L67) (commit `8231bf3e`), [re-estimate-overrun-migration.md](../../../../../docs/operations/re-estimate-overrun-migration.md#L151-L152) (Story 5.3 `26040696`–`3b7e5716`), vs [sdk-reminder-process-adoption.md](../../../../../docs/sdk-reminder-process-adoption.md#L160-L184) (Story 5.5 `81b24235`).
   - **Evidence:** Story 5.5 added a `private set` to `WorkItemState.SpawnedChildWorkItemIds` for SDK snapshot rehydration while deferring sibling `WorkItemState.AwaitConditions` (`DW-96`), and documented the `DW-96` hazard in `docs/sdk-reminder-process-adoption.md`. Story 5.3's earlier runbook instructs operators to let EventStore re-snapshot rehydrated items without warning that snapshot-only activation of a `Suspended` item drops `AwaitConditions`, causing `WorkItemLifecycle.DecideResume` to reject all subsequent resumes.
   - **Disposition:** **Fix now** (close `DW-96` by adding the matching `private set` on `WorkItemState.AwaitConditions`, or add the `DW-96` warning to `re-estimate-overrun-migration.md`) · **Upstream lesson:** Audit sibling getter-only collection properties on the same state type when fixing a snapshot rehydration defect.

5. **[F5] `RuntimeAdapterGovernanceTests` logging-guard gaps and invalid C# raw-string literal** *(adversarial + edge-case-hunter)*
   - **Source:** [RuntimeAdapterGovernanceTests.cs](../../../../../tests/Hexalith.Works.ArchitectureTests/FitnessTests/RuntimeAdapterGovernanceTests.cs#L749-L767) (`L883`, `L923`, `L976-L1044`).
   - **Evidence:** (a) Line 883 passes invalid C# `@"""..."""` instead of a valid multiline raw string literal `"""\n...\n"""`; (b) lines 750–766 still check `forbiddenLogPlaceholders` (`{Payload`, `{Command`, `{Secret`, `{Token`, `{Body`, `{EventJson`, `{Json`) via raw `string.Contains` instead of `FindLogPlaceholders` (`DW-93`), letting `{@Payload}` / `{$Command}` bypass the guard; (c) line 923 misses generic `BeginScope<T>($"...")` / `Log<T>($"...")`; (d) line 991 checks `WorkItemActNotePolicy` only once globally in `WorkItemAggregate.cs` (not per handler) and line 1041 does not replay `rejectionEvent` onto `state` (unlike Story 5.5's obligation guard).
   - **Disposition:** **Fix now** (instance; also closes `DW-93`) · **Upstream lesson:** When upgrading a shared governance test pattern in a later story, update sibling guards in the same file together.

6. **[F6] `HandleDelegatedCascadeExpiry` reports hardcoded `"LinkConversation"` identity error** *(adversarial)*
   - **Source:** [WorkItemAggregate.cs](../../../../../src/Hexalith.Works.Server/Aggregates/WorkItemAggregate.cs#L562) (`L608-L619`; touched in Story 5.2 `75de15eb`).
   - **Evidence:** `HandleDelegatedCascadeExpiry` calls `EnsureEstablishedIdentityMatches`, which throws `"LinkConversation payload identity does not match the established work-item state."`.
   - **Disposition:** **Fix now** (parameterize command name in `EnsureEstablishedIdentityMatches`) · **Upstream lesson:** Pass caller context when sharing a private guard helper across handlers.

7. **[F7] Unbounded raw whitespace padding on verbatim `Obligation` (`DW-94`)** *(adversarial)*
   - **Source:** [WorkItemObligationPolicy.cs](../../../../../src/Hexalith.Works.Contracts/ValueObjects/WorkItemObligationPolicy.cs#L34-L45), [Obligation.cs](../../../../../src/Hexalith.Works.Contracts/ValueObjects/Obligation.cs#L14) (Story 5.5 `7bda2802`–`bc18398e`).
   - **Evidence:** `WorkItemObligationPolicy` bounds trimmed length (`1..4,000`) while `Obligation` persists raw text verbatim. Near-1-MiB whitespace-padded events pass domain admission; 4–5 such events on one item can exceed `WorkItemRuntimeHistoryStore.MaxItemBytes` (4 MiB) / `WorksSourceStreamReader.MaxContextBytes` (4 MiB). Intentionally deferred per Story 5.5's frozen spec under `DW-94` (paired with `DW-90`).
   - **Disposition:** **Defer** (tracked in `DW-94` / `DW-90` for host/Platform ingress caps) · **Upstream lesson:** Specify ingress raw-byte caps alongside any domain policy that bounds trimmed text while persisting verbatim; Story 5.5's 16-commit / EventStore 6.0.0 recovery cascade stemmed directly from this gap.

8. **[F8] Defense-in-depth guard hardening gaps** *(adversarial + edge-case-hunter)*
   - **Source:** [SchemaEvolutionGoldenCorpusTests.cs](../../../../../tests/Hexalith.Works.IntegrationTests/SchemaEvolution/SchemaEvolutionGoldenCorpusTests.cs#L54-L64) (note check skips `CommandGolden`), [EventShapeGovernanceTests.cs](../../../../../tests/Hexalith.Works.ArchitectureTests/FitnessTests/EventShapeGovernanceTests.cs#L20-L40) (omits `IsSealed` on `IRejectionEvent`), [EventStoreApiSurfaceCharacterizationTests.cs](../../../../../tests/Hexalith.Works.ArchitectureTests/FitnessTests/EventStoreApiSurfaceCharacterizationTests.cs#L11-L54) (does not characterize EventStore 6.0.0's 2 MiB `MaxEventBytes` cap or `DomainProcessorStateRehydrator` private-setter behavior), [WorkItemLifecycle.cs](../../../../../src/Hexalith.Works.Server/Aggregates/WorkItemLifecycle.cs#L226-L268) (`VerifyEmittedTarget` does not check `Enum.IsDefined(from)` or validate emitted event types against `outcome.AttemptedAct`), [LifecycleTransitionMatrixParser.cs](../../../../../tests/Hexalith.Works.ArchitectureTests/FitnessTests/LifecycleTransitionMatrixParser.cs#L231-L232) (ignores markdown tables before the first `##` heading).
   - **Disposition:** **Defer** (low-risk hardening; no current defect or unmet AC) · **Upstream lesson:** None beyond existing review checklists.

9. **[F9] Verified intentional design trade-offs (recorded to avoid re-flagging)** *(adversarial)*
   - **Source:** [WorkItemAggregate.cs](../../../../../src/Hexalith.Works.Server/Aggregates/WorkItemAggregate.cs#L301-L317) (`L365-L381`, `L408-L424`, `L588-L597`), [WorksRecoveryExtensions.cs](../../../../../src/Hexalith.Works/Runtime/WorksRecoveryExtensions.cs#L30-L33) (`L58-L69`).
   - **Evidence:** (a) Evaluating `WorkItemLifecycle.Decide` and `WorkItemActNotePolicy` before `ThrowIfNull(Unit/Schedule)` is mandated by Story 5.3's frozen spec (`3b7e5716`); (b) resolving `IConfiguration` from DI in `_processOptionsBinder` matches `BindConfiguration` reload semantics (`ProcessRecoveryBindsLateConfigurationWithoutWritingToProviders`); (c) `NextSequence` omitting a negative-`Sequence` check was triaged in Story 5.1 (`WorkItemState.Sequence` is monotonically driven from `0`).
   - **Disposition:** **Accept as-is** · **Upstream lesson:** None.

### Aggregate views (`58f8ae78..46000faa`)

- **Architecture delta (clean):** Zero dependency-direction violations across all 5 `src/` projects. `Contracts` added only `System.Diagnostics.CodeAnalysis`; `Server` added `InternalsVisibleTo` for `UnitTests` and `ArchitectureTests` (`Hexalith.Works.Server.csproj:7-10`) so `WorkItemLifecycle` stays internal without expanding public NuGet API; `Projections` and `Reactor` were untouched; `Hexalith.Works` host added only `Microsoft.Extensions.Options`. `Directory.Build.props` / `Directory.Packages.props` bumped `HexalithEventStoreVersion` from `5.8.0` → `6.0.0` to support Works' 1.5 MiB recovery budget.
- **Duplication map:**
  - `WorkItemState.SpawnedChildWorkItemIds` (private setter) vs `WorkItemState.AwaitConditions` (getter-only, `DW-96`) → **F4**.
  - `WorksSdkRecoveryProfileTests.BindProcess` duplicating deleted pre-5.5 `WorksRecoveryExtensions` logic → **F1**.
  - Pre-existing ad-hoc `Contracts` assembly reflection in 4 older tests (`DW-98`) + `LifecycleTransitionMatrixDocTests` hardcoded 15 commands → **F2**.
  - `WorkItemLifecycle.ApplyStatusEffect` (`WorkItemLifecycle.cs:332-352`) intentionally mirrors `WorkItemState.Apply` due to `Server -> Contracts` direction and is pinned by policy-parity tests (accepted).
- **[F10] God-class / test-file bloat across multiple stories** *(God-class / size growth)*
  - **Source:** `git_evidence.py` (`58f8ae78..46000faa`) and current file line counts.
  - **Evidence:** Production `src/` stayed compact (`+612` net lines across 15 files; `WorkItemAggregate.cs` 560 → 632L, `WorkItemLifecycle.cs` 78 → 353L). In contrast, six test/governance files crossed 1,000 lines during Epic 5:
    - [WorksSdkProtectedHttpTests.cs](../../../../../tests/Hexalith.Works.IntegrationTests/WorksSdkProtectedHttpTests.cs): `2,266 → 2,853L` (+587L; 5 pre-existing types, 35 tests).
    - [WorkItemSharedProjectionRebuildHandlerTests.cs](../../../../../tests/Hexalith.Works.IntegrationTests/WorkItemSharedProjectionRebuildHandlerTests.cs): `1,265 → 1,889L` (+624L; 24 tests).
    - [RuntimeAdapterGovernanceTests.cs](../../../../../tests/Hexalith.Works.ArchitectureTests/FitnessTests/RuntimeAdapterGovernanceTests.cs): `725 → 1,239L` (+514L; 22 tests).
    - [WorkItemLifecycleTests.cs](../../../../../tests/Hexalith.Works.UnitTests/WorkItemLifecycleTests.cs): `641 → 1,129L` (+488L; 3 pre-existing types, 27 tests).
    - [EnvelopeCanonicalSequencingTests.cs](../../../../../tests/Hexalith.Works.IntegrationTests/EnvelopeCanonicalSequencingTests.cs): `578 → 1,107L` (+529L; 15 tests).
    - [LifecycleTransitionMatrixParser.cs](../../../../../tests/Hexalith.Works.ArchitectureTests/FitnessTests/LifecycleTransitionMatrixParser.cs): `0 → 1,042L` (nearly 3× the 353L `WorkItemLifecycle.cs` it verifies).
  - **Disposition:** **Defer** (split `WorksSdkProtectedHttpTests.cs` and `RuntimeAdapterGovernanceTests.cs` by concern when next touched) · **Upstream lesson:** Add focused companion test classes per new capability instead of appending hundreds of lines to existing integration/governance files.
- **[F11] Pattern divergence: test naming, CRLF/LF line endings, and XML doc terminology** *(Pattern divergence)*
  - **Source:** Deterministic diff scan across `58f8ae78..46000faa`.
  - **Evidence:** (a) 78 newly added test methods across Stories 5.2–5.5 use `snake_case` or mixed `Method_snake_case` despite `hexalith-llm-instructions.md:286` requiring `PascalCase`; (b) 49 touched `.cs` files have LF endings (including newly authored `LifecycleDecision.cs`, `LifecycleTransitionMatrixParser.cs`, `WorkItemOrdinalOverflowTests.cs`, `GoldenCorpusFiles.cs`, and 9 fixture files) while Story 5.3/5.5 new files use CRLF + per-file `.gitattributes` entries (`epic-1-retro-item-11`); (c) [WorkItemActNotePolicy.cs](../../../../../src/Hexalith.Works.Contracts/ValueObjects/WorkItemActNotePolicy.cs#L153-L158) says `"UTF-16 characters"` whereas [WorkItemObligationPolicy.cs](../../../../../src/Hexalith.Works.Contracts/ValueObjects/WorkItemObligationPolicy.cs#L200-L208) says `"UTF-16 code units"`, and note-bearing commands still omit XML docs (`DW-92`).
  - **Disposition:** **Defer** (track under existing `epic-1-retro-item-11` and `DW-92`; use `PascalCase` for new tests) · **Upstream lesson:** Settle `.gitattributes` once at repo level rather than adding per-file entries story by story.
- **[F12] Spec-to-implementation & build-order reconciliation** *(Spec reconciliation)*
  - **Source:** [tickets.toml](tickets/tickets.toml), [epics.md](../../archive-v6/epics.md#L3134-L3162), and git log (`58f8ae78..46000faa`).
  - **Evidence:** (a) `tickets.toml` declares `5.3 after = [2, 4]` and `5.5 after = [4]`, yet 5.3 completed (`26040696..dfedf27c`, 2026-12-01) and 5.5 started (`7bda2802`, 2026-12-01) two days before 5.4 landed (`cd741823..e116736b`, 2026-12-03). Because neither 5.3 nor 5.5 added a durable contract type (catalog stayed at 40), no un-gated type shipped, and 5.4 subsequently validated all 40 types; however, building out-of-order contributed to F2. (b) Story 5.5's `tickets.toml` / archived `epics.md` text mentions only `CreateWorkItem`/`WorkItemCreated` and `"4,000 characters"`, while the approved plan and shipped code also cover `SpawnChild`/`ChildSpawned` and `"UTF-16 code units"` (`DW-99`). (c) Migrated plans for 5.1, 5.2, and 5.5 retain unchecked `- [ ]` boxes in archived `## Implementation tasks` sections while all execution tasks are `[x]`. (d) All Epic 5 Requirements (`R1`–`R5`), Constraints (`C1`, `C2`, `C4`), and `Done when` criteria are met in shipped code and tests.
  - **Disposition:** **Accept as-is** for out-of-order delivery; **Propose spec reconciliation** (owner: `bmad-agent-po` / human) for `DW-99` (`SpawnChild`/`ChildSpawned` and UTF-16 code-unit wording). · **Upstream lesson:** Respect `after` dependencies when a prerequisite delivers shared verification infrastructure, and split pure-domain contract stories from cross-module transport/recovery-budget stories when upstream SDK caps surface.

## Behavior verification

Exercised compiled Release binaries (`Hexalith.Works.slnx`, `Configuration=Release`, `-warnaserror -m:1`, published `Hexalith.EventStore` `6.0.0` NuGet packages; 0 errors, 19 pre-existing Aspire `CS0618` warnings in untouched Platform/integration test files):

- **UnitTests (`Hexalith.Works.UnitTests`):** **894 / 894 passed**, 0 failed, 0 skipped (1.64s). Covers 5.1 overflow-safe effort & ordinal preflight, 5.2 10-status × 15-act `WorkItemLifecycle` & duplicate `AwaitConditions` / competing `Resume`, 5.3 `WorkItemActNotePolicy` & `ReEstimate` overrun preservation, and 5.5 `WorkItemObligationPolicy` verbatim admission & precedence.
- **PropertyTests (`Hexalith.Works.PropertyTests`):** **3 / 3 passed** (100 FsCheck cases each), 0 failed, 0 skipped (0.89s).
- **ArchitectureTests (`Hexalith.Works.ArchitectureTests`):** **511 / 511 passed**, 0 failed, 0 skipped (34.6s). Verifies cell-for-cell `docs/lifecycle-transition-matrix.md` parity, 1:1 `WorkItemAggregate.Handle` → `LifecycleAct` mapping, non-contract durable boundaries, note/obligation log redaction, and kernel dependency purity.
- **End-to-end IntegrationTests (14 Epic 5 classes, compiled Release binary):** **349 / 349 passed**, 0 errors, 0 failed, 0 skipped:
  - Real Kestrel HTTP `POST /process` + JWT `EventStoreWorkload` auth + public gateway HTTP 422 `ProblemDetails` no-echo + near-1-MiB padded obligation persistence (`WorksSdkProtectedHttpTests`: 147/147, 94.0s).
  - Shared projection rebuild (`WorkItemSharedProjectionRebuildHandler`), `GetWorkItemQueryHandler`, and `WhatsNextQueryHandler` overrun & historical oversized-obligation parity/redaction (`WorkItemSharedProjectionRebuildHandlerTests`: 44/44).
  - Canonical `EventPersister`/`EventStreamReader` sequencing, rejection-only envelope advancement, and 1.5 MiB recovery budget (`EnvelopeCanonicalSequencingTests`: 35/35; `WorksSdkRecoveryProfileTests`: 10/10).
  - `AggregateActor` ordinal-exhaustion preflight before append/publish (`WorkItemOrdinalOverflowDispatchTests`: 5/5).
  - Contract round-trip & snapshot/historical replay (`WorkItemCreateContractFlowTests`: 21/21; `AwaitConditionSerializationContractFlowTests`: 10/10; `WorkItemProgressContractFlowTests`: 7/7; `WorkItemReEstimateRescheduleContractFlowTests`: 6/6).
  - Assembly-derived durable catalog completeness & frozen byte-for-byte golden corpora (`WorkItemSerializationRegistrationTests`: 16/16; `SchemaEvolutionGoldenCorpusTests`: 23/23; `GoldenCorpusFilesTests`: 15/15; `EventPersisterGoldenCorpusTests`: 6/6; `CommandGoldenCorpusTests`: 4/4).
- **Narrowed scope (not re-executed in this retrospective run):** Full multi-container Docker/Dapr/Aspire `scripts/verify-platform-parity-ci.sh` fleet topology; last qualified at Story 5.5 closure on 2026-12-06/07 against Platform `2320407e` and EventStore `6.0.0` (11/11 rows, 44/44 proofs, including complete-fleet rollback and tenant-scoped subscriber retry).

## Previous-retro follow-through

Checked against [epic-assign-discover-and-operate-work-reliably-retrospective.md](../epic-assign-discover-and-operate-work-reliably/epic-assign-discover-and-operate-work-reliably-retrospective.md) (§9 Action Items and §6 unlanded Epic 3 carryovers):

| Previous action item (Owner) | Landed? | Source evidence |
|---|---|---|
| Epic 4 #1 — Close test-count drift before review (Amelia / Dev) | **Partial** | Exact per-run counts recorded across Stories 5.2–5.5 with no blocking count-drift findings; `test-summary.md` retired in v6→v7 migration; 5.1 had one rejected low-severity pre/post-patch `644` vs `642` note ([5.1 plan](tickets/story-make-progress-and-event-ordinals-overflow-safe-plan.md#L222)). |
| Epic 4 #2 — Require authored proof for every live/restart/recovery AC before claiming done (Amelia / Dev, Dana / QA) | **Yes** | Story 5.5 stayed `in-review` until the live fleet near-limit delivery and complete-fleet rollback retry proof ([WorksSubscriberRollbackProof.cs](../../../../../tests/Hexalith.Works.IntegrationTests/WorksSubscriberRollbackProof.cs), commit `c9f8fa03`) executed and passed ([5.5 plan](tickets/story-enforce-the-obligation-bound-without-rewriting-history-plan.md#L676-L711)). |
| Epic 4 #3 — Stand up an infra-equipped test lane so live smoke lanes run rather than skip (Charlie) | **Yes** | [.github/hexalith-ci.json](../../../../../.github/hexalith-ci.json#L16-L24) defines the `platform-parity` job (`aspire: true`, `dapr: true`) running `scripts/verify-platform-parity-ci.sh` (passed in [CI run 47655384094](https://github.com/Hexalith/Hexalith.Works/actions/runs/47655384094/job/146102735875)). |
| Epic 4 #4 — Decide EventStore domain-wide stream-read seam (E1/E2) (Charlie) | **Yes** | Formalized via SDK shared-projection rebuild (`/project/rebuild/shared/v1`, [CHANGELOG.md](../../../../../CHANGELOG.md#L66-L73)) and per-aggregate recovery ([docs/sdk-reminder-process-adoption.md](../../../../../docs/sdk-reminder-process-adoption.md)); `StreamsController` null-`AggregateId` 400 documented in [docs/eventstore-api-surface-constraints.md](../../../../../docs/eventstore-api-surface-constraints.md#L222). |
| Epic 4 #5 — Resolve submodule drift (D6) so `git status` is clean between stories (Administrator) | **Partial / Recurred** | Guarded by `scripts/verify-source-debug.py` and `tools/source-debug-dependencies.json`, yet `Hexalith.Builds` / submodule drift recurred repeatedly during Epic 5 (commits `76744e4c`, `098c2544`, `871b4f88`, `649478e2`, `b7b076a0`, `83521813`, `844aadaa`) and `references/Hexalith.Builds` is locally modified (`d4d4ba5d...4335a967`) at retro time. |
| Epic 4 #6 — Reconcile `architecture.md`, `README.md`, and `CHANGELOG.md` with Epic 4 (Paige / Tech Writer) | **Yes** | Applied in Epic 4 §11 and maintained through Platform hosting cutover ([CHANGELOG.md](../../../../../CHANGELOG.md#L75-L100)); Epic 5 entries intentionally omitted per Conventional Commit release-note convention ([5.3 plan](tickets/story-preserve-re-estimate-overrun-and-enforce-bounded-act-notes-plan.md#L241)). |
| Epic 3 A5 (carried in Epic 4 §6) — Decide D1 (`SpawnChild.MaxDepth = 32` literal duplication) and D2 (cross-tenant-ancestor diagnostic) | **No evidence found** | [SpawnChild.cs](../../../../../src/Hexalith.Works.Contracts/Commands/SpawnChild.cs#L42) and [CreateWorkItem.cs](../../../../../src/Hexalith.Works.Contracts/Commands/CreateWorkItem.cs#L41) still duplicate `int MaxDepth = 32` alongside [WorkTreeDepthPolicy.cs](../../../../../src/Hexalith.Works.Server/Aggregates/WorkTreeDepthPolicy.cs#L5). |

## Action items

All items below were confirmed by the user in Phase 4 as proposed follow-up work for the normal dev/PO loop (none auto-applied during this retrospective).

### Proposed remediation (Dev)

1. **[A1] Replace stale shadow options binder in `WorksSdkRecoveryProfileTests`** *(Owner: Dev · Source: F1, [WorksSdkRecoveryProfileTests.cs](../../../../../tests/Hexalith.Works.IntegrationTests/WorksSdkRecoveryProfileTests.cs#L135-L143))* — Replace hand-rolled `BindProcess` with DI-registered `IConfigureOptions<EventStoreProcessOptions>` from `AddWorksReminderAndCascadeRecovery` and assert Works' `1536 * 1024` `MaxEventBytes` default.
2. **[A2] Migrate `LifecycleTransitionMatrixDocTests` onto `DurableContractDiscovery.IsCommand`** *(Owner: Dev · Source: F2, [LifecycleTransitionMatrixDocTests.cs](../../../../../tests/Hexalith.Works.ArchitectureTests/FitnessTests/LifecycleTransitionMatrixDocTests.cs#L12-L29))* — Derive expected commands from `DurableContractDiscovery.ConcreteTypes(typeof(WorksContractsAssembly).Assembly).Where(DurableContractDiscovery.IsCommand)` and reconcile `WorkItemAggregate.Handle` against reflected durable commands (pairs with `DW-98`).
3. **[A3] Reconcile `docs/development-assurance.md` with `PolymorphicSerializations` `2.0.6`** *(Owner: Dev / Docs · Source: F3, [development-assurance.md](../../../../../docs/development-assurance.md#L17-L26), [source-debug-dependencies.json](../../../../../tools/source-debug-dependencies.json#L9-L13))* — Update prose from `2.0.5` (`dd42b8d0...`) to match the active `2.0.6` manifest pin or reference the manifest directly.
4. **[A4] Close `DW-96` snapshot-only `AwaitConditions` gap (or add runbook warning)** *(Owner: Dev · Source: F4, [WorkItemState.cs](../../../../../src/Hexalith.Works.Contracts/State/WorkItemState.cs#L49-L67), [re-estimate-overrun-migration.md](../../../../../docs/operations/re-estimate-overrun-migration.md#L151-L152))* — Add a matching `private set` on `WorkItemState.AwaitConditions` with snapshot-only replay tests, or add the `DW-96` `Suspended` snapshot-only hazard warning to `docs/operations/re-estimate-overrun-migration.md` until `DW-96` lands.
5. **[A5] Close `RuntimeAdapterGovernanceTests` logging and note-policy guard gaps** *(Owner: Dev · Source: F5, [RuntimeAdapterGovernanceTests.cs](../../../../../tests/Hexalith.Works.ArchitectureTests/FitnessTests/RuntimeAdapterGovernanceTests.cs#L749-L1044))* — Fix the invalid C# `@"""..."""` literal on line 883, route the 7 remaining `forbiddenLogPlaceholders` through `FindLogPlaceholders` (closing `DW-93`), allow generic `<...>` on `Log`/`BeginScope` calls, and bring Story 5.3's note guard up to Story 5.5's per-handler + `state.Apply(rejectionEvent)` standard.
6. **[A6] Parameterize command name in `WorkItemAggregate.EnsureEstablishedIdentityMatches`** *(Owner: Dev · Source: F6, [WorkItemAggregate.cs](../../../../../src/Hexalith.Works.Server/Aggregates/WorkItemAggregate.cs#L608-L619))* — Pass the caller command name so `HandleDelegatedCascadeExpiry` reports `ExpireWorkItem` rather than a hardcoded `"LinkConversation"` identity error.

### Proposed spec reconciliation (PO)

7. **[A7] Reconcile Story 5.5 wording for `SpawnChild`/`ChildSpawned` and UTF-16 code units** *(Owner: PO / `bmad-agent-po` · Source: F12, `DW-99`, [tickets.toml](tickets/tickets.toml), [epics.md](../../archive-v6/epics.md#L3134-L3162))* — Update historical planning/ticket wording so it matches the approved Story 5.5 plan and shipped implementation covering both `CreateWorkItem`/`WorkItemCreated` and `SpawnChild`/`ChildSpawned` in UTF-16 code units.

### Process lessons (Team / Maintainers)

- **Gate story starts on shared-utility prerequisites:** Respect `tickets.toml` `after` edges when a prerequisite delivers shared test/discovery infrastructure (Story 5.4's `DurableContractDiscovery`), or sweep sibling fitness tests when it lands (`F2`, `F12`).
- **Sweep shadow test binders and sibling state properties:** When modifying DI options binding (`WorksRecoveryExtensions`) or snapshot rehydration (`WorkItemState`), audit tests for duplicate option binders (`F1`) and sibling getter-only collections (`F4`).
- **Bound transport/ingress impacts upfront and split large test files:** Specify transport/ingress raw-byte caps alongside trimmed-length verbatim domain policies (`F7`/`DW-94`), split cross-module recovery-budget work into its own story when upstream SDK caps surface (`F12`), and add companion test classes instead of growing existing integration/governance files past 1,000 lines (`F10`).
- **Settle `.gitattributes` repo-wide:** Resolve `epic-1-retro-item-11` once at repo level instead of adding per-file `whitespace=cr-at-eol` workarounds story by story (`F11`).

## Decision records

Three decisions from Epic 5's `<frozen-after-approval>` blocks passed the ADR test (hard to reverse, surprising without context, result of a real trade-off, and not already recorded under `docs/decisions/`). All three were approved by the user and written:

| Decision | Source plan & commit(s) | Governed IDs | Approved? | File written |
|---|---|---|---|---|
| Reuse existing v1 rejection contracts for bounded act notes and obligations | [5.3 plan](tickets/story-preserve-re-estimate-overrun-and-enforce-bounded-act-notes-plan.md) (`26040696`), [5.5 plan](tickets/story-enforce-the-obligation-bound-without-rewriting-history-plan.md) (`7bda2802`) | R1, R3, C2 | Yes | [adr-reuse-v1-rejections-for-bounded-notes-and-obligations.md](../../../../../docs/decisions/adr-reuse-v1-rejections-for-bounded-notes-and-obligations.md) |
| Store obligations verbatim while bounding trimmed admission length | [5.5 plan](tickets/story-enforce-the-obligation-bound-without-rewriting-history-plan.md) (`7bda2802`, `8231bf3e`) | R1, C2 | Yes | [adr-verbatim-obligation-storage-with-trimmed-admission-bound.md](../../../../../docs/decisions/adr-verbatim-obligation-storage-with-trimmed-admission-bound.md) |
| Set Works process recovery envelope budget default to 1.5 MiB | [5.5 plan](tickets/story-enforce-the-obligation-bound-without-rewriting-history-plan.md) (`00ee0fcd`, `81b24235`, `bc18398e`, `47db3b33`) | R1, C1, C2 | Yes | [adr-works-1536kib-process-envelope-budget-default.md](../../../../../docs/decisions/adr-works-1536kib-process-envelope-budget-default.md) |

## Acceptance verdict

- **Verdict:** `accepted-with-open-items` *(confirmed by user; matches machine verdict)*
- **Criteria:** `declared` (Requirements `R1`–`R5`, Constraints `C1`, `C2`, `C4`, and `Done when` in [epic-stabilize-the-work-item-contract-and-planning-record.md](epic-stabilize-the-work-item-contract-and-planning-record.md); `tickets.py trace` clean with 0 uncovered IDs and `pending_tickets` empty — 5/5 stories `done`, 0 at `built`).
- **Evidence:**
  - **R1 (Obligation bound without rewriting history):** `WorkItemObligationPolicy` (1–4,000 trimmed UTF-16 code units) enforced on `CreateWorkItem` and `SpawnChild`, verbatim storage in `Obligation`, historical >4,000-unit replay verified across decoders/snapshots/projections/queries, 1.5 MiB recovery budget qualified on EventStore `6.0.0`, and Kestrel HTTP `/process` + gateway 422 no-echo verified (`5.5`).
  - **R2 (Singular executable lifecycle authority):** All 15 catalog commands (16 handlers) routed through `WorkItemLifecycle` with target consumption/verification, mechanical cell-for-cell comparison against `docs/lifecycle-transition-matrix.md` (`LifecycleTransitionMatrixDocTests`), and ordered duplicate `AwaitConditions` / competing `Resume` verified (`5.2`).
  - **R3 (Bounded act notes and derived catalog completeness):** `WorkItemActNotePolicy` (0–1,000 verbatim) enforced across `ReportProgress`, `ReEstimate`, and `RescheduleWorkItem` with log redaction (`5.3`); assembly-derived catalog completeness (`DurableContractDiscovery` / `WorkItemDurableCatalog`) verified bidirectionally against registrations and all 3 byte-frozen golden corpora (`5.4`).
  - **R4 (Overflow-safe progress and event ordinals):** Whole-batch ordinal preflight (`NextSequence(state, eventCount)`) enforced across all 16 handlers including both 2-event paths, saturating `WorkItemEffort.Report` preserved, and `AggregateActor` fault-before-append verified (`5.1`).
  - **R5 (Preserve `ReEstimate` overrun and migration):** `Done > Estimated` preserved with `Remaining = max(Estimated - Done, 0)`, live/rebuild/query parity proven on checked-in migration fixtures, and operator runbook authored (`5.3`).
  - **Constraints C1, C2, C4 & runtime verification:** Zero dependency-direction violations, catalog frozen at 40, golden bytes unchanged, and 1,757/1,757 Release tests green (894 unit, 3 property, 511 architecture, 349 focused integration, 0 skips).
  - **Why `accepted-with-open-items` rather than `accepted`:** Non-blocking cross-story follow-ups remain open and routed — action items A1–A7 plus deferred items `F7`/`DW-94`, `F8`, `F10`, `F11`, and existing ledger items `DW-89`–`DW-92`, `DW-97`–`DW-101`.

## Open questions

- **Raw whitespace ingress cap (`DW-94` / `DW-90`):** Confirm whether raw command-body / surrounding-whitespace limits will be enforced at the Platform gateway ingress layer or via a future additive domain cap.
- **Full multi-container fleet re-run:** This retrospective exercised all compiled Release unit, property, architecture, and Kestrel/in-process integration suites (1,757 tests), relying on Story 5.5's 2026-12-06/07 `verify-platform-parity-ci.sh` run (11/11 rows, 44/44 proofs) for Docker/Dapr fleet parity; rerun if Platform or EventStore pins move before epic closeout.
- **Epic closeout:** Closing `epic-stabilize-the-work-item-contract-and-planning-record` in the ticket tree remains Sofia's (`bmad-agent-po`), confirmed by the user.

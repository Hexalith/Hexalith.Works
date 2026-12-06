---
ticket: 5
status: built
type: bugfix
baseline_revision: dfedf27cec95650fee0b981d32e1ac896868b069
title: 'Story 5.5: Enforce the Obligation Bound Without Rewriting History'
created: '2026-12-01'
baseline_commit: dfedf27cec95650fee0b981d32e1ac896868b069
route: dispatch
review_loop_iteration: 0
review: quick
review_source: pinned
lenses_ran:
- quick
context:
- '{project-root}/_bmad-output/initiative-works/archive-v6/epic-5-context.md'
---

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

**Problem:** `CreateWorkItem` and `SpawnChild` enforce only non-blank Obligations with no upper length limit, `Obligation` trims its description instead of preserving the Raw Act verbatim, and no fixture proves oversized historical `WorkItemCreated` / `ChildSpawned` events replay intact.

**Approach:** Enforce one shared pure `WorkItemObligationPolicy` (trimmed length 1–4,000 UTF-16 chars) across both `CreateWorkItem` and `SpawnChild` using existing v1 rejections (zero durable schema expansion), keep `Obligation` verbatim and free of max-length replay checks, and add Obligation redaction, catalog/golden, historical replay, and protected HTTP coverage.

## Boundaries & Constraints

**Always:**
- Enforce one pure policy (`WorkItemObligationPolicy`: `MinTrimmedLength = 1`, `MaxTrimmedLength = 4_000`, measured via `obligation.AsSpan().Trim().Length`) across `CreateWorkItem`, `SpawnChild`, catalog/golden checks, and tests.
- Ignore surrounding whitespace only for emptiness and length checks; persist accepted text verbatim in `Obligation.Description`.
- Retain `WorkItemCannotBeCreatedWithoutObligation` and its frozen bytes for `null`/empty/whitespace-only inputs (`WorkItemId` on `CreateWorkItem`, `ChildWorkItemId` on `SpawnChild`).
- Reuse `WorkItemTransitionRejected(TenantId, WorkItemId, from, outcome.AttemptedAct)` for over-limit Obligations (`from == Unknown, "CreateWorkItem"` on `CreateWorkItem`; parent `WorkItemId`, `from`, `"SpawnChild"` on `SpawnChild`), keeping the durable catalog at 40 with zero golden changes and avoiding a new rejection producer.
- Emit zero success events, mutate zero state, and consume zero Works ordinals on any Obligation rejection (EventStore may persist its own rejection envelope).
- Keep `Obligation`, `WorkItemState.Apply`, `WorksEventDecoder`, `WorksRecoveryEventDecoder`, and `WorkItemProjectionEventDecoder` free of max-length checks so historical `> 4,000`-char `WorkItemCreated` and `ChildSpawned` events replay verbatim.
- Never echo rejected Obligations in rejections, logs, diagnostics, or `ProblemDetails`; guard compound/destructured Obligation log placeholders in host code.
- Keep kernel pure (`Server -> Contracts`), one C# type per file, CRLF, XML docs, `TreatWarningsAsErrors=true`.

**Never:**
- Rewrite streams, apply the 4,000-char bound on replay/reads, or throw on max length in `Obligation`.
- Add a new rejection type, change the 40-type catalog count, alter existing `CreateWorkItem`/`SpawnChild`/`WorkItemCreated`/`ChildSpawned`/`WorkItemCannotBeCreatedWithoutObligation` wire shapes, or modify existing `Golden/*.v1.json` / `EventPersisterGolden/*.v1.json` bytes.
- Add `V2` types, expand public APIs to other actors, or add a proprietary MCP/CLI surface.

## I/O & Edge-Case Matrix

| Scenario | Input / State | Expected Output / Behavior | Error Handling |
|----------|--------------|---------------------------|----------------|
| Valid bounds (`CreateWorkItem` / `SpawnChild`) | Eligible state; 1 char, 4,000 chars, `"  a  "`, `"  "+4,000+"  "`, `\t\r\n` padded | Accepted; emitted `Obligation.Description` equals input verbatim; ordinal advances normally | N/A |
| Blank / whitespace | `null`, `""`, `"   "`, `"\t\r\n"` on eligible `CreateWorkItem` / `SpawnChild` | 0 success events, no state mutation, 0 ordinals; no echo | `WorkItemCannotBeCreatedWithoutObligation` (`WorkItemId` / `ChildWorkItemId`) |
| Over-limit Obligation | 4,001 chars, padded 4,001, surrogate-pair 4,001 UTF-16 units on eligible `CreateWorkItem` / `SpawnChild` | 0 success events, no state mutation, 0 ordinals; no echo in rejection/HTTP/logs | `WorkItemTransitionRejected(TenantId, WorkItemId, from, "CreateWorkItem" / "SpawnChild")` |
| Precedence (earlier) | Ineligible status (or invalid `Expiry` on `CreateWorkItem`) + blank/over-limit Obligation | `WorkItemLifecycle.Decide` (and `Expiry`) precede Obligation check | `WorkItemTransitionRejected(from, act)` |
| Precedence (later) | Eligible status/expiry + blank/over-limit Obligation + bad `InitialEffort` or cross-tenant `Parent` | Obligation check precedes `InitialEffort` and `WorkTreeAttachmentGuard` | Obligation rejection |
| Historical oversized replay | Checked-in pre-change `WorkItemCreated` & `ChildSpawned` JSON (PascalCase + camelCase, 4,001 chars) | `EventStorePayloadSerialization.Options`, `WorksEventDecoder`, `WorksRecoveryEventDecoder`, `WorkItemProjectionEventDecoder`, and `WorkItemState.Apply` replay verbatim | N/A |

</frozen-after-approval>

## Code Map

- `src/Hexalith.Works.Contracts/ValueObjects/WorkItemObligationPolicy.cs` (new) -- Shared pure policy (`MinTrimmedLength = 1`, `MaxTrimmedLength = 4_000`, `IsValid`, `IsBlank`, `ExceedsMaxLength`), modeled on `WorkItemActNotePolicy.cs`.
- `src/Hexalith.Works.Contracts/ValueObjects/Obligation.cs` (L5-24) -- Remove `.Trim()` (`Description = description`) so Raw Acts stay verbatim while keeping `ThrowIfNullOrWhiteSpace` and no max-length check on replay.
- `src/Hexalith.Works.Server/Aggregates/WorkItemAggregate.cs` (L13-162) -- Enforce `WorkItemObligationPolicy` in `Handle(CreateWorkItem)` and `Handle(SpawnChild)`: keep `WorkItemCannotBeCreatedWithoutObligation` for blanks and return `Reject(command.TenantId, command.WorkItemId, from, outcome.AttemptedAct)` when over limit.
- `docs/lifecycle-transition-matrix.md` (L23-40) -- Document Obligation 1–4,000 trimmed bound, verbatim Raw Act storage, reuse of `WorkItemTransitionRejected` for over-limit refusals, no-echo rule, and historical replay tolerance (keep parsed tables 1:1 with `WorkItemLifecycle`).
- `tests/Hexalith.Works.ArchitectureTests/FitnessTests/RuntimeAdapterGovernanceTests.cs` (L695-879) -- Add regex guard for Obligation log placeholders (`{@Obligation}`, `{ChildObligation}`, etc.) and reflection guard pinning Obligation-bearing commands (`{CreateWorkItem, SpawnChild}`) to `WorkItemObligationPolicy`.
- `tests/Hexalith.Works.UnitTests/{WorkItemObligationPolicyTests.cs (new), WorkItemCreateTests.cs, WorkItemSpawnChildTests.cs}` -- Boundary matrix (null/empty/whitespace/1/4,000/4,001/padded/surrogate pairs), precedence, zero ordinal consumption, no-echo assertions.
- `tests/Hexalith.Works.IntegrationTests/{WorkItemCreateContractFlowTests.cs (L290-305), SchemaEvolution/SchemaEvolutionGoldenCorpusTests.cs (L34-64), WorksSdkProtectedHttpTests.cs (L76-142), MigrationFixtures/OversizedObligationPreChangeStream.v1.json (new)}` -- Update padded-obligation test to verbatim, check catalog/golden Obligations against `WorkItemObligationPolicy`, replay historical 4,001-char `WorkItemCreated` & `ChildSpawned` (PascalCase + camelCase) through production decoders/state, and verify protected `/process` HTTP rejection + logs never echo rejected Obligation.
- Do not change: `WorkItemV1Catalog.cs` (stays at 40), existing `Golden/*.v1.json` and `EventPersisterGolden/*.v1.json` bytes, `WorkItemCannotBeCreatedWithoutObligation.cs`, `WorkItemCreated.cs`, `ChildSpawned.cs`, `WorkItemLifecycle.cs`, `WorkItemActNotePolicy.cs`.

## Tasks & Acceptance

**Execution:**
- [x] `src/Hexalith.Works.Contracts/ValueObjects/WorkItemObligationPolicy.cs` -- Add pure 1–4,000 trimmed policy (`MinTrimmedLength`, `MaxTrimmedLength`, `IsBlank`, `ExceedsMaxLength`, `IsValid`) -- Single source of truth across admission, catalog checks, and tests.
- [x] `src/Hexalith.Works.Contracts/ValueObjects/Obligation.cs` -- Store `description` verbatim without trimming or max-length check -- Satisfies Raw Act verbatim storage and historical replay.
- [x] `src/Hexalith.Works.Server/Aggregates/WorkItemAggregate.cs` -- Enforce `WorkItemObligationPolicy` in `Handle(CreateWorkItem)` and `Handle(SpawnChild)` reusing `WorkItemCannotBeCreatedWithoutObligation` for blanks and `WorkItemTransitionRejected` for over-limit -- Uniform bound with zero catalog expansion, mutation, or ordinal consumption.
- [x] `docs/lifecycle-transition-matrix.md` -- Document Obligation bound, verbatim Raw Act, over-limit refusal mapping, no-echo, and replay compatibility -- Keeps docs synced without changing parsed tables.
- [x] `tests/Hexalith.Works.ArchitectureTests/FitnessTests/RuntimeAdapterGovernanceTests.cs` -- Add Obligation placeholder regex guard and reflection guard pinning `{CreateWorkItem, SpawnChild}` to `WorkItemObligationPolicy` -- Prevents leaks and unguarded Obligation commands.
- [x] `tests/Hexalith.Works.UnitTests/{WorkItemObligationPolicyTests.cs, WorkItemCreateTests.cs, WorkItemSpawnChildTests.cs}` -- Unit-test full I/O matrix (bounds, padding, surrogates, precedence, 0 ordinals, no-echo) -- Verifies pure kernel invariants.
- [x] `tests/Hexalith.Works.IntegrationTests/{MigrationFixtures/OversizedObligationPreChangeStream.v1.json, WorkItemCreateContractFlowTests.cs, SchemaEvolution/SchemaEvolutionGoldenCorpusTests.cs, WorksSdkProtectedHttpTests.cs}` -- Verbatim padded replay, catalog/golden Obligation validation, historical 4,001-char `WorkItemCreated`/`ChildSpawned` replay through production decoders/state, and protected `/process` HTTP + log no-echo proof -- Verifies end-to-end compatibility and confidentiality.

**Acceptance Criteria:**
- Given Debug builds and unit, architecture, property, and targeted integration suites (`TreatWarningsAsErrors=true`), when run, then all pass with 0 errors, 0 new warnings, and 0 skips.
- Given every `Hexalith.Works.Contracts` command with an `Obligation` property, when reflected by `RuntimeAdapterGovernanceTests`, then the set equals `{CreateWorkItem, SpawnChild}` and both admit padded 4,000-trimmed-char inputs verbatim and reject 4,001-trimmed-char inputs without echoing.
- Given every catalog sample and frozen golden payload carrying an `Obligation`, when checked in `SchemaEvolutionGoldenCorpusTests`, then all satisfy `WorkItemObligationPolicy` and existing golden bytes remain unchanged (catalog stays at 40).
- Given protected HTTP `/process` requests for `CreateWorkItem` and `SpawnChild` carrying over-limit Obligation sentinels, when handled, then bounded `WorkItemTransitionRejected` responses return with no success events and neither response bodies nor captured logs contain the sentinels.

### Review Findings

- [x] [Review][Patch] Removed `"{Obligation"` guard regresses detection of space-bearing and non-word MEL log placeholders such as `"{Obligation }"`, `"{Obligation Text}"`, `"{Child Obligation}"`, and `"{Obligation/Raw}"` (`blind-hunter+edge-case-hunter`, `medium`) [tests/Hexalith.Works.ArchitectureTests/FitnessTests/RuntimeAdapterGovernanceTests.cs:31-43,710-808]
- [x] [Review][Patch] Historical oversized obligation replay test passes live `WorkItemState` (`SnapshotState: state`) instead of a serialized `JsonElement`, bypassing `RehydrateFromJsonObject<WorkItemState>` and omitting `DomainStateReplay.Rehydrate<WorkItemState>` `Obligation.Description` assertion (`blind-hunter+verification-gap`, `medium`) [tests/Hexalith.Works.IntegrationTests/WorkItemCreateContractFlowTests.cs:441-483]
- [x] [Review][Patch] Missing shared projection rebuild and query confidentiality integration test for historical >4,000-character obligations through `WorkItemSharedProjectionRebuildHandler`, `GetWorkItemQueryHandler`, and non-empty `WhatsNextQueryHandler` (`blind-hunter`, `medium`) [tests/Hexalith.Works.IntegrationTests/WorkItemSharedProjectionRebuildHandlerTests.cs:1205-1302]
- [x] [Review][Patch] Weak and incomplete protected `/process` HTTP assertions (identity-mismatch error checks only `StatusCode != OK` without status/body/log proof, omits accepted padded `SpawnChild` and malformed JSON with obligation sentinel, redundant sentinel check in loop) (`blind-hunter`, `medium`) [tests/Hexalith.Works.IntegrationTests/WorksSdkProtectedHttpTests.cs:146-278]
- [x] [Review][Patch] Malformed entry appended to `../../../deferred-work.md` uses legacy `- source_spec:` bullets instead of structured `### DW-94:` heading and `origin`/`location`/`severity`/`reason`/`status: open` fields (`blind-hunter`, `medium`) [_bmad-output/initiative-works/deferred-work.md:2614-2617]
- [x] [Review][Patch] Missing `EventPersister`/`EventStreamReader`/`AggregateReconstruction` canonical-sequencing and non-persistence integration row for over-limit obligation rejections (`blind-hunter`, `medium`) [tests/Hexalith.Works.IntegrationTests/EnvelopeCanonicalSequencingTests.cs:47-135]
- [x] [Review][Patch] Null `string? Obligation` catalog sample throws misleading `InvalidOperationException` about property type instead of failing `WorkItemObligationPolicy.IsValid` (`edge-case-hunter`, `low`) [tests/Hexalith.Works.IntegrationTests/SchemaEvolution/SchemaEvolutionGoldenCorpusTests.cs:87-92]
- [x] [Review][Patch] Incomplete decoder and projection assertions in historical oversized obligation replay test (short-name-only `WorkItemProjectionEventDecoder.Decode`, missing child roll-up node/topology checks, and no eligible item folded into `WhatsNextQueueProjection`) (`blind-hunter`, `low`) [tests/Hexalith.Works.IntegrationTests/WorkItemCreateContractFlowTests.cs:385-440]
- [x] [Review][Patch] Public command contracts `CreateWorkItem` and `SpawnChild` omit XML documentation of `WorkItemObligationPolicy` (1–4,000 trimmed UTF-16 bound, verbatim storage, blank vs. over-limit rejections) (`blind-hunter`, `low`) [src/Hexalith.Works.Contracts/Commands/CreateWorkItem.cs:6-16; src/Hexalith.Works.Contracts/Commands/SpawnChild.cs:6-17]
- [x] [Review][Patch] Missing unit-test assertions for blank-obligation vs. cross-tenant `Parent` precedence on Create, `null`-state over-limit Create, terminal status and `state.Apply(rejection)` on ineligible-status over-limit Create/SpawnChild, and state/sequence invariance on overlong whitespace-only rejections (`blind-hunter`, `low`) [tests/Hexalith.Works.UnitTests/WorkItemCreateTests.cs:451-626; tests/Hexalith.Works.UnitTests/WorkItemSpawnChildTests.cs:321-485]
- [x] [Review][Defer] Unbounded surrounding whitespace on non-blank obligations passes trimmed length check and persists verbatim [src/Hexalith.Works.Contracts/ValueObjects/WorkItemObligationPolicy.cs:34-45] — deferred: pre-existing host/Platform ingress raw-payload cap boundary outside Story 5.5's pure domain policy (paired with DW-90; malformed ledger entry repaired by patch above)
- [x] [Review][Defer] Newly authored CRLF files trigger `git diff --check` CR-at-EOL warnings due to missing `.gitattributes` entries [.gitattributes] — deferred: pre-existing repository-wide `.gitattributes` policy debt tracked in `../../../archive-v6/sprint-status.yaml` (`epic-1-retro-item-11`)
- [x] [Review][Patch] `_logPlaceholder` negative lookbehind `|\bnew[ \t]*` suppresses structured log templates preceded by `new` (e.g., `"Rejected new {Obligation}"`, `"Recorded new {ActNote}"`) while single-line `with`/typed initializers still false-positive (`acceptance-auditor+blind-hunter+edge-case-hunter+verification-gap`, `high`) [tests/Hexalith.Works.ArchitectureTests/FitnessTests/RuntimeAdapterGovernanceTests.cs:32-33,710-822]
- [x] [Review][Patch] `_logPlaceholder` alignment clause `(?:,[ \t]*-?\d+)?` rejects `+`-signed and trailing-whitespace alignment specifiers accepted by MEL `LogValuesFormatter` (`"{Obligation,+12}"`, `"{Obligation, -12 }"`) (`blind-hunter+edge-case-hunter`, `medium`) [tests/Hexalith.Works.ArchitectureTests/FitnessTests/RuntimeAdapterGovernanceTests.cs:32-33,754-817]
- [x] [Review][Patch] `WorksReminderRecoveryLogCapture.Log` does not unwrap `Dictionary<string, string>` / non-generic `IDictionary` scopes or capture scope keys (`blind-hunter+edge-case-hunter`, `medium`) [tests/Hexalith.Works.IntegrationTests/WorksReminderRecoveryLogCapture.cs:41-48]
- [x] [Review][Patch] `OverLimitActNotesReturnBoundedRejectionsWithoutExposingNotesAsync` discards captured `ScopeValues` instead of scanning them for leaked note sentinels (`blind-hunter+edge-case-hunter`, `medium`) [tests/Hexalith.Works.IntegrationTests/WorksSdkProtectedHttpTests.cs:134-143]
- [x] [Review][Patch] `OverLimitObligationsReturnBoundedRejectionsWithoutExposingObligationsAsync` omits parent-state obligation sentinel checks, `SpawnChild` `ProblemDetails` error paths with established `parentState`, and `SpawnChild(InProgress, SuspendParentUntilChildCompletes: true)` `/process` coverage (`blind-hunter`, `medium`) [tests/Hexalith.Works.IntegrationTests/WorksSdkProtectedHttpTests.cs:148-338]
- [x] [Review][Patch] `../../../deferred-work.md` appends an unstructured legacy `## Deferred from:` `.gitattributes` bullet breaking the `### DW-<N>:` ledger schema, and `DW-94` line range (`34-45`) omits `IsBlank` (`25-26`) and closing brace (`46`) (`blind-hunter`, `medium`) [_bmad-output/initiative-works/deferred-work.md:2615-2625]
- [x] [Review][Patch] Protected HTTP log value scanner in `WorksSdkProtectedHttpTests` decodes only `byte[]`, missing `ReadOnlyMemory<byte>` and `ArraySegment<byte>` payloads (`edge-case-hunter`, `low`) [tests/Hexalith.Works.IntegrationTests/WorksSdkProtectedHttpTests.cs:273-284]
- [x] [Review][Patch] `CatalogSamplesAndFrozenObligationsSatisfyTheSharedPolicy` throws misleading `InvalidOperationException` on a `null` `Obligation`-typed property instead of failing `WorkItemObligationPolicy.IsValid` (`blind-hunter+edge-case-hunter`, `low`) [tests/Hexalith.Works.IntegrationTests/SchemaEvolution/SchemaEvolutionGoldenCorpusTests.cs:87-96]
- [x] [Review][Patch] `WorkItemCreateContractFlowTests` omits production-decoder/aggregate validation of padded 4,000-char `WorkItemCreated`/`ChildSpawned`, full CLR `EventTypeName` envelopes in `rawEnvelopes`, follow-up padded/blank `SpawnChild`, and child oversized stream replay (`blind-hunter`, `low`) [tests/Hexalith.Works.IntegrationTests/WorkItemCreateContractFlowTests.cs:303-520]
- [x] [Review][Patch] `EnvelopeCanonicalSequencingTests` omits `CommittedState`/envelope-metadata/`StateJson` sentinel checks and mid-stream `SpawnChild(InProgress, suspendParent: true)` / blank-obligation `SpawnChild` cases (`blind-hunter`, `low`) [tests/Hexalith.Works.IntegrationTests/EnvelopeCanonicalSequencingTests.cs:80-138,237-300]
- [x] [Review][Patch] `WorkItemSharedProjectionRebuildHandlerTests` omits persisted `InMemoryReadModelStore` document / repeated-body sentinel checks and full CLR `EventTypeName` rebuild input (`blind-hunter`, `low`) [tests/Hexalith.Works.IntegrationTests/WorkItemSharedProjectionRebuildHandlerTests.cs:1304-1378]
- [x] [Review][Patch] `CreateWorkItem` and `SpawnChild` XML `<remarks>` hardcode `1–4,000` instead of linking `<see cref="WorkItemObligationPolicy.MinTrimmedLength"/>` / `MaxTrimmedLength` and omit `WorkItemTransitionRejected` mapping, precedence ahead of `InitialEffort`/tree checks, and no-echo contract (`blind-hunter`, `low`) [src/Hexalith.Works.Contracts/Commands/CreateWorkItem.cs:17-23; src/Hexalith.Works.Contracts/Commands/SpawnChild.cs:18-24]
- [x] [Review][Patch] Unit tests in `WorkItemObligationPolicyTests`, `WorkItemCreateTests`, and `WorkItemSpawnChildTests` omit leading-only/trailing-only padding, valid non-null `Expiry` fallthrough, over-limit `SpawnChild` from `Assigned`/`Queued`/`Suspended`, and `state.Apply(rejection)` on ineligible-status blank-obligation tests (`blind-hunter`, `low`) [tests/Hexalith.Works.UnitTests/WorkItemObligationPolicyTests.cs:102-141; tests/Hexalith.Works.UnitTests/WorkItemCreateTests.cs:553-633; tests/Hexalith.Works.UnitTests/WorkItemSpawnChildTests.cs:445-462]
- [x] [Review][Defer] Unbounded leading/trailing whitespace padding on non-blank obligations passes trimmed length check and persists verbatim (`edge-case-hunter`, `medium`) [src/Hexalith.Works.Contracts/ValueObjects/WorkItemObligationPolicy.cs:25-45] — deferred: domain policy intentionally ignores surrounding whitespace per frozen spec; host/Platform ingress raw-payload cap boundary is already tracked in `DW-94` (paired with `DW-90`)
- [x] [Review][Defer] Full verification gates are not green (`scripts/verify-source-debug.py` exits 1 due to intervening Builds catalog 2.0.5 vs. reviewed manifest 2.0.4 pin from `a39ea1c`; full `WorksSdkProtectedHttpTests` exits 1 on 2 pre-existing baseline failures in `AuthorizedProcessDispositionAuditsBeforeImmediateOrDeferredRevalidation`) (`acceptance-auditor+blind-hunter`, `medium`) [_bmad-output/initiative-works/tickets/epic-stabilize-the-work-item-contract-and-planning-record/tickets/story-enforce-the-obligation-bound-without-rewriting-history-plan.md:160-165] — deferred: upstream Builds-catalog advance and pre-existing baseline HTTP test failures outside Story 5.5 code changes (tracked in `DW-95`)

#### Independent full review, 2026-12-03

Story-scoped diff `dfedf27..8231bf3`. Four independent layers reviewed the same diff. Later `main` dependency changes were checked separately.

- [x] [Review][Patch] Align write-side and recovery envelope budgets (`blind-hunter`, high) — Resolved with a Works-only 1.5 MiB default for `EventStore:Processes:MaxEventBytes`, covering the default 1 MiB EventStore writer payload after Base64 and metadata. Explicit overrides, page and contextual-read budgets, and Obligation admission and storage remain unchanged. The new Create and Spawn tests reproduced quarantine under the old default and now verify verbatim recovery and durable checkpoint advancement near the writer limit. The broader ingress-size follow-up remains in DW-94. [src/Hexalith.Works/Runtime/WorksRecoveryExtensions.cs:64-72, tests/Hexalith.Works.IntegrationTests/EnvelopeCanonicalSequencingTests.cs:59-158]
- [x] [Review][Patch] Make the mixed-writer drain check verifiable (`blind-hunter`, medium). Require reciprocal child-creation stream evidence for legacy oversized spawns before cutover, and stop the rollout if a pair is incomplete. [docs/lifecycle-transition-matrix.md:53-58]
- [x] [Review][Patch] Document live snapshot recovery after rollback (`blind-hunter`, medium). Identify the affected snapshots without logging Obligation text, link the operator procedure for invalidating them, and verify that the live writer rehydrates the original description rather than continuing to use a trimmed snapshot. [docs/lifecycle-transition-matrix.md:47-52]
- [x] [Review][Patch] Verify public gateway ProblemDetails for an actual over-limit command (`verification-gap`, medium). The protected test proves the HTTP 200 domain-service rejection and the non-echo of unrelated HTTP 500 responses. Add a headless gateway case that checks the HTTP 422 rejection type and absence of submitted text. [tests/Hexalith.Works.IntegrationTests/WorksSdkProtectedHttpTests.cs:229-251,368-381]
- [x] [Review][Patch] Cover Unicode padding and supplementary characters at the HTTP boundary (`blind-hunter`, low). Exercise accepted 4,000 and rejected 4,001 UTF-16 code-unit inputs over the wire, including verbatim round-trip of accepted text. [tests/Hexalith.Works.IntegrationTests/WorksSdkProtectedHttpTests.cs:196-227,274-295]
- [x] [Review][Patch] Verify snapshot-only restoration of multiple child IDs (`verification-gap`, low). The new setter copies a collection, but current snapshot tests would pass if it copied only the first entry. [tests/Hexalith.Works.IntegrationTests/WorkItemCreateContractFlowTests.cs:492-514]
- [x] [Review][Defer] Snapshot-only replay can lose the await condition needed to resume a suspended parent (`blind-hunter+acceptance-auditor`, medium) [src/Hexalith.Works.Contracts/State/WorkItemState.cs:49-60] — deferred: pre-existing getter-only collection behavior already tracked as DW-96. New snapshot rows do not exercise suspension.

Fresh Debug verification passed 149 focused unit and 14 focused integration cases, with zero failures or skips. Frozen v1 event and persister goldens have no diff. On current `main`, `run-with-temp bash -c 'python3 scripts/verify-source-debug.py --check-only --artifacts-path "$TMPDIR/source-debug"'` exited 1 with `references/Hexalith.PolymorphicSerializations: source revision drift; review the manifest, gitlink and checkout together`. Commit `3c7ff91` moved the gitlink and checkout to `c200a6f` while the reviewed manifest still pins `dd42b8d`. The focused test pass does not clear that gate.

After the recovery-budget change, the fresh Debug build and all 166 tests in `EnvelopeCanonicalSequencingTests`, `WorksSdkProcessRecoveryPolicyTests`, and `WorksSdkProtectedHttpTests` passed with no failures or skips. The exact source preflight still fails for the same unrelated revision drift. The other review findings are left open.

The source-pair follow-up cleared the preflight failure. The reviewed Debug pin now matches the indexed and checked-out `c200a6fe9d5b93aec927977959c05c59fd621661`. The two intervening upstream commits only update CI/CD configuration and an unused nested Builds gitlink. The signed runtime and code-generator NuGet packages remain at Release `2.0.5`, produced by `dd42b8d09685ad1cc39845e97404a472546d655e`. Exact preflight, full source Debug restore/build, and all 20 verifier tests passed. No source-verification rules or other review findings changed.

#### Full code review, 2026-12-03 (Story 5.5 files, `dfedf27..HEAD`)

Four independent layers (`blind-hunter`, `edge-case-hunter`, `verification-gap`, `acceptance-auditor`) reviewed the 28-file Story 5.5 diff including commit `00ee0fc`. Items marked *(carried from earlier 2026-12-03 review)* correspond to the five still-open checkboxes above.

- [x] [Review][Patch] Verify public gateway HTTP 422 `ProblemDetails` mapping and non-echo for actual over-limit `CreateWorkItem` and `SpawnChild` commands (`acceptance-auditor+blind-hunter+verification-gap`, `medium`, *carried from earlier 2026-12-03 review*) [tests/Hexalith.Works.IntegrationTests/WorksSdkProtectedHttpTests.cs:152-393]
- [x] [Review][Patch] Guard `WorkItemState.SpawnedChildWorkItemIds` private setter against self-assignment data loss, null elements, and duplicate `WorkItemId` entries (`blind-hunter+edge-case-hunter`, `medium`) [src/Hexalith.Works.Contracts/State/WorkItemState.cs:49-58]
- [x] [Review][Patch] Fix `_sourceString` and interpolated-log regexes so multiline `@$"..."` verbatim interpolated strings and `@"""...` verbatim strings cannot evade the host logging guards (`blind-hunter+edge-case-hunter`, `medium`) [tests/Hexalith.Works.ArchitectureTests/FitnessTests/RuntimeAdapterGovernanceTests.cs:37-40,786]
- [x] [Review][Patch] Separate query-facing read-model documents from double-Base64 `WorksRuntimeHistoryPage` cache pages in `HistoricalOversizedObligationsRebuildAndQueryWithoutExposingDescriptions`, check Base64-encoded descriptions on query outputs and query-facing models, and add `FoldCatchUpAsync` coverage (`blind-hunter`, `medium`) [tests/Hexalith.Works.IntegrationTests/WorkItemSharedProjectionRebuildHandlerTests.cs:1395-1412]
- [x] [Review][Patch] Add multi-event near-writer-limit padded recovery coverage (two near-1-MiB padded events in one 2-event page) and document the 2-event contextual (`Works:Recovery:MaxContextBytes`) and `WorkItemRuntimeHistoryStore.MaxItemBytes` ceilings (`blind-hunter`, `medium`) [tests/Hexalith.Works.IntegrationTests/EnvelopeCanonicalSequencingTests.cs:64-160; docs/sdk-reminder-process-adoption.md:109-116]
- [x] [Review][Patch] Make the mixed-version rollout drain check verifiable by requiring reciprocal committed child `WorkItemCreated` streams for every legacy oversized `ChildSpawned` event and halting cutover if any pair is incomplete (`blind-hunter`, `medium`, *carried from earlier 2026-12-03 review*) [docs/lifecycle-transition-matrix.md:53-58]
- [x] [Review][Patch] Document rollback snapshot identification without logging Obligation text, reconcile snapshot recovery with the full-fleet rollback procedure in `docs/sdk-reminder-process-adoption.md`, and require verifying verbatim live-writer rehydration (`blind-hunter`, `medium`, *carried from earlier 2026-12-03 review*) [docs/lifecycle-transition-matrix.md:48-52]
- [x] [Review][Patch] Add snapshot-only `DomainStateReplay.Rehydrate<WorkItemState>` tests for multiple ordered child IDs (`[firstChild, secondChild]`) and `"spawnedChildWorkItemIds": null` (`blind-hunter+verification-gap`, `low`, *carried from earlier 2026-12-03 review*) [tests/Hexalith.Works.IntegrationTests/WorkItemCreateContractFlowTests.cs:347-373,492-514]
- [x] [Review][Patch] Treat empty/whitespace `EventStore:Processes:MaxEventBytes` configuration strings as unset (`string.IsNullOrWhiteSpace`) so empty env vars do not silently revert recovery to 64 KiB (`edge-case-hunter`, `low`) [src/Hexalith.Works/Runtime/WorksRecoveryExtensions.cs:71]
- [x] [Review][Patch] Cover Unicode whitespace padding (`\u00A0`, `\u3000`), leading/trailing-only padding, and supplementary-character UTF-16 boundary inputs (`4,000` accepted / `4,001` rejected) at the HTTP boundary and in `WorkItemAggregate` unit tests (`acceptance-auditor+blind-hunter`, `low`, *carried from earlier 2026-12-03 review*) [tests/Hexalith.Works.IntegrationTests/WorksSdkProtectedHttpTests.cs:196-227,265-292,391-392; tests/Hexalith.Works.UnitTests/WorkItemCreateTests.cs:716-740; tests/Hexalith.Works.UnitTests/WorkItemSpawnChildTests.cs:585-609]
- [x] [Review][Patch] Use `AssertNoLogEcho(body)` on `/process` rejection responses and scan `properties.Keys`, `message`, and `exception?.ToString()` for Base64 payloads in `OverLimitActNotesReturnBoundedRejectionsWithoutExposingNotesAsync` (`blind-hunter+edge-case-hunter`, `low`) [tests/Hexalith.Works.IntegrationTests/WorksSdkProtectedHttpTests.cs:135-147,236-240]
- [x] [Review][Patch] Mark `WorksReminderRecoveryLogCapture._scopeProvider` `volatile` and coalesce `null` in `SetScopeProvider` (`edge-case-hunter`, `low`) [tests/Hexalith.Works.IntegrationTests/WorksReminderRecoveryLogCapture.cs:13,29]
- [x] [Review][Patch] Expand `SpawnChild` ineligible-status precedence unit tests to cover remaining terminal statuses (`Cancelled`, `Rejected`, `Expired`) and live `suspendParent: true` statuses (`Assigned`, `Queued`, `Suspended`) (`blind-hunter`, `low`) [tests/Hexalith.Works.UnitTests/WorkItemSpawnChildTests.cs:470-538]
- [x] [Review][Patch] Handle `JsonValueKind.Null` consistently via `WorkItemObligationPolicy.IsValid(null)` in `AssertBoundedObligationProperties` and include `CommandGolden/*.v1.json` in the golden obligation policy scan (`blind-hunter`, `low`) [tests/Hexalith.Works.IntegrationTests/SchemaEvolution/SchemaEvolutionGoldenCorpusTests.cs:96-111,530-571]
- [x] [Review][Defer] Sibling getter-only `WorkItemState.AwaitConditions` loses pending await conditions on snapshot-only replay (`edge-case-hunter+verification-gap`, `medium`) [src/Hexalith.Works.Contracts/State/WorkItemState.cs:60] — deferred: pre-existing getter-only collection debt already tracked as `DW-96` in `../../../deferred-work.md`
- [x] [Review][Defer] Unbounded surrounding whitespace on non-blank obligations passes domain policy and persists verbatim (`edge-case-hunter`, `medium`) [src/Hexalith.Works.Contracts/ValueObjects/WorkItemObligationPolicy.cs:34-45] — deferred: pre-existing host/Platform ingress payload-cap boundary outside Story 5.5's frozen pure domain policy, already tracked as `DW-94` in `../../../deferred-work.md`

#### Rejected (2026-12-03 full code review)

- (`blind-hunter+edge-case-hunter`, `false`) `WorksRecoveryExtensions.cs:71` failing startup when `MaxPageBytes < 1.5 MiB` without explicit `MaxEventBytes` — refuted: failing fast via `ValidateOnStart()` is intentional fail-closed behavior explicitly documented in `docs/sdk-reminder-process-adoption.md:113` and consistent with `MaxEffectsPerEnvelope`/`SourceServiceQuantum` (lines 68–69); silently clamping `MaxEventBytes` down to `MaxPageBytes` would re-introduce silent runtime quarantine on near-writer-limit padded obligations.
- (`acceptance-auditor+blind-hunter`, `low`) Spec frontmatter `status: 'done'` vs. open review checkboxes and `sprint-status.yaml: review` — rejected per review triage rule prohibiting edits to the spec under review as a finding fix (sprint status synchronization belongs to Step 4 section 6).
- (`edge-case-hunter`, `low`) Root-only JSON scan in `AssertBoundedObligationProperties` skipping nested `Obligation` properties (`SchemaEvolutionGoldenCorpusTests.cs:530-568`) — rejected as `low`: no nested `Obligation` contract exists in `Hexalith.Works.Contracts` (pinned by reflection), and adding recursive JSON traversal adds non-trivial guard complexity for an unreachable v1 shape.

#### Rejected, 2026-12-03

- (`blind-hunter`, low) PRD FR-2 documents Create and historical WorkItemCreated explicitly. It does not prohibit the additive Spawn behavior authorized in the frozen implementation spec, and its incomplete delivery trace does not change any admission path.
- (`blind-hunter`, low) No additional publisher-observed test. The tests verify the exact persisted rejection-only envelope, and EventStore's actor passes those persisted envelopes to the publisher. A separate topology harness would retest that composition without a changed publication path.
- (`blind-hunter`, low) No malformed outer-request no-echo test. Outer binding exits before the feature's command dispatch and is unchanged. The retained proof covers the inner payload and the actual admission rejection.
- (`blind-hunter`, low) The interpolation guard misses overloads with an exception or EventId first. This matcher predates the story, no such payload-bearing call was identified in the host, and robust coverage would require resolving invocation arguments.
- (`blind-hunter`, low) The disposition-audit test does not run a final covering sweep. It still verifies the audited mutation and recovered checkpoint. The separate Works recovery policy suite asserts fresh-sweep readiness and empty pending state.
- (`edge-case-hunter`, low) A template split across C# constants can evade literal matching. No current host logging template uses that spelling, and a compiler-based constant evaluator is disproportionate to this change.
- (`edge-case-hunter`, low) A direct CLR string with an unpaired surrogate does not round-trip through JSON. The encoder behaved this way before the story, and making well-formedness a new admission rule exceeds the approved trim-and-length policy.
- (`edge-case-hunter`, low) The revised deferred disposition row no longer asserts `Applied` at the intermediate checkpoint. EventStore intentionally defers completion until fresh sweep coverage, which the recovery policy suite covers independently.

#### Rejected

- (`blind-hunter`, `low`) Status and Review Triage Log line-reference drift in `story-enforce-the-obligation-bound-without-rewriting-history-plan.md` vs. `../../../archive-v6/sprint-status.yaml` — rejected per review triage rule prohibiting edits to the spec under review as a finding fix.
- (`blind-hunter`, `low`) Top-level-only reflection/golden JSON scans (`RuntimeAdapterGovernanceTests.cs`, `SchemaEvolutionGoldenCorpusTests.cs`) and `CommandGolden` omission — rejected as `low` because no nested or collection `Obligation` contract exists in `Hexalith.Works.Contracts` (`CommandGolden` holds only `LinkConversation.v1.json`), adding recursive type-graph traversal introduces non-trivial guard complexity for an unlikely everyday scenario, and `null`-state `CreateWorkItem` coverage is handled directly in `WorkItemCreateTests`.
- (`blind-hunter`, `false`) `WorksSdkProtectedHttpTests.cs` coupling to conditionally referenced `Hexalith.Platform.Works.Runtime` and skipping standalone `WorksHost.Build` error path — refuted because `Hexalith.Works.IntegrationTests.csproj:55` unconditionally references `Hexalith.Platform.Composition.csproj`, which unconditionally references `Hexalith.Platform.Works.Runtime.csproj:72`, and `AddWorksPlatformHosting()` layers Platform-owned RFC 9457 `ProblemDetails` onto `BuildProtectedHost` (`WorksHost.Build`). Also refuted: `Hexalith.CiCd` diff entries belong to intervening `github-actions[bot]` commit `a39ea1c` on `main` after `baseline_commit`, not Story 5.5 edits.
- (`blind-hunter`, `low`) `Obligation` record compiler-synthesized `ToString()`/`PrintMembers` rendering `Description` verbatim (`src/Hexalith.Works.Contracts/ValueObjects/Obligation.cs:9-32`) — rejected as `low` because default record `ToString()` is pre-existing across all `Hexalith.Works.Contracts` records, never called in `src/`, guarded by `RuntimeAdapterGovernanceTests`, and overriding `PrintMembers`/`ToString()` adds non-trivial cross-contract behavior for an unlikely everyday scenario.

#### Full code review, 2026-12-03 (Story 5.5 files, `dfedf27`..working tree)

Four independent layers (`blind-hunter`, `edge-case-hunter`, `verification-gap`, `acceptance-auditor`) reviewed the 28-file Story 5.5 diff (`+3,277 / -209`). `acceptance-auditor` and `verification-gap` reported zero findings.

- [x] [Review][Patch] Replace in-place `configuration[maxEventBytesKey] = null` mutation in `AddWorksReminderAndCascadeRecovery` with non-mutating options binding so read-only providers, lower-precedence config sources, and late/DI `IConfiguration` bindings are preserved (`blind-hunter+edge-case-hunter`, `medium`) [src/Hexalith.Works/Runtime/WorksRecoveryExtensions.cs:64-78]
- [x] [Review][Patch] Extend `ContainsInterpolatedLogCall` to catch `Log(LogLevel.*, $...)`, `BeginScope($...)`, and overloads where `Exception`/`EventId` precedes the interpolated message (`blind-hunter+edge-case-hunter`, `medium`) [tests/Hexalith.Works.ArchitectureTests/FitnessTests/RuntimeAdapterGovernanceTests.cs:901-902]
- [x] [Review][Patch] Match `$@"..."` verbatim-interpolated string literals in `_sourceString` (`(?:@\$?|\$@)"`) and add a `$@"..."` positive control in `PayloadLoggingGuardScansAlternativeStringLiterals` (`blind-hunter`, `medium`) [tests/Hexalith.Works.ArchitectureTests/FitnessTests/RuntimeAdapterGovernanceTests.cs:37-40,880-889]
- [x] [Review][Patch] Guard `WorksReminderRecoveryLogCapture.Log` against duplicate structured placeholder names (`ToDictionary` throws `ArgumentException`) and unwrap generic non-`IDictionary` `KeyValuePair<string, T>` scopes (`blind-hunter+edge-case-hunter`, `low`) [tests/Hexalith.Works.IntegrationTests/WorksReminderRecoveryLogCapture.cs:39-72]
- [x] [Review][Patch] Call `AssertNoLogEcho(body)` in `AssertProcessFailureAsync` and include Base64-encoded sentinel strings in `encodedPayloads` (`blind-hunter+edge-case-hunter`, `low`) [tests/Hexalith.Works.IntegrationTests/WorksSdkProtectedHttpTests.cs:208-212,373-385]
- [x] [Review][Patch] Assert `title`, `type`, `detail`, `reasonCode`, and `correctiveAction` on gateway 422 `ProblemDetails`, verify persisted `InMemoryCommandStatusStore` records do not echo submitted obligations, and add blank-obligation `WorkItemCannotBeCreatedWithoutObligation` gateway 422 coverage (`blind-hunter`, `low`) [tests/Hexalith.Works.IntegrationTests/WorksSdkProtectedHttpTests.cs:407-490]
- [x] [Review][Patch] Assert the exact obligation-bearing golden fixture set (`WorkItemCreated.v1.json`, `ChildSpawned.v1.json`) rather than summing property counts, and validate every matching `Description` property instead of breaking on the first match (`blind-hunter+edge-case-hunter`, `low`) [tests/Hexalith.Works.IntegrationTests/SchemaEvolution/SchemaEvolutionGoldenCorpusTests.cs:96-119,553-560]
- [x] [Review][Patch] Pin the exact `1536 * 1024` default on `EventStoreProcessOptions.MaxEventBytes` in `PaddedObligationNearWriterLimitRemainsRecoverable` (`blind-hunter`, `low`) [tests/Hexalith.Works.IntegrationTests/EnvelopeCanonicalSequencingTests.cs:161-164]
- [x] [Review][Patch] Cover omitted `spawnedChildWorkItemIds`, empty array `[]`, and tail `ChildSpawned` duplicate suppression/ordered append on snapshot-restored state in `SnapshotOnlyReplayRestoresSpawnedChildren` (`blind-hunter`, `low`) [tests/Hexalith.Works.IntegrationTests/WorkItemCreateContractFlowTests.cs:377-395]
- [x] [Review][Patch] Verify `WorkItemRuntimeHistoryStore.ReadAsync` for `child.Value` in `HistoricalOversizedObligationsRebuildAndQueryWithoutExposingDescriptions` (`blind-hunter`, `low`) [tests/Hexalith.Works.IntegrationTests/WorkItemSharedProjectionRebuildHandlerTests.cs:1451-1457]
- [x] [Review][Patch] Expand `CreateWorkItem` ineligible-status precedence to all established statuses, assert `state.Apply(rejection)` on invalid-expiry and blank-spawn tests, add Unicode whitespace blank-spawn rows, and run `AssertProductionObligationDecoders` + snapshot-only replay on the child oversized `WorkItemCreated` (`blind-hunter`, `low`) [tests/Hexalith.Works.UnitTests/WorkItemCreateTests.cs:550-638; tests/Hexalith.Works.UnitTests/WorkItemSpawnChildTests.cs:296-318; tests/Hexalith.Works.IntegrationTests/WorkItemCreateContractFlowTests.cs:568-587]
- [x] [Review][Patch] Align `WorkItemObligationPolicy` XML documentation and `docs/lifecycle-transition-matrix.md` to "UTF-16 code units" (matching `CreateWorkItem.cs`, `SpawnChild.cs`, and `epics.md`) (`blind-hunter`, `low`) [src/Hexalith.Works.Contracts/ValueObjects/WorkItemObligationPolicy.cs:9-39; docs/lifecycle-transition-matrix.md:35-40]
- [x] [Review][Patch] Synchronize conflicting `last_updated` timestamps between header comment (`14:08`) and YAML field (`13:24`) in `../../../archive-v6/sprint-status.yaml` (`blind-hunter`, `low`) [_bmad-output/initiative-works/archive-v6/sprint-status.yaml:2,40]
- [x] [Review][Defer] Non-blank obligations with unbounded surrounding whitespace pass trimmed-length admission and persist verbatim, so 3–4 near-writer-limit padded events on one aggregate can exceed the 4 MiB cumulative `MaxContextBytes` / `MaxItemBytes` ceilings (`blind-hunter+edge-case-hunter`, `medium`) [src/Hexalith.Works.Contracts/ValueObjects/WorkItemObligationPolicy.cs:25-46] — deferred: domain policy intentionally ignores surrounding whitespace per frozen spec; host/Platform ingress cap boundary is already tracked as `DW-94` in `../../../deferred-work.md`
- [x] [Review][Defer] Sibling getter-only `WorkItemState.AwaitConditions` loses pending await conditions on snapshot-only replay (`blind-hunter+edge-case-hunter`, `medium`) [src/Hexalith.Works.Contracts/State/WorkItemState.cs:67] — deferred: pre-existing getter-only collection debt already tracked as `DW-96` in `../../../deferred-work.md`

#### Rejected (2026-12-03 Story 5.5 working-tree review)

- (`edge-case-hunter`, `low`) Programmatic `EventStoreProcessOptions.MaxEventBytes` configured before `AddWorksReminderAndCascadeRecovery` overwritten by 1.5 MiB default (`WorksRecoveryExtensions.cs:70-78`) — rejected as `low`: matches pre-existing convention on lines 74–75 (`WorksHost` runs caller configuration after `AddWorksDomainAdapters`), unlikely in everyday use, and comparing against the SDK default adds a heuristic branch that cannot distinguish explicit programmatic `65536` from untouched default.
- (`edge-case-hunter`, `low`) MEL placeholder names containing newlines or quotes inside verbatim/raw strings evading `_logPlaceholder` (`RuntimeAdapterGovernanceTests.cs:43-44`) — rejected as `low`: no host template uses multiline or quoted placeholder names, and supporting them without false-positiving on JSON/non-log strings requires a full C# literal and invocation parser.
- (`blind-hunter+edge-case-hunter`, `low`) Root-only JSON/property scans in `SchemaEvolutionGoldenCorpusTests.cs:539-578` and `RuntimeAdapterGovernanceTests.cs:1021-1039` (and `CommandGolden` returning `0`) — rejected as `low`: no nested or collection `Obligation` contract exists in `Hexalith.Works.Contracts` (pinned by reflection), `CommandGolden` holds only `LinkConversation.v1.json`, and recursive traversal adds guard complexity for an unreachable v1 shape.
- (`blind-hunter`, `false`) Raising `MaxEventBytes` to 1.5 MiB reducing `CheckpointedProcessRunner` `PageSize` from 4 to 2 (`WorksRecoveryExtensions.cs:77`) — refuted: intentional documented behavior (`docs/sdk-reminder-process-adoption.md:112`); SDK resumes cleanly from durable checkpoints with no demonstrated missed readiness threshold.
- (`blind-hunter`, `false`) Mixed-writer cutover procedure missing suspended parents with failed legacy oversized child creation and inaccurate doc anchor links (`docs/lifecycle-transition-matrix.md:48-69`, `docs/sdk-reminder-process-adoption.md:109-175`) — refuted: `docs/lifecycle-transition-matrix.md:55-61` already requires reciprocal committed child `WorkItemCreated` streams for every legacy oversized `ChildSpawned` (including suspended parents) and stops cutover until outstanding creates complete; `#verification-and-rollback` deliberately covers both fleet rollback (line 152) and snapshot recovery (line 154).
- (`blind-hunter`, `false`) Pruning run-by-run review/verification history in `story-enforce-the-obligation-bound-without-rewriting-history-plan.md` and adding a producer-commit field to `tools/source-debug-dependencies.json` — spec edits as finding fixes are rejected per triage rules; `sourceRevision` (`c200a6fe...`) in `tools/source-debug-dependencies.json` is required by `scripts/verify-source-debug.py:27-52` to match the checked-out submodule commit under `schemaVersion: 1`.

#### Full code review, 2026-12-03 (Story 5.5 Group 1: `src/`, `docs/`, `tools/`, artifacts; `dfedf27`..working tree)

Four independent layers (`blind-hunter`, `edge-case-hunter`, `verification-gap`, `acceptance-auditor`) reviewed the 16-file Group 1 Story 5.5 diff (`+721 / -23`; 12 `../../../tests/` files deferred to Group 2). `acceptance-auditor` and `verification-gap` reported zero findings.

- [x] [Review][Patch] Handle empty/whitespace `EventStore:Processes:MaxEffectsPerEnvelope` and `SourceServiceQuantum` overrides consistently with `MaxEventBytes` in `BindProcessOptions` so blank env vars do not trigger `ValidateOnStart` failure (`12s < 14.5s`), silent 5→4 fan-out regression, or whitespace bind exceptions (`blind-hunter+edge-case-hunter`, `medium`) [src/Hexalith.Works/Runtime/WorksRecoveryExtensions.cs:91-114]
- [x] [Review][Patch] Convert the two trailing legacy `- source_spec:` bullets in `../../../deferred-work.md` into structured `### DW-<N>:` entries with `origin`, `location`, `severity`, `reason`, and `status: open` fields (`blind-hunter+edge-case-hunter`, `medium`) [_bmad-output/initiative-works/deferred-work.md:2658-2664]
- [x] [Review][Patch] Move the quarantine-revalidation sentence out of the `WorkItemRuntimeHistoryStore.MaxItemBytes` paragraph into the `EventStore:Processes:MaxEventBytes` paragraph and clarify that `MaxItemBytes` (4 MiB) / `MaxTenantBytes` (16 MiB) are compile-time ceilings not repairable via process disposition (`blind-hunter`, `medium`) [docs/sdk-reminder-process-adoption.md:109-122]
- [x] [Review][Patch] Validate gateway address and register/replace `AddEventStoreProcesses` before mutating `IServiceCollection` in `AddWorksReminderAndCascadeRecovery` so SDK-first rejection leaves `services` untouched (`blind-hunter+edge-case-hunter`, `low`) [src/Hexalith.Works/Runtime/WorksRecoveryExtensions.cs:35-86]
- [x] [Review][Patch] Note EventStore's 1 MiB advisory folded-snapshot ceiling (`SnapshotManager.MaximumFoldedStateBytes`) and `WorksSourceStreamReader`'s fixed 200-event page size against the 16 MiB SDK HTTP buffer in `Verbatim Obligation cutover preflight` (`blind-hunter`, `low`) [docs/sdk-reminder-process-adoption.md:126-148]
- [x] [Review][Patch] Note the known `AwaitConditions` snapshot-only limitation (`DW-96`) for `Suspended` items in `Obligation snapshot recovery on re-upgrade` (`blind-hunter`, `low`) [docs/sdk-reminder-process-adoption.md:160-184]
- [x] [Review][Patch] Align `docs/lifecycle-transition-matrix.md` lines 47–48 from "longer than 4,000 characters" to "whose trimmed length exceeds 4,000 UTF-16 code units" (`blind-hunter`, `low`) [docs/lifecycle-transition-matrix.md:47-48]
- [x] [Review][Patch] Document `WorkItemTransitionRejected.FromStatus` (`WorkItemStatus.Unknown` / parent's live `WorkItemStatus`) in `CreateWorkItem` and `SpawnChild` XML `<remarks>` (`blind-hunter`, `low`) [src/Hexalith.Works.Contracts/Commands/CreateWorkItem.cs:24-25; src/Hexalith.Works.Contracts/Commands/SpawnChild.cs:25-26]
- [x] [Review][Defer] Sibling getter-only `WorkItemState.AwaitConditions` loses pending await conditions on snapshot-only replay (`blind-hunter+edge-case-hunter`, `medium`) [src/Hexalith.Works.Contracts/State/WorkItemState.cs:67] — deferred: pre-existing getter-only collection debt already tracked as `DW-96` in `../../../deferred-work.md`
- [x] [Review][Defer] Non-blank obligations with unbounded surrounding whitespace pass trimmed-length admission and persist verbatim (`blind-hunter+edge-case-hunter`, `medium`) [src/Hexalith.Works.Contracts/ValueObjects/WorkItemObligationPolicy.cs:25-45] — deferred: domain policy intentionally ignores surrounding whitespace per frozen spec; host/Platform ingress cap boundary is already tracked as `DW-94` in `../../../deferred-work.md`
- [x] [Review][Defer] `epics.md` Story 5.5 Acceptance Criteria text still mentions `CreateWorkItem`/`WorkItemCreated` only and `"4,000 characters"` while `FR2` was updated (`blind-hunter`, `low`) [_bmad-output/initiative-works/archive-v6/epics.md:3134-3162] — deferred: pre-existing planning text in a separate spec file (tracked as `DW-99` in `../../../deferred-work.md`)

#### Rejected (2026-12-03 Story 5.5 Group 1 review)

- (`edge-case-hunter`, `low`) Repeat `AddWorksReminderAndCascadeRecovery` after wrapping/cloning `IConfigureOptions<EventStoreProcessOptions>` descriptors (`WorksRecoveryExtensions.cs:32-33`) — rejected as `low`: standard DI does not clone `ServiceDescriptor` instances before duplicate registration, and adding a separate marker class/file adds guard complexity for an unlikely scenario.
- (`edge-case-hunter`, `low`) Programmatic `Configure<EventStoreProcessOptions>` registered before `AddWorksReminderAndCascadeRecovery` overwritten by Works defaults (`WorksRecoveryExtensions.cs:109-114`) — rejected as `low`: unlikely in everyday Works hosting (caller overrides run after `AddWorksDomainAdapters`), matches pre-existing `MaxEffectsPerEnvelope`/`SourceServiceQuantum` behavior, and reordering to index 0 or comparing against SDK defaults adds options-precedence complexity.
- (`blind-hunter`, `false`) Fragile single-slot `IConfigureOptions<EventStoreProcessOptions>` replacement dropping an SDK configurator and split `IConfiguration` resolution (`WorksRecoveryExtensions.cs:19-22,73-84`) — refuted: `EventStoreProcessServiceCollectionExtensions.cs:39-41` registers exactly one `IConfigureOptions<EventStoreProcessOptions>` via `BindConfiguration` when `configure` is null, and resolving `IConfiguration` from DI matches `BindConfiguration` itself (intentionally tested by `ProcessRecoveryBindsLateConfigurationWithoutWritingToProviders`).
- (`blind-hunter`, `false`) `SpawnedChildWorkItemIds` private setter omitting `[JsonInclude]` and silently filtering null/duplicate entries (`WorkItemState.cs:49-65`) — refuted: none of `WorkItemState`'s `private set` properties use `[JsonInclude]` (EventStore rehydrates via reflection in `DomainProcessorStateRehydrator.RehydrateFromJsonObject`), and first-seen unique non-null restoration intentionally matches `Apply(ChildSpawned)`.
- (`blind-hunter`, `low`) Redundant double zero-allocation `AsSpan().Trim()` scan across `IsBlank`/`ExceedsMaxLength` (`WorkItemObligationPolicy.cs:25-45`, `WorkItemAggregate.cs:34-45,101-112`) — rejected as `low`: negligible cost unlikely to matter in everyday use, and adding a single-pass classification helper expands public `Contracts` surface.
- (`blind-hunter`, `low`) Conflicting spec frontmatter status (`done` vs `review`), incomplete Code Map, and accumulated review logs (`story-enforce-the-obligation-bound-without-rewriting-history-plan.md`, `../../../archive-v6/sprint-status.yaml:110`) — rejected per triage rule prohibiting edits to the spec under review as a finding fix (`../../../archive-v6/sprint-status.yaml` synchronization belongs to Step 4).
- (`blind-hunter`, `false`) Missing `../../../tests/` files in the Group 1 diff (`/tmp/bmad-code-review-5-5-d0060d15.diff`) — refuted: the 12 Story 5.5 test files (`+2,952 / -198`) exist in the repository and were intentionally deferred to Group 2 per user-selected review chunking.

#### Full code review, 2026-12-04 (Story 5.5 Group 1: `src/`, `docs/`, `tools/`; `dfedf27c..e185babb`)

Four independent layers (`blind-hunter`, `edge-case-hunter`, `verification-gap`, `acceptance-auditor`) reviewed the 12-file Group 1 Story 5.5 diff (`+303 / -24`, 518 unified diff lines; Groups 2–4 scheduled for follow-up runs). `acceptance-auditor` and `verification-gap` reported zero findings.

- [x] [Review][Patch] Preserve non-default prior programmatic `Configure<EventStoreProcessOptions>` values when matching config keys are absent or blank in `BindProcessOptions`, register `_processOptionsBinder` as `Singleton` instead of `Transient`, and avoid the unchecked `(ConfigurationRoot)` cast (`blind-hunter+edge-case-hunter`, `medium`) [src/Hexalith.Works/Runtime/WorksRecoveryExtensions.cs:19-22,111,126-129]
- [x] [Review][Patch] Eliminate the TOCTOU reload race in `BindProcessOptions` by snapshotting `section.AsEnumerable(makePathsRelative: true)` once before checking blank overrides and binding (`edge-case-hunter`, `low`) [src/Hexalith.Works/Runtime/WorksRecoveryExtensions.cs:100-129]
- [x] [Review][Patch] Add `.gitattributes` `whitespace=cr-at-eol` entries for newly authored/modified CRLF C# files (`WorkItemObligationPolicy.cs`, `WorksRecoveryExtensions.cs`) so `git diff --check` passes cleanly (`blind-hunter`, `low`) [.gitattributes; src/Hexalith.Works.Contracts/ValueObjects/WorkItemObligationPolicy.cs; src/Hexalith.Works/Runtime/WorksRecoveryExtensions.cs]
- [x] [Review][Patch] Note in `docs/sdk-reminder-process-adoption.md` that raising `EventStore:Processes:MaxEventBytes` to 1.5 MiB halves `CheckpointedProcessRunner`'s effective default page size from 4 to 2 envelopes per pass across all streams (`blind-hunter`, `low`) [docs/sdk-reminder-process-adoption.md:109-115]
- [x] [Review][Patch] Tighten doc cross-links (`#obligation-snapshot-recovery-on-re-upgrade` and an anchored cutover subsection), add over-limit obligation refusal notes to `CreateWorkItem`/`SpawnChild` in the commands table, and replace private `SnapshotManager.MaximumFoldedStateBytes` with `FoldedSnapshotCaptureLimits.MaximumCanonicalStateMeasurementBytes` (`blind-hunter`, `low`) [docs/lifecycle-transition-matrix.md:50,75-76; docs/sdk-reminder-process-adoption.md:99,117-118]
- [x] [Review][Patch] Clarify whitespace-sensitive record value equality in `Obligation` XML documentation (`blind-hunter`, `low`) [src/Hexalith.Works.Contracts/ValueObjects/Obligation.cs:5-16]
- [x] [Review][Defer] Non-blank obligations with unbounded surrounding whitespace pass trimmed-length admission and persist verbatim (`blind-hunter+edge-case-hunter`, `medium`) [src/Hexalith.Works.Contracts/ValueObjects/WorkItemObligationPolicy.cs:25-35; src/Hexalith.Works.Contracts/ValueObjects/Obligation.cs:14] — deferred: domain policy intentionally ignores surrounding whitespace per frozen Story 5.5 spec; host/Platform ingress raw-payload cap boundary is already tracked as `DW-94` in `../../../deferred-work.md`.
- [x] [Review][Defer] Pre-existing getter-only `WorkItemState.AwaitConditions` omits pending await conditions on snapshot-only replay and `SpawnedChildWorkItemIds` returns its mutable backing list (`blind-hunter`, `medium`) [src/Hexalith.Works.Contracts/State/WorkItemState.cs:49-67] — deferred: pre-existing getter-only collection debt already tracked as `DW-96` in `../../../deferred-work.md` (`[JsonInclude]` sub-claim disproved: all 12 other persisted `WorkItemState` properties use `private set` without `[JsonInclude]`, and EventStore rehydrates via reflection in `DomainProcessorStateRehydrator.cs:245`).

#### Rejected (2026-12-04 Story 5.5 Group 1 review)

- (`blind-hunter`, `low`) Premature `_processOptionsBinder` idempotency marker in `WorksRecoveryExtensions.AddWorksReminderAndCascadeRecovery` (`src/Hexalith.Works/Runtime/WorksRecoveryExtensions.cs:32-92`) — rejected as `low`: DI registration exceptions abort startup in everyday use rather than retrying on a mutated `IServiceCollection`, and fixing cleanly requires adding sentinel/rollback complexity.
- (`blind-hunter`, `low`) Duplicate `AsSpan().Trim()` scan across `IsBlank` and `ExceedsMaxLength` (`src/Hexalith.Works.Server/Aggregates/WorkItemAggregate.cs:34-44,101-111`) — rejected as `low`: `ReadOnlySpan<char>.Trim()` only scans leading/trailing whitespace (negligible cost in everyday use), and eliminating it cleanly without duplicating policy logic expands public `Contracts` API surface.
- (`blind-hunter`, `false`) Claimed missing `references/Hexalith.PolymorphicSerializations` gitlink update and ambiguous wording in `docs/development-assurance.md:12-18` — refuted: the gitlink is updated to `c200a6fe` at `HEAD` (excluded only because Group 1 chunked to `src/`, `docs/`, `tools/`), and `docs/development-assurance.md:12-18` unambiguously scopes "unchanged" to the two commits after `v2.0.5` (`dd42b8d0...`).

## Implementation Notes

- Added `WorkItemObligationPolicy` (`MinTrimmedLength = 1`, `MaxTrimmedLength = 4_000`) in `Hexalith.Works.Contracts.ValueObjects`, removed `.Trim()` from `Obligation` so Raw Acts preserve verbatim text without max-length replay checks, and enforced the shared policy in `WorkItemAggregate.Handle(CreateWorkItem)` and `Handle(SpawnChild)` reusing `WorkItemCannotBeCreatedWithoutObligation` for blanks and `WorkItemTransitionRejected` for over-limit inputs (catalog stays at 40, golden bytes untouched).
- Verified via `python3 scripts/verify-source-debug.py` (0 errors, 0 new warnings), `Hexalith.Works.UnitTests` (834/834), `Hexalith.Works.ArchitectureTests` (454/454), `Hexalith.Works.PropertyTests` (3/3), focused `Hexalith.Works.IntegrationTests` classes (50/50), and `WorksSdkProtectedHttpTests.OverLimitObligationsReturnBoundedRejectionsWithoutExposingObligationsAsync` (1/1), all with 0 skips.
- Completed 3-layer independent review (`blind-hunter`, `edge-case-hunter`, `verification-gap`): triaged 15 findings (0 intent gaps, 0 spec defects, 1 deferred host/Platform ingress raw-payload cap, 6 rejected, 8 consolidated into 7 surgical patches covering `RuntimeAdapterGovernanceTests`, `WorkItemTransitionRejected` XML docs, `docs/lifecycle-transition-matrix.md` precedence, `WorkItemSpawnChildTests`/`WorkItemObligationPolicyTests`/`WorkItemCreateTests` edge cases, `SchemaEvolutionGoldenCorpusTests` lookup diagnostics, `WorkItemCreateContractFlowTests` snapshot/projection/full-name replay, and `WorksSdkProtectedHttpTests` accepted + error-path confidentiality). Re-verified via `python3 scripts/verify-source-debug.py`, UnitTests (848/848), ArchitectureTests (454/454), PropertyTests (3/3), focused IntegrationTests (50/50), and protected HTTP Obligation test (1/1), all with 0 skips.

## Spec Change Log

## Review Triage Log

| Layer | Location | Verdict | Route | Evidence |
| --- | --- | --- | --- | --- |
| `edge-case-hunter` | `src/Hexalith.Works.Contracts/ValueObjects/WorkItemObligationPolicy.cs:34-45` | `medium` | defer | Trimmed-length rule intentionally ignores surrounding whitespace while persisting verbatim; capping raw request size belongs to the host/Platform ingress boundary (paired with DW-90). |
| `blind-hunter` | `src/Hexalith.Works.Contracts/ValueObjects/WorkItemObligationPolicy.cs`, `Obligation.cs`, `WorkItemAggregate.cs` | `medium` | defer | Shared root cause with `edge-case-hunter` above: domain policy must ignore surrounding whitespace per spec; raw body cap belongs at host/Platform ingress. |
| `blind-hunter` | `src/Hexalith.Works.Contracts/ValueObjects/WorkItemObligationPolicy.cs`, `WorkItemAggregate.cs` | `low` | reject | Ordering-mistake claim is false (`ExceedsMaxLength` returns `false` on whitespace-only strings); double-trimming a span is negligible and adding a public classification API expands Contracts surface. |
| `blind-hunter` | `src/Hexalith.Works.Contracts/ValueObjects/Obligation.cs` | `low` | reject | Blank-check drift claim is false (`ThrowIfNullOrWhiteSpace` and `Trim().Length < 1` both use `char.IsWhiteSpace`); record `ToString()` is pre-existing across all contracts and unused in `src/`. |
| `blind-hunter` | `tests/Hexalith.Works.ArchitectureTests/FitnessTests/RuntimeAdapterGovernanceTests.cs:708` | `medium` | patch | Residual literal `"{Obligation"` in `forbiddenLogPlaceholders` still rejects escaped `"{{Obligation}}"` despite the new `FindObligationLogPlaceholders` matcher (Story 5.3 removed `"{Note"`). |
| `blind-hunter` | `tests/Hexalith.Works.ArchitectureTests/FitnessTests/RuntimeAdapterGovernanceTests.cs:205-248` | `medium` | patch | `CreateWorkItem` path passes `state == null` making `(state?.Sequence ?? 0).ShouldBe(0)` tautological, rejections are never applied to `state`, and `SpawnChild` only checks `Created` without suspend. |
| `blind-hunter` | `tests/Hexalith.Works.IntegrationTests/WorkItemCreateContractFlowTests.cs:440-561` | `medium` | patch | Historical oversized replay test passes `SnapshotState: null`, never folds decoded events into `WorkItemRollUpProjection`/`WhatsNextQueueProjection`, and omits full type-name `WorksRecoveryEventDecoder` coverage. |
| `blind-hunter` | `tests/Hexalith.Works.IntegrationTests/WorksSdkProtectedHttpTests.cs:619-706` | `medium` | patch | Protected HTTP test omits an accepted padded 4,000-char `/process` verbatim + no-log-echo check and an HTTP error/`ProblemDetails` no-echo path, and passes unused sentinels on blank rows. |
| `blind-hunter` | `tests/Hexalith.Works.UnitTests/WorkItemCreateTests.cs`, `WorkItemSpawnChildTests.cs` | `medium` | patch | `WorkItemSpawnChildTests` omits ineligible-status + over-limit Obligation (with no-echo) and `InProgress` + `suspendParent: true` padded 4,000-char coverage; `CreateWorkItem` identical-rejection payload is inherent to reusing `WorkItemTransitionRejected`. |
| `blind-hunter` | `tests/Hexalith.Works.UnitTests/WorkItemObligationPolicyTests.cs`, `WorkItemCreateTests.cs`, `WorkItemSpawnChildTests.cs` | `low` | patch | Surrogate length is already asserted (`== 4001`), but adding Unicode whitespace (`\u00A0`, `\u3000`), `Obligation` value-inequality (`"  a  " != "a"`), non-null `ExpectationReference`, and uncreated `new WorkItemState()` are trivial direct improvements. |
| `blind-hunter` | `tests/Hexalith.Works.IntegrationTests/SchemaEvolution/SchemaEvolutionGoldenCorpusTests.cs:346-367` | `low` | patch | `.First(...)` in `AssertBoundedObligationProperties` throws without naming fixture/field on missing or non-string `Description`; root-only scan is sufficient for frozen goldens. |
| `blind-hunter` | `src/Hexalith.Works.Contracts/Events/Rejections/WorkItemTransitionRejected.cs:8-11` | `medium` | patch | `WorkItemTransitionRejected` XML summary enumerates every payload-admission refusal (including `WorkItemActNotePolicy.MaxLength`) and now omits obligations exceeding `WorkItemObligationPolicy.MaxTrimmedLength`. |
| `blind-hunter` | `docs/lifecycle-transition-matrix.md:33-44` | `low` | patch | Story 5.5 Obligation section omits the exact guard precedence (`WorkItemLifecycle` → `Expiry` → blank Obligation → over-limit Obligation → `InitialEffort` → `WorkTreeAttachmentGuard`). |
| `blind-hunter` | `tests/Hexalith.Works.ArchitectureTests/FitnessTests/RuntimeAdapterGovernanceTests.cs` | `low` | reject | `AppHost`/`ServiceDefaults` do not exist in `src/`; catching generic placeholder names requires Roslyn dataflow analysis beyond a direct fix and runtime log capture already verifies emitted logs. |
| `blind-hunter` | `.gitattributes` / CRLF files | `false` | reject | All new files follow `.editorconfig`'s `end_of_line = crlf` and edited files preserved existing line endings; `git diff --check` CR warning on pre-existing CRLF files is pre-existing (Epic 1 retro item 11). |

### Follow-up review

| Layer | Location | Verdict | Route | Evidence |
| --- | --- | --- | --- | --- |
| `blind-hunter` | `RuntimeAdapterGovernanceTests.cs` | `medium` | patch | MEL renders arguments for names beginning with whitespace or a digit. The guard now covers both shapes with escaped-brace controls. |
| `blind-hunter` | `RuntimeAdapterGovernanceTests.cs` | `low` | patch | Trailing whitespace reached the note matcher and defeated the metadata exception. The check now trims the captured name before classification. |
| `blind-hunter` | `WorksSdkProtectedHttpTests.cs` | `medium` | patch | Serialized envelope payloads encode the submitted bytes as Base64. The HTTP and diagnostic assertions now check the encoded representation. |
| `blind-hunter` | `WorksReminderRecoveryLogCapture.cs` | `medium` | patch | The previous provider discarded scopes. It now captures scope values separately from event properties. |
| `blind-hunter` | `RuntimeAdapterGovernanceTests.cs` | `medium` | patch | A single source-file match let either handler duplicate the policy. The check now verifies both calls in each handler and retains the behavior assertions. |
| `blind-hunter` | `OversizedObligationPreChangeStream.v1.json` | `medium` | patch | The previous constructor would have removed two padded edges. The fixture now matches that writer and covers both JSON encodings. |
| `blind-hunter` | `WorkItemCreateContractFlowTests.cs` | `medium` | patch | Snapshot and event-only checks left the combined input untested. The test now sends a serialized wrapper with an oversized snapshot and its committed child tail. |
| `blind-hunter` | `Obligation.cs` | `low` | patch | Previous readers deserialize new padded events and trim the reconstructed description. The lifecycle documentation now records that rollback behavior. |
| `blind-hunter` | `epics.md` | `false` | reject | The protected HTTP fixture exercises headless dispatch. `WorkItemEventStoreAggregate` validates command identity and delegates to the kernel admission handler. There is no separate Obligation validation entry point. |
| `blind-hunter` | Build spec verification list | `low` | reject | The finding requests an edit to the reviewed spec. The rebuild class ran in the focused integration lane. |
| `blind-hunter` | `.github/hexalith-ci.json` | `low` | reject | The workflow uses the baseline SHA already recorded in the spec. The CI/CD changes are part of an independent commit in that history. The working patch contains no CI/CD changes. |
| `edge-case-hunter` | `RuntimeAdapterGovernanceTests.cs` | `medium` | patch | MEL accepts Unicode initials and equals signs in names. Both have explicit positive controls. |
| `edge-case-hunter` | `WorksSdkProtectedHttpTests.cs` | `medium` | patch | An Obligation in an active scope could bypass the event-property assertions. The test now scans captured scopes and checks the scope capture itself. |
| `edge-case-hunter` | `WorksSdkProtectedHttpTests.cs` | `low` | patch | The rejection loop did not dispose requests. It now uses the same disposing helper as the success and error paths. |
| `edge-case-hunter` | `WorkItemObligationPolicy.cs` | `low` | reject | An unpaired surrogate in a direct CLR input already had a lossy JSON round trip under the previous constructor. Rejecting that input would add an admission rule beyond the approved bounds. |
| `edge-case-hunter` | `OversizedObligationPreChangeStream.v1.json` | `medium` | patch | Two descriptions did not match the previous writer's trimming. The normalization assertion now pins historical input and the accepted-command tests cover verbatim padding. |
| `edge-case-hunter` | `CreateWorkItem.cs`, `SpawnChild.cs` | `low` | patch | Lifecycle and applicable expiry refusals take precedence over Obligation admission. Both public remarks now describe that order. |
| `verification-gap` | `WorksSdkProtectedHttpTests.cs` | `medium` | patch | Plaintext-only checks miss a nested serialized envelope. The test now scans exact Base64 payloads, including the malformed request. |
| `verification-gap` | `Hexalith.Works.IntegrationTests.csproj` | `false` | reject | The ordinary solution build succeeds with the selector unset. Platform Composition has an unconditional project reference to Platform Works Runtime, which is transitive to the integration project. |

### Build resume review

| Layer | Location | Verdict | Route | Evidence |
| --- | --- | --- | --- | --- |
| `blind-hunter` | `RuntimeAdapterGovernanceTests.cs`, source string matcher | low | reject | The matcher does not evaluate compiler-decoded constants, such as a template with an escaped brace. Ordinary host templates are direct literals, and introducing a compiler-based evaluation lane for this uncommon spelling is not a direct correction. |
| `blind-hunter` | `RuntimeAdapterGovernanceTests.cs`, source string matcher | low | reject | String literals documenting reserved placeholders would match even outside log calls. No such literal exists in host source. Restricting the scan reliably would require resolving both generated logger attributes and indirect template use. |
| `blind-hunter` | `WorksSdkProtectedHttpTests.cs`, log-value scanner | low | reject | An arbitrarily nested structured value can hide data from a `ToString()` check. The exercised host does not attach a nested command dictionary to these diagnostics. Inspecting arbitrary sink-specific destructuring and object graphs is beyond a direct scanner correction. |
| `blind-hunter` | protected `/process`, SDK admission instrumentation | false | reject | The trigger is not active in the Works host: no admission stage is registered by the route fixture, Works, or Platform Works Runtime. The SDK emits those measurements and spans only within its stage loop and supplies metadata-only tags. |
| `blind-hunter` | `EnvelopeCanonicalSequencingTests.cs`, accepted Create and Spawn | medium | patch | The earlier success controls persisted short, unpadded text. The focused sequencing rows now exercise boundary padding through the actual persister and reader. |
| `blind-hunter` | `WorkItemCreateContractFlowTests.cs`, historical snapshot | low | reject | The matrix requires predecessor-shaped event JSON and an oversized snapshot round trip. The older writer already trimmed these descriptions, so the unchanged snapshot contract writes the same shape for the pre-trimmed inputs. A second predecessor store qualification is not required for this compatibility result. |
| `blind-hunter` | `WorkItemSharedProjectionRebuildHandlerTests.cs`, catch-up | low | reject | Catch-up and rebuild share `WorkItemSharedRebuildManifestBuilder.BuildEpoch` and its obligation decoder and redacted projection. Catch-up's separate family and batch capacity checks are unchanged. A second end-to-end harness for the same normal-size legacy event would add nontrivial duplication. |
| `blind-hunter` | `WorkItemCreateTests.cs`, invalid expiry plus oversized input | low | patch | Both guards return identical rejection bytes. The test should claim bounded rejection only. The blank-input case distinguishes the two outcomes and the production method order was inspected. |
| `blind-hunter` | `docs/lifecycle-transition-matrix.md`, rollback | low | patch | Old writers still trim and accept oversized text. Mixed deployment guidance should distinguish writer behavior from old reader replay. |
| `blind-hunter` | `.github/actions/after-unit-tests/action.yml` | medium | defer | The configured CI hook reruns the same producer-identity gate. `--check-only` independently reproduced the PolymorphicSerializations drift. This is the existing DW-95 producer-pair blocker. |
| `edge-case-hunter` | `RuntimeAdapterGovernanceTests.cs`, source string matcher | low | reject | Split constant literals and escaped braces bypass the name matcher. The host uses direct template literals and this unusual case would require compiler-level constant handling, not a local regex correction. |
| `edge-case-hunter` | `WorksSdkProtectedHttpTests.cs`, log-value scanner | low | patch | A boxed `Memory<byte>` does not match `ReadOnlyMemory<byte>`. Decode it explicitly and exercise a positive control. |
| `edge-case-hunter` | `WorkItemObligationPolicy.cs`, UTF-16 | low | reject | Carried. Malformed direct CLR strings already had a lossy JSON round trip in the predecessor, and a well-formedness rule would change the approved admission contract. |
| `verification-gap` | `EnvelopeCanonicalSequencingTests.cs`, accepted Create and Spawn | medium | patch | Existing golden and HTTP coverage would not detect a writer-side trim. The sequencing rows now assert exact persisted descriptions and aggregate reconstruction. |

### Resumed independent review

| Layer | Location | Verdict | Route | Evidence |
| --- | --- | --- | --- | --- |
| `blind-hunter` | `tools/source-debug-dependencies.json` | medium | defer | Carried as DW-95. The unchanged preflight reproduces the reviewed 2.0.4 versus resolved 2.0.5 pair mismatch. |
| `blind-hunter` | `docs/lifecycle-transition-matrix.md`, mixed-version child creation | medium | patch | Parent spawn and child creation are separate commands. An older parent writer can commit oversized evidence that a new child writer refuses on admission. The rollout note now calls for draining those outstanding creates before upgrading their write path. |
| `blind-hunter` | `RuntimeAdapterGovernanceTests.cs`, unusual template names | low | reject | The heuristic omits quoted and multiline names. None occur in host templates. Supporting exotic MEL names without accepting JSON or other non-template strings as log calls requires distinguishing actual logging call sites and parsing decoded literals. |
| `blind-hunter` | `RuntimeAdapterGovernanceTests.cs`, policy-call pin | low | reject | A manually inserted comment combined with separately duplicated admission logic could satisfy the text and behavior checks. Actual handlers call the shared policy. Invocation parsing would be a separate analyzer rather than a direct feature correction. |
| `blind-hunter` | `WorksSdkProtectedHttpTests.cs`, log property keys | low | patch | The provider captures property keys but the assertion only inspected their values. Both now participate in the sentinel scan. |
| `blind-hunter` | `WorksSdkProtectedHttpTests.cs`, `EnvelopeCanonicalSequencingTests.cs`, encoded payloads | low | patch | Exact Base64 checks now cover both the full rejected command and the independently encoded oversized obligation. General decoding of arbitrary fragments or sink formats is outside this focused check. |
| `blind-hunter` | `WorksSdkProtectedHttpTests.cs`, pre-dispatch denial | low | patch | Added an unauthenticated sentinel-bearing request and checked both its protected response and the captured log entries. |
| `blind-hunter` | `WorkItemCreateContractFlowTests.cs`, historical replay topology | low | patch | Child membership is now asserted for each historical replay shape. The new assertion exposed loss of child IDs in snapshot-only replay because EventStore skipped the getter-only property. A private setter restores the existing JSON array without changing snapshot or event shape. |
| `blind-hunter` | `WorkItemSharedProjectionRebuildHandlerTests.cs`, queue redaction | low | patch | Both parent and child are now eligible and checked in the queue response before its text and persisted documents are examined for obligations. |
| `blind-hunter` | `epics.md`, FR2 | low | patch | The earlier wording treated trimming as storage behavior. The requirements inventory now preserves verbatim storage and limits trimming to measurement. |
| `blind-hunter` | `../../../archive-v6/sprint-status.yaml`, 5.5 status | low | reject | Carried. The build remains at the spec's review phase and has not advanced to the workflow step that synchronizes the sprint status after verification. |
| `edge-case-hunter` | `RuntimeAdapterGovernanceTests.cs`, C# escapes and concatenation | low | reject | Carried. No host template uses these uncommon spellings. Evaluating constant expressions and compiler-decoded literals calls for compiler-level analysis. |
| `edge-case-hunter` | `docs/lifecycle-transition-matrix.md`, snapshots during rollback | low | patch | A snapshot written by a legacy reader can retain trimmed text even after re-upgrade. The rollback note now distinguishes snapshot contents from the original events and explains replay-based recovery. |
| `edge-case-hunter` | `WorkItemObligationPolicy.cs`, malformed CLR UTF-16 | low | reject | Carried. Malformed direct CLR input already had a lossy JSON round trip in the predecessor, and a Unicode well-formedness rule would alter the approved admission contract. |
| `edge-case-hunter` | `EnvelopeCanonicalSequencingTests.cs`, midstream lifecycle rejection | low | patch | The original lifecycle row again assigns after the rejection and asserts the resulting status and ordinal. Obligation rejection rows still prove that a later spawn persists boundary padding. |
| `verification-gap` | `WorkItemCreateContractFlowTests.cs`, newly admitted padded snapshot | medium | patch | Both snapshot-only and snapshot-plus-tail recovery now assert that a newly admitted boundary-padded description stays verbatim. |
| `verification-gap` | `scripts/verify-source-debug.py`, CI preflight | medium | defer | Carried as DW-95. The reviewer independently reproduced the same release-version drift with `--check-only`. |


### Final independent build review (2026-12-03)

| Layer | Location | Verdict | Route | Evidence |
| --- | --- | --- | --- | --- |
| `blind-hunter` | `WorkItemRuntimeHistoryStore.MaxItemBytes` | medium | defer | Carried under DW-94. Four near-writer-limit payloads exceed the pre-existing fixed 4 MiB retained-history limit. Changing admission or the derived history capacity is outside the approved trim-only policy. |
| `blind-hunter` | `WorksSourceStreamReader`, cumulative context | medium | defer | Carried under DW-94. The same padding exceeds the pre-existing 4 MiB default across pages. This context limit is independently configurable and the documentation distinguishes it from page sizing. |
| `blind-hunter` | `CheckpointedProcessRunner`, page size | low | reject | The default request cap moves from four to two. The SDK resumes from the committed checkpoint across runs and the reviewer showed no missed checkpoint or readiness threshold under the supported workload. |
| `blind-hunter` | `WorksRecoveryExtensions`, config reload | false | reject | All SDK recovery consumers use singleton `IOptions<EventStoreProcessOptions>`, evaluated at startup, not `IOptionsMonitor` or `IOptionsSnapshot`. Runtime reload cannot recreate their validated options. The sole normalized input is the explicitly blank key. |
| `blind-hunter` | `docs/sdk-reminder-process-adoption.md`, override compatibility | medium | patch | The tested 64 KiB override quarantines near-limit envelopes. Require an effective recovery budget check before the writer starts accepting verbatim input. |
| `blind-hunter` | `docs/lifecycle-transition-matrix.md`, reverse mixed-writer pairing | medium | patch | The legacy child creation path can trim a newly accepted padded obligation independently of its parent's event. Fence it before enabling upgraded spawn writes. |
| `blind-hunter` | Verification summary, command archive | low | reject | The persistence claim is about Works event-stream evidence and ordinals, not the SDK-owned private command archive. No change to this spec as a review fix. |
| `blind-hunter` | `WorksSdkProtectedHttpTests`, public gateway logging | medium | patch | The new 422 case exercised the real gateway response, but disabled the submit-handler logger. Capture both gateway layers and check rejection diagnostics for raw and encoded content. |
| `blind-hunter` | `RuntimeAdapterGovernanceTests`, generic template label | low | reject | A value passed as `{Description}` is outside the placeholder-name guard. No such vulnerable Works logging call was found. Generic source-argument flow analysis is beyond the guard's scope. |
| `blind-hunter` | `GoldenPayloadJson`, additive probe name | low | reject | No v1 payload has a `futureField` property. A collision would be in a future Story 5.4 compatibility change, where the failing test would be actionable. |
| `blind-hunter` | `.editorconfig`, command corpus newline | low | reject | The only command golden already contains its exact bytes and this story does not author or reformat that fixture. The command corpus gate detects any future editor drift. |
| `blind-hunter` | `.gitattributes`, CRLF | low | defer | Carried under `epic-1-retro-item-11`. The applicable check with the repository's CRLF convention passes and no exact fixture bytes changed. |
| `edge-case-hunter` | `WorksRecoveryExtensions`, late blank setting | false | reject | The same singleton validated options are used throughout the running host, so the claimed runtime rebinding does not occur. |
| `edge-case-hunter` | `docs/lifecycle-transition-matrix.md`, legacy snapshot during rollout | medium | patch | The reverse mixed-writer scenario can also produce a legacy snapshot from new verbatim evidence. Fence legacy snapshot-producing operations on affected streams before enabling new writes. |
| `edge-case-hunter` | `WorkItemAggregate`, cumulative history | medium | defer | Carried under DW-94. Aggregate admission intentionally measures trimmed text only. An aggregate history cap or compaction policy is independent of the approved command-admission behavior. |
| `edge-case-hunter` | `RuntimeAdapterGovernanceTests`, quoted placeholder | low | reject | Carried from the previous review. No such host template is present. Correct handling of decoded string escapes requires analysis beyond this heuristic. |
| `verification-gap` | `EnvelopeCanonicalSequencingTests`, explicit override | low | patch | The prior explicit value was equal to the SDK default. Asserting a distinct configured value detects a binder or callback that drops otherwise valid overrides. |
| `verification-gap` | `WorksRecoveryExtensions`, smaller explicit page | low | reject | Carried. When the selected event maximum exceeds the explicitly set page, failing startup is intentional. Clamping would accept a configuration that quarantines valid writer output. The operator preflight documents the required fit. |


### Resumed build review (2026-12-03)

| Layer | Location | Verdict | Route | Evidence |
| --- | --- | --- | --- | --- |
| `blind-hunter` | `WorksRecoveryExtensions`, SDK-first registration | medium | patch | The SDK avoids duplicate registrations, so Works can see no newly appended options binder and silently miss its limits. |
| `blind-hunter` | `EnvelopeCanonicalSequencingTests`, terminal cascade on a second page | low | reject | The tested boundary is durable Create/Spawn replay and checkpointing. The actual contextual reader also replays the padded page in this test. A terminal cascade adds separate child authority, effect persistence, and pagination setup to the already-existing cascade suite. |
| `blind-hunter` | `sdk-reminder-process-adoption.md`, cumulative history budget | medium | patch | The default pair fits, but longer valid histories need a qualification that measures cumulative context and retained history. Admission sizing remains DW-94. |
| `blind-hunter` | `sdk-reminder-process-adoption.md`, per-tenant projection capacity | medium | patch | The catch-up and partition code both apply `MaxTenantBytes` in addition to the per-item cap. Process disposition cannot repair projection capacity. |
| `blind-hunter` | `sdk-reminder-process-adoption.md`, stale snapshot topology | medium | patch | A legacy snapshot could contain a matching description with missing child IDs. Check both against committed replay before accepting the snapshot. |
| `blind-hunter` | `WorkItemCreateContractFlowTests`, ordered snapshot membership | low | patch | The historical fixture proves a real single-spawn fold. The multi-child snapshot was synthetic, so extend the test with an actual two-spawn fold. |
| `blind-hunter` | `WorksSdkProtectedHttpTests`, actor-owned terminal status | low | reject | The test checks gateway-written status history, not an actual actor status transition. Independent envelope sequencing tests use the real persister to prove rejection durability without a Works payload ordinal. |
| `blind-hunter` | `RuntimeAdapterGovernanceTests`, nested interpolation | low | patch | Redundant parentheses and a conditional expression can pass an interpolated string to the logging argument without matching the direct-literal check. |
| `blind-hunter` | `WorksReminderRecoveryLogCapture`, generic direct log state | low | reject | The exercised MEL log states use `IEnumerable<KeyValuePair<string, object?>>`. The typed-dictionary regression was for scopes. No Works logging site uses a typed dictionary as direct `TState`. |
| `blind-hunter` | `WorkItemSerializationRegistrationTests`, stale embedded manifest | low | defer | Story 5.4's discriminator gate uses only the embedded manifest. A stale test binary can pass after its checked-in input changes. |
| `blind-hunter` | `ScaffoldGovernanceTests`, WhatsNext durable declaration | low | defer | The targeted assertion only checks the wire attribute. Story 5.4's cross-suite gates protect the current catalog, but this assertion could use the common predicate. |
| `edge-case-hunter` | `WorksRecoveryExtensions`, SDK-first registration | medium | patch | Same root cause as the blind finding. The alternate ordering must not silently revert to SDK limits. |
| `edge-case-hunter` | `sdk-reminder-process-adoption.md`, cumulative context budget | medium | patch | The preflight needs the longest supported stream as well as a two-event page. Capacity policy remains DW-94. |
| `edge-case-hunter` | `RuntimeAdapterGovernanceTests`, neutral structured placeholders | low | reject | Carried. This source guard detects named placeholders and interpolation. No host logging site binds raw Obligation text under a generic label, and general argument-flow analysis is beyond this guard. |
| `verification-gap` | `EnvelopeCanonicalSequencingTests`, configured HTTP transport | medium | patch | The substitute bypasses the registered client's independent response-size bound. Exercise the same padded page through the SDK HTTP client resolved from Works DI. |

### Group 2 test review (2026-12-03)

| Layer | Location | Verdict | Route | Evidence |
| --- | --- | --- | --- | --- |
| blind-hunter | `EnvelopeCanonicalSequencingTests.PaddedObligationNearWriterLimitRemainsRecoverable` | medium | patch | The sequencing fixture skips the command invoker's payload bound. The protected HTTP companion now takes a near-limit input through the real invoker, persists the returned bytes, and reads them back verbatim. |
| blind-hunter | `EnvelopeCanonicalSequencingTests.RecoverAsync` | low | reject | The fixture isolates a two-event page and checkpoint advance. Separate stream-reader pagination tests exercise continuation, and the byte check is per page regardless of cursor. |
| blind-hunter | `EnvelopeCanonicalSequencingTests.PaddedObligationNearWriterLimitRemainsRecoverable` | low | reject | Create and Spawn need no effects in this fixture. Checkpointing and history reads are directly asserted, and separate recovery tests exercise effect submission and its durable outcome. |
| blind-hunter | `EnvelopeCanonicalSequencingTests.ProcessRecoveryBindsLateConfigurationWithoutWritingToProviders` | low | patch | The options factory test does not observe cached options across reload. A new monitor test uses a real configuration reload to verify that the SDK's change token still refreshes the Works-bound value. |
| blind-hunter | `SchemaEvolutionGoldenCorpusTests.WebCompatibilityCorpusMatchesEveryFrozenV1EventPayloadBidirectionally` | false | reject | `WorkItemSerializationRegistrationTests.AssertFrozenDiscriminators` compares the current registrations with an independent 40-row frozen discriminator manifest. Removing a durable type and its JSON fixtures still fails that gate. |
| blind-hunter | `SchemaEvolutionGoldenCorpusTests.CatalogSamplesAndFrozenObligationsSatisfyTheSharedPolicy` | low | reject | Carried. No current command golden bears an Obligation, and the loop still validates any future one. The Create and Spawn catalog samples and accepted HTTP writer payloads are checked separately. |
| blind-hunter | `WorkItemCreateContractFlowTests.HistoricalOversizedObligationsReplayVerbatimAcrossProductionDecodersAndStateAsync` | low | reject | The actual historical Create and Spawn event bytes are independent fixtures. Separate literal-snapshot coverage checks the recovered child list. A second frozen child Create and snapshot corpus would add fixtures without a new durable wire shape. |
| blind-hunter | `WorkItemSharedProjectionRebuildHandlerTests.HistoricalOversizedObligationsRebuildAndQueryWithoutExposingDescriptions` | low | reject | The fixture-backed parent Create goes through rebuild. The catch-up case already inserts a previously absent child using a Create carrying the same historical oversized rule and proves retained bytes and redacted queries. |
| blind-hunter | `WorksSdkProtectedHttpTests.PublicGatewayReturnsBoundedObligationRejectionProblemDetailsAsync` | low | reject | Carried. The gateway fixture proves refusal mapping and gateway-written status confidentiality, not actor terminal state. The persister and reader tests independently prove the durable rejection envelope and unchanged Works sequence. |
| blind-hunter | `WorkItemCreateTests` and `WorkItemSpawnChildTests` ineligible over-limit rows | low | patch | The two possible guards produce observationally identical refusals. Names now describe the rejection without claiming to measure guard order. Blank-input precedence remains observable and separately tested. |
| blind-hunter | `RuntimeAdapterGovernanceTests` structured-placeholder scan | low | reject | The literal scan is intentionally conservative and no ordinary Works string was shown to trigger it. Restricting it accurately would require distinguishing logging templates and attributes from unrelated strings. |
| blind-hunter | `EnvelopeCanonicalSequencingTests.MidStreamRejectionAdvancesEnvelopeButNotPayloadOrdinal` | low | patch | A valid retry now preserves the original suspend intent and checks both persisted events, consecutive Works ordinals, the final Suspended state, and the child-completion await. |
| edge-case-hunter | `WorksReminderRecoveryLogCapture.Log` | low | reject | Carried. Exercised direct MEL states use object-valued structured pairs. Typed and non-generic dictionary states are covered for scopes, where the fixture expects them. No current caller uses those representations as direct log state. |
| edge-case-hunter | `RuntimeAdapterGovernanceTests` escaped placeholder literals | low | reject | The guard parses source spelling rather than decoded C# tokens, but no current host logging template spells a sensitive placeholder with escapes. Correctly handling every literal kind would require a C# token parser. |
| edge-case-hunter | `RuntimeAdapterGovernanceTests` invocation matching | low | reject | Source matching can miss unusual call syntax, but no current logging call uses that syntax with a sensitive value. Invocation and overload resolution would be disproportionate to this guard. |
| verification-gap | `EnvelopeCanonicalSequencingTests.ProcessRecoveryTreatsBlankEffectsAndQuantumOverridesAsWorksDefaults` | medium | patch | Mixed settings now exercise the filtered configuration branch for each blank key and assert both the Works default and the explicitly configured sibling limits. |
| verification-gap | `EnvelopeCanonicalSequencingTests.PaddedObligationNearWriterLimitRemainsRecoverable` | medium | patch | The original test does not run the protected response through the actual command invoker. The companion HTTP test covers that writer boundary and the durable payload bytes, alongside the existing recovery checkpoint proof. |

### Dependency reconciliation quick review (2026-12-04)

| Layer | Location | Verdict | Route | Evidence |
| --- | --- | --- | --- | --- |
| `quick` | `references/Hexalith.Builds`, `.github/hexalith-ci.json` | false | reject | The historical baseline snapshot includes both intervening CiCd commits and the pre-existing local Builds checkout divergence. No protected files or gitlinks were changed by this build. The Debug verifier attests the observed workspace and does not qualify the committed Builds input. The focused package check below separately checked the Release SDK limit. |
| `quick` | `WorkItemEventStoreAggregate.cs`, `WorkItemObligationPolicy.cs` | false | reject | Carried from the earlier command-admission review. The SDK adapter validates command identity, then delegates to the kernel where the shared pure policy validates the obligation before any success output. The approved plan does not require independent pre-dispatch validation. Such a gate would bypass the lifecycle and expiry precedence and typed rejection path. |
| `quick` | `WorkItemAggregate.cs`, `WorkItemState.cs` | low | defer | Carried under the repository line-ending debt, `epic-1-retro-item-11`. Both files were already LF at the current HEAD and were not edited in the resumed build. Newly changed C# files retain their required checkout line endings. |
| `quick` | `WorkItemObligationPolicy.cs`, `WorksRecoveryExtensions.cs` | medium | defer | Carried under DW-94. Several near-writer-limit accepted padded events can exceed the existing 4 MiB cumulative ceilings independently of the per-envelope limit. The trim-only rule and verbatim persistence are frozen intent. |

### Published proof resume quick review (2026-12-05)

| Layer | Location | Verdict | Route | Evidence |
| --- | --- | --- | --- | --- |
| `quick` | `WorkItemEventStoreAggregate.cs`, obligation validator | false | reject | Carried. The protected command adapter checks envelope identity and delegates to the kernel, which is the command-admission validator. It uses the shared policy after lifecycle and expiry checks and before state or event creation. A separate refusal in the adapter would change the approved ordering. |
| `quick` | `WorksSdkProtectedHttpTests.cs`, actor-owned terminal status | low | reject | Carried. The gateway test checks the gateway-written status and a redacted 422 from the actual domain refusal. It does not claim that the actor's terminal status counts zero persisted events. `EnvelopeCanonicalSequencingTests` independently proves persistence of the one rejection envelope without a Works payload ordinal. |
| `quick` | `WorksSdkProofPreparationTests.cs`, pinned Platform Builds tuple | medium | defer | The independent local preparation and current `custom-platform-parity` both fail on the same recorded Platform Builds gitlink mismatch. The failing check is outside the obligation implementation and still blocks qualification of the pinned tree. Tracked as DW-102. |
| `quick` | `WorkItemAggregate.cs`, `WorkItemCreateTests.cs`, C# formatting and test XML docs | low | defer | Carried for LF files under the repository line-ending debt `epic-1-retro-item-11`. The inspected test fixture's xUnit entrypoints also follow its pre-existing undocumented pattern. The new policy and public contract documentation are present. |

### Subscriber recovery quick review (2026-12-06)

| Lens | Location | Verdict | Route | Evidence |
| --- | --- | --- | --- | --- |
| quick | `WorksSdkProtectedHttpTests`, near-writer-limit invoker; recovery smoke fixture | high | patch | The protected invoker test stops at persistence. The live fleet now submits the padded command, reads the actual broker event and waits for its persisted Works subscriber completion marker. The canonical Release gate verified the persisted completion. |
| quick | `WorksSdkRecoveryPipelineSmokeTests`, retained restore | medium | patch | The fixture previously replayed only a trusted-effect receipt. It now captures the exact already-applied CloudEvent before the fleet snapshot, calls the real tenant-scoped Admin.Server retry after restore, and checks audit completion and the unchanged subscriber completion marker. The canonical Release gate verified the same operation completed and the subscriber marker stayed unchanged after the repeated retry. |
| quick | `docs/sdk-reminder-process-adoption.md`, verbatim Obligation cutover preflight | medium | patch | Stream and projection budget checks cannot detect a subscriber observation refusal. The preflight now requires a live broker delivery and persisted completion on deployments that enable isolated subscriber recovery. |

### Build closure quick review (2026-12-07)

| Lens | Location | Verdict | Route | Evidence |
| --- | --- | --- | --- | --- |
| quick | `WorksSubscriberRollbackProof.cs`, retained subscriber retry | low | reject | The fleet test observes the acknowledged retry and unchanged durable state, not a Works handler invocation count. Published EventStore 6.0.0 returns `Duplicate` before dispatch on an exact completed marker, and its `ProcessAsync_ExactRedeliveryIsDuplicateAndConflictingContentRetries` test asserts the handler receives the duplicate identity only once. An extra Works proof hook would duplicate that SDK check. |
| quick | `RuntimeAdapterGovernanceTests.cs`, log template guard | low | reject | Scanning individual string literals does not fold constant concatenations. No host logging template uses this form for Obligation data, and covering it would expand this guard into C# expression evaluation without correcting a current leak. |
| quick | Platform parity ledger, subscriber delivery and retry | low | reject | The 44 matrix proofs do not independently require the two new subscriber measurements. The required `platform-recovery` lane runs the live test that asserts both, and the saved subscriber evidence records the exact same message identity at delivery and retry. The story does not add a Platform ledger schema requirement. |
| quick | `deferred-work.md#dw-102`, published Builds tuple | medium | patch | The open entry still described a superseded file-host failure. Published Builds preparation exited 0 on the current recorded Platform pin, and the verified Release ledger includes the passing file-host and rollback lanes. Marked the entry done without changing any dependency pins. |

## Verification

**Commands:**
- `python3 scripts/verify-source-debug.py` (or static-graph Debug restore + `dotnet build Hexalith.Works.slnx -c Debug --no-restore -m:1` with source selectors) -- expected: 0 errors, 0 new warnings.
- `dotnet test tests/Hexalith.Works.UnitTests/Hexalith.Works.UnitTests.csproj -c Debug --no-build` -- expected: all pass, 0 skips.
- `dotnet test tests/Hexalith.Works.ArchitectureTests/Hexalith.Works.ArchitectureTests.csproj -c Debug --no-build` -- expected: all pass, 0 skips.
- `dotnet test tests/Hexalith.Works.PropertyTests/Hexalith.Works.PropertyTests.csproj -c Debug --no-build` -- expected: all pass, 0 skips.
- Focused `Hexalith.Works.IntegrationTests` classes via built assembly (`-class`/`-method`): `WorkItemCreateContractFlowTests`, `SchemaEvolutionGoldenCorpusTests`, `EventPersisterGoldenCorpusTests`, `EnvelopeCanonicalSequencingTests`, `WorksSdkProtectedHttpTests` -- expected: all pass, 0 skips.

**Follow-up verification results**

- `python3 scripts/verify-source-debug.py --artifacts-path "$TMPDIR/source-debug"` exited 1 before compilation. The reviewed PolymorphicSerializations pair expects Release 2.0.4, and the delivered Builds catalog resolves 2.0.5.
- Static-graph Debug restore and serialized solution build with the verifier's source selectors passed with 0 errors and the same 17 warnings as the baseline. The existing catalog count is 40 and frozen golden paths match the baseline bytes.
- Direct xUnit execution passed 850 unit, 467 architecture, 3 property, 92 focused integration, and 2 targeted protected HTTP checks with 0 skips. The focused integration classes were `WorkItemCreateContractFlowTests`, `SchemaEvolutionGoldenCorpusTests`, `EventPersisterGoldenCorpusTests`, `EnvelopeCanonicalSequencingTests`, and `WorkItemSharedProjectionRebuildHandlerTests`. HTTP coverage includes the obligation route and the scope-capture control.
- `dotnet "$integration_assembly" -class '*WorksSdkProtectedHttpTests'` exited 1 with 139 passes and 2 failures. Both existing `AuthorizedProcessDispositionAuditsBeforeImmediateOrDeferredRevalidation` rows reproduced their baseline failure because the persisted `Applied` flag was false where the test expected true. Story status remains in review pending full verification.

### Build resume verification (2026-12-02)

- Closed all 13 open review patches and four follow-up fixes. The actual persister and reader retain padded boundary Obligations verbatim, structured log checks cover captured binary scope values, and the lifecycle documentation covers mixed reader and writer versions. The catalog remains at 40 and the frozen golden bytes are unchanged.
- `python3 scripts/verify-source-debug.py --artifacts-path "$TMPDIR/source-debug"` exited 1 before compilation because the Builds catalog resolves PolymorphicSerializations 2.0.5 while the reviewed manifest pins 2.0.4. The CI hook equivalent with `--check-only` exits 1 for the same mismatch. After the review fixes, the fallback source-selected static-graph Debug restore and serialized solution build passed with 0 errors and the same 17 baseline warnings.
- Direct xUnit execution passed 860 unit, 477 architecture, 3 property, 98 focused integration, and 3 targeted protected HTTP checks with 0 skips. The executed matrix covers trimmed bounds and verbatim padding, blank and over-limit rejections with no Works ordinal or payload persistence, guard precedence, and oversized historical replay through decoders, snapshots, projections, and queries.
- `dotnet "$integration_assembly" -class '*WorksSdkProtectedHttpTests'` exited 1 with 139 passed and the same two `AuthorizedProcessDispositionAuditsBeforeImmediateOrDeferredRevalidation` failures recorded in DW-95. Both broad verification blockers remain open. The build workflow stopped in review without marking the story done.

### Resumed independent review verification (2026-12-02)

- The new historical replay assertions reproduced a snapshot-only defect in both fixture encodings. EventStore skipped the getter-only child list. Restoring it through a private setter preserved the existing snapshot JSON shape, child topology, and obligation text. Newly admitted boundary padding also survives both snapshot-only and snapshot-plus-tail recovery.
- Static-graph Debug restore and serialized source-selected solution build passed with 0 errors and the same 17 baseline warnings. The final assemblies passed 860 unit, 477 architecture, 3 property, 98 focused integration, and all 141 protected HTTP tests with 0 skips. Both disposition-audit rows now assert durable source mutation before fresh sweep coverage and pass. The catalog remains at 40 and frozen golden paths have no diff against the story baseline.
- `python3 scripts/verify-source-debug.py --artifacts-path "$TMPDIR/source-debug"` still exits 1 before compilation with `references/Hexalith.PolymorphicSerializations: Release version drift; review the supported source/package pair`. The held source is v2.0.4 and the Builds catalog resolves 2.0.5. The fallback build does not satisfy this producer-pair gate. Story status remains in review pending DW-95.

### Source pair reconciliation (2026-12-02)

- Aligned the reviewed PolymorphicSerializations source and Release pin with Builds at 2.0.5. The published tag and both signed NuGet packages identify commit `dd42b8d09685ad1cc39845e97404a472546d655e`. No library or generator source changed between the two releases.
- Both the exact version preflight (`--check-only`) and full `scripts/verify-source-debug.py` gate passed. Debug restore and build reported 0 errors and the same 17 baseline warnings. The verifier's own 20 tests passed.
- The corrected source build passed 860 unit, 477 architecture, 3 property, 98 focused integration, and 141 protected HTTP tests with 0 skips. No frozen v1 golden bytes changed. DW-95 is closed.

### Full review patch verification (2026-12-03)

- Closed the 14 latest review patches, including five carried findings. The protected Works endpoint and the real public gateway return bounded refusals without echoing oversized Create or Spawn input. The public route returns typed HTTP 422 `ProblemDetails`.
- Verified Unicode boundaries, ordered snapshot child restoration, historical rebuild and catch-up redaction, and two near-writer-limit events in one recovery page. Blank recovery limits use the Works default and malformed nonblank values still fail. The rollout and snapshot recovery procedures identify durable evidence without recording obligation text.
- `python3 scripts/verify-source-debug.py --artifacts-path "$TMPDIR/source-debug"` passed with 0 errors and 18 existing Aspire deprecation warnings on unchanged sources. Direct xUnit execution passed 878 unit, 495 architecture, 3 property, and 327 targeted integration tests with 0 skips. The architecture binaries were run beneath the checkout with a separate scratch directory outside it to isolate the SDK relocation probe.
- The 40-type catalog and frozen v1 golden bytes are unchanged. DW-94 and DW-96 remain deferred. Live Platform parity was not part of this verification.

### Final independent review verification (2026-12-03)

- Closed the final review follow-ups. The public 422 path now verifies the real gateway and submit-handler logs, the options tests retain an explicit 256 KiB limit and reject undersized pages, and the rollout guide fences legacy writers before enabling verbatim input.
- The full source Debug verifier passed again with 0 errors and the same 18 existing warnings. The final assemblies passed 878 unit, 495 architecture, 3 property, and 330 targeted integration tests with 0 skips. The 40-type catalog and all frozen v1 golden payload bytes remain unchanged.

### Review patch verification (2026-12-03)

- Closed the 13 working-tree review patches. Recovery binds a blank envelope limit without mutating configuration providers, while still honoring late DI configuration and explicit nonblank values. The test matrix checks redacted refusal responses and gateway-written status records, log scopes, snapshot recovery, historical replay, and exact golden fixture membership.
- The full source Debug verifier passed with 0 errors and the same 18 existing warnings. Unit (894), architecture (506), property (3), and nine targeted integration classes (341) passed with zero skips. Integration ran with `WORKS_GOLDEN_SOURCE_ROOT` set for the out-of-tree test binaries. The durable catalog remains at 40 and all frozen v1 golden bytes are unchanged.

### Resumed build verification (2026-12-03)

- Closed all five follow-up patches. The near-limit two-envelope page now crosses the registered SDK HTTP client and advances the durable checkpoint. Tests cover SDK-first and repeated Works registration, nested log interpolation, and ordered snapshot replay from two committed spawns. The rollout procedure checks cumulative capacity and snapshot topology.
- `python3 scripts/verify-source-debug.py --artifacts-path "$TMPDIR/source-debug"` passed with 0 errors and the same 18 existing warnings. The final assemblies passed 894 unit, 511 architecture, 3 property, and 359 targeted integration tests, with 0 failures or skips. The catalog remains at 40 and no frozen v1 golden bytes changed. DW-94 and DW-96 remain deferred, with two adjacent Story 5.4 guard improvements recorded separately. Live Platform parity was not run.

### Group 2 verification (2026-12-03)

- The protected command invoker passes a near-writer-limit Obligation to EventPersister. EventStreamReader returns the same serialized bytes and description. Regression tests also prove that configuration reload and mixed blank/explicit overrides preserve the applicable limits, and that a corrected Spawn retry commits consecutive events and the child-completion await.
- The full source Debug verifier passed with 0 errors and the same 18 existing warnings. Unit (894), architecture (511), property (3), and ten targeted integration classes (368) passed with zero failures or skips. The 40-type catalog and all frozen v1 golden bytes are unchanged. Live Platform parity was not run.

### Group 1 build resume verification (2026-12-04)

- Closed the six remaining Group 1 patches. Works recovery defaults apply before host options, blank settings leave programmatic values intact, and explicit settings bind from the same captured configuration view used to filter blanks. Tests prove singleton options binding, repeat registration, precedence, and reload behavior.
- The source-selected Debug solution restore and serialized build succeeded with zero errors and 18 existing Aspire deprecation warnings. Unit (894), property (3), story-focused architecture (151), and six targeted integration classes (276) passed with zero skips. Integration exercised the complete obligation matrix, historical replay, and HTTP refusal redaction. The durable catalog remains at 40 and frozen v1 golden payload bytes are unchanged.
- `python3 scripts/verify-source-debug.py --artifacts-path "$TMPDIR/source-debug"` exited 1 before compilation: `references/Hexalith.EventStore: source revision drift; review the manifest, gitlink and checkout together`. The current indexed EventStore and PolymorphicSerializations revisions differ from the previously reviewed pair following the upstream submodule refresh. Full architecture passed 509/511, with the current-source marker and ETag-backed projection characterization checks failing against the refreshed EventStore source. Neither the dependency inputs nor the guards were changed. The plan remains in progress pending dependency qualification and full verification.

### Dependency reconciliation verification (2026-12-04)

- Reconciled the manifest and both EventStore source markers with the existing root gitlinks, EventStore `42b26f35bb92078f1f404ee731b2e0c2605cb83e` and PolymorphicSerializations `33f9251a0620f8fc79510b483b2e23f8694b3e77`. Release remains on EventStore 5.8.0 and PolymorphicSerializations 2.0.5. The actor-cache characterization now verifies the projection writer signature and the live notifier call, not the upstream XML wording.
- The identity preflight and full `scripts/verify-source-debug.py` gate passed. The build had zero errors and the same 18 existing Aspire deprecation warnings. Full unit (894), architecture (511), property (3), and selected Debug integration (1,697) tests passed with zero failures or skips. The 24 explicit integration cases were not selected. Every obligation matrix row was checked against a passing test result.
- Updated the model-only Aspire isolation fixture to invoke the selected SDK's real owner guard with its expected application map. Both the accepted listener and changed-listener rejection passed on current Debug source and the pinned Release package. The Release integration project compiled with no errors. No live Platform topology was qualified.
- The durable catalog remains at 40, all frozen v1 golden payload bytes are unchanged, and `git diff --check` passed.

### Published SDK Release gate (2026-12-04)

- Release compiled against published EventStore 5.8.0. The direct xUnit run of `WorksAppHostDiscoveryIsolationTests` and `EnvelopeCanonicalSequencingTests` returned exit 1 with 13 failures out of 61. All 13 failures report `MaxEventBytes must be 1..1048576.` EventStore 5.8.0 caps the encoded process envelope at 1 MiB, which cannot carry a 1 MiB producer payload after Base64 encoding. Works needs its 1.5 MiB recovery default for that contract.
- EventStore source already raises the encoded cap to 2 MiB in `ab0d3df5320ec7b83b883e8688dc30c75c359dbd`, included in the reviewed Debug checkout. The public NuGet version index still ends at 5.8.0. A published SDK containing that fix must be pinned and reverified before Release can pass. No package version was changed and no admission, recovery, or test guard was weakened.
- The Release check used an archived copy of the committed Builds revision for the build imports, but the package graph still resolved Aspire.Hosting 17.0.1 from the existing package catalog path. This is Release-package evidence for the EventStore failure, not full CI-pinned qualification. The build remains in review pending the compatible published package.

### Pinned Release and source Debug verification (2026-12-05)

- Verified Works `main` at `bcafde6ed64426e4b384e7b52e4765ae6ea3cf46` in a disposable checkout with its recorded Builds revision `aca07ff3007d4ec06b76112c871b5b9fb3085dc5`. Release restore and serialized solution build passed. The integration assets resolved EventStore exclusively as NuGet packages at the committed `6.0.0` pin. The local Builds checkout was not changed.
- Ran the named Release suites first. `WorksAppHostDiscoveryIsolationTests` passed 26/26 and `EnvelopeCanonicalSequencingTests` passed 35/35, with no failures or skips. This clears the earlier EventStore 5.8.0 envelope-limit failure. Release unit (894), architecture (511), and property (3) suites passed. Release integration reported 1,697 passes, one failure, zero skips, and 24 explicit cases not run. All Story 5.5 obligation admission, replay, projection, corpus, and protected HTTP cases passed, including all 147 protected HTTP cases.
- The source Debug verifier passed with zero errors and the same 18 Aspire deprecation warnings. Debug unit (894), architecture (511), property (3), and nine targeted integration classes (318) passed with zero failures or skips. Running the binaries beneath the pinned checkout resolved the initial repository-discovery errors. The full Debug integration rerun passed all 1,697 selected cases with zero skips and 24 explicit cases not run. The durable catalog remains at 40 and no frozen command, event, or persister JSON payload bytes differ from the story baseline.
- **Release blocker.** The full Release invocation of `dotnet tests/Hexalith.Works.IntegrationTests/bin/Release/net11.0/Hexalith.Works.IntegrationTests.dll` exited 1 in `WorksSdkProofPreparationTests.PublishedSdkPreparesTheRealDeclaredProofAndGuardsItsStartAsync`. Its child command `python3 scripts/prepare-platform-builds.py` reproduced the same exit 1 independently: `ValueError: Builds release tag v6.13.1 names commit f484b4f1f0b0c614ceca920e11a34cc46b4f9a51, but the recorded Builds gitlink is 222c9fbdc12a2380583b3bd62c12e55e05c4b2bd.` This is the gitlink of the pinned Platform checkout (`cfc327c6398b4be076bd9279b4532ddeff642b3e`), separate from the Works Builds revision used to compile Release. No pin or proof guard was altered. Story 5.5 remains `in-review` until the published proof gate passes.

### Published proof resume (2026-12-05)

- [Works CI at `3b32947ef6a9f04a3651d62916fff7e7925c24ca`](https://github.com/Hexalith/Hexalith.Works/actions/runs/47547381616) passed Release build and tests, including 1,698 selected integration cases with 24 explicit cases not run. Its separate Platform parity job failed on the same Builds tag/gitlink mismatch reproduced by `python3 scripts/prepare-platform-builds.py` (exit 1) on the pinned Platform checkout.
- In a disposable checkout of that Works revision, Platform candidate `c07b962dca92c3faa8413bbf484235d0e990b8ec` verified published Builds `v6.15.0` at its recorded gitlink `3c33e746a6e95a5d6a8624679aa0ed2c137781fd`. Release restore and build succeeded with 0 errors and 19 Aspire deprecation warnings. `dotnet tests/Hexalith.Works.IntegrationTests/bin/Release/net11.0/Hexalith.Works.IntegrationTests.dll -class '*WorksSdkProofPreparationTests'` then passed 1/1 with no skips, using the test's own published-tool preparation. This qualifies the targeted SDK proof on the candidate, not full live parity or the existing pin.
- The quick review required no product-code change. Frozen v1 fixtures are unchanged. The workspace dependencies remain untouched, and the story stays `in-review` pending the Platform pin change and parity verification (DW-102).

### Platform repin and parity rerun (2026-12-05)

- Updated the local Works gitlink diff to Platform `c07b962dca92c3faa8413bbf484235d0e990b8ec`. In an isolated checkout of Works `3b32947ef6a9f04a3651d62916fff7e7925c24ca` and its recorded Builds `2e144992d41844c50959b2de8ed8eb58ce390c00`, `python3 scripts/prepare-platform-builds.py` verified Platform's published Builds tuple. The old tag/gitlink mismatch did not recur.
- `bash scripts/verify-platform-parity-ci.sh --artifacts-path "$TMPDIR/works-platform-proof"` passed all 193 Platform Release tests with no skips, then exited 1 in `platform-file-host-release`. Platform's file AppHost directly selects Aspire Kubernetes and Redis `17.0.0` and Keycloak `17.0.0-preview.1.26567.5`, below the Composition dependencies resolved from Works' Builds `v6.15.1`. NuGet reports `NU1605` for all three. No live parity or rollback lane started. DW-102 remains open pending Platform/Builds pin alignment. Story 5.5 remains `in-review`.

### Subscriber recovery verification (2026-12-06)

- Verified the working changes from disposable copies of Works `f8a6619e382928b4e28661e6daf29b0c4e2c8427` using its recorded direct dependencies. The source Debug verifier passed with 0 errors and the same 18 existing warnings. Unit (894), architecture (511), property (3), and selected obligation integration (232) cases passed with no failures or skips. The architecture rerun used a normal Release restore in the disposable repository to provide the evaluated `obj/project.assets.json` files this suite requires. No frozen v1 command, event, or persister JSON changed from the story baseline.
- The unchanged baseline at `abd9e6e2a39bac905e938715a25a555c6f3734de` passed the pre-live Release lanes, then `bash scripts/verify-platform-parity-ci.sh --artifacts-path "$TMPDIR/parity"` exited 1 in `platform-recovery`. Docker Desktop refused to expose `127.0.0.1:65532` for the Scheduler container, before either Works or its sidecar began the test. An isolated Docker port probe reproduced the refusal, and port 65432 published successfully. No verifier check, catalog binding, or ACL was changed.

- The patched Release run selected Scheduler port 65432 through the existing port selector and passed Platform (193) and supporting Works (457) cases without skips. The live fleet preserved the admitted obligation verbatim in a 1,047,906-byte event, exceeded the old observation limit after encoding, and persisted the completed subscriber marker through the actual broker and Operations precheck. This qualifies the 1.5 MiB observation budget for the exercised near-writer-limit payload. The remaining proof is operator retry on the restored retained fleet.

- That run completed the fleet snapshot, brought back the retained host, and verified the restored delivery and subscriber marker. `platform-recovery` then exited 1. Admin.Server accepted the operator at its own boundary and relayed the request using the catalog transport, but Operations rejected the fixture issuer with HTTP 401 (`IDX10205`). Admin.Server surfaced it as HTTP 403. The fixture already selected the Operations proof hosting startup, but the Operations build did not declare the proof assembly. The test target now declares it just as it does for the other proof hosts, so the existing Development fixture can install the same issuer at both ends. No supported authority, ACL, binding, or product package was changed.

- A rerun with the declared Operations fixture passed the Debug verifier and all 1,640 selected Debug tests. Its first Release parity attempt timed out at Dapr Sentry health before Works started. The single unchanged retry cleared that runner failure and `bash scripts/verify-platform-parity-ci.sh --artifacts-path "$TMPDIR/parity"` exited 0. The ledger reports all 11 rows and 44 proofs passed, including complete-fleet rollback, on Platform `2320407e9791e029edfca3c8fd72a168b22d46c1` and published EventStore 6.0.0. On the restored fleet the tenant-scoped retry completed durably, repeating it returned the same operation, the subscriber marker was unchanged, and the stream still held just one creation event. No new findings were deferred.

## Migrated requirement trace

This maps the original acceptance record to the v7 tree. It does not change delivery status or add acceptance evidence.

- R1 in this epic → R2 (FR-2) in the initiative.

## Original epic acceptance criteria

**Given** a new `CreateWorkItem` command whose Obligation has a trimmed length from 1 through 4,000 characters
**When** admission validation and aggregate handling run
**Then** creation is accepted when all other rules pass and the new Raw Act preserves the submitted text verbatim
**And** surrounding whitespace is ignored only when determining whether the value is empty and whether its bounded content exceeds the limit.

**Given** a new Obligation is empty, whitespace-only, or has a trimmed length greater than 4,000 characters
**When** `CreateWorkItem` is handled
**Then** the defined domain rejection is returned with no success event or state mutation
**And** EventStore may persist the rejection under its own envelope sequence. No creation event is appended or published and the Works payload ordinal stays unchanged.

**Given** the Obligation admission rule is represented at every boundary
**When** the command validator, aggregate, contract catalog, golden payloads, headless evidence, and tests are inspected
**Then** they use the same 4,000-character limit and trimming rule
**And** logs and ProblemDetails do not echo rejected Obligation content.

**Given** a historical `WorkItemCreated` payload contains a previously accepted Obligation longer than 4,000 characters
**When** current readers deserialize and replay it
**Then** the event remains readable and reconstructs the same historical state
**And** the new command-admission bound is not retroactively applied during replay.

**Given** implementation requires a new rejection type for the over-limit case
**When** rollout is prepared
**Then** reader, validator, discriminator, catalog sample, and required golden representations land and pass through Story 5.4's completeness gate before the producer is enabled
**And** rollback retains the reader while the new durable evidence exists.

**Given** focused Obligation-boundary tests
**When** they exercise empty or whitespace-only, 1-character, 4,000-character, and 4,001-character inputs with surrounding-whitespace variants
**Then** every admission outcome matches the common trimming and length rules
**And** a historical oversized-event fixture proves replay compatibility.

## Prior builds

### 5-5-enforce-the-obligation-bound-without-rewriting-history.md

Archived original — `_bmad-output/initiative-works/archive-v6/5-5-enforce-the-obligation-bound-without-rewriting-history.md`

### Story 5.5: Enforce the Obligation Bound Without Rewriting History

Status: backlog

As a Hexalith builder,
I want new Work Item obligations bounded at admission while historical events remain replayable,
So that aggregate content stays appropriately small without invalidating previously accepted work.

#### Dependencies and scope

Story 5.4 must qualify any new rejection before its producer is enabled. Covers PRD FR-2 and FR-7 and AD-29.

#### Acceptance criteria

**Given** a new `CreateWorkItem` command whose Obligation has a trimmed length from 1 through 4,000 characters
**When** admission validation and aggregate handling run
**Then** creation is accepted when all other rules pass and the new Raw Act preserves the submitted text verbatim
**And** surrounding whitespace is ignored only when determining whether the value is empty and whether its bounded content exceeds the limit.

**Given** a new Obligation is empty, whitespace-only, or has a trimmed length greater than 4,000 characters
**When** `CreateWorkItem` is handled
**Then** the defined domain rejection is returned with no success event or state mutation
**And** EventStore may persist the rejection under its own envelope sequence. No creation event is appended or published and the Works payload ordinal stays unchanged.

**Given** the Obligation admission rule is represented at every boundary
**When** the command validator, aggregate, contract catalog, golden payloads, headless evidence, and tests are inspected
**Then** they use the same 4,000-character limit and trimming rule
**And** logs and ProblemDetails do not echo rejected Obligation content.

**Given** a historical `WorkItemCreated` payload contains a previously accepted Obligation longer than 4,000 characters
**When** current readers deserialize and replay it
**Then** the event remains readable and reconstructs the same historical state
**And** the new command-admission bound is not retroactively applied during replay.

**Given** implementation requires a new rejection type for the over-limit case
**When** rollout is prepared
**Then** reader, validator, discriminator, catalog sample, and required golden representations land and pass through Story 5.4's completeness gate before the producer is enabled
**And** rollback retains the reader while the new durable evidence exists.

**Given** focused Obligation-boundary tests
**When** they exercise empty or whitespace-only, 1-character, 4,000-character, and 4,001-character inputs with surrounding-whitespace variants
**Then** every admission outcome matches the common trimming and length rules
**And** a historical oversized-event fixture proves replay compatibility.

#### Implementation tasks

- [ ] Check the submitted description at every new Create admission. Measure its trimmed length for the 1–4,000 bound. Preserve the original accepted text in the Raw Act. The current `Obligation` constructor trims its argument. Separate admission and event representation explicitly so a shared constructor does not silently alter the Raw Act or impose a new length check during replay.
- [ ] Cover null, empty, whitespace-only, one character, exactly 4,000 and 4,001 characters. Add padded cases and verify the emitted text, the rejection disposition, the unchanged Works payload ordinal and the absence of a creation event. Capture diagnostic fields and ProblemDetails to check that rejected input is absent.
- [ ] Retain the blank-input rejection and its frozen bytes. Qualify an over-limit rejection with the appropriate reader, validation, catalog and golden fixtures before enabling its producer. Replay a pre-change `WorkItemCreated` with a 4,001-character description through deserialization and state reconstruction. Rollback must still read all produced evidence.

#### Compatibility and verification

The present Create handler rejects blanks and has no upper limit. EventStore may persist a domain refusal at an envelope position without creating an item. Keep accepted historical descriptions readable. This story changes new Create admission. It does not authorize rewriting streams, applying the bound during reads or expanding the public API to other actors.

#### Source and test entry points

- [CreateWorkItem.cs](../../../../../src/Hexalith.Works.Contracts/Commands/CreateWorkItem.cs)
- [Obligation.cs](../../../../../src/Hexalith.Works.Contracts/ValueObjects/Obligation.cs)
- [WorkItemCreated.cs](../../../../../src/Hexalith.Works.Contracts/Events/WorkItemCreated.cs)
- [WorkItemCannotBeCreatedWithoutObligation.cs](../../../../../src/Hexalith.Works.Contracts/Events/Rejections/WorkItemCannotBeCreatedWithoutObligation.cs)
- [WorkItemAggregate.cs](../../../../../src/Hexalith.Works.Server/Aggregates/WorkItemAggregate.cs)
- [WorkItemCreateTests.cs](../../../../../tests/Hexalith.Works.UnitTests/WorkItemCreateTests.cs)
- [WorkItemCreateContractFlowTests.cs](../../../../../tests/Hexalith.Works.IntegrationTests/WorkItemCreateContractFlowTests.cs)
- [SchemaEvolution](../../../../../tests/Hexalith.Works.IntegrationTests/SchemaEvolution)

[Product requirements](../../../prd-works-2026-06-14/prd-works-2026-06-14.md) · [Architecture decisions](../../../architecture-works/architecture-works.md) · [Epic 5 acceptance criteria](../../../archive-v6/epics.md#story-55-enforce-the-obligation-bound-without-rewriting-history) · [September handoff and retrospective gates](../../../sprint-change-proposal-2026-09-14/sprint-change-proposal-2026-09-14.md)

## Code Review

### 2026-12-06 — Platform alignment review (`800523d8`)

**Code review complete.** 0 `decision-needed`, 4 `patch`, 0 `defer`, 0 rejected.

The published Builds tuple blocker in DW-102 is cleared. [Works CI for `800523d8`](https://github.com/Hexalith/Hexalith.Works/actions/runs/47655384094) passed the Release build and test job. The [canonical Platform parity job](https://github.com/Hexalith/Hexalith.Works/actions/runs/47655384094/job/146102735875) qualified Platform `2673f5f0` and Builds `v6.15.3` (`2a7c8063`). Its ledger confirms the file-host Release lane, 193 Platform tests, all 11 rows and 44 proofs, and complete-fleet rollback. The source Debug verifier passed with zero errors and the same 18 existing warnings. The Debug unit (894), architecture (511), property (3), and selected integration (290 executed, 2 explicit not run) tests had zero failures or skips. The architecture suite ran beneath the pinned disposable checkout with its expected restored dependency artifacts present. All frozen command, reader, and persister v1 golden bytes are unchanged from the story baseline.

Story 5.5 is not ready to close. The new isolated Development subscriber path in both Platform and the retained topology calls Operations before Works handles a delivery. With published EventStore 6.0.0, Operations allows 1,056,768 bytes for the observation request. The accepted near-writer-limit payload in `WorksSdkProtectedHttpTests.NearWriterLimitObligationPersistsVerbatimThroughProtectedInvokerAsync` needs at least 1,396,736 bytes after Base64 encoding, before JSON metadata. Operations refuses it and the SDK returns 503 before invoking the subscriber. The existing test proves admission and persistence, not delivery through the Operations hop. Align the transport limit with the encoded producer contract and verify the accepted boundary case through live delivery before closing.

- [x] [Review][Patch] Encoded subscriber-observation limit rejects valid Works events (high) [references/Hexalith.Platform/src/Hexalith.Platform.Composition/WorksPreviewModel.cs:204,273; tests/Hexalith.Works.IntegrationTests/WorksSdkRecoveryPipelineSmokeTests.cs:956-986; references/Hexalith.EventStore/src/Hexalith.EventStore.Operations/Endpoints/DeadLetterOperationsEndpointExtensions.cs:156-165]
- [x] [Review][Patch] Operations policy test does not pin the new Works grant (medium) [tests/Hexalith.Works.IntegrationTests/WorksSdkDaprConfigCopyTests.cs:17-40]
- [x] [Review][Patch] Rollback tests do not verify subscriber redelivery through Operations (medium) [tests/Hexalith.Works.IntegrationTests/WorksSdkRecoveryPipelineSmokeTests.cs:711-731,956-986]
- [x] [Review][Patch] Operator guide omits the Development precheck dependency (medium) [docs/operations/subscriber-dead-letter-operator.md]

#### Rejected

None.

#### Patch verification and SDK handoff

The Platform preview and retained Works configuration now size Operations at 1.5 MiB. The exact Works route and POST grant is pinned with both default denies. The operator guide distinguishes broker capture from the isolated Development precheck and records its body and route-catalog constraints. The last scoped Release verification passed the Platform budget model (1/1) and Works ACL tests (12/12) without skips. The full rerun with the live probe passed 193 Platform tests and 457 supporting Works tests before the live recovery lane.

`bash scripts/verify-platform-parity-ci.sh --artifacts-path "$TMPDIR/parity"` ran inside `run-with-temp` and exited 1 in the live `platform-recovery` lane. The direct sidecar observation probe reached Operations but received HTTP 503 rather than 200. Its failure is preserved in the local parity artifacts. The finite Development receiver requires the committed peer binding before executing the Operations handler. The probe did not use the SDK HTTP factory, so its refusal did not establish whether the SDK clients attach the binding. Raising the body budget does not clear a catalog refusal. The direct probe was not kept in the canonical suite.

Leave the end-to-end capacity and retained subscriber replay items open. Verify both directions through the actual SDK clients without weakening receiver admission. Then qualify the selected published producer with a live near-limit delivery and an authorized subscriber retry after rollback, with durable completion and no duplicate effect. No EventStore source or dependency pin was changed. Story status remains `in-review`.

#### EventStore main qualification

EventStore `71812b988c76e87d673763e19cdd4771476ed0ec` already routes both subscriber calls through `RouteCatalogInvocationHandler`. Both clients use the SDK HTTP factory. Catalog enrollment installs its transport filter, which acquires the committed generation, checks the target and adds the peer binding. The earlier direct sidecar probe did not exercise that handler. Its 503 remains valid refusal evidence, not proof the SDK clients omit the binding.

The EventStore Release `PubSubDeliveryProofTests` passed 6/6 in a private Dapr 1.19.1 topology. Ordinary broker delivery passed the Operations precheck and persisted a completed subscriber marker. An expired delivery was durably retained across an Operations restart. Unbound replay and the cross-tenant operator retry were refused. The authorized retry persisted completion and a repeated action left the effect count at one. Only the test fixture's runtime lookup was redirected to the checksum-pinned executable. No EventStore product source, receiver authorization, ACL, or Works dependency pin changed.

Local candidate `6.0.1-rc.works.55.1` was packed from that exact main revision. All 14 packages passed the EventStore release-manifest validator, and the matching Operations host was published to a local directory. Nothing was pushed or published to an external feed.

The standalone Works host also compiled in Release against the local candidate with zero warnings and errors. The full Works integration build was refused by the Platform version catalog (`MSB3073`, candidate Aspire selection versus authoritative `6.0.0`). The catalog was not changed or bypassed.

Main advanced during verification to `4aa0de0153824f1e9a34d02889c8bb2c17170609`. The observation and replay senders, invocation handler, and finite receiver were unchanged. The new human authorization contract refused the test setup's legacy administrator role. With the fixture updated locally to issue the signed Boolean `global_admin` claim, ordinary delivery and authorized replay passed, including the refusal and duplicate-effect checks. Three other cases received HTTP 500 from the sample command-processing hop before subscriber delivery. Keep the candidate on the earlier 6/6 revision. The test-only adjustments were not included in the candidate or applied to tracked SDK files.

The exact producer source for the currently published `6.0.0` pin, `c1faa0bf14cf189b24453d50611c8613e58be545`, also passed all six live SDK cases with the same test-only runtime lookup adjustment. The peer-binding path does not require a new release. These remain EventStore transport proofs, not Works fleet qualification. Story 5.5 remains `in-review` until Works verifies live near-writer-limit delivery and authorized subscriber retry after rollback in the retained fleet, with persisted completion and no duplicate effect.

#### Build closure (2026-12-07)

The subscriber recovery verification above clears that condition. During closure, the canonical evidence checker revalidated the saved Release results and the ledger's Works product, test fixture, and consumed Builds input hashes against the current sources. The near-limit delivery and restored retry records identify the same message, with durable completion and an unchanged subscriber marker. Published Builds preparation also passed from disposable copies of the recorded dependencies. No frozen v1 golden bytes changed, and the independent review left no open patch or new deferral.

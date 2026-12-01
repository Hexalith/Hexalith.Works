---
title: 'Story 5.5: Enforce the Obligation Bound Without Rewriting History'
type: 'feature'
created: '2026-12-01'
status: 'in-progress'
baseline_commit: 'dfedf27cec95650fee0b981d32e1ac896868b069'
route: 'dispatch'
review_loop_iteration: 0
context:
  - '{project-root}/_bmad-output/implementation-artifacts/epic-5-context.md'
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

- [ ] [Review][Patch] Removed `"{Obligation"` guard regresses detection of space-bearing and non-word MEL log placeholders such as `"{Obligation }"`, `"{Obligation Text}"`, `"{Child Obligation}"`, and `"{Obligation/Raw}"` (`blind-hunter+edge-case-hunter`, `medium`) [tests/Hexalith.Works.ArchitectureTests/FitnessTests/RuntimeAdapterGovernanceTests.cs:31-43,710-808]
- [ ] [Review][Patch] Historical oversized obligation replay test passes live `WorkItemState` (`SnapshotState: state`) instead of a serialized `JsonElement`, bypassing `RehydrateFromJsonObject<WorkItemState>` and omitting `DomainStateReplay.Rehydrate<WorkItemState>` `Obligation.Description` assertion (`blind-hunter+verification-gap`, `medium`) [tests/Hexalith.Works.IntegrationTests/WorkItemCreateContractFlowTests.cs:441-483]
- [ ] [Review][Patch] Missing shared projection rebuild and query confidentiality integration test for historical >4,000-character obligations through `WorkItemSharedProjectionRebuildHandler`, `GetWorkItemQueryHandler`, and non-empty `WhatsNextQueryHandler` (`blind-hunter`, `medium`) [tests/Hexalith.Works.IntegrationTests/WorkItemSharedProjectionRebuildHandlerTests.cs:1205-1302]
- [ ] [Review][Patch] Weak and incomplete protected `/process` HTTP assertions (identity-mismatch error checks only `StatusCode != OK` without status/body/log proof, omits accepted padded `SpawnChild` and malformed JSON with obligation sentinel, redundant sentinel check in loop) (`blind-hunter`, `medium`) [tests/Hexalith.Works.IntegrationTests/WorksSdkProtectedHttpTests.cs:146-278]
- [ ] [Review][Patch] Malformed entry appended to `deferred-work.md` uses legacy `- source_spec:` bullets instead of structured `### DW-94:` heading and `origin`/`location`/`severity`/`reason`/`status: open` fields (`blind-hunter`, `medium`) [_bmad-output/implementation-artifacts/deferred-work.md:2614-2617]
- [ ] [Review][Patch] Missing `EventPersister`/`EventStreamReader`/`AggregateReconstruction` canonical-sequencing and non-persistence integration row for over-limit obligation rejections (`blind-hunter`, `medium`) [tests/Hexalith.Works.IntegrationTests/EnvelopeCanonicalSequencingTests.cs:47-135]
- [ ] [Review][Patch] Null `string? Obligation` catalog sample throws misleading `InvalidOperationException` about property type instead of failing `WorkItemObligationPolicy.IsValid` (`edge-case-hunter`, `low`) [tests/Hexalith.Works.IntegrationTests/SchemaEvolution/SchemaEvolutionGoldenCorpusTests.cs:87-92]
- [ ] [Review][Patch] Incomplete decoder and projection assertions in historical oversized obligation replay test (short-name-only `WorkItemProjectionEventDecoder.Decode`, missing child roll-up node/topology checks, and no eligible item folded into `WhatsNextQueueProjection`) (`blind-hunter`, `low`) [tests/Hexalith.Works.IntegrationTests/WorkItemCreateContractFlowTests.cs:385-440]
- [ ] [Review][Patch] Public command contracts `CreateWorkItem` and `SpawnChild` omit XML documentation of `WorkItemObligationPolicy` (1–4,000 trimmed UTF-16 bound, verbatim storage, blank vs. over-limit rejections) (`blind-hunter`, `low`) [src/Hexalith.Works.Contracts/Commands/CreateWorkItem.cs:6-16; src/Hexalith.Works.Contracts/Commands/SpawnChild.cs:6-17]
- [ ] [Review][Patch] Missing unit-test assertions for blank-obligation vs. cross-tenant `Parent` precedence on Create, `null`-state over-limit Create, terminal status and `state.Apply(rejection)` on ineligible-status over-limit Create/SpawnChild, and state/sequence invariance on overlong whitespace-only rejections (`blind-hunter`, `low`) [tests/Hexalith.Works.UnitTests/WorkItemCreateTests.cs:451-626; tests/Hexalith.Works.UnitTests/WorkItemSpawnChildTests.cs:321-485]
- [x] [Review][Defer] Unbounded surrounding whitespace on non-blank obligations passes trimmed length check and persists verbatim [src/Hexalith.Works.Contracts/ValueObjects/WorkItemObligationPolicy.cs:34-45] — deferred: pre-existing host/Platform ingress raw-payload cap boundary outside Story 5.5's pure domain policy (paired with DW-90; malformed ledger entry repaired by patch above)
- [x] [Review][Defer] Newly authored CRLF files trigger `git diff --check` CR-at-EOL warnings due to missing `.gitattributes` entries [.gitattributes] — deferred: pre-existing repository-wide `.gitattributes` policy debt tracked in `sprint-status.yaml` (`epic-1-retro-item-11`)

#### Rejected

- (`blind-hunter`, `low`) Status and Review Triage Log line-reference drift in `spec-5-5-enforce-the-obligation-bound-without-rewriting-history.md` vs. `sprint-status.yaml` — rejected per review triage rule prohibiting edits to the spec under review as a finding fix.
- (`blind-hunter`, `low`) Top-level-only reflection/golden JSON scans (`RuntimeAdapterGovernanceTests.cs`, `SchemaEvolutionGoldenCorpusTests.cs`) and `CommandGolden` omission — rejected as `low` because no nested or collection `Obligation` contract exists in `Hexalith.Works.Contracts` (`CommandGolden` holds only `LinkConversation.v1.json`), adding recursive type-graph traversal introduces non-trivial guard complexity for an unlikely everyday scenario, and `null`-state `CreateWorkItem` coverage is handled directly in `WorkItemCreateTests`.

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

## Verification

**Commands:**
- `python3 scripts/verify-source-debug.py` (or static-graph Debug restore + `dotnet build Hexalith.Works.slnx -c Debug --no-restore -m:1` with source selectors) -- expected: 0 errors, 0 new warnings.
- `dotnet test tests/Hexalith.Works.UnitTests/Hexalith.Works.UnitTests.csproj -c Debug --no-build` -- expected: all pass, 0 skips.
- `dotnet test tests/Hexalith.Works.ArchitectureTests/Hexalith.Works.ArchitectureTests.csproj -c Debug --no-build` -- expected: all pass, 0 skips.
- `dotnet test tests/Hexalith.Works.PropertyTests/Hexalith.Works.PropertyTests.csproj -c Debug --no-build` -- expected: all pass, 0 skips.
- Focused `Hexalith.Works.IntegrationTests` classes via built assembly (`-class`/`-method`): `WorkItemCreateContractFlowTests`, `SchemaEvolutionGoldenCorpusTests`, `EventPersisterGoldenCorpusTests`, `EnvelopeCanonicalSequencingTests`, `WorksSdkProtectedHttpTests` -- expected: all pass, 0 skips.

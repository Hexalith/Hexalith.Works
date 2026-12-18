---
title: 'One Parent Wins the Child'
type: feature
ticket: 1
created: '2026-12-08'
status: in-progress
baseline_revision: '6a9e57ee7f0504ea452c3f534b97b115d1548caf'
route: full
route_source: auto
risk: high
review: ''
review_source: ''
lenses_ran: []
review_loop_iteration: 0
context:
  - _bmad-output/initiative-works/architecture-works/architecture-works.md
  - _bmad-output/initiative-works/prd-works-2026-06-14/prd-works-2026-06-14.md
  - docs/sdk-reminder-process-adoption.md
  - docs/work-tree-shape-guard.md
  - docs/eventstore-api-surface-constraints.md
---

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

**Traces:** E06-REQ-01, E06-REQ-02, E06-REQ-03, E06-REQ-04, E06-REQ-12, E06-REQ-14, INV-1, INV-2, INV-3.

**Problem:** Separate parent streams can each claim the same child. Neither parent bookkeeping nor a command status proves a relationship.

**Approach:** Public reserve leads to serialized parent admission, then a tenant Registry reserves and authorizes creation. Only a matching committed child event makes the edge Attached and triggers parent bookkeeping.

## Boundaries & Constraints

**Always:** INV-1 Registry alone authorizes topology. INV-2 only exact Attached edges count. INV-3 effects apply once logically per durable occurrence.

**Never:** Executor/Handoff or query authority changes. Executor Binding is carried as data. No Works-owned persistence, gateway, AppHost or receipt store. Story 6.2 owns termination drain, release and cascade. Story 6.3 owns wait-occurrence Resume, recovery and tenant cutover. Keep competing writers disabled for unqualified tenants.

## I/O & Edge-Case Matrix

| ID | Scenario | Input / State | Expected Output / Behavior | Error Handling |
| --- | --- | --- | --- | --- |
| E06-REQ-01, INV-1 | Arbitration | Two admissible parents, same child | One reservation | Persist loser's refusal |
| E06-REQ-01 | Shape | Caller hints, self/cycle, second parent, cross-tenant, excess depth or missing/exhausted quota | Validate Registry's attached and outstanding edges, using trusted depth (default 32) and quota. Isolate equal child IDs across tenants | Refuse before `EdgeReserved` |
| E06-REQ-02 | Origin | Ordinary parented Create or SpawnChild, wrong workload/purpose, missing token | No child append, attachment or parent mutation. Ordinary root Create stays parentless | Stable denial |
| E06-REQ-02, INV-3 | Fence | Reserved-only, released, superseded or independently changed tenant, parent, child, reservation ID, fence or digest | No child domain dispatch or append | Stable authenticated refusal or fail closed on unavailable evidence |
| E06-REQ-03, INV-2 | Attach | Verified committed `WorkItemCreated` matches the entire current tuple | One matching `EdgeAttached` before bookkeeping | Noncommitted or inconsistent evidence cannot attach. Inconsistent bookkeeping facts cannot mutate the parent |
| E06-REQ-04 | Identity and Unit | Full payload/suspend choice, exact retry after changed parent effort, then one changed caller field | Preserve original fields and resolved Unit, including pending Unit for an unestimated child | Same ID with changed caller input conflicts durably. Altered persisted bytes or digest cannot reserve on delivery or replay |
| E06-REQ-12 | Wait | Flagged attach to InProgress winner | One `ChildSpawned` and one `ChildCompleted(child)` wait | Loser gains neither. Exact replays and a fresh identical Attached-pair request add no facts |
| E06-REQ-14 | Compatibility | Historical and new records before any producer | AD-29 readers, validators, catalogs and G5 N↔N+1 vectors first | Missing fence fields/unknown state-affecting data fail closed. Keep frozen fixtures and discriminators |

</frozen-after-approval>

## Code Map

- `tools/source-debug-dependencies.json` pins Debug `148b89c79789e6139735edefef39b72a5dd9518e`. Release `6.0.0` nuspecs and tag identify `c1faa0bf14cf189b24453d50611c8613e58be545`. Relevant coordination/effect source matches. This is inspection, not runtime qualification.
- `references/Hexalith.EventStore/src/Hexalith.EventStore.Server/Actors/` has tenant/domain/id `AggregateActor` turns, `CoordinatedCommandActor` for ordinary commands and the trusted receipt-first path. `Commands/TrustedEffectRouter.cs` bypasses coordination and calls the target actor. `TrustedEffectAdmissionPolicy` and `TrustedEffectRetentionGate` check provenance and retained source, not current `Creating` state. Generic `EffectIdentityCodec`, atomic target receipts and replay exist.
- `src/Hexalith.Works/WorkItemEventStoreAggregate.cs` and `src/Hexalith.Works.Server/Aggregates/WorkItemAggregate.cs` are the current caller-hint path. Reuse SDK discovery and pure handlers, not hints as authority. `src/Hexalith.Works/Recovery/WorksSourceStreamReader.cs` validates committed paging but currently fixes domain `work`.

## Tasks & Acceptance

- [ ] `references/Hexalith.EventStore/src/Hexalith.EventStore.Server/Actors/AggregateActor.cs` and `Commands/TrustedEffectRouter.cs` — EventStore-owner blocker. Publish and qualify a fail-closed current-Registry check immediately before child invocation on authenticated receipt misses. Match `Creating` and all six creation fields, with a stable denial and no target event. Exact receipt hits must replay after attachment. Prove G1 with per-leg tuple/ordinal, versioned semantic/payload vectors, atomic dispositions, restart, below-floor denial and unchanged receipt/target on collision. A modified tuple under the old key is denied before lookup today. Demonstrate G1 quarantine for that case or extend upstream. Jointly record exact EventStore/Platform inputs and protocol review with Works.
- [ ] `references/Hexalith.Platform/src/Hexalith.Platform.Composition/WorksPreviewModel.cs` — Platform-owner prerequisite. Bind `work-tree` routing, `work-tree.events` to `/work-tree/events`, trusted purposes and tenant depth/quota in the owned topology. The pinned composition only wires `work`. Never substitute test-only policy for the live qualification.
- [x] `src/Hexalith.Works.Contracts/{Commands,Events,State}/`, both `src/Hexalith.Works.Projections/Strategies/*PayloadDescriptor.cs` catalogs, `tests/Hexalith.Works.IntegrationTests/SchemaEvolution/` — land additive readers and exact-byte vectors before writers. Extend `WorkItemDurableCatalog.cs` and obligation privacy tests. Preserve pending Unit without fabricating an estimate.
- [ ] `src/Hexalith.Works.Server/Aggregates/`, `src/Hexalith.Works/WorkItemEventStoreAggregate.cs`, `src/Hexalith.Works/Routing/WorksCatalogDeclarations.cs`, `src/Hexalith.Works/Recovery/WorksProcessTranslator.cs` and `WorksEffectPurposes.cs` — wire public reserve, trusted parent admission and Registry reducer, fenced child Create, committed evidence attachment, and trusted bookkeeping. Keep the existing SDK process mechanism. Add focused matrix unit tests and update `docs/lifecycle-transition-matrix.md` and `docs/work-tree-shape-guard.md`.
- [ ] `tests/Hexalith.Works.IntegrationTests/WorksSdkRecoveryPipelineSmokeTests.cs` and `WorksAppHostSmokeHarness.cs` — add `TwoParentsRaceThroughRegistryAndPersistOneChildAndAttachedEdge`. Use domain-aware submit/read helpers and stable IDs. Hold both committed parent admissions at a test barrier before releasing their real Registry effects. Await durable outcomes and SDK drain. Move current-path fixtures off direct parented Create/SpawnChild. Keep legacy setup only in history/rollback fixtures.

**Acceptance Criteria:**

- E06-REQ-01, E06-REQ-03, E06-REQ-12: WHEN both requests converge, persisted Registry and work streams shall show one `EdgeReserved`, one `ChildCreateAuthorized`, one child creation stream with exactly one `WorkItemCreated`, one matching `EdgeAttached`, and exactly one winning spawn/wait. The losing request shall have a durable refusal, no child bookkeeping and no new wait.
- INV-1, INV-2, INV-3: WHEN delivery restarts between committed acts, it shall converge to the same owner without duplicates. After quiescence, replaying both requests and submitting a fresh identical Attached pair shall leave the four stream heads unchanged. Independently replay both parents, rebuild the Registry fold and compare the owner.

## Implementation Notes

- 2026-12-09 — Approved. The pinned EventStore and Platform checkouts still lack the first two owner prerequisites: no authoritative pre-dispatch Registry check and no `work-tree` routing. Treat upstream changes and qualification as inputs, not edits to those repositories in this run. Until those inputs land, implement only the independent domain/identity-aware proof-harness support with tests against existing contracts. Do not invent upstream API/wire shapes, freeze Registry payload vectors, turn on new writers, or claim the persisted race passed.
- 2026-12-09 — Test-only preparation implemented. The harness preserves exact submit identities, polls the accepted message ID, and validates stream scope, exclusive continuation, gapless evidence and the observed head. Existing recovery evidence reads reuse it. Source Debug and the Release build passed. Release checks passed 86 focused, 894 Unit, 511 Architecture, 3 Property, and 1,713 ordinary Integration cases. The 24 existing explicit Integration cases were not run in that lane. Re-running Architecture and Integration with wrapper scratch outside the repository removed the initial fixture contamination from parent MSBuild imports and path-policy checks. No Platform parity or Story 6.1 race was run. The two owner prerequisites still block the distributed implementation and proof.

- 2026-12-18 — Both upstream inputs accepted for their published scope. Works uses the qualified checkouts and 7.2.0 package defaults. The proposed gitlinks remain unstaged. An external fast-forward from `775af946` to `7e7d622e` changed four CI-owned entries during verification. After accounting for those four entries, the original index fingerprint matched and all 22 staged changes remained intact.
- Reader implementation and [G5 matrix](../../../../../docs/work-tree-shape-guard.md#g5-compatibility-matrix-for-story-61) completed in isolation. [Mixed SDK results](../../../../../.artifacts/story-6-1-verification/g5/mixed-versions.log) cover four historical contracts in both directions and the 11 new types. Older readers ignore authorization, so they cannot process new Registry operations safely. No frozen fixture changed.
- Pure Registry decisions, parent admission, pending Unit, proof checks, process translations and a four-stream replay verifier are available. Registry delegation and new routes remain disabled. The pre-cutover parented operations still require the historical single-writer restriction. The published Platform policy lacks a trusted admission grant for the first AD-21 leg. The remote EventStore server needs the Works evidence adapter for receipt misses. Platform's hosted fixture registered its own adapter. These integration requirements remain open.
- In disposable copies with the independent 7.2.0 catalog `595bb7a0`, the Release build passed. Unit passed 904 and Property passed 3. Architecture passed 511 of 512, with the committed EventStore gitlink check still reading the earlier HEAD pin. Integration passed 1,740, skipped 24 explicit cases and failed only the published SDK preparation check. Platform's recorded Builds gitlink `3eb4101b` differs from the v6.20.1 tag `53b8ac80`. The [final reader and harness run](../../../../../.artifacts/story-6-1-verification/final-readers/harness.xml) passed all 108 cases, including the fixture-only replay verifier. All 904 unit cases passed again after the refused-key regression fix.
- Standard Release restore failed with HXW0003 and source Debug failed with MSB3073 at the catalog check. The checked-out Builds catalog selects 7.0.1. The new HEAD Builds pin selects 7.1.0. The [parity ledger](../../../../../.artifacts/story-6-1-platform-proof/gate/ledger.json) stopped before discovery. No live recovery XML or four-stream evidence exists for race, retries, denials or restart. Keep this story in progress.
- The [explicit Platform race](../../../../../tests/Hexalith.Works.IntegrationTests/WorksSdkRecoveryPipelineSmokeTests.cs) now holds both parent SDK leases across restart and compares four drained histories after retries and denials. The Registry proof startup installs the real Works server adapter and SDK actor retention without changing the configured grants. Deployment and route enrollment remain closed. The separate [G5 run with released Builds v6.22.0](../../../../../.artifacts/story-6-1-verification/v6.22.0/g5/mixed-versions.log) passed. This release appears in the CiCd rendering at `8bfe7833`. Its delivery to Works remains CiCd-owned.

- 2026-12-18 — [Resume verification](../../../../../.artifacts/story-6-1-resume-20261218-205220/RESULTS.md) on Works `4b6fd48e` with local edits, EventStore 7.2.0, Builds 6.22.0 and Platform `acf67644`. Source Debug and Release build passed. Unit passed 904, Architecture 512, Property 3 and ordinary Integration 1,758 with 25 explicit cases outside that run. G5 and 27 parity verifier tests passed. Registry intake, discovery and delegation require Development tenant policy. Ordinary parented writes remain denied. Evidence acceptance requires the named passing recovery test and ledger-bound histories through restart, retries and denials.
- The [canonical ledger](../../../../../.artifacts/story-6-1-resume-20261218-205220/parity/gate/ledger.json) from an earlier snapshot stopped at retained Works readiness, before recovery. The separate [race diagnostic](../../../../../.artifacts/story-6-1-resume-20261218-205220/parity/diagnostic-race.xml) stopped at Platform's clean owner check before any writes. Platform still pins the pre-enrollment Works revision and requires a direct checkout without a proof runtime. Joint owner selection and a compatible qualification run remain necessary. No persisted race, restart or replay proof. Keep competing writers disabled and Story 6.2 on hold.

- 2026-12-18 — [Verification of the captured Works tree](../../../../../.artifacts/registry-admission-20261218/RESULTS.md) used local diagnostic commit `723e02dc7e1ad0bf36165bd77983981ab9fbbd44` on Platform `acf6764486fdfd56cb642a82f94cee33bf859546`. The [separate remote actor](../../../../../.artifacts/registry-admission-20261218/actor-policy/actor-startup.json) served liveness with Dapr channel health, 20 declared intents and the Platform single-adapter check. The [canonical ledger](../../../../../.artifacts/registry-admission-20261218/qualified-inputs/gate/ledger.json) stopped at retained readiness. The [explicit race](../../../../../.artifacts/registry-admission-20261218/qualified-inputs/focused-race.xml) using its binaries and environment failed at Platform's proof runtime guard before dispatch. No canonical recovery XML or persisted four-stream proof exists. Keep competing writers disabled and the story in progress.

## Plan Change Log

- 2026-12-18 — Resume approved with EventStore 7.2.0 at `946688d8e2aa177e9117d54c9eef52fb5dbe836a` and Platform at `e2985c46a27cc9c29fafb3fbb0ae0c231295202c`. Both root dependency checkouts now match. The [upstream qualification](../epic-authoritative-work-trees-and-child-recovery.md#story-61-upstream-qualification-2026-12-18) and [hosted proof](https://github.com/Hexalith/Hexalith.Platform/actions/runs/50315197555) supersede the December 9 pause. Align Works source and package pins with this pair. Preserve the existing Works index and reuse staged harness preparation. Use a disposable index copy for verification of proposed gitlinks. Keep the CI-owned Builds checkout and release guards intact. Use `run-with-temp` for disposable builds, tests and verification, with scratch, temporary repository copies, feeds and outputs beneath `$TMPDIR`. Keep useful logs outside scratch. Qualify additive readers and G5 before enabling writers. Retain the four streams for race, retries, denials and restart. No remote operations.

- 2026-12-18 — User resumed this approved plan on Works `4b6fd48e5a1b866329f4afc7e584fa9e0a0bcd94`. Use the clean local sibling Platform worktree `../platform-works-admission` at `acf6764486fdfd56cb642a82f94cee33bf859546`. Its `../platform-works-admission-evidence/local-summary.json` is diagnostic only. Use committed Builds 6.22.0 `b3f1e2a9c67a0c974a022697707aab8cfb7a3247` in disposable copies, preserving the existing divergent Builds checkout and all CiCd files. Keep EventStore 7.2.0. Enroll live Registry declarations and declared idempotency intents, occurrence-bound delegation including `works.registry-admit` to `work/AdmitChild`. Verify committed ChildRequested, original request, exact parent, tenant, message identity and ordinal zero. Demonstrate authorized admission and refusal for wrong workload, purpose, tenant, target or unverifiable source. Use Platform's actual remote EventStore actor host with exactly one Works RegistryChildCreationEvidenceAdapter, without test startup injection. Exercise the named race including restart, retries, stale authorization and negatives. Retain recovery XML, ledger and persisted four-stream evidence from one candidate and run. Keep competing writers disabled. Preserve all guards. Report each criterion, remaining owner dependencies, exact revisions and results. No push or shared index changes. Use run-with-temp for disposable jobs, with outputs under $TMPDIR and useful evidence outside it. Work from the Works repository.

- 2026-12-18 - Resume the existing implementation and resolve integration failures without weakening Registry authorization. Complete the live race, restart and replay with persisted evidence. Keep competing writers disabled until qualification passes. Story 6.2 waits for 6.1. Preserve all existing edits and use run-with-temp for every disposable job, including local copies, builds and tests.

## Review Triage Log

## Design Notes

Use the tenant's `(work-tree, registry)` actor for every topology write. A verified already-Attached identical pair is a no-op before issuing another parent admission. Use durable causal references between stages, not comparisons of sequences from different streams. Don't synchronously call back into a held Registry turn. Parent Create/Spawn assertions stay local and cannot grant topology authority.

## Verification

- In `run-with-temp`, export `HexalithBuildsRoot="$PWD/references/Hexalith.Builds"`, unset source mapping overrides, and run `python3 scripts/verify-source-debug.py --artifacts-path "$TMPDIR/works-source-debug"`. Run `dotnet restore Hexalith.Works.slnx -p:Configuration=Release` and `dotnet build Hexalith.Works.slnx --configuration Release --no-restore -warnaserror -m:1`, then `dotnet test --project tests/Hexalith.Works.UnitTests --configuration Release --no-build` and repeat for ArchitectureTests, PropertyTests and IntegrationTests.
- Run `bash scripts/verify-platform-parity-ci.sh --artifacts-path .artifacts/story-6-1-platform-proof` via `run-with-temp` with a clean qualified Platform input. Require the named race to pass in recovery XML. Page all four authoritative streams with exclusive `LastSequenceReturned`. Repeat with exact retries, negatives and restart between durable acts. A mock, historical Claim race or status-only result cannot qualify the story.

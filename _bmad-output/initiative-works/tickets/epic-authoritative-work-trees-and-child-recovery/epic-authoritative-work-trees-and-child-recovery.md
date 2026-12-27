---
type: epic
title: Establish Authoritative Work Trees and Durable Child Recovery
parent: initiative-works
covers: [R1, R5, R13, R16, R26]
invariants: [INV-1, INV-2, INV-3]
sources:
  - _bmad-output/initiative-works/initiative-works.md
companions:
  - _bmad-output/initiative-works/architecture-works/architecture-works.md
after: [epic-coordinate-durable-work-trees-and-sagas, epic-assign-discover-and-operate-work-reliably]
refined: true
risk: high
---

# Epic 6 — Establish Authoritative Work Trees and Durable Child Recovery

## Description

The December 8 completion decision treats the delivered parent-stream path as a baseline, not proof of registry arbitration. This epic delivers the outstanding authoritative-tree outcome within the existing Platform-owned host, using the EventStore SDK. The product behavior and observable success conditions are already settled by that decision, AD-21 and the amended PRD. No new epic PRD is proposed.

## Outcome

A builder can request child work through the Registry and trust that one parent wins a competing claim, pending children cannot escape a terminating parent's cascade, and an eligible child wait resumes once across restart and replay.

## Invariants

- **INV-1 — Sole topology authority:** The Registry shall authorize every new tenant-scoped edge.
- **INV-2 — Attached-only topology:** Topology consumers shall use only exactly matched Attached edges.
- **INV-3 — Durable effects:** Authorized child effects shall apply once logically per durable occurrence.

## Requirements

- **E06-REQ-01 — Arbitration (R5, R13):** WHEN competing parents request the same child, the Registry shall durably accept at most one admissible edge.
- **E06-REQ-02 — Creation fence (R1, R16):** IF a child Create lacks current matching Registry authorization or trusted Reactor origin, THEN EventStore shall deny dispatch.
- **E06-REQ-03 — Attachment proof (R5, R16):** WHEN committed child creation exactly matches the current authorization, the Registry shall make that edge Attached.
- **E06-REQ-04 — Request evidence (R13, R16):** WHEN a parent admits a request, the parent shall persist stable request identity, complete caller input and the resolved child Unit.
- **E06-REQ-05 — Termination cutoff (R16, R26):** IF a new admission arrives after parent termination, THEN the parent shall refuse it.
- **E06-REQ-06 — Cascade closure (R5, R16, R26):** WHEN a parent cancels or expires, the Reactor shall track earlier admissions until refusal, release or attached-child cascade closure.
- **E06-REQ-07 — Release fence (R16, R26):** IF child creation is already authorized, THEN the Registry shall prevent timeout release.
- **E06-REQ-08 — Wait installation (R5, R16):** WHEN authorized bookkeeping records an attachment, the parent shall apply the persisted suspension choice without duplicating waits.
- **E06-REQ-09 — Occurrence-bound Resume (R5, R26):** WHEN an attached child completes, the Reactor shall reconcile completion with the exact installed parent wait.
- **E06-REQ-10 — Replay (R16, R26):** WHEN delivery resumes after interruption, the Reactor shall recover outstanding attachment and child Resume effects from durable evidence.
- **E06-REQ-11 — Cutover (R5, R13, R26):** IF tenant registry equivalence is unproven, THEN Works shall keep concurrent registry-backed writers disabled.
- **E06-REQ-12 — Initial child wait (R5, R16):** WHEN authorized bookkeeping records a flagged attachment on an InProgress parent, the parent shall install exactly one child wait.
- **E06-REQ-13 — Cascade topology (R5, R26):** WHEN the Reactor resolves a cascade target, the Reactor shall use the exact Attached Registry relationship.
- **E06-REQ-14 — Compatible producer (R1, R16):** BEFORE producers write the new Registry contracts, Works shall qualify compatible readers, validators, catalog entries and golden evidence.

## Story Coverage Matrix

| Story | Journey | Requirements |
| --- | --- | --- |
| 6.1 | One parent wins the child | E06-REQ-01–04, E06-REQ-12, E06-REQ-14 |
| 6.2 | Parent termination drains already-admitted children | E06-REQ-05–07, E06-REQ-13 |
| 6.3 | Attachment and the exact installed child wait recover | E06-REQ-08–11 |

All three stories bind INV-1–3. The supporting FR-10 cascade, FR-12 Unit, and FR-14/15 wait rules apply to the child journey only. They are not new lifecycle or Roll-Up scope.

## Done when

- A persisted, concurrent two-parent run yields exactly one child stream and one matching Attached edge. The winning parent records one child reference and the losing parent records none. Invalid origins, evidence and fences create no target facts.
- Both Cancel and Expire orderings converge through admitted-request checkpoints, including a request in transit at termination. A parent never leaves terminal status and there is no untracked child.
- Restarts at durable attach and Resume boundaries, reordered delivery, duplicate delivery, and replay preserve one logical attachment and one effective eligible Resume. A stale effect cannot clear a reinstalled wait.
- Attached-only topology reads and per-tenant migration checks agree at quiescence. Leave competing writers disabled for unqualified tenants and unresolved histories.

## EventStore prerequisites

- **Before 6.1 distributed integration:** PRD G1 and AD-26. Qualify purpose-bound trusted dispatch and the SDK's stable effect identities, versioned tuple and payload digest with golden vectors, and target-partition receipts atomic with target events and metadata. Exact retries replay success, refusal or no-op; changed tuples or digests quarantine without changing the prior receipt or target. Evidence below the retained floor refuses or quarantines.
- **Before the 6.1 race can count:** qualify serialized Registry turns and trusted delivery for the tenant's work-tree Registry, plus EventStore's authoritative pre-dispatch validation of the current Creating reservation and exact creation tuple. The existing generic coordination and receipt seams are candidates; the documented Release pin (6.0.0) is not evidence that the new registry path is qualified.
- **For 6.2–6.3 and cutover:** qualify EventStore retained plans, checkpoints, authoritative stream paging and quarantine/readiness; CAS-backed topology projection and relationship reads with stable cursors; Registry snapshots, bounded rehydration, saturation/backpressure and latency under the configured quota. The current five-direct-child process profile quarantines a sixth before submission. Qualify a coherent larger fan-out budget before relying on it. Platform supplies trusted depth, timeout and quota. Product and Architecture own binding G8 budgets before distributed acceptance.
- Works and EventStore jointly record review and qualification of the parent-admission and wait-occurrence protocols on the exact candidate package/source and Platform inputs. Historical Development proof is baseline evidence only.

## Boundaries

- **Separate outcome:** executor/Handoff command authority and caller-bound What's Next and Roll-Up query authority, including former-executor denial and independent coordinator access. Caller binding remains an immediate owner priority independent of this dependency lane. Trusted origin for Registry/Reactor mechanics is in scope here. Capturing an Executor Binding in the reserved payload grants no authority.
- **Topology touch point:** provide one Attached-only topology contract for existing cascade, recovery, Roll-Up, rebuild and repair consumers. Do not redesign AD-22 incremental Roll-Up, notification transport or query policy.
- **Keep separate:** Epic 5 maintenance (including snapshot-only Work Item recovery), gateway-mediated Abort requalification, production and real-data admission, UI, channel adapters, routing and cost governance. No Works-owned host or persistence plumbing.

## References

- decision — _bmad-output/initiative-works/initiative-works.md#completion-decision-for-2026-12-08
- architecture — _bmad-output/initiative-works/architecture-works/architecture-works.md (AD-04, AD-10, AD-13, AD-19–21, AD-23–27, AD-29, Work-tree integration gate)
- product — _bmad-output/initiative-works/prd-works-2026-06-14/prd-works-2026-06-14.md (FR-1, FR-5, FR-10, FR-12–16, FR-26, G1/G5/G8)
- SDK baseline — docs/eventstore-api-surface-constraints.md; docs/sdk-reminder-process-adoption.md

## Notes

- [December 27 remediation, owner handoffs and qualification matrix](tickets/story-one-parent-wins-the-child-result.md) updates the earlier prompts. Preserve the six original race observations and require a subsequent `child-conflict-replayed` record. Keep Story 6.1 in progress through owner fixes, synchronized requalification and independent review.
- [Current Story 6.1 owner handoffs and live qualification gate](#story-61-owner-handoffs-after-verification) supersede the earlier assignments below.

- Decision: 2026-12-08 — Approved Epic 6 and the three story acceptance checks for a ticket-only commit. Implementation requires separate approval.
- Decision: 2026-12-08 — one serial lane, 6.1 → 6.2 → 6.3. 6.1 supplies the persisted edge, fence and basic parent bookkeeping that 6.2 needs.
- Decision: 2026-12-08 — 6.2 first uses the shared Registry topology reader for its cascade and closes incomplete admissions. 6.3 reuses that reader for child recovery and proves consumer migration, attach replay and occurrence-bound Resume.
- Delivery gap — current parent-stream bookkeeping and recovery are not the target authority. Preserve the trusted single-writer restriction where stale facts could corrupt a tree until the tenant passes migration and competing-writer qualification.
- Risk is high because two independent writers or a stale internal effect could persist an invalid tree or discharge the wrong wait. Additional check after cutover qualification: restore a production-shaped synthetic fixture at the configured quota and confirm pre-cutover unresolved evidence is still tracked.

### Story 6.1 upstream qualification, 2026-12-17

- Decision: 2026-12-17 — Keep distributed implementation of 6.1, One Parent Wins the Child, paused pending both owner checks below. Its approved plan remains in progress. 6.2, Drain Admitted Children After Parent Termination, waits on 6.1. 6.3, Recover Attachment and the Exact Child Wait, waits on 6.2. The approved requirements and build order still apply. Keep competing writers disabled for unqualified tenants. [Approved plan](tickets/story-one-parent-wins-the-child-plan.md)

**EventStore — prerequisite open.** The clean checkout and staged Works gitlink agree on `a4790079368b969986f846cf5bb7742aa775b676`. `TrustedEffectRouter` invokes the target actor directly. The actor handles stored receipts and generic collisions, then a receipt miss proceeds to command processing without an authoritative check of the current Registry `Creating` tuple. Admission rejects an independently changed tuple under the old effect key before receipt lookup, so the existing receipt-collision tests do not establish G1 quarantine for that case. The exact-SHA CI run failed its owned-content guard and skipped build and tests. Remote `main` was `4beaa06bdc61100adb855ae67490b1c6735fe4e6` when queried. The relevant dispatch and receipt paths were unchanged, and that revision's CI failed the unit-test stage. [Router](https://github.com/Hexalith/Hexalith.EventStore/blob/a4790079368b969986f846cf5bb7742aa775b676/src/Hexalith.EventStore.Server/Commands/TrustedEffectRouter.cs#L37-L51) · [Actor](https://github.com/Hexalith/Hexalith.EventStore/blob/a4790079368b969986f846cf5bb7742aa775b676/src/Hexalith.EventStore.Server/Actors/AggregateActor.cs#L265-L290) · [Checkout CI](https://github.com/Hexalith/Hexalith.EventStore/actions/runs/49531665514) · [Remote CI](https://github.com/Hexalith/Hexalith.EventStore/actions/runs/49995178906)

**Platform — prerequisite open.** The clean checkout and staged Works gitlink agree on `7f79f5e4fbd17ccaba923e78a0f2b304ab6cb4c8`. The Works preview registers `work` and publishes `work.events` to the subscription at `/work/events`. Its broker scopes cover the existing `work` topics. The generic trusted-effect grant supplies no Registry-specific purpose or trusted tenant depth and quota binding. Remote `main` was `53d37a8766d1af45ff08acb98b8fcd6ecd0fd3ac` when queried, with the same Works topology. Both exact-SHA tuple preflights failed source resolution and skipped hosted evidence. [Composition](https://github.com/Hexalith/Hexalith.Platform/blob/7f79f5e4fbd17ccaba923e78a0f2b304ab6cb4c8/src/Hexalith.Platform.Composition/WorksPreviewModel.cs#L180-L187) · [Subscription](https://github.com/Hexalith/Hexalith.Platform/blob/7f79f5e4fbd17ccaba923e78a0f2b304ab6cb4c8/DaprComponents/works/subscription.work.events.yaml#L7-L12) · [Checkout CI](https://github.com/Hexalith/Hexalith.Platform/actions/runs/49531502206) · [Remote CI](https://github.com/Hexalith/Hexalith.Platform/actions/runs/49995247633)

**Works evidence.** The retained December 9 harness results under `.artifacts/story-6-1-harness-verification/` cover preparatory tests. `debug/result.json` binds EventStore `148b89c79789e6139735edefef39b72a5dd9518e` and Platform `2320407e9791e029edfca3c8fd72a168b22d46c1`. The approved plan records EventStore Release `6.0.0` from `c1faa0bf14cf189b24453d50611c8613e58be545`. The current Release MSBuild evaluation selects `7.0.1`, whose packages identify `d05f325e690e2a597da658d3c2d6955ee2e1b131`. The source-debug manifest still names the older source and Release pair. `python3 scripts/verify-source-debug.py --check-only --artifacts-path "$TMPDIR/works-source-debug"` under `run-with-temp` exited 1 with `references/Hexalith.EventStore: source revision drift; review the manifest, gitlink and checkout together`. The parity lane and the persisted Story 6.1 race were unrun in this assessment.

At the Release `7.0.1` producer commit, `TrustedEffectPersistenceTests.EffectReceiptAndEventPersistTogether` passed in the live-sidecar TRX. It verifies one atomically persisted event and receipt and exact replay for the test counter domain. The producer's dispatch path still lacks the Registry check. [Release-producer CI](https://github.com/Hexalith/Hexalith.EventStore/actions/runs/49104742669) · [Integration artifact](https://github.com/Hexalith/Hexalith.EventStore/actions/runs/49104742669/artifacts/16673870030)

#### Draft handoff to Hexalith.EventStore

Publish the SDK path for authenticated, purpose-bound child creation from the tenant's serialized `work-tree/registry` turn. On a receipt miss, verify the authoritative current `Creating` reservation immediately before child domain dispatch. Match tenant, parent, child, reservation ID, fencing token and reserved-payload digest. Prove that the exact authorized create commits once, and that wrong origin, missing proof, Reserved-only, released, superseded or unavailable Registry state, and each independently mismatched field produce a stable refusal or fail closed before child invocation or append. Prove exact receipt replay after attachment and restart.

For G1, publish stable per-leg tuple, ordinal and causation vectors and versioned semantic and payload bytes. On the persisted SDK path, prove atomic receipt, target events and metadata, exact success/refusal/no-op replay after lost acknowledgement and restart, denial or quarantine below the retained floor, and quarantine for a changed tuple **or** digest under the same scoped key, with the original receipt and target unchanged. Return the exact source SHA and package, paired Platform input, passing commands and results with persisted evidence, and the joint protocol review with Works and Platform.

#### Draft handoff to Hexalith.Platform

In the Platform-owned Works topology, route tenant `work-tree/registry` commands and wire EventStore publication, broker scope and the declarative Works subscriber for `work-tree.events` → `/work-tree/events`. Bind the agreed trusted Works/Reactor purposes and the per-tenant maximum depth (default 32) and required topology quota. In a live synthetic-tenant run using that topology, show a persisted Registry command and delivery to the real subscriber. Show denial of the wrong workload, purpose and tenant, isolation of equal child IDs across tenants, and no `EdgeReserved` for excess depth or missing or exhausted quota.

Return the exact Platform SHA and paired EventStore source/package, the run link, effective routing and tenant policy, and passing `gate/platform-recovery.xml` and Registry stream evidence from the canonical hosted lane. Use the Platform-owned policy throughout the run. Works will then use the qualified pair in the approved parity lane for the two-parent race, including the Registry, the child and both parent streams.

### Story 6.1 upstream qualification, 2026-12-18

- Decision: 2026-12-18 — Both upstream prerequisites qualify on the exact pair below. Resume 6.1, One Parent Wins the Child, from the approved plan with these dependency inputs. The existing Works gitlinks still point to the earlier revisions recorded above. Align the Works source and package pins with the qualified pair in the build. The reader-first gate and the persisted two-parent race remain Works acceptance checks. [Approved plan](tickets/story-one-parent-wins-the-child-plan.md)
- **EventStore** `946688d8e2aa177e9117d54c9eef52fb5dbe836a`, published tag `v7.2.0` and NuGet version `7.2.0`. The exact-revision CI live-sidecar TRX passed `EffectReceiptAndEventPersistTogether`, `RegistryFixtureGoldenVectors` and `RegistryCreationAndConflictEvidenceSurvivesRestart`. The release and publish jobs passed. [Release](https://github.com/Hexalith/Hexalith.EventStore/releases/tag/v7.2.0) · [Release run](https://github.com/Hexalith/Hexalith.EventStore/actions/runs/50296253320) · [CI integration artifact](https://github.com/Hexalith/Hexalith.EventStore/actions/runs/50272956329/artifacts/17219185332)
- **Platform** `e2985c46a27cc9c29fafb3fbb0ae0c231295202c` paired with that EventStore release. Hosted run `50315197555`, attempt 1, passed five of five Registry checks with zero failures or skips. The ledger reports `official-hosted-qualified` and binds all eight restored EventStore packages to the tag commit. The artifact includes `gate/platform-recovery.xml`, the effective routing and tenant policy, and persisted Registry evidence for routing and subscriber delivery, fenced Create, workload/purpose/tenant refusals, tenant isolation, and depth and quota. [Hosted run](https://github.com/Hexalith/Hexalith.Platform/actions/runs/50315197555) · [Qualification artifact](https://github.com/Hexalith/Hexalith.Platform/actions/runs/50315197555/artifacts/17234178086)

### Story 6.1 replan input, 2026-12-18

[Platform #88](https://github.com/Hexalith/Hexalith.Platform/issues/88) passed [hosted Registry qualification](https://github.com/Hexalith/Hexalith.Platform/actions/runs/50315197555) on Platform `e2985c46a27cc9c29fafb3fbb0ae0c231295202c` with [EventStore v7.2.0](https://github.com/Hexalith/Hexalith.EventStore/releases/tag/v7.2.0) at `946688d8e2aa177e9117d54c9eef52fb5dbe836a`. The [release](https://github.com/Hexalith/Hexalith.EventStore/actions/runs/50296253320) includes the [Registry fence](https://github.com/Hexalith/Hexalith.EventStore/commit/91ca762b656b15291bf4d47eeaf23e1ff347b03e). All eight restored EventStore packages matched NuGet.org and the tagged source.

The [hosted evidence](https://github.com/Hexalith/Hexalith.Platform/actions/runs/50315197555/artifacts/17234178086) includes `gate/platform-recovery.xml` (5 passed, 0 failed, skipped or errored), `registry-stream-evidence.json`, `effective-routing-and-tenant-policy.json` and `ledger.json`. The subscriber received `EdgeReserved` and `ChildCreateAuthorized` from `tenant-a:work-tree:registry` at sequences 1 and 2 via `work-tree.events` → `/work-tree/events`. Replay after attachment and restart kept child invocation at one. The tests also verified access denials, tenant isolation, default depth 32, depth overrides and required positive tenant quotas.

Use this pair for joint protocol review and reconcile the Works source and package pins before running the [Story 6.1 plan](tickets/story-one-parent-wins-the-child-plan.md). The persisted two-parent race across the Registry, child and both parent streams remains open. Keep competing writers disabled for unqualified tenants.

### Story 6.1 integration hold, 2026-12-18

- Decision: 2026-12-18 — Pause **One Parent Wins the Child** in progress. This supersedes the earlier direction to resume, preserving the upstream qualification within its tested scope. Keep the [approved plan](tickets/story-one-parent-wins-the-child-plan.md), [acceptance criteria](tickets/story-one-parent-wins-the-child.md#verification) and story order. Termination drain (6.2) waits on 6.1 and recovery (6.3) waits on 6.2. Keep competing writers disabled.

The [verification report](../../../../.artifacts/story-6-1-verification/RESULTS.md) records 131 focused passes and three explicit cases unrun. The isolated v6.22.0 compatibility vectors passed. Its earlier parity snapshot passed 238 Platform tests before Works consumer preparation failed. Neither run reached the live Works race.

#### Owner handoffs

- **CiCd delivered. Works checkout alignment remains open.** Local `origin/main` records [Works delivery c7c995b9](https://github.com/Hexalith/Hexalith.Works/commit/c7c995b9767a6a6e8492a97169803e04a0719cf7) from CiCd `8bfe7833`. Its configuration and gitlink agree on Builds v6.22.0 (`b3f1e2a9`), selecting EventStore 7.2.0. Works HEAD `7e7d622e` pins v6.21.0 (7.1.0) and the Builds checkout is v6.19.1 (7.0.1). Use the delivered base in an isolated workspace with the existing product changes. Preserve the shared index and CiCd-owned files. Verify normal Release restore and source Debug without overrides.
- **Platform — repair the release binding.** At `e2985c46`, the Builds gitlink `3eb4101b` disagrees with `eng/builds-tuple.json` v6.20.1 (`53b8ac80`). Align the gitlink, published tag, tool manifest, lock and catalog. Return a clean Platform SHA paired with EventStore 7.2.0, verified release provenance and a passing [published SDK preparation](../../../../.artifacts/story-6-1-verification/v6.22.0/gate/works-consumer-supporting.log) result.
- **Platform — authorize parent admission.** The five Registry grants in `WorksTrustedEffectPolicy` omit `AdmitChild`. Agree a distinct purpose with Works for attested `works` dispatch from committed `work-tree/registry` `ChildRequested` to the exact same-tenant `work` parent. Return the effective hosted policy, run link and persisted `ChildAdmitted` evidence. Show wrong workload, purpose, tenant and target cannot mutate a parent.
- **Platform and EventStore actor-host owners — register the Works adapter.** Works supplies the exact Works.Server build. Register exactly one `IRegistryChildCreationEvidenceAdapter` backed by `RegistryChildCreationEvidenceAdapter` in the remote EventStore actor host with declared intent and retained-source checks. Return host and package revisions plus synthetic proof using production composition without test startup. On a receipt miss, verify the current `Creating` authorization, source occurrence and all six fields. Show one valid create, denial on mismatch, retryable unavailability with no terminal receipt for absent or duplicate adapters, and exact replay after attachment and restart without reinvocation. Neither Platform’s fixture adapter nor Works proof injection establishes deployment.

#### Resume and acceptance

Resume `bmad-build 6.1` from the existing plan once the above evidence agrees on one candidate and the owners record joint protocol review. Reconcile the Works EventStore and Platform gitlinks with the qualified sources, manifest, Release defaults and revision markers. The Architecture check still sees committed EventStore `148b89c7`. Recheck G5, readers, validators and catalogs before enrolling routes and trusted effects for synthetic proof. Keep the single-writer restriction in deployment.

For acceptance, run the plan’s full Debug, Release, four test projects and [Platform race procedure](../../../../docs/work-tree-shape-guard.md#platform-race-proof). Require `TwoParentsRaceThroughRegistryAndPersistOneChildAndAttachedEdge` to pass in `gate/platform-recovery.xml` with the same run’s ledger and `gate/persisted-states.jsonl`. Verify both admissions across restart, four drained streams, one reservation, authorization, creation, attachment and winning spawn/wait, and a durable refusal with no loser bookkeeping or wait. Exact retries, a fresh identical pair and ordinary denials must leave all four heads unchanged. Independently replay the parents and rebuild the Registry to confirm the same owner.

### Story 6.1 owner handoffs after verification

- Decision: 2026-12-18 — Keep **6.1 One Parent Wins the Child** in progress. Resume live qualification only after the owner evidence below agrees on the same inputs. **6.2 Termination drain** stays on hold behind 6.1 and **6.3 Recovery** stays behind 6.2. Keep competing writers disabled. The [approved plan](tickets/story-one-parent-wins-the-child-plan.md), [verification matrix](tickets/story-one-parent-wins-the-child.md#verification), requirements and scope stand. No story was added, dropped or reopened.

#### What the evidence changes

The [resume report](../../../../.artifacts/story-6-1-resume-20261218-205220/RESULTS.md) and [Registry admission report](../../../../.artifacts/registry-admission-20261218/RESULTS.md) cover different snapshots. The [earlier hosted checks](https://github.com/Hexalith/Hexalith.Platform/actions/runs/50315197555) qualify five upstream cases on Platform `e2985c46` and EventStore 7.2.0. Preserve that evidence within its original scope.

| Earlier handoff | Verified progress | Remaining acceptance |
| --- | --- | --- |
| Release and checkout alignment | Works now records Builds 6.22.0 `b3f1e2a9c67a0c974a022697707aab8cfb7a3247`, EventStore 7.2.0 `946688d8e2aa177e9117d54c9eef52fb5dbe836a` and Platform `acf6764486fdfd56cb642a82f94cee33bf859546`. Isolated preparation, source Debug, Release and ordinary suites passed. G5 ran separately. | Leave the shared Builds checkout `bfa77871` untouched. Verify the exact clean candidate, published inputs and downstream pin. No further CiCd repair follows from these reports. |
| Admission grant and enrollment | Platform now has six purposes. Works has 20 typed intents, including public `RequestChild` and six trusted legs. Protected HTTP tests used substituted history. | Prove fresh trusted issuance, committed-source validation, persisted `ChildAdmitted` and denials against the real host. Seeded history and synthetic delegation carry no acceptance credit. |
| Remote actor | The [separate actor startup](../../../../.artifacts/registry-admission-20261218/actor-policy/actor-startup.json) verified the catalog and one Works adapter, liveness and sidecar health with offline issuer settings. | Prove authenticated dispatch and receipt behavior. The actor had no Works peer or accepted commands. |
| Subscription | Platform declares the route. Works has Registry wakeup handlers and retained-item reconciliation. The pinned SDK configures one callback. | Observe both real SDK callbacks in the same Works process. Reconciliation can mask a missing callback. |

The ordinary suites passed 904 Unit, 512 Architecture, 3 Property and 1,758 Integration cases. The ordinary runner excluded 25 explicit cases, including the race.

Both invocations of `bash scripts/verify-platform-parity-ci.sh --artifacts-path "$TMPDIR/proof"` exited 1. The [resume ledger](../../../../.artifacts/story-6-1-resume-20261218-205220/parity/gate/ledger.json) and [admission ledger](../../../../.artifacts/registry-admission-20261218/qualified-inputs/gate/ledger.json) each bind 240 Platform passes, 458 supporting passes and the binary and telemetry checks. Both stopped at [archived Works readiness](../../../../.artifacts/registry-admission-20261218/qualified-inputs/gate/retained-preflight.xml). Only the binary inventory persisted. Neither produced recovery XML. The separate [physical owner refusal](../../../../.artifacts/story-6-1-resume-20261218-205220/parity/diagnostic-race.xml) and [proof runtime refusal](../../../../.artifacts/registry-admission-20261218/qualified-inputs/focused-race.xml) occurred before dispatch. No race, restart, retry or denial outcome can be inferred.

#### Order of work

Start with [Works source review](#1-works-source-review). [EventStore delivery](#2-eventstore-delivery), [Platform Identity](#3-platform-identity-and-hosting) and the [Platform readiness investigation](#5-platform-composition-and-readiness) can proceed independently. Agree the SDK and host interfaces before [freezing Works](#4-works-candidate-for-platform). Platform then pins that candidate and proves the composed path. [Resume Works](#6-works-live-qualification) only after joint review.

Use each block in its owning repository. Preserve existing work and all guards. Use `run-with-temp` for disposable jobs, with copies, feeds and build outputs under `$TMPDIR`. Keep sanitized evidence outside scratch. Follow each owner's Git and CiCd rules. These prompts grant no permission to change shared indexes, push, publish, update nested submodules or edit centrally owned files.

#### 1. Works source review

```text
Hexalith.Works — Prepare the review base for Story 6.1. Keep competing writers off.
Read the approved story-one-parent-wins-the-child-plan.md (baseline
6a9e57ee7f0504ea452c3f534b97b115d1548caf) and both December 18
RESULTS.md reports under .artifacts/registry-admission-20261218 and
.artifacts/story-6-1-resume-20261218-205220. Preserve the plan and all existing work.

Inspect local commit e8ed7e438837fbb6a9227d01375d6bff188b3d9f, tree
2d6e336894fe83b50045810ffbdf1ab1f0afb4bd, against parent
4b6fd48e5a1b866329f4afc7e584fa9e0a0bcd94. At review it was one commit ahead
of local origin/main. The captured diagnostic 723e02dc7e1ad0bf36165bd77983981ab9fbbd44
used tree f98a041bf32aa218dbd6ea946ebfc202077b4dec. HEAD adds later verifier
and test changes plus plan notes. Relative to 576fdd01599989e960a02626bb0e56d68c26f138
only the notes differ. Preserve those changes. Do not apply the old bundle over HEAD.

Reproduce the candidate in a clean isolated checkout with committed direct inputs,
including Builds 6.22.0 and FrontComposer. Leave shared Builds and the index alone.
Return the base, commit, tree, scoped diff, clean status including untracked files,
direct gitlinks, package and catalog provenance, exact commands and results.
Identify what Platform can actually resolve. A local commit alone proves no delivery.
```

#### 2. EventStore delivery

```text
Hexalith.EventStore — Qualify two SDK subscriptions in one Works host for Story 6.1.
Start at 7.2.0 (946688d8e2aa177e9117d54c9eef52fb5dbe836a). Inspect
EventStoreDomainEventsOptions, service registration, endpoint mapping and markers.
Demonstrate an existing supported path or add backward-compatible SDK support for
work.events → /work/events and work-tree.events → /work-tree/events together.
Preserve the single-subscription API, trusted ingress, catalog validation, durable
acknowledgement, retry and poison handling. Keep competing writers disabled.

Return the supported registration example, exact source and published package
identity, commands, test output and persisted sidecar evidence. Prove each route
delivers to the right handler, duplicate delivery across restart is idempotent,
markers cannot suppress the other route, failures retry and wrong-scope deliveries
cannot advance work. Include the existing single-route regression.

Preserve G1 and return exact-version receipt and fence evidence. On a signed first
delivery with no receipt, check current Creating, tenant, parent, child, reservation
ID, fencing token and reserved payload digest immediately before dispatch.
Prove Reserved-only, released, superseded and stale post-attachment deliveries
cannot invoke or append. Fail closed if authoritative evidence is unavailable.
Separately replay a successful receipt after attachment and restart without
reinvocation. Verify atomic target events, metadata and receipt, lost-ack replay
of success, refusal and no-op, retained-floor refusal and same-key tuple or digest
conflict quarantine with original receipt and target intact. Supply vectors and
run links for joint review. Flag any required package change before adoption.
```

#### 3. Platform Identity and hosting

```text
Hexalith.Platform — Identity/hosting owner, implement the AD-23 Workload Delegation
Service path for Story 6.1. Supply the real IReminderDelegationTokenProvider behind
WorksProcessDelegationProvider and configure the remote EventStore JWT verifier.
Use attested works workload identity, a single Development writer and a synthetic
tenant. Keep test issuers, proof startup and caller-selected purposes out of this path.

Require committed occurrence verification for each fresh delegation, including
retained retries. Bind the short-lived asymmetric JWT to issuer, eventstore-gateway
audience, lifetime, workload, tenant, exact purpose, source domain/id and envelope
sequence, source message as causation, Registry kind, ordinal zero, target domain/id,
command type, digest and effect identity. Verify SDK message and idempotency keys,
exact payload and child creation digest. Preserve all six purpose mappings.
Match WorksEffectPurposes.ForCommand to WorksTrustedEffectPolicy for admission,
reservation, authorization, creation, attachment and bookkeeping.
Only works.registry-admit may carry work/AdmitChild from work-tree/registry
ChildRequested to the exact same-tenant parent with the original request.

Return issuer and host revisions, redacted effective policy, commands and run links.
Show real issuance and verification, fresh retry with stable effect identity, then
jointly demonstrate one persisted ChildAdmitted. Exercise missing authority, invalid
signature, expiry, wrong audience, workload, purpose, tenant, target including another
valid parent, altered request, message, sequence, ordinal or digest, and missing or
gapped source. Fail closed with no unauthorized target change. Show empty 403s at
protected ingress where applicable. Never include tokens, keys or raw payloads.
```

#### 4. Works candidate for Platform

```text
Hexalith.Works — Finalize the reviewed Story 6.1 candidate once EventStore supplies
the supported dual subscription and Platform agrees the delegation and host inputs.
Keep competing writers disabled. Use WorksDomainAdapters and the SDK to enroll
work-tree.events → /work-tree/events alongside work.events → /work/events.
Preserve WorksRecoveryWakeupHandler and gap-free reconciliation. No custom Dapr
endpoint, second dispatcher, local issuer or Works-owned host.

Coordinate scripts/verify-platform-parity-ci.py and the Registry path in
WorksSdkRecoveryPipelineSmokeTests.Configure with Platform. Provide a real clean
Works checkout for the Registry lane. Remove its reliance on linked consumer roots,
proof assembly/startup, injected keys and proof callbacks. Keep the SDK lease
barrier, exact named test, all six observations, evidence validation and other lanes.
Keep the 20 typed intents, committed source reconstruction, retained-plan checks,
parent re-read and all purpose and fence denials.

Retain EventStore 7.2.0 unless a reviewed successor is required and approved.
For a change, reconcile published package, source gitlink, tools/source-debug-dependencies.json,
Directory.Build.props, Directory.Packages.props, both API/boundary revision markers
and compatible released Builds inputs with their owners. No private override.

Return one clean, reviewable, independently resolvable Works commit and tree,
diff from the review base, dependency manifest, Works.Server and catalog hashes.
Include commands and logs for source Debug, Release restore/build, all four suites,
parity verifier tests, protected ingress and all six golden occurrence vectors.
Before any new writer, rerun G5 N↔N+1 for the four historical shapes and eleven new
types, validators and catalogs. Preserve frozen bytes and reject incomplete fences.
Keep older readers out of Registry operations. Record joint candidate selection
with Platform. If the deployed inputs change, re-pin and repeat affected checks.
```

#### 5. Platform composition and readiness

```text
Hexalith.Platform — Starting from the evidence at acf6764486fdfd56cb642a82f94cee33bf859546,
repair Story 6.1 qualification. Investigate retained readiness immediately. Both
canonical attempts failed WorksPlatformRetainedHostPreflightTests.ArchivedTopologyReachesHealthyReadiness.
The archived host passed liveness but WaitForRetainedWorksReadinessAsync exceeded
180 seconds on /ready. Catalog readback refusals are a lead. Establish the cause
with bounded startup, probe, catalog and sidecar evidence and fix it with the owner.
Return the reproducer, fix revision, both retained starts, passing retained-preflight.xml
and timings under the existing budget. Preserve archived binaries and rollback checks.

After Works supplies its reviewed candidate, replace the pre-enrollment gitlink
4b6fd48e5a1b866329f4afc7e584fa9e0a0bcd94. Prove a physical, clean direct
references/Hexalith.Works checkout with HEAD equal to the committed gitlink.
Keep WorksPreviewModel.RequireRegistryOwner and RequireRegistryDeclarations.
In eng/verify_works_host.py and the host launcher provide one Development Works
writer with no proof runtime manifest, injected assembly, fixture startup or test
authority for Registry. Isolate existing fixture-dependent tests from this path.
Coordinate the real consumer path with Works. Keep every
existing parity, provenance, isolation, readiness, security and rollback check.
Require negative tests for linked, dirty, wrong-revision, multi-writer, injected
and incomplete-catalog inputs. Keep competing writers disabled.

Compose the actual remote EventStoreHost with exactly one revision-matched
RegistryChildCreationEvidenceAdapter, verified catalog, retention, six grants and
trusted JWT verification. Supply exact Platform and Works SHAs, package and binary
hashes, effective broker scopes, routes, tenant policy and redacted host observations.
Demonstrate both callbacks in the Works process, committed ChildRequested →
ChildAdmitted, one authorized create and no target mutation on wrong authority.
Show missing/duplicate adapters cause retryable unavailability without terminal
receipts. Verify signed stale receipt misses and successful receipt replay with
EventStore against this host. Prove
tenant isolation, default depth 32, depth overrides and mandatory positive quota.
Return the passing preparation, readiness and integration commands, XML and
persisted evidence. Preserve canonical recording of the named race exactly once
in gate/platform-recovery.xml. Works owns final race acceptance.
```

#### 6. Works live qualification

The owners must record joint review of admission, effect identity, receipts and wait occurrence on the selected inputs. Record the deployed Works SHA first, then the Platform SHA that pins it. If a later Works coordinator revision selects that Platform SHA, record it separately and verify the deployed Works checkout and binaries still match the approved candidate. Do not require circular gitlinks or silently substitute a different build.

```text
bmad-build 6.1 — Resume One Parent Wins the Child in Hexalith.Works from the existing
approved plan only after checking the Epic 6 owner evidence and joint review.
If any prerequisite is missing or inconsistent, report the exact gap and stop
before live dispatch. Keep 6.1 in progress, 6.2 on hold and competing writers off.
Preserve the shared index, all work, CiCd inputs and every Registry guard.

Use run-with-temp in clean isolated copies with committed dependencies. Export
HexalithBuildsRoot="$PWD/references/Hexalith.Builds", unset HEXALITH_SOURCE_MAPPING_HASH
and HexalithSourceMappingMode, and run the plan's source Debug, Release restore,
build with -warnaserror -m:1 and per-project Unit, Architecture, Property and
Integration tests. Confirm G1, G5 and the full story verification matrix.
Run bash scripts/verify-platform-parity-ci.sh --artifacts-path "$TMPDIR/proof"
inside the wrapper. Save sanitized results outside scratch before exit, including
on failure. Use a fresh run directory. Record commands, revisions, hashes and exits.

Use one synthetic tenant, quota one, two distinct InProgress parents requesting
the same new child with suspension via concurrent public RequestChild. Hold both
SDK process leases. Verify two committed ChildRequested and two ChildAdmitted,
restart, renew both leases and release together. Drain all four checkpoints.
Page tenant-scoped gap-free streams using envelope SequenceNumber and exclusive
LastSequenceReturned. Independently replay both parents and rebuild the Registry.

Require one EdgeReserved, ChildCreateAuthorized, WorkItemCreated and EdgeAttached
matching tenant, parent, child, ReservationId, FencingToken and reserved payload
digest. Only then may the winner record one ChildSpawned and one WorkItemSuspended
with one ChildCompleted(child) wait. Require durable EdgeRefused and no losing
spawn or wait. Verify stable original input and resolved Unit across effort changes,
changed input conflict, shape refusals, every fence mismatch, invalid attachment
and parentless root control in the approved matrix.

Require one passing WorksSdkRecoveryPipelineSmokeTests method named
TwoParentsRaceThroughRegistryAndPersistOneChildAndAttachedEdge in gate/platform-recovery.xml.
Verify that same run's gate/ledger.json binds the XML and gate/persisted-states.jsonl
by SHA-256, with all R1–R11 checks and complete fleet rollback passing.
Require exactly these observations once in order
  registry-before-restart
  registry-race-after-restart
  registry-exact-retries
  registry-fresh-pair
  registry-consumed-authorization-denied
  registry-ordinary-denials
Compare all four histories, heads, owner and fence to the drained post-restart
baseline after each subsequent phase. Ordinary reuse of consumed authorization
cannot substitute for signed stale first delivery on a receipt miss or successful
receipt replay. Require those distinct actor proofs on the same candidate.
Report each criterion and artifact path. Never combine attempts or count discovery,
supporting suites or standalone diagnostics as live proof. Do not enable writers,
start 6.2 or authorize tenant cutover.
```

### Story 6.1 synchronized live-qualification prerequisites and joint review, 2026-12-26

- **Decision (2026-12-26, Option 1B + 2A + 3B):** Advance Story 6.1 into Step 6 live qualification on the synchronized baseline below using a **Development-only synthetic ordinary UI caller** (`Platform:Works:RegistrySyntheticCaller=true` backed by `PlatformLocalRealm`'s confidential PKCE S256 `works-registry-ui` client and single `works-registry-synthetic` user, gated by `WORKS_REGISTRY_SYNTHETIC_CALLER=1` alongside `WORKS_REGISTRY_TENANT` and Linux private-file metadata validation on `WORKS_REGISTRY_BEARER_FILE`). Production admission, `Platform:Works:RegistryUi`, standalone `--registry-access` (Story 13.2), competing writers, and Story 6.2 remain closed/on hold.
- **Synchronized candidate inputs:**
  - **Deployed Works SHA:** `7a1b9dad54889c8208394e40b7dfdd58be1a2e81` (tree `86949d3bf8a0f91441d921ea015e9a5449251145`, local branch `feat/story-6-1-live-qualification`, clean tree; adds ordinary `CreateWorkItem` parent/authorization pre-admission safe denial in `WorksRegistryAdmission` with `/process/authorize` tests in `WorksSdkProtectedHttpTests`, test-only request-scoped legacy-tree fixture support (`WorksLegacyTreeProofFixture` + `WorksLegacyTreeProofStartupFilter` via `WorksSdkProofHostingStartup` opt-in, leaving `src/Hexalith.Works` and `platform-registry` untouched) for pre-cutover `platform-recovery` and `platform-historical` parity/rollback fixtures, Development synthetic Keycloak PKCE S256 login and pre-readiness restart-barrier hook (`WithAppHostCoreAsync`/`beforeWorksHealthy`, preserving exact 10-parameter `WithAppHostAsync` reflection contract) in `WorksAppHostSmokeHarness`, stopped-fleet quiescence enrollment (`enableQuiescence: true`) on both `TwoParentsRaceThroughRegistryAndPersistOneChildAndAttachedEdge` and `WorksPlatformHistoricalPipelineSmokeTests`, restart-barrier lease release before healthy-readiness check, safe `/ready` and metadata-only `process-sweep` startup diagnostics, `.NET 11.0.1` CoreLib patch version reporting in `WorksManagedRuntimeEvidence`, and `gate/registry-callbacks/*.json` upload in `.github/actions/platform-parity/action.yml`, while keeping `RequireRegistryServer()` and `MintToken()` refusals intact).
  - **Platform SHA pinning Works `7a1b9dad`:** `bfaf4e0a8f69fc85d008935a1a99c7fc2b895eb2` (local branch `feat/story-6-1-live-qualification` from `3fbbf9f3`; qualifies shared `.NET 11.0.1` managed runtime and catalog-derived Aspire `17.0.2`, adds `PlatformLocalRealm.RegistrySyntheticEnrollment` and `WORKS_REGISTRY_SYNTHETIC_CALLER=1` gating for `run_registry()` while preserving `REGISTRY_BLOCKED` on standalone `--registry-access` and `Platform:Works:RegistryUi`, enables EventStore `CommandPreAdmissionAuthorization` for domain `work` and grants `eventstore -> works POST /process/authorize` in Registry mode (`WorksPreviewModel`), composes the SDK-validated synthetic Development Registry reminder/process recovery timeout profile inside `if (registrySyntheticEnabled)` in `WorksPreviewModel`, binds `WorksRegistryActorServices.Verify` catalog digest checks to configured `EventStore:IdempotencyAdmission:*` key custody, and registers Development stopped-fleet quiescence verification in `WorksRegistryActorServices` when `Platform:Works:StoppedFleetOwner` is composed for synthetic Development Registry restarts).
  - **Works coordinator SHA pinning Platform `bfaf4e0a`:** `34505ce436f7f94df2c7ba92ff0d5cee6d3118c8` (tree `71be92af2125ec826869d4bc592665dc26eafcf9`; recorded separately without circular gitlinks — Platform's direct `references/Hexalith.Works` gitlink deploys `7a1b9dad`).
  - **EventStore `v7.6.0`:** `7642e92e54ded6f5337a0ab8f86929b34c1ce515` (NuGet `7.6.0`, paired with Builds `v6.24.3` `f2b7186a7c9e95a74236320d12aa7ef2db4b38e5`).
- **Prerequisite verification evidence (outside scratch under `$HOME/.local/state/works-story-6-1-20261226/`):**
  - **EventStore `v7.6.0` G1 live-sidecar proof (`eventstore-g1-v760/g1-v760.xml`):** `TrustedEffectPersistenceTests` passed **3/3, 0 failed, 0 skipped** (`RegistryCreationAndConflictEvidenceSurvivesRestart`, `EffectReceiptAndEventPersistTogether`, `RegistryFixtureGoldenVectors`) on exact tag `v7.6.0`.
  - **Works G5 offline compatibility (`works-g5-final/report.json`):** `offline-pass` (`writerClearance: withheld`, `oldReaders: incompatible`, `oldReaderExclusion: required`) on coordinator `34505ce4` with Builds `6.24.3` / EventStore `7.0.1` ↔ `7.6.0`, **15 policy + 22 golden + 4 refusal = 41 tests passed, 0 skipped**.
  - **Platform Step 5b deployment & verifier proofs (`platform-step5b/`):** Python verifier suites **129/129 passed** (`4` managed runtime + `13` toolchain + `112` host verifier), `PlatformLocalRealmTests` **94/94 passed**, ordinary `Hexalith.Platform.Works.Tests` **268/268 passed, 0 skipped**, plus live Step 5b proofs (`WorksRegistryOwnerTests` + `WorksRegistryStartupTests` + `WorksRegistryCatalogCustodyTests`, `WorksRegistryOwnerLiveTests.OwnerAdmissionAndFencedCreationPersistAcrossActorRestart` (`owner-live-diagnostic.json`), `WorksDelegationRealmTests.KeycloakRecognizesOnlyTheWorksTrustedEffectGrant`, `WorksDelegationTests`, `WorksDelegationRefusalTests`, and `WorksRegistryLiveQualificationTests.GH88_01–05`: tenant isolation, default depth 32, depth override, mandatory positive quota, 0/2/unreadable adapter 503s, signed stale post-attachment refusal on receipt miss, and exact receipt replay after attachment and restart).

**December 27 scope correction.** The signed actor diagnostic used Works `87b6ee42` and Platform
`5db08813`. Both acceptance flags were false. The Step 5b XML recorded 270 passes and 22 failures.
The ordinary Release runs covered the 21 preview failures but omitted the owner-host setup failure
and signed live method. The following table describes protocol intent and historical evidence across
runs. Only the canonical race and rollback qualify the December 26 pair for their observed scope.
Require owner-host setup, signed stale first delivery and receipt replay on the replacement pair.

#### Joint 4-protocol review (Works `7a1b9dad` + Platform `bfaf4e0a` + EventStore `v7.6.0`)

| Protocol | Joint review verification | Evidence binding |
| --- | --- | --- |
| **1. Parent admission** | `RequestChild` on `work-tree/registry` commits `ChildRequested`; `works.registry-admit` delegates `work/AdmitChild` to the exact same-tenant `work` parent after reconstructing the committed source occurrence; `WorkItemAggregate.Admit` persists stable `RequestId`, caller `ChildRequest`, and captured `ResolvedUnit` in `ChildAdmitted`; wrong workload, purpose, tenant, target (including another valid parent), command, or occurrence fails closed with HTTP `401`/`403` and zero parent mutation. | `WorksDelegationRealmTests`, `WorksRegistryOwnerLiveTests` (`owner-live-diagnostic.json`), `WorksDelegationTests`, `WorksDelegationRefusalTests` |
| **2. Effect identity** | All six Registry legs use EventStore `EffectKindCatalog.Registry` and primary ordinal `0`, bound to source envelope `SequenceNumber`, source message causation, target identity, and version-1 options-free UTF-8 SHA-256 digest of `{Version, RequestId, Request, ResolvedUnit}` via `EffectIdentityCodec.RenderDigest`; deterministic `MessageId` / `IdempotencyKey` match all six golden vectors; changed tuples or digests quarantine without mutating prior receipts or targets. | `EventStore` `v7.6.0` `RegistryFixtureGoldenVectors` + `RegistryCreationAndConflictEvidenceSurvivesRestart`; Works `WorkTreeGoldenTests` (`6/6` occurrence vectors, `6/6` missing-field refusals) |
| **3. Receipts & child creation** | Remote `Hexalith.Platform.EventStoreHost` binds exactly one revision-matched `RegistryChildCreationEvidenceAdapter` (`Hexalith.Works.Server.dll` SHA-256 verified identical to writer) plus all six `WorksTrustedEffectPolicy` grants and retention; on a receipt miss EventStore validates current `Creating` state and all six fields atomically before dispatch; missing/duplicate/unreadable adapter returns retryable HTTP `503` with zero receipt or child stream change; signed post-attachment receipt miss returns `Denied`; exact retry replays persisted receipt with zero re-invocation. | `EventStore` `v7.6.0` `g1-v760.xml` (3/3); Platform `WorksRegistryOwnerLiveTests` (`receiptSha256 == replayedReceiptSha256`, `creations == 1`) & `GH88_02` |
| **4. Wait occurrence** | After `EdgeAttached`, `works.registry-bookkeeping` dispatches `SpawnChild` with authenticated attachment evidence; only the winning `InProgress` parent records one `ChildSpawned` followed by one `WorkItemSuspended` carrying `AwaitCondition.ChildCompleted(child)` (E06-REQ-12); the Registry records durable `EdgeRefused` for the loser, whose parent stream has zero spawn or wait; occurrence-bound completion resume remains scoped to Story 6.3. | Works `WorkTreeGoldenTests`, `WorkItemAggregate` + `WorkTreeAggregate`, and Step 6 live race (`TwoParentsRaceThroughRegistryAndPersistOneChildAndAttachedEdge`) |

#### Step 6 live qualification evidence, 2026-12-26

- **Canonical Platform parity (`$HOME/.local/state/works-story-6-1-20261226/step6/parity-final/`):** `bash scripts/verify-platform-parity-ci.sh --artifacts-path "$REAL_TMP/proof"` via `run-with-temp` with synthetic tenant `sdk415-tree-q61-202612261947`, `WORKS_REGISTRY_SYNTHETIC_CALLER=1`, and Linux `0600` private file inside `0700` outside source/evidence directories exited **0** (`32m24s`).
  - **`gate/ledger.json`** (SHA-256 `918dc555a103105974fd310bb4c36283f30a721665ee593f00cfb151de184e02`): `status = "passed-disposable-synthetic-parity-and-rollback"`, `rollback.complete = true`, `platformSourceSnapshot.originCommit = bfaf4e0a8f69fc85d008935a1a99c7fc2b895eb2` (`unrelatedOriginInputDrift = {}`), `registryDeployment.owner = 7a1b9dad54889c8208394e40b7dfdd58be1a2e81` (tree `86949d3bf8a0f91441d921ea015e9a5449251145`), `registryDeployment.bindingSha256 = 79dcaa46d701835199399939188bcca83256d5a1520c3268b71d1b6d9c13bc3a`, and all **R1–R11** rows `passed`.
  - **`gate/platform-recovery.xml`** (SHA-256 `40033cbf613863baddf2d23453aa377480b351c4ef98f3f02c01b1dbb0a1f890`, bound at `checks.liveRecovery.sha256`): `TwoParentsRaceThroughRegistryAndPersistOneChildAndAttachedEdge` passed **1/1** (`0` failed, `0` skipped, `141.866s`).
  - **`gate/persisted-states.jsonl`** (SHA-256 `76a106e8d0adc1c57d2ea0ec16ab8776475497d5ecae6f3e9d42f655346595c2`, bound at `commands[23].persistedPrefix.sha256`, `rows.R4.targetCommands[1].persistedPrefix.sha256`, and `rollback.evidenceSha256`): recorded all six `registry-*` phases once in exact order (`registry-before-restart`, `registry-race-after-restart`, `registry-exact-retries`, `registry-fresh-pair`, `registry-consumed-authorization-denied`, `registry-ordinary-denials`). Drained post-restart baseline (`Child=work-sdk415-child-a8fc70473c`, `Winner=work-sdk415-left-a8fc70473c`, `Loser=work-sdk415-right-a8fc70473c`, `FencingToken=1`, `RegistryHead=6` `1/ChildRequested,2/ChildRequested,3/EdgeReserved,4/EdgeRefused,5/ChildCreateAuthorized,6/EdgeAttached`, `ChildHead=1` `1/WorkItemCreated`, `WinnerHead=6` `1/WorkItemCreated,2/WorkItemAssigned,3/WorkItemClaimed,4/ChildAdmitted,5/ChildSpawned,6/WorkItemSuspended`, `LoserHead=4` `1/WorkItemCreated,2/WorkItemAssigned,3/WorkItemClaimed,4/ChildAdmitted`) had identical recorded summaries across retries, fresh pair, consumed-authorization denial, and ordinary denials.
  - **`gate/registry-callbacks/`**: `1314546.json` (Start #1) and `1366736.json` (Start #2) both recorded `work.events` (`/work/events`) and `work-tree.events` (`/work-tree/events`) in the same Works process PID for `sdk415-tree-q61-202612261947`.
  - **All 11 XML suites in `gate/`:** `platform-recovery` 1/1, `platform-recovery-fixtures` 10/10, `platform-historical` 1/1, `platform-ha` 1/1, `platform-mtls` 1/1, `platform-projection` 1/1, `platform-telemetry` 1/1, `retained-preflight` 1/1, `selected-runtime-binaries` 1/1, `platform-release` 268/268, `works-consumer-supporting` 462/462 (`0` failed, `0` skipped).
- **Final local qualification suite (`$HOME/.local/state/works-story-6-1-20261226/step6/final-checks/`):** Final source Debug unverified (empty log, earlier passing report names `fd9b7c0c`). Release restore and build (`-warnaserror -m:1`) passed with 19 warnings and zero errors; Unit **919/919**, Architecture **512/512**, Property **3/3**, Integration **1,773 passed / 25 explicit skipped / 0 failed**; script discovery ran 162 with one skip. Lint covered shell syntax and Python compilation only because ShellCheck and Ruff were unavailable; `references/Hexalith.Builds/check.py` EXIT 0.
- **Guardrails retained:** Competing writers remain disabled; production admission, `Platform:Works:RegistryUi`, and standalone `--registry-access` (Story 13.2) remain closed; Story 6.2 stays on hold; Story 6.1 remains `in-progress` pending human closeout/cutover decision; no remote push and `main` untouched.

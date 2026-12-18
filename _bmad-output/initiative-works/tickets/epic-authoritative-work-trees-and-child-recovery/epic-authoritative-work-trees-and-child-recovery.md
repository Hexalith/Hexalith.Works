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

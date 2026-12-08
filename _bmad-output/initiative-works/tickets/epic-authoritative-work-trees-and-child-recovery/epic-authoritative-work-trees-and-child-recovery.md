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

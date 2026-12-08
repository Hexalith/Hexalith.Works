---
id: 1
type: story
title: One Parent Wins the Child
parent: epic-authoritative-work-trees-and-child-recovery
covers: ["E06-REQ-01", "E06-REQ-02", "E06-REQ-03", "E06-REQ-04", "E06-REQ-12", "E06-REQ-14"]
invariants: ["INV-1", "INV-2", "INV-3"]
after: ["3.2", "4.15"]
context: ["_bmad-output/initiative-works/architecture-works/architecture-works.md", "_bmad-output/initiative-works/prd-works-2026-06-14/prd-works-2026-06-14.md", "docs/sdk-reminder-process-adoption.md", "docs/work-tree-shape-guard.md", "docs/eventstore-api-surface-constraints.md"]
refined: true
hitl: false
risk: high
---

# One Parent Wins the Child

## Description

Two parents compete through the public Registry reserve path. Exactly one attaches through fenced creation, leaving a committed edge and parent bookkeeping for later cascade and recovery.

## Requirements

- **E06-REQ-01 — Registry arbitration:** WHEN two admissible parents compete for one child, the Registry shall issue one reservation and durably refuse the loser.
- **E06-REQ-01 — Shape refusal:** IF a proposed edge violates Registry tree shape, THEN the Registry shall refuse the reservation.
- **E06-REQ-02 — Child origin:** IF an ordinary caller submits a parent-bearing Create or SpawnChild, THEN Works shall deny that act.
- **E06-REQ-02 — Fence:** IF the requested creation does not match the current Creating reservation, THEN EventStore shall deny child dispatch.
- **E06-REQ-03 — Topology evidence:** WHEN the Registry verifies matching committed child creation, the Registry shall attach the edge.
- **E06-REQ-04 — Request identity:** IF a caller reuses a request ID with changed input, THEN the parent shall record a conflict.
- **E06-REQ-04 — Retry Unit:** WHEN a parent receives an exact retry, the parent shall reuse the originally resolved child Unit.
- **E06-REQ-12 — Winning wait:** WHEN authorized bookkeeping records a flagged attachment on an InProgress parent, the parent shall install exactly one child wait.
- **E06-REQ-14 — Compatible producer:** BEFORE producers write the new Registry contracts, Works shall qualify the additive reader and catalog changes.

## Invariants & Boundaries

Binding invariants — INV-1 sole topology authority, INV-2 Attached-only topology, INV-3 durable effects.

## Verification

Run the real persisted command/event path for a synthetic tenant. The public reserve request reaches the parent's serialized admission turn before Registry reservation. The Registry's own state governs outstanding and attached edges. Neither a successful command-status response nor a mocked Reactor proves the race.

| Case | Expected persisted result |
| --- | --- |
| Two distinct InProgress parents concurrently request the same new child with suspension requested. Replay requests with exact identities, then send a new request for the already attached identical pair. | One winning reservation, one Creating authorization, one child creation, one EdgeAttached, and one winner ChildSpawned with one child wait. The loser has a durable refusal, no child bookkeeping, and no new wait. Exact retries replay their outcome and the attached-pair duplicate adds no facts. |
| Submit caller ancestry hints, a self/cycle edge, a second parent, a cross-tenant edge, or an edge beyond trusted depth. Separately inject inconsistent Registry facts into trusted bookkeeping. | Caller hints cannot authorize any edge. The Registry checks its own attached and outstanding topology (default maximum depth 32) and refuses inadmissible edges without child creation. The Work Item refuses inconsistent Registry facts as a bookkeeping assertion, not a second topology decision. The same child ID in a different tenant remains isolated. Missing or exhausted required tenant quota refuses before EdgeReserved. |
| Try a caller-facing parented Create, ordinary SpawnChild, wrong workload/purpose, missing token, Reserved-only proof, or stale/superseded fence. Keep root Create as a positive control. | No unauthorized child append, attachment or parent mutation. Root Create remains parentless. A fenced attempt returns its stable refusal. |
| Change each field independently in creation command or attachment evidence: tenant, parent, child, ReservationId, FencingToken, reserved-payload digest. Present noncommitted or inconsistent creation evidence. | Failed dispatch or failed attach as applicable. One stable ReservationId and monotonic FencingToken identify authorization. Only exact committed WorkItemCreated can produce EdgeAttached. Parent bookkeeping follows EdgeAttached, never the reverse. |
| Reserve full caller payload, pause after admission, change the parent's estimate/Unit situation, then retry with identical input and with one altered field. | Original Obligation, estimate/Unit, schedule, Executor Binding, Conversation reference and suspend choice survive mechanically. The chosen Unit stays fixed, including for an unestimated child. Changed caller input with the same request ID conflicts. Altered persisted input or digest cannot drive a reservation on delivery or replay. |


Verify: Race both parent requests through the persisted SDK path, then read the Registry, the child and both parent streams. Repeat with exact retries and invalid authorization.

## References

- parent — ../epic-authoritative-work-trees-and-child-recovery.md, Requirements
- architecture — _bmad-output/initiative-works/architecture-works/architecture-works.md (AD-21, AD-26, AD-27)
- product — _bmad-output/initiative-works/prd-works-2026-06-14/prd-works-2026-06-14.md (FR-1, FR-5, FR-10, FR-12–FR-16, FR-26)

| Exercise historical and new records before enabling the first durable producer. | AD-29 reader, validator and catalog ship first. Add golden cases without rewriting frozen fixtures or changing existing discriminators. Qualify the G5 N↔N+1 matrix before catalog shipment. Missing required fence fields and unknown state-affecting evidence fail closed. |

## Notes

- High risk — wrong arbitration or a weak fence can create a second edge or ghost child. Also replay the winner and loser streams independently before rebuilding the Registry and compare its final owner.
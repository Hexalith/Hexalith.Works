---
type: epic
title: Coordinate Durable Work Trees and Sagas
parent: initiative-works
status: done
refined: true
covers:
- R5
- R10
- R11
- R12
- R13
- R14
- R15
- R16
- R26
sources:
- _bmad-output/initiative-works/prd-works-2026-06-14/prd-works-2026-06-14.md
- _bmad-output/initiative-works/archive-v6/epics.md
companions:
- _bmad-output/initiative-works/architecture-works/architecture-works.md
after:
- epic-advance-work-through-a-trustworthy-lifecycle
---

# Coordinate Durable Work Trees and Sagas

## Description

Coordinators can decompose work into tenant-safe trees, observe recursive progress, wait on durable conditions, and execute idempotent cascades and saga consequences.

## Outcome

Coordinators can decompose work into tenant-safe trees, observe recursive progress, wait on durable conditions, and execute idempotent cascades and saga consequences.

## Requirements

- R1 (parent R5): A Work Item references at most one parent and zero-or-more children, and may hold one or more Await-Conditions while Suspended. The edge behind each reference is owned by the Work-Tree Registry; only durable child-creation evidence makes the edge `Attached` and authoritative, after which the parent records its child-reference bookkeeping. *(Amended 2026-09-13 — supersedes the 2026-09-08 ChildSpawned-first attachment rule.)* Forward acceptance: Epic 3 - Represent Work Tree references and multiple Await-Conditions against authoritative Registry topology.
- R2 (parent R10): A Work Item can terminate abnormally via Cancel or Expire; a bound Executor can Reject an assignment. Forward acceptance: Epic 2 - Cancel, reject, and expire work; Epic 3 supplies eventual descendant-cascade coordination.
- R3 (parent R11): The system maintains a Roll-Up projection where each Work Item exposes its own Remaining and its subtree-rolled Remaining. The single-item access rule in §9 governs both values. *(Amended 2026-11-20.)* Forward acceptance: Epic 3 - Maintain an idempotent, rebuildable, freshness-aware recursive Roll-Up.
- R4 (parent R12): The Roll-Up does not silently sum incompatible Units. Forward acceptance: Epic 3 - Inherit Units safely and expose mixed-Unit subtotals without conversion.
- R5 (parent R13): Attaching a child enforces an acyclic, single-parent, single-tenant tree within a bounded depth. The guard is enforced by the **Work-Tree Registry** when the edge is reserved, evaluated against the registry's own state (no staleness window); the Work Item re-asserts the registry-supplied ancestry/depth facts when it records the spawn, as an assertion check, not as the authority. *(Amended 2026-09-08 — AD-21; was "Spawning enforces …".)* Forward acceptance: Epic 3 - Enforce tenant-safe, single-parent, acyclic, bounded-depth topology through the Work-Tree Registry.
- R6 (parent R14): An `InProgress` Work Item can suspend on one or more valid, non-null typed Await-Conditions. An empty collection or an invalid member cannot suspend the item. *(Amended 2026-11-20 under the September 15 decision.)* Forward acceptance: Epic 3 - Suspend active work on one or more typed Await-Conditions.
- R7 (parent R15): The Reactor (FR-26) submits Resume commands. When several triggers are eligible, the first matching Resume committed in the Work Item’s serialized command order wins. Collection position, message timestamp and wall-clock arrival confer no priority. *(Amended 2026-11-20.)* Forward acceptance: Epic 3 - Resume only on an exact matching trigger with narrow consumed-condition idempotency.
- R8 (parent R16): A Work Item can gain one or more children, optionally suspending itself awaiting them. The **public act is the Work-Tree Registry's reserve command**, which carries the complete child-creation payload verbatim (Obligation, optional Estimated/Unit, Schedule, Executor Binding, Conversation reference, and whether the parent suspends awaiting the child). The Registry authorizes creation, the Reactor submits the origin-restricted child Create (FR-1), durable child-creation evidence makes the edge `Attached`, and only then does the Reactor submit the parent’s `SpawnChild` to record the child and apply the reserved suspension choice. `SpawnChild` is not builder-facing and never makes the edge authoritative. *(Amended 2026-09-13 — aligned with the latest AD-21 sequence.)* Forward acceptance: Epic 3 - Create and attach child work through the fenced Registry/Reactor protocol.
- R9 (parent R26): The **Reactor** performs every behavior that spans more than one aggregate: the FR-16 child-creation sequence, resuming a parent when its child completes (FR-15), cascading termination through a subtree (FR-10), and issuing date or expiry reminders (FR-10, FR-15). It is a mechanical process manager that translates Domain Events into commands and lives outside the `WorkItem` and Work-Tree Registry aggregates. The aggregates' `Handle` stays pure and single-aggregate (§9); the Reactor is the one place a cross-aggregate step may be taken. *(Amended 2026-09-14 — aligns the summary with FR-16's adopted sequence.)* Forward acceptance: Epic 3 - Coordinate every cross-aggregate effect through the durable mechanical Reactor.

## Constraints

- C1 (PRD §10): Keep Works domain-centric. Use the EventStore domain-service SDK and Platform-owned hosting, with no Works-owned AppHost, direct Dapr integration, or duplicated sibling capability.
- C2 (PRD §§4, 8, 10): Maintain tenant isolation, authenticated actor provenance, historical replay, stable discriminators, and compatible durable contracts.

## Done when

Registry-enforced tree shapes, child attachment, replayable Roll-Up, exactly matched resumes, and durable terminal cascades.

## Boundaries

This epic owns its mapped Works coordination requirements. Historical scope and verification stay with the original build plans.

## References

- parent — `_bmad-output/initiative-works/initiative-works.md`, Requirements
- historical story and forward-coverage source — `_bmad-output/initiative-works/archive-v6/epics.md`

## Notes

- Preserve original build acceptance as historical evidence. Parent requirements describe the forward target, not a retroactive acceptance test.
- Retrospective: `_bmad-output/initiative-works/tickets/epic-coordinate-durable-work-trees-and-sagas/epic-coordinate-durable-work-trees-and-sagas-retrospective.md`

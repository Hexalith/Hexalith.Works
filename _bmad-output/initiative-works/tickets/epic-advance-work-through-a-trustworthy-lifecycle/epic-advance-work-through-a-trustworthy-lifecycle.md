---
type: epic
title: Advance Work Through a Trustworthy Lifecycle
parent: initiative-works
status: done
refined: true
covers:
- R3
- R4
- R6
- R7
- R8
- R9
- R10
sources:
- _bmad-output/initiative-works/prd-works-2026-06-14/prd-works-2026-06-14.md
- _bmad-output/initiative-works/archive-v6/epics.md
companions:
- _bmad-output/initiative-works/architecture-works/architecture-works.md
after:
- epic-create-and-integrate-a-tenant-safe-work-kernel
---

# Advance Work Through a Trustworthy Lifecycle

## Description

Executors can move Work Items through assignment, progress, suspension, resumption, correction, and terminal outcomes while preserving exact accepted acts and explicit invalid outcomes.

## Outcome

Executors can move Work Items through assignment, progress, suspension, resumption, correction, and terminal outcomes while preserving exact accepted acts and explicit invalid outcomes.

## Requirements

- R1 (parent R3): A Work Item carries Estimated, Done, and Remaining effort, each tagged with the item's Unit. Forward acceptance: Epic 2 - Maintain immutable-Unit Effort Burn-Down with derived non-negative Remaining.
- R2 (parent R4): A Work Item carries a Priority and an optional Due Date that establish its standing in a contended queue. Forward acceptance: Epic 2 - Carry and change Priority/Due Date Schedule facts.
- R3 (parent R6): The aggregate enforces a defined set of legal transitions. The forward path is `Created → Assigned | Queued → InProgress → Suspended → InProgress → Completed`; in addition, `Assigned ↔ Queued` is bidirectional (FR-18), Cancelled and Expired are reachable from every non-terminal state, and terminal Rejected is reachable only from `Assigned` with `Requeue = false` (FR-10). Forward acceptance: Epic 2 - Enforce the complete lifecycle and stable outcomes; Epic 5 hardens its singular executable authority.
- R4 (parent R7): Each state change and progress fact is recorded as a past-tense Domain Event capturing the acting Party, timestamp, and verbatim payload. Forward acceptance: Epic 2 - Record authenticated append-only Raw Acts; Epic 5 hardens note bounds and catalog completeness.
- R5 (parent R8): An Executor can report progress in the item's Unit; the item completes either when Remaining reaches 0 through progress or when the Executor explicitly completes it. *(Amended 2026-09-08 — product decision on completion semantics; was "complete by Remaining=0".)* Forward acceptance: Epic 2 - Report/correct progress and complete work; Epic 5 hardens overflow and correction evidence.
- R6 (parent R9): Any tenant member (authority carried-not-enforced in v1 — FR-19) can re-estimate remaining effort and change Priority/Due Date as first-class facts. *(Amended 2026-09-08; was "An authorized Executor".)* Forward acceptance: Epic 2 - Re-estimate and reschedule without changing cumulative Done; Epic 5 owns the preserve-Done replay migration.
- R7 (parent R10): A Work Item can terminate abnormally via Cancel or Expire; a bound Executor can Reject an assignment. Forward acceptance: Epic 2 - Cancel, reject, and expire work; Epic 3 supplies eventual descendant-cascade coordination.

## Constraints

- C1 (PRD §10): Keep Works domain-centric. Use the EventStore domain-service SDK and Platform-owned hosting, with no Works-owned AppHost, direct Dapr integration, or duplicated sibling capability.
- C2 (PRD §§4, 8, 10): Maintain tenant isolation, authenticated actor provenance, historical replay, stable discriminators, and compatible durable contracts.

## Done when

State transitions and accepted acts replay consistently, with unit-safe progress, re-estimation, scheduling, and terminal outcomes.

## Boundaries

This epic owns its mapped Works coordination requirements. Historical scope and verification stay with the original build plans.

## References

- parent — `_bmad-output/initiative-works/initiative-works.md`, Requirements
- historical story and forward-coverage source — `_bmad-output/initiative-works/archive-v6/epics.md`

## Notes

- Preserve original build acceptance as historical evidence. Parent requirements describe the forward target, not a retroactive acceptance test.
- Retrospective: `_bmad-output/initiative-works/tickets/epic-advance-work-through-a-trustworthy-lifecycle/epic-advance-work-through-a-trustworthy-lifecycle-retrospective.md`

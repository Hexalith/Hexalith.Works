---
type: epic
title: Stabilize the Work Item Contract and Planning Record
parent: initiative-works
status: done
refined: true
covers:
- R2
- R6
- R7
- R8
- R9
sources:
- _bmad-output/initiative-works/prd-works-2026-06-14/prd-works-2026-06-14.md
- _bmad-output/initiative-works/archive-v6/epics.md
companions:
- _bmad-output/initiative-works/architecture-works/architecture-works.md
after:
- epic-create-and-integrate-a-tenant-safe-work-kernel
- epic-advance-work-through-a-trustworthy-lifecycle
---

# Stabilize the Work Item Contract and Planning Record

## Description

Maintainers can close approved lifecycle, compatibility, and planning gaps without rewriting delivered evidence or destabilizing durable Work Item history.

## Outcome

Maintainers can close approved lifecycle, compatibility, and planning gaps without rewriting delivered evidence or destabilizing durable Work Item history.

## Requirements

- R1 (parent R2): A Work Item holds a human-readable Obligation description and an optional reference to an Expectation resolved via the `IExpectationResolver` port. Forward acceptance: Epic 1 - Carry a bounded Obligation and resolve an optional Expectation reference; Epic 5 owns the undelivered admission-bound compatibility delta.
- R2 (parent R6): The aggregate enforces a defined set of legal transitions. The forward path is `Created → Assigned | Queued → InProgress → Suspended → InProgress → Completed`; in addition, `Assigned ↔ Queued` is bidirectional (FR-18), Cancelled and Expired are reachable from every non-terminal state, and terminal Rejected is reachable only from `Assigned` with `Requeue = false` (FR-10). Forward acceptance: Epic 2 - Enforce the complete lifecycle and stable outcomes; Epic 5 hardens its singular executable authority.
- R3 (parent R7): Each state change and progress fact is recorded as a past-tense Domain Event capturing the acting Party, timestamp, and verbatim payload. Forward acceptance: Epic 2 - Record authenticated append-only Raw Acts; Epic 5 hardens note bounds and catalog completeness.
- R4 (parent R8): An Executor can report progress in the item's Unit; the item completes either when Remaining reaches 0 through progress or when the Executor explicitly completes it. *(Amended 2026-09-08 — product decision on completion semantics; was "complete by Remaining=0".)* Forward acceptance: Epic 2 - Report/correct progress and complete work; Epic 5 hardens overflow and correction evidence.
- R5 (parent R9): Any tenant member (authority carried-not-enforced in v1 — FR-19) can re-estimate remaining effort and change Priority/Due Date as first-class facts. *(Amended 2026-09-08; was "An authorized Executor".)* Forward acceptance: Epic 2 - Re-estimate and reschedule without changing cumulative Done; Epic 5 owns the preserve-Done replay migration.

## Constraints

- C1 (PRD §10): Keep Works domain-centric. Use the EventStore domain-service SDK and Platform-owned hosting, with no Works-owned AppHost, direct Dapr integration, or duplicated sibling capability.
- C2 (PRD §§4, 8, 10): Maintain tenant isolation, authenticated actor provenance, historical replay, stable discriminators, and compatible durable contracts.
- C4 (PRD §§9–11): Verify traceable behavior through focused kernel, architectural, and persisted runtime gates.

## Done when

Overflow safety, singular lifecycle authority, bounded obligation and act-note admission with compatible history, and complete catalogs.

## Boundaries

This epic owns its mapped Works coordination requirements. Historical scope and verification stay with the original build plans.

## References

- parent — `_bmad-output/initiative-works/initiative-works.md`, Requirements
- historical story and forward-coverage source — `_bmad-output/initiative-works/archive-v6/epics.md`

## Notes

- Preserve original build acceptance as historical evidence. Parent requirements describe the forward target, not a retroactive acceptance test.
- Retrospective: `_bmad-output/initiative-works/tickets/epic-stabilize-the-work-item-contract-and-planning-record/epic-stabilize-the-work-item-contract-and-planning-record-retrospective.md` (2026-12-08, `accepted-with-open-items`).
- Decision: 2026-12-08 — Closed Epic 5 against declared R1–R5, C1/C2/C4, and `Done when` after fresh-context closure verification. Reconciled Story 5.5 wording (A7 / DW-99) in `tickets.toml` and `architecture-works.md` AD-29 while keeping `archive-v6/epics.md` immutable as v6 history. Routed retro Dev items A1–A6 (with A4 implementing the `WorkItemState.AwaitConditions` snapshot-rehydration fix for DW-96) to standalone backlog story `_bmad-output/backlog/story-harden-epic-5-recovery-lifecycle-and-governance-follow-ups.md`.

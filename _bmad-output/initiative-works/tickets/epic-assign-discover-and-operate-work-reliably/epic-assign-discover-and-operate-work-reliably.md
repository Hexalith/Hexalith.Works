---
type: epic
title: Assign, Discover, and Operate Work Reliably
parent: initiative-works
status: done
refined: true
covers:
- R17
- R18
- R19
- R20
- R24
- R25
sources:
- _bmad-output/initiative-works/prd-works-2026-06-14/prd-works-2026-06-14.md
- _bmad-output/initiative-works/archive-v6/epics.md
companions:
- _bmad-output/initiative-works/architecture-works/architecture-works.md
after:
- epic-create-and-integrate-a-tenant-safe-work-kernel
- epic-advance-work-through-a-trustworthy-lifecycle
- epic-coordinate-durable-work-trees-and-sagas
---

# Assign, Discover, and Operate Work Reliably

## Description

Executors and operators can bind, claim, query, dispatch, recover, and observe work through tenant-safe runtime paths with deterministic outcomes.

## Outcome

Executors and operators can bind, claim, query, dispatch, recover, and observe work through tenant-safe runtime paths with deterministic outcomes.

## Requirements

- R1 (parent R17): A Work Item can be bound to an Executor and moved to a different Executor regardless of executor kind. `Assign`/reassign is the operation before work starts; the dedicated `Handoff` act is its auditable active-work counterpart. Forward acceptance: Epic 4 - Bind, reassign, and hand off every executor kind through one uniform binding.
- R2 (parent R18): A Work Item can be pushed (assigned to a specific Executor) or pulled (placed in a shared queue and claimed), and can move between modes. Forward acceptance: Epic 4 - Support push/pull assignment and single-winner Claim behavior.
- R3 (parent R19): The Executor Binding carries an AuthorityLevel describing what the Executor may do; v1 stores it as part of the contract without branching on its value. v1 nevertheless enforces the actor-to-binding and trusted-origin relationships in §9. Forward acceptance: Epic 4 - Carry AuthorityLevel while enforcing tenant, responsibility, and trusted-origin relationships.
- R4 (parent R20): The system exposes a read-side query returning a tenant's claimable/assigned Work Items ordered by Priority then Due Date, in two views: **an Executor's next work** and **the tenant's coordination view**. *(Consumer named 2026-09-08.)* Forward acceptance: Epic 4 - Expose authorized Executor/coordinator "what's next" views with deterministic ordering.
- R5 (parent R24): Works exposes the canonical EventStore domain-service host, and a platform-owned Aspire AppHost composes Works with EventStore and shared infrastructure for local manual and automated testing. *(Amended 2026-09-05: was "Run the kernel under an Aspire host" owned by Works — sprint-change-proposal-2026-09-05 §4.1.)* Forward acceptance: Epic 4 - Exercise the Works domain service through the platform-owned Aspire topology.
- R6 (parent R25): The kernel is exercisable through its command/event pipeline in automated tests without production adapters. Forward acceptance: Epic 4 - Prove command/event outcomes through pure and boundary-appropriate automated tests.

## Constraints

- C1 (PRD §10): Keep Works domain-centric. Use the EventStore domain-service SDK and Platform-owned hosting, with no Works-owned AppHost, direct Dapr integration, or duplicated sibling capability.
- C2 (PRD §§4, 8, 10): Maintain tenant isolation, authenticated actor provenance, historical replay, stable discriminators, and compatible durable contracts.
- C4 (PRD §§9–11): Verify traceable behavior through focused kernel, architectural, and persisted runtime gates.

## Done when

Uniform binding and Claim, authorized queue order, reminder/process recovery, and a demonstrated Platform boundary and rollback.

## Boundaries

This epic owns its mapped Works coordination requirements. Historical scope and verification stay with the original build plans.

## References

- parent — `_bmad-output/initiative-works/initiative-works.md`, Requirements
- historical story and forward-coverage source — `_bmad-output/initiative-works/archive-v6/epics.md`
- path-bound proof packets — `_bmad-output/implementation-artifacts/evidence`
- pre-cutover record — `_bmad-output/initiative-works/tickets/epic-assign-discover-and-operate-work-reliably/evidence-notes/story-4-9-pre-cutover-evidence.md`

## Notes

- Preserve original build acceptance as historical evidence. Parent requirements describe the forward target, not a retroactive acceptance test.
- Retrospective: `_bmad-output/initiative-works/tickets/epic-assign-discover-and-operate-work-reliably/epic-assign-discover-and-operate-work-reliably-retrospective.md`
- Decision: 2026-12-08 — Close Epic 4 as `accepted-with-open-items` for the delivered Development scope. The [retrospective](epic-assign-discover-and-operate-work-reliably-retrospective.md) covers Stories 4.7–4.16 and preserves 4.1–4.6. Binding and Claim, qualified delegated queue serving, durable recovery, and Platform cutover and fleet rollback were demonstrated. Closure does not waive the open caller-authority gap, prove live coordinator admission or gateway Abort, or qualify production. The [initiative decision](../../initiative-works.md#completion-decision-for-2026-12-08) retains the forward requirements.

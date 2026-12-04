---
type: epic
title: Create and Integrate a Tenant-Safe Work Kernel
parent: initiative-works
status: done
refined: true
covers:
- R1
- R2
- R21
- R22
- R23
sources:
- _bmad-output/initiative-works/prd-works-2026-06-14/prd-works-2026-06-14.md
- _bmad-output/initiative-works/archive-v6/epics.md
companions:
- _bmad-output/initiative-works/architecture-works/architecture-works.md
---

# Create and Integrate a Tenant-Safe Work Kernel

## Description

Builders can create tenant-scoped Work Items, reference sibling-owned data safely, and integrate through stable domain boundaries without custom infrastructure.

## Outcome

Builders can create tenant-scoped Work Items, reference sibling-owned data safely, and integrate through stable domain boundaries without custom infrastructure.

## Requirements

- R1 (parent R1): A builder or Executor can create a root Work Item with at minimum an Obligation description and a Tenant context, optionally supplying an initial Estimated effort (+Unit), Schedule, and Executor Binding. Ordinary creation cannot supply a parent reference; child creation is an origin-restricted Reactor act under FR-16. Forward acceptance: Epic 1 - Create a tenant-scoped root Work Item through the stable kernel contract.
- R2 (parent R2): A Work Item holds a human-readable Obligation description and an optional reference to an Expectation resolved via the `IExpectationResolver` port. Forward acceptance: Epic 1 - Carry a bounded Obligation and resolve an optional Expectation reference; Epic 5 owns the undelivered admission-bound compatibility delta.
- R3 (parent R21): Identities, dialogue, persistence, isolation, and IDs are Reference Value Objects resolved on demand from the owning module. Forward acceptance: Epic 1 - Reference sibling-owned identity, Conversation, persistence, tenant, and ID data without copying it.
- R4 (parent R22): The domain depends on `IExpectationResolver` and `IExecutorRouter` as ports, with a no-LLM `IExpectationResolver` implementation shipped in v1. Forward acceptance: Epic 1 - Expose expectation and routing ports while keeping deferred concerns outside the domain.
- R5 (parent R23): v1 includes a written owns-vs-references boundary decision record as a tracked artifact. Forward acceptance: Epic 1 - Track the owns-versus-references boundary decision record.

## Constraints

- C1 (PRD §10): Keep Works domain-centric. Use the EventStore domain-service SDK and Platform-owned hosting, with no Works-owned AppHost, direct Dapr integration, or duplicated sibling capability.
- C2 (PRD §§4, 8, 10): Maintain tenant isolation, authenticated actor provenance, historical replay, stable discriminators, and compatible durable contracts.

## Done when

Tenant-scoped creation, external links by reference, and domain boundaries with verified ports and compatibility.

## Boundaries

This epic owns its mapped Works coordination requirements. Historical scope and verification stay with the original build plans.

## References

- parent — `_bmad-output/initiative-works/initiative-works.md`, Requirements
- historical story and forward-coverage source — `_bmad-output/initiative-works/archive-v6/epics.md`

## Notes

- Preserve original build acceptance as historical evidence. Parent requirements describe the forward target, not a retroactive acceptance test.
- Retrospective: `_bmad-output/initiative-works/tickets/epic-create-and-integrate-a-tenant-safe-work-kernel/epic-create-and-integrate-a-tenant-safe-work-kernel-retrospective.md`

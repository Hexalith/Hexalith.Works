---
id: 3
type: story
title: Recover Attachment and the Exact Child Wait
parent: epic-authoritative-work-trees-and-child-recovery
covers: ["E06-REQ-08", "E06-REQ-09", "E06-REQ-10", "E06-REQ-11"]
invariants: ["INV-1", "INV-2", "INV-3"]
after: [2, "3.5"]
context: ["_bmad-output/initiative-works/architecture-works/architecture-works.md", "_bmad-output/initiative-works/prd-works-2026-06-14/prd-works-2026-06-14.md", "docs/sdk-reminder-process-adoption.md", "docs/work-roll-up-projection.md", "docs/platform-hosting-cutover.md"]
refined: true
hitl: false
risk: high
---

# Recover Attachment and the Exact Child Wait

## Description

The attachment path from 6.1 and resolver from 6.2 recover across restart and replay, including when a child completes before its parent waits. A stale effect cannot clear a later wait for that child.

The base InProgress installation is proven by 6.1.

## Requirements

- **E06-REQ-08 — Wait choice:** WHEN post-attachment bookkeeping requests suspension, the parent shall install the child condition according to its current status.
- **E06-REQ-08 — Preserved conditions:** IF the reserved suspension flag is clear, THEN bookkeeping shall preserve parent Status and waits.
- **E06-REQ-09 — Durable reconciliation:** WHEN completion or wait installation arrives first, the Reactor shall retain its evidence for the matching occurrence.
- **E06-REQ-09 — Obsolete receipt:** IF a trusted Resume refers to a consumed or superseded wait installation, THEN the target shall record an obsolete no-op.
- **E06-REQ-10 — Replay:** WHEN interrupted delivery restarts, the Reactor shall reuse durable attachment and Resume identities.
- **E06-REQ-11 — Cutover proof:** IF tenant topology equivalence is unproven, THEN Works shall prevent concurrent registry-backed writes.

## Invariants & Boundaries

Binding invariants — INV-1 sole topology authority, INV-2 Attached-only topology, INV-3 durable effects.

## Verification

| Case | Expected persisted result |
| --- | --- |
| Restart after parent admission, reservation, Creating authorization, committed child Create, EdgeAttached, or parent bookkeeping or target receipt before acknowledgement. Redeliver and replay the original actions. | One logical child creation, one Attached edge and one parent ChildSpawned survive. Temporary states never become topology facts. A duplicate cannot add a second condition or change its occurrence. |
| Attach to InProgress or already Suspended with the flag set, with the flag clear, and after termination. Include an existing ordered collection with duplicate members. | InProgress suspends on the child. Suspended appends an absent child condition once without disturbing prior members, duplicates or order. The added condition gets its own installation occurrence. A no-op keeps the original occurrence. Flag-clear and terminal cases preserve Status and waits. |
| Deliver child completion before wait and wait before child completion. Reorder completed/reopened/completed child history and lose the response after a target commit. | Reconciliation verifies ordered child history and freezes the earliest matching completion envelope plus exact effect payload before first send. Identity is tied to tenant, parent, installation envelope sequence and canonical kind/key, using the installation message ID for causation and stable per-installation child ordinals. Exactly one effective WorkItemResumed clears the wait collection when still eligible. Retry returns the stored disposition. |
| Delay the first child Resume until another trigger wins and the parent reinstalls a wait for the same child. Restart before retry. Include a parent that instead became terminal. | The first committed matching trigger wins. The old installation records an obsolete no-op where consumed or superseded. Its replay returns the same receipt and cannot clear the new wait or change terminal status. A later installation has its own effect identity. Ordinary Resume rules stay unchanged. |
| Interrupt at stream-page or checkpoint boundaries. Provide missing, malformed, or conflicting state-affecting evidence. | No accepted event is skipped. Read the next page from the last returned envelope sequence as an exclusive bound. Unresolved work is retried or durably quarantined and degrades readiness; acknowledgement follows durable outcome, checkpoint or quarantine capture. |
| Compare migrated same-tenant legacy trees with the Registry read model across recovery, cascade, Roll-Up topology, rebuild and repair, including restart. Try a Reserved, Creating, mismatched or unproven legacy edge. | One Works topology reader resolves exact-token ancestry, paged Attached descendants and attachment lookup. An unready edge is not acknowledged as Attached. Historical evidence requires explicit per-tenant migration, not inference. Keep competing writers disabled for tenants without equivalence. After the synthetic tenant qualifies, enable competing writers and repeat the one-winner check. Retain readers on rollback while new bytes exist. Demonstrate the same Attached result on replay. |


Verify: Run completion and wait in both orders across restart. First deliver the stale Resume after same-key reinstall, then replay its receipt after restart. Verify tenant writers stay off without equivalence proof.

## References

- parent — ../epic-authoritative-work-trees-and-child-recovery.md, Requirements
- architecture — _bmad-output/initiative-works/architecture-works/architecture-works.md (AD-21, AD-26, AD-27)
- product — _bmad-output/initiative-works/prd-works-2026-06-14/prd-works-2026-06-14.md (FR-1, FR-5, FR-10, FR-12–FR-16, FR-26)

## Notes

- High risk — a key-only comparison can resume the wrong wait after reinstall. Also run a synthetic restore with the source below the supported receipt retention floor and verify fail-closed behavior.
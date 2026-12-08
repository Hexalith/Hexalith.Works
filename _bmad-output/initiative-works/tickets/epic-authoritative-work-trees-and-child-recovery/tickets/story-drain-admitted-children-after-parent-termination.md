---
id: 2
type: story
title: Drain Admitted Children After Parent Termination
parent: epic-authoritative-work-trees-and-child-recovery
covers: ["E06-REQ-05", "E06-REQ-06", "E06-REQ-07", "E06-REQ-13"]
invariants: ["INV-1", "INV-2", "INV-3"]
after: [1, "3.6"]
context: ["_bmad-output/initiative-works/architecture-works/architecture-works.md", "_bmad-output/initiative-works/prd-works-2026-06-14/prd-works-2026-06-14.md", "docs/sdk-reminder-process-adoption.md", "docs/lifecycle-transition-matrix.md", "docs/work-tree-shape-guard.md"]
refined: true
hitl: false
risk: high
---

# Drain Admitted Children After Parent Termination

## Description

Using the committed edges from 6.1, a cancelling or expiring parent settles prior child admissions even if they are still in transit. Later requests cannot start child work.

## Requirements

- **E06-REQ-05 — Serialized cutoff:** IF a new request reaches a terminal parent, THEN the parent shall refuse admission.
- **E06-REQ-06 — Pending admission:** WHEN Cancel or Expire commits, the Reactor shall track every prior admission, including admissions not yet delivered to the Registry.
- **E06-REQ-06 — Late attachment:** WHEN attachment arrives after Cancel or Expire, the Reactor shall durably schedule matching child termination before acknowledging bookkeeping.
- **E06-REQ-06 — Reopened descendant:** WHEN a previously skipped descendant reopens, the Reactor shall reconcile it with the attached ancestor's committed termination.
- **E06-REQ-07 — Creating fence:** IF a reservation is Creating, THEN the Registry shall retain its fence through timeout.
- **E06-REQ-07 — Released fence:** IF a delayed saga leg presents a Released token, THEN the Registry path shall refuse it without changing topology.
- **E06-REQ-13 — Cascade topology:** WHEN the Reactor resolves a cascade target, the Reactor shall use the exact Attached Registry relationship.

## Invariants & Boundaries

Binding invariants — INV-1 sole topology authority, INV-2 Attached-only topology, INV-3 durable effects.

## Verification

For each ordering use the 6.1 path, stop and restart the host across the parent/Registry append boundaries, and use recorded acknowledgement or persisted disposition to check closure.

| Case | Expected persisted result |
| --- | --- |
| Commit Cancel or Expire before a fresh admission. Separately attempt suspension-request admission outside InProgress or Suspended. | Fresh request is refused with no reservation, child or wait. Exact replay of an earlier request still returns its original result, not a fresh admission. |
| Admit first, hold the request in transit, terminate the parent, restart, then deliver. Repeat with a Reserved or Creating request at termination. | Every admission remains discoverable. Refused or Released requests contribute no edge. If a valid child attaches, bookkeeping records it once without changing terminal status or adding a wait. For Cancel or Expire, the matching durable cascade is recorded before bookkeeping acknowledgement. |
| Attach after termination with an active child and an already-terminal descendant. Interrupt during the cascade. | The first consumer of the shared Registry topology reader sees only exact Attached descendants, including late attachments. Reserved, Creating and mismatched edges never become cascade targets. The active subtree converges to the matching termination; already-terminal descendants retain status. Closure is recorded only after admitted requests settle and active Attached descendants terminate. Progress recorded before the cascade remains in history. |
| Reopen a progress-completed descendant previously skipped by cascade, then restart and replay the reopen and original cascade. | Correction/reopen facts survive; a new occurrence-specific effect recascades it once. A prior receipt cannot discharge the new occurrence. |
| Release before authorization and redeliver late legs. Time out a Creating reservation, then test audited repair with exact child evidence or a proven permanent conflict. | Released remains final. Creating never timeout-releases or makes a new reservation possible for that token. Quarantine preserves its fence, is discoverable and degrades readiness until verified attachment or audited orphan disposition. |
| Explore a late attachment against another terminal parent status. | Bookkeeping keeps the Attached edge and the terminal state; no wait or Cancel/Expire cascade is invented. |


Verify: Pause between parent admission and the Registry turn, commit Cancel or Expire, then restart. Repeat with termination first and inspect the persisted closure in both orders.

## References

- parent — ../epic-authoritative-work-trees-and-child-recovery.md, Requirements
- architecture — _bmad-output/initiative-works/architecture-works/architecture-works.md (AD-21, AD-26, AD-27)
- product — _bmad-output/initiative-works/prd-works-2026-06-14/prd-works-2026-06-14.md (FR-1, FR-5, FR-10, FR-12–FR-16, FR-26)

## Notes

- High risk — omission at the cutoff can strand a live descendant under a terminal parent. Also restore a fixture where a pending admission and a previously scheduled cascade coexist.
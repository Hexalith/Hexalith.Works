---
id: 1
type: story
title: Harden Epic 5 Recovery, Lifecycle, and Governance Follow-Ups
okrs: []
invariants: []
context:
- _bmad-output/initiative-works/tickets/epic-stabilize-the-work-item-contract-and-planning-record/epic-stabilize-the-work-item-contract-and-planning-record-retrospective.md
- _bmad-output/initiative-works/deferred-work.md
- docs/development-assurance.md
- docs/operations/re-estimate-overrun-migration.md
- docs/sdk-reminder-process-adoption.md
- docs/decisions/adr-works-1536kib-process-envelope-budget-default.md
after: []
refined: true
hitl: false
risk: medium
---

# Harden Epic 5 Recovery, Lifecycle, and Governance Follow-Ups

## Description

Close the six confirmed Dev remediation items (A1–A6) from Epic 5's retrospective so snapshot-only `Suspended` recovery preserves await conditions, delegated expiry identity mismatches name `ExpireWorkItem`, and recovery, lifecycle, logging, and assurance guards enforce current contracts.

## Requirements

- **REQ-01 — Recovery options DI binding (A1):** WHEN recovery profile tests bind process options, the test harness shall resolve registered DI configuration validating Works' 1.5 MiB default event budget.
- **REQ-02 — Lifecycle matrix command discovery (A2):** WHEN the lifecycle matrix architecture test runs, the test shall derive expected durable commands from the Contracts assembly rather than a hardcoded list.
- **REQ-03 — Aggregate handler command reconciliation (A2):** IF a concrete durable command exists outside the aggregate handler map, THEN the lifecycle matrix architecture test shall fail.
- **REQ-04 — Development assurance version pin (A3):** WHEN maintainers read development assurance documentation, the document shall defer `PolymorphicSerializations` version pins to the source manifest rather than duplicating stale pins.
- **REQ-05 — Snapshot-only await preservation (A4 / DW-96):** WHEN a suspended Work Item rehydrates solely from a snapshot, the state model shall preserve all pending await conditions in submitted order including duplicates.
- **REQ-06 — Snapshot-only resume acceptance (A4 / DW-96):** WHEN a valid resume arrives after snapshot-only activation of a suspended Work Item, the aggregate shall accept the matching await condition.
- **REQ-07 — Snapshot recovery doc alignment (A4 / DW-96):** WHEN snapshot-only await preservation lands, the reminder-process adoption guide shall replace the resolved `DW-96` getter-only caveat with the verified snapshot behavior.
- **REQ-08 — Forbidden log placeholder parsing (A5 / DW-93):** IF source code logs a destructured forbidden payload placeholder such as `{@Payload}` or `{$Command}`, THEN the runtime governance test shall fail.
- **REQ-09 — Multiline raw-string placeholder detection (A5):** WHEN source code logs forbidden placeholders in a valid multiline C# raw string literal, the runtime governance test shall detect them.
- **REQ-10 — Generic logger interpolation guard (A5):** IF source code interpolates strings into generic logger or scope calls, THEN the runtime governance test shall fail.
- **REQ-11 — Per-handler act-note guard (A5):** WHEN the act-note governance test runs, the test shall verify act-note validation inside every note-bearing aggregate command handler.
- **REQ-12 — Act-note rejection replay parity (A5):** WHEN the act-note governance test runs, the test shall verify replaying each emitted act-note rejection event leaves aggregate `Sequence` unchanged.
- **REQ-13 — Delegated expiry identity error naming (A6):** IF a delegated cascade expiry carries mismatched aggregate identity, THEN the aggregate shall report `ExpireWorkItem` in the identity mismatch error.

## Invariants & Boundaries

- Binding invariants: Preserve Works kernel purity, additive durable wire-shape compatibility, zero frozen golden-corpus mutations, and Release `-warnaserror` test gates.
- Must not change: Durable JSON wire shape of `WorkItemState`, frozen schema-evolution golden files, or the 40-entry durable contract catalog.

## Verification

| Case / ID | Input / Condition | Expected Observable Output | Check Method |
| --- | --- | --- | --- |
| REQ-01 | Recovery profile test resolves process options via DI | Configured `MaxEventBytes` equals 1.5 MiB default (`1536 * 1024`), blank overrides preserve Works defaults, and unsafe non-blank values fail validation | Integration test |
| REQ-02, REQ-03 | Lifecycle matrix architecture test reflects over Contracts | Expected command set matches assembly-derived durable commands; unmapped command fails | Architecture test |
| REQ-04 | Inspect `docs/development-assurance.md` against `tools/source-debug-dependencies.json` | No stale `2.0.5` pin contradicts active `2.0.6` manifest; prose defers to the source manifest | Document review |
| REQ-05, REQ-06, REQ-07 | Rehydrate `Suspended` item from snapshot alone (including duplicate await conditions) and dispatch matching `ResumeWorkItem` | `AwaitConditions` survives snapshot-only rehydration in submitted order with duplicates intact, `ResumeWorkItem` transitions to `InProgress`, and `docs/sdk-reminder-process-adoption.md` reflects resolved `DW-96` | Unit / integration test & doc review |
| REQ-08, REQ-09, REQ-10 | Run runtime governance tests with destructured placeholder, valid multiline C# raw-string literal, and generic interpolated log fixtures | Destructured, multiline raw-string, and generic interpolated fixtures trigger guard failures | Architecture test |
| REQ-11, REQ-12 | Run act-note governance test across every note-bearing command handler | Every handler enforces act-note validation and replaying each rejection event leaves `Sequence` unchanged | Architecture test |
| REQ-13 | Invoke delegated cascade expiry with mismatched tenant or aggregate ID | Exception message names `ExpireWorkItem`, not `LinkConversation` | Unit test |

Verify: Build `Hexalith.Works.slnx` in Release (`-warnaserror -m:1`), run `Hexalith.Works.UnitTests`, `Hexalith.Works.ArchitectureTests`, and the affected `Hexalith.Works.IntegrationTests` classes with zero failures or skips, and confirm `DW-93` and `DW-96` are marked done in `_bmad-output/initiative-works/deferred-work.md`.

## References

- retrospective — `_bmad-output/initiative-works/tickets/epic-stabilize-the-work-item-contract-and-planning-record/epic-stabilize-the-work-item-contract-and-planning-record-retrospective.md`, Findings F1–F6 and Action items A1–A6
- deferred work — `_bmad-output/initiative-works/deferred-work.md`, DW-93, DW-96, DW-98
- adr — `docs/decisions/adr-works-1536kib-process-envelope-budget-default.md`, Set the Works Process Recovery Envelope Budget Default to 1.5 MiB
- docs — `docs/development-assurance.md`, Development verification boundaries
- docs — `docs/operations/re-estimate-overrun-migration.md`, Step 3
- docs — `docs/sdk-reminder-process-adoption.md`, Obligation snapshot recovery on re-upgrade

## Notes

- Decision: 2026-12-08 — User confirmed bundling Epic 5 retro items A1–A6 into one standalone backlog story and implementing the real `WorkItemState.AwaitConditions` snapshot-rehydration fix (`private set` preserving submitted order including duplicates per AD-13 + snapshot-only replay test) for A4 / `DW-96` rather than a runbook-only warning.
- Risk rationale (`medium`): A4 modifies `WorkItemState` rehydration in `Contracts` and A6 modifies identity-mismatch reporting in `WorkItemAggregate`; wire compatibility and snapshot round-trips must stay backward-compatible.
- Source pointers from Epic 5 retro (for builder orientation):
  - A1: `tests/Hexalith.Works.IntegrationTests/WorksSdkRecoveryProfileTests.cs` (`BindProcess`) vs `src/Hexalith.Works/Runtime/WorksRecoveryExtensions.cs`
  - A2: `tests/Hexalith.Works.ArchitectureTests/FitnessTests/LifecycleTransitionMatrixDocTests.cs` vs `tests/Shared/DurableContractDiscovery.cs` (pairs with `DW-98`)
  - A3: `docs/development-assurance.md` vs `tools/source-debug-dependencies.json`
  - A4: `src/Hexalith.Works.Contracts/State/WorkItemState.cs` (`AwaitConditions`), `docs/operations/re-estimate-overrun-migration.md`, and `docs/sdk-reminder-process-adoption.md`
  - A5: `tests/Hexalith.Works.ArchitectureTests/FitnessTests/RuntimeAdapterGovernanceTests.cs` (closes `DW-93`)
  - A6: `src/Hexalith.Works.Server/Aggregates/WorkItemAggregate.cs` (`HandleDelegatedCascadeExpiry` / `EnsureEstablishedIdentityMatches`)

---
title: 'Derive Durable Catalog Completeness from Contracts'
type: 'chore'
created: '2026-12-03'
status: 'done'
route: 'oneshot'
review_loop_iteration: 0
context: []
---

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

**Problem:** A hand-maintained sample catalog and count can omit a new durable contract without requiring compatibility evidence. Stale or orphaned fixtures and registrations can also hide drift.

**Approach:** Derive nonempty command, success-event, and rejection inventories from the built Works Contracts assembly, classifying rejections once. Require one representative catalog sample and one unique v1 discriminator per contract. Compare independently with registrations and source/copied fixtures in both directions. Require historical Web-reader and exact EventPersister goldens for events and rejections. Exercise the concrete writer and shared tolerant reader for every command sample and enforce the exact command corpus where policy requires it (currently LinkConversation). Prove the same gates refuse missing and orphaned evidence. Preserve existing discriminator values, golden bytes, and replay coverage. Change no production contracts or producers.

</frozen-after-approval>

## Implementation Notes

- The compatibility universe is reflected from the Works Contracts assembly. EventStore interfaces identify success and rejection events, and the original polymorphic decoration identifies non-event command contracts. The gate compares this set with samples, Works-only DI mappers, the runtime resolver, and the required corpus membership.
- All commands exercise representative concrete writer and shared reader forms. Only LinkConversation currently requires an exact command-payload fixture. The independent embedded v1 wire-identity baseline freezes existing contract names and discriminators. No production code, existing golden payload, or dependency checkout changed.
- Full Debug integration exposed a separate recovery-diagnostics fixture with a noncanonical process-catalog cursor. Replaced that synthetic value with `ProcessSource.CatalogKey` so the pinned EventStore validator can read it. Existing privacy and diagnostic assertions are unchanged.
- All 247 focused Debug checks passed with no skips, including the missing-type evidence, stale-copy, command dispatch, and recovery-diagnostics controls. An external-output run passed all 41 schema-evolution checks with `WORKS_GOLDEN_SOURCE_ROOT` pointing to the checkout.
- Debug solution build passed with no errors and 18 existing Aspire obsolescence warnings. Default Debug project runs passed with 860 unit, 477 architecture, 3 property, and 1,642 integration tests. The runner did not execute 24 explicit integration tests. Git confirmed that production source and existing JSON fixtures are unchanged. No staged changes, commit, push, or Builds checkout update.

## Review Triage Log

- Medium, patched. Matching names no longer hide stale copied bytes. The corpus compares each source file with its copied bytes and tests the stale-copy case.
- Medium, patched. A historical success fixture must carry a nonempty aggregate ID and positive ordinal. Existing assertions for historical field values remain intact.
- Medium, patched. An embedded baseline independently pins the existing fully qualified contract names and registered discriminator values.
- Medium, patched. Decorated non-event contracts are discovered across the entire assembly, not by namespace.
- Medium, patched. A separate assembly supplies a newly decorated fixture type to the same discovery and coverage logic. It fails for the named missing sample.
- Medium, patched. Integration and architecture checks no longer require manually maintained catalog totals. The separate runtime and scaffold restrictions remain focused on their actual boundaries.
- Medium, patched. External test binaries can use `WORKS_GOLDEN_SOURCE_ROOT` to locate source when the runner changes its working directory. Conflicting checkouts still fail closed.
- Medium, patched. Command tests check casing and unknown fields recursively through nested objects and array items.

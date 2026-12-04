---
title: 'Close Story 5.4 durable catalog review findings'
type: 'bugfix'
created: '2026-12-03'
status: 'done'
route: 'oneshot'
review_loop_iteration: 0
context: []
---

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

## Intent

**Problem:** Story 5.4 derives compatibility membership from Contracts, but adjacent coverage still uses fixed counts, namespace or source-text checks, and insufficient negative controls. The Builds checkout was not at its checked-in revision.

**Approach:** Close all eight documented review findings. Use the same compiled-type rules for durable command shape, note/obligation policy enrollment, and integration completeness. Reflect the four non-contract assemblies to enforce the durable boundary. Drive integration coverage from reflected membership and validate the golden source override and negative controls. Preserve production code, existing v1 discriminator strings and golden bytes, and the tracked Builds gitlink.

</frozen-after-approval>

## Implementation Notes

- Restored the Builds checkout to the revision already recorded in both `HEAD` and `origin/main`. The gitlink is unchanged.
- Architecture and integration checks share compiled-type discovery. The four non-contract assemblies are loaded without starting the host. Replay, recovery, projection admission, and compatibility tests select samples and fixtures from reflected categories.
- Negative controls exercise undecorated commands and event markers, single classification, missing and orphaned types, duplicate or invalid discriminators, empty inventories, invalid checkout overrides, and missing source or copied files.

- The Debug solution built with no errors and 18 existing Aspire obsolescence warnings. All 477 architecture tests passed with the standard restore layout. The default runs passed 1,659 integration, 860 unit, and 3 property tests. The runner did not execute 24 explicit integration tests.
- All 149 focused checks passed. Another 47 schema-evolution checks passed from an external binary directory with `WORKS_GOLDEN_SOURCE_ROOT` pointing to the checkout. Git verified that production sources, frozen v1 discriminator identities, and existing fixtures are unchanged.

## Review Triage Log

- Medium, patched. The non-contract reflection boundary rejects both declared wire attributes and undecorated concrete durable payloads.
- Medium, patched. New fixture types use the same category composition and sample-indexing path as Works Contracts. The test verifies exactly one category before asserting the named missing entry.
- Medium, patched. The success and rejection fixtures are deliberately undecorated, so their event interfaces alone must drive discovery.
- Medium, patched. A subprocess exercises the real environment lookup, and the override must name a checkout that contains the requested corpus.
- Low, rejected. Distinct directory aliases of one checkout can still be refused. The existing fail-closed behavior applies only when both aliases are supplied by the runner or override. Resolving directory links throughout each path is separate from rejecting an invalid override.
- Medium, deferred. The pre-existing projection omitted-scalar test still needs a per-type scalar inventory. Derived event iteration closes the membership gap, but by itself does not infer a future event's required non-ordinal scalar fields.
- Medium, patched. Recovery tests require a creation-specific diagnostic, then replay each sample after valid creation to prove that the sample itself was admissible.
- Medium, addressed in the story and sprint records. The review findings and evidence are recorded against this follow-up rather than the earlier implementation run.

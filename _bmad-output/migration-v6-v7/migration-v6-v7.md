---
type: migration
title: Migrate Hexalith.Works planning and tickets from Method v6 to v7
status: done
created: 2026-12-04
---

# Method v6 → v7 migration plan for Hexalith.Works

## Decision and scope

- Confirmed by the user on 2026-12-04: carry stories 4.9 and 5.5 into v7 as `in-progress`, with their acceptance criteria, build history, review findings, and baseline evidence. Do not finish them in v6 or change their status as part of this migration.
- Approved on 2026-12-04: use the configured `planning-artifacts/` and `implementation-artifacts/` under `_bmad-output/`. No other source was identified. Keep `_bmad-output/` in this repository and create one `initiative-works` for the one Works PRD. Do not create a repository or workspace or change a submodule.
- Approved: retain every architecture version and planning run. Keep unnumbered standalone specs as direct build input at their current paths. There are no unstarted numbered stories to fold and no separate prerelease spec folder to convert.
- Approved exception: keep `implementation-artifacts/evidence/` as a read-only historical path, and link to it from the initiative and Epic 4. Its verification manifests and engineering documentation cite the existing paths. Moving those packets would break citations and could invalidate checks over the retained artifacts. This keeps 10,102 evidence files (9,129 tracked) byte-for-byte at their original paths. Ordinary test summaries and loose story-specific evidence are still placed with their owners.
- The BMad Method installation is already 7.2.0. The v6 → v7 artifact migration applies because there is an `epics.md` and a `sprint-status.yaml` and no v7 initiative. The separate v7 preview migration does not match. The new ticket tree already uses `tickets/` at both levels.
- Verified backup: `.v6-v7-migration-backup-20261204-1950/`. Recursive content comparisons of `_bmad/` and `_bmad-output/` both passed, and the backup ignores itself in Git. The backup will not be staged or committed.

## Target and placement

All paths in this section are relative to `_bmad-output/` unless otherwise noted.

| Source | Destination or disposition |
| --- | --- |
| `planning-artifacts/` (114 files) | `initiative-works/`. Preserve the source folders and their companions as units, except for the entry point renames below. |
| `planning-artifacts/prds/prd-works-2026-06-14/` | `initiative-works/prd-works-2026-06-14/`, with `prd.md` renamed to `prd-works-2026-06-14.md`. |
| `planning-artifacts/briefs/brief-works-2026-06-14/` | `initiative-works/brief-works-2026-06-14/`, with `brief.md` renamed to `brief-works-2026-06-14.md`. |
| `planning-artifacts/architecture.md` | `initiative-works/architecture-works/architecture-works.md`. This is the flat decision spine cited by the PRD. |
| `planning-artifacts/architecture/architecture-works-2026-09-06/` and `architecture-works-2026-09-08/` | Directly under the initiative, keeping both folder names. Rename each `ARCHITECTURE-SPINE.md` to match its folder. |
| `planning-artifacts/architecture-validation-2026-*` | Preserve each complete run under the initiative. Add a same-named router where the run has no unique main file. |
| `planning-artifacts/ux-designs/ux-works-2026-06-14/` | `initiative-works/ux-works-2026-06-14/`. Keep `DESIGN.md`, `EXPERIENCE.md`, and companions. Add `ux-works-2026-06-14.md` as a router. |
| Flat sprint change proposals and implementation-readiness documents | One same-stem folder per file under the initiative. Keep each main filename and all dated versions. |
| `brainstorming/brainstorming-session-2026-06-14-0910.md` | Move under the initiative in its own same-stem folder. The PRD cites it as a source. |
| `planning-artifacts/epics.md`, `implementation-artifacts/sprint-status.yaml`, `implementation-artifacts/epic-*-context.md` | Move verbatim into `initiative-works/archive-v6/`. |
| Numbered implementation records | One plan per numbered story, in its epic’s `tickets/` directory. When there are multiple records, keep the highest numeric suffix or latest source commit as primary, fold prior criteria and history under `Prior builds`, and archive the superseded source files verbatim in `archive-v6/`. This retains the route catalog and reserved-tenant prerequisite work without creating duplicate story IDs. |
| Four numbered epic retrospectives | Place one historical report directly under each owning epic as `<epic-slug>-retrospective.md`. Preserve findings and only assert acceptance verdicts that are evidenced. |
| `implementation-artifacts/deferred-work.md` | Move verbatim to `initiative-works/deferred-work.md`. Keep the older `deferred-work-archive.md` in place as historical input. |
| `implementation-artifacts/tests/test-summary.md` | Move into `initiative-works/tests/` unchanged. |
| `implementation-artifacts/story-4-9-{pre-cutover-evidence,route-catalog-design}.md` | Move to the Epic 4 folder. Preserve the records and retarget their live links as necessary. |
| Remaining implementation files | Leave in place as detailed below. |
| `backlog/` and `archive/` | Create both at the store root. Nothing is assigned to them by this plan, so put a `.gitkeep` in each. |

## Ticket and status rules

- Create the initiative envelope `initiative-works/initiative-works.md`, `initiative-works/tickets/tickets.toml`, five epic envelopes in the order below, and a `tickets/tickets.toml` under each epic. Use the existing BMad ticket templates. No extra epic story Markdown files will be generated.
- Initiative requirements trace to the PRD’s numbered clauses and the FR1–FR26 forward coverage map in `epics.md`. Carry source wording from the relevant PRD clause where available, and distinguish forward requirements from historical acceptance. Epic requirements trace to initiative requirement IDs, and each story’s `covers` and verification trace to its epic and original criteria. Preserve build order and declared dependencies without inferring dependencies from that order. The provisional `F1-*` through `F4-*` candidates stay non-executable in the archived epic source.
- Map all 37 authoritative statuses using `sprint-status.yaml` and the numbered records. Its current values supersede the expressly historical baseline view in `epics.md`. Keep 35 `done` and two `in-progress`. Move open or in-progress retro action items into the initiative's Notes with owners and epic numbers. Preserve the source YAML, including closed items.
- Keep each evidenced baseline revision, including a resolvable `baseline_commit` recorded by v6. Disclose missing or unresolvable baselines after verification and never substitute the migration revision. Preserve prior baselines alongside prior build histories.

| Epic | v7 folder under `initiative-works/tickets/` | Status | Proposed done criteria derived from the source |
| --- | --- | --- | --- |
| 1 | `epic-create-and-integrate-a-tenant-safe-work-kernel` | `done` | Tenant-scoped creation, external links by reference, and domain boundaries with verified ports and compatibility. |
| 2 | `epic-advance-work-through-a-trustworthy-lifecycle` | `done` | State transitions and accepted acts replay consistently, with unit-safe progress, re-estimation, scheduling, and terminal outcomes. |
| 3 | `epic-coordinate-durable-work-trees-and-sagas` | `done` | Registry-enforced tree shapes, child attachment, replayable Roll-Up, exactly matched resumes, and durable terminal cascades. |
| 4 | `epic-assign-discover-and-operate-work-reliably` | `in-progress` | Uniform binding and Claim, authorized queue order, reminder/process recovery, and a demonstrated Platform boundary and rollback. |
| 5 | `epic-stabilize-the-work-item-contract-and-planning-record` | `in-progress` | Overflow safety, singular lifecycle authority, bounded obligation and act-note admission with compatible history, and complete catalogs. |

## Configuration and Git

- Set `[core] active_initiative = "initiative-works"` in the ignored personal `_bmad/custom/config.user.toml`, retaining its other settings. Keep `core.output_folder` as configured. This does not select an initiative for anyone else's checkout.
- Set `[modules.core-tools] design_system = "{project-root}/_bmad-output/initiative-works/ux-works-2026-06-14/DESIGN.md"` in `_bmad/custom/config.toml` to override the moved installer-managed path. Leave TEA output paths and other module paths that do not move unchanged.
- Leave installer-managed BMad files and legacy `planning_artifacts` and `implementation_artifacts` settings unchanged. Read-only cleanup found no retired PO customization to remove. The broad `--clean` also removes the legacy installation settings and shims, which are outside this migration's authorized configuration scope.
- Rewrite the live paths affected by this migration within the affected store artifacts. Check project-relative and file-relative paths in frontmatter, prose, links, and configuration. Do not rewrite archived or left-in-place files. Report changed-target references outside the store by file and line, including shared instruction files, without editing them in this migration.
- Approval authorizes local, validated Conventional Commits for the baseline and each non-empty migration step, as called for by the migration. Stage only owned migration paths, prefer an unmodified rename checkpoint for traceable history, and never stage the backup or ignored personal config. Do not push. No branch or dependency changes are part of this plan.

## Verification to record after approval

1. Reconcile every source file against the backup and its exact moved or intentionally retained location.
2. Verify document folders, companion contents, correctly named entry points, and the initiative, backlog, and archive roots.
3. Verify that every dated and numbered version is retained or archived as planned.
4. Run `uv run _bmad/method/scripts/tickets.py --project-root "$PWD" status _bmad-output/initiative-works` and reconcile five epics and 37 stories, including 35 done and two in-progress.
5. Run the ticket `find` check for all 37 plans, verifying joins, absence of duplicate entries, and absence of pulled epic story files.
6. Verify build types, statuses, evidenced baselines and missing-baseline disclosures, and retrospective placement and metadata.
7. Verify each epic and story `covers` points at a real parent requirement, and all requirements in the forward coverage map are covered.
8. Recheck that no eligible prerelease spec folder or migrated `CAP-*` reference remains. Preserve provisional identifiers in the archived evidence.
9. Verify live paths and config. Report pre-existing dead links separately from any migration-caused failures, and list outside-store references for follow-up.
10. Resolve the merged BMad `output_folder` and `active_initiative` values and verify the active ticket tree.
11. Verify the moved design-system override and that unmoved module output paths still resolve as before.
12. Confirm the store remains under the same Git root and no files are tracked by two repositories.
13. Verify the complete backup, that it stayed ignored, and that no commit includes it. Check tracked rename history.
14. Record the approved choices, every verified result, any remaining outside-store references, and the final Git and backup state in this plan.

## Per-story mapping

The v7 entry ID is the original story number within its epic. The plan path is `initiative-works/tickets/<epic-slug>/tickets/<plan file>`. Prior numbered records not chosen as primary are archived by their original names.

| Entry | v6 key | Status | Primary source file | v7 plan file |
| --- | --- | --- | --- | --- |
| 1.1 | `1-1-set-up-initial-project-from-starter-template` | `done` | `1-1-set-up-initial-project-from-starter-template.md` | `story-set-up-initial-project-from-starter-template-plan.md` |
| 1.2 | `1-2-create-a-tenant-scoped-work-item` | `done` | `1-2-create-a-tenant-scoped-work-item.md` | `story-create-a-tenant-scoped-work-item-plan.md` |
| 1.3 | `1-3-reference-sibling-modules-without-copying-data` | `done` | `1-3-reference-sibling-modules-without-copying-data.md` | `story-reference-sibling-modules-without-copying-data-plan.md` |
| 1.4 | `1-4-expose-boundary-ports-and-decision-record` | `done` | `1-4-expose-boundary-ports-and-decision-record.md` | `story-expose-boundary-ports-and-decision-record-plan.md` |
| 1.5 | `1-5-link-a-conversation-after-creation` | `done` | `spec-1-5-link-a-conversation-after-creation.md` | `story-link-a-conversation-after-creation-plan.md` |
| 2.1 | `2-1-define-the-lifecycle-state-machine` | `done` | `2-1-define-the-lifecycle-state-machine.md` | `story-define-the-lifecycle-state-machine-plan.md` |
| 2.2 | `2-2-record-raw-act-events-and-replay-state` | `done` | `2-2-record-raw-act-events-and-replay-state.md` | `story-record-raw-act-events-and-replay-state-plan.md` |
| 2.3 | `2-3-report-progress-with-unit-tagged-burn-down` | `done` | `2-3-report-progress-with-unit-tagged-burn-down.md` | `story-report-progress-with-unit-tagged-burn-down-plan.md` |
| 2.4 | `2-4-re-estimate-and-reschedule-work` | `done` | `2-4-re-estimate-and-reschedule-work.md` | `story-re-estimate-and-reschedule-work-plan.md` |
| 2.5 | `2-5-complete-cancel-reject-and-expire-work` | `done` | `2-5-complete-cancel-reject-and-expire-work.md` | `story-complete-cancel-reject-and-expire-work-plan.md` |
| 3.1 | `3-1-guard-tenant-safe-work-tree-shape` | `done` | `3-1-guard-tenant-safe-work-tree-shape.md` | `story-guard-tenant-safe-work-tree-shape-plan.md` |
| 3.2 | `3-2-spawn-child-work-from-a-parent` | `done` | `3-2-spawn-child-work-from-a-parent.md` | `story-spawn-child-work-from-a-parent-plan.md` |
| 3.3 | `3-3-maintain-recursive-roll-up-with-per-child-sequence` | `done` | `3-3-maintain-recursive-roll-up-with-per-child-sequence.md` | `story-maintain-recursive-roll-up-with-per-child-sequence-plan.md` |
| 3.4 | `3-4-preserve-heterogeneous-unit-subtotals` | `done` | `3-4-preserve-heterogeneous-unit-subtotals.md` | `story-preserve-heterogeneous-unit-subtotals-plan.md` |
| 3.5 | `3-5-suspend-and-resume-on-await-conditions` | `done` | `3-5-suspend-and-resume-on-await-conditions.md` | `story-suspend-and-resume-on-await-conditions-plan.md` |
| 3.6 | `3-6-cascade-terminal-work-through-active-descendants` | `done` | `3-6-cascade-terminal-work-through-active-descendants.md` | `story-cascade-terminal-work-through-active-descendants-plan.md` |
| 4.1 | `4-1-bind-work-to-a-uniform-party-executor` | `done` | `4-1-bind-work-to-a-uniform-party-executor.md` | `story-bind-work-to-a-uniform-party-executor-plan.md` |
| 4.2 | `4-2-assign-reassign-and-hand-off-work` | `done` | `4-2-assign-reassign-and-hand-off-work.md` | `story-assign-reassign-and-hand-off-work-plan.md` |
| 4.3 | `4-3-claim-queued-work-with-single-claim-wins` | `done` | `4-3-claim-queued-work-with-single-claim-wins.md` | `story-claim-queued-work-with-single-claim-wins-plan.md` |
| 4.4 | `4-4-resolve-the-tenant-s-what-s-next-queue` | `done` | `4-4-resolve-the-tenant-s-what-s-next-queue.md` | `story-resolve-the-tenant-s-what-s-next-queue-plan.md` |
| 4.5 | `4-5-prove-the-command-event-pipeline-under-aspire` | `done` | `4-5-prove-the-command-event-pipeline-under-aspire.md` | `story-prove-the-command-event-pipeline-under-aspire-plan.md` |
| 4.6 | `4-6-prove-reminder-and-reactor-recovery` | `done` | `4-6-prove-reminder-and-reactor-recovery.md` | `story-prove-reminder-and-reactor-recovery-plan.md` |
| 4.7 | `4-7-trigger-reactor-translators-from-the-live-event-stream` | `done` | `4-7-trigger-reactor-translators-from-the-live-event-stream.md` | `story-trigger-reactor-translators-from-the-live-event-stream-plan.md` |
| 4.8 | `4-8-register-and-reconcile-date-reminders-durably` | `done` | `spec-4-8-register-and-reconcile-date-reminders-durably-11.md` | `story-register-and-reconcile-date-reminders-durably-plan.md` |
| 4.9 | `4-9-migrate-works-hosting-to-the-platform-boundary` | `in-progress` | `spec-4-9-migrate-works-hosting-to-the-platform-boundary.md` | `story-migrate-works-hosting-to-the-platform-boundary-plan.md` |
| 4.10 | `4-10-publish-eventstore-projection-delivery-and-rebuild-fence` | `done` | `spec-4-10-publish-eventstore-projection-delivery-and-rebuild-fence.md` | `story-publish-eventstore-projection-delivery-and-rebuild-fence-plan.md` |
| 4.11 | `4-11-publish-eventstore-typed-reminder-reconciliation` | `done` | `spec-4-11-publish-eventstore-typed-reminder-reconciliation.md` | `story-publish-eventstore-typed-reminder-reconciliation-plan.md` |
| 4.12 | `4-12-publish-eventstore-checkpointed-process-and-recovery-runtime` | `done` | `spec-4-12-publish-eventstore-checkpointed-process-and-recovery-runtime.md` | `story-publish-eventstore-checkpointed-process-and-recovery-runtime-plan.md` |
| 4.13 | `4-13-publish-eventstore-trusted-effect-submission` | `done` | `spec-4-13-publish-eventstore-trusted-effect-submission.md` | `story-publish-eventstore-trusted-effect-submission-plan.md` |
| 4.14 | `4-14-adopt-sdk-projection-and-query-seams-in-works` | `done` | `spec-4-14-adopt-sdk-projection-and-query-seams-in-works.md` | `story-adopt-sdk-projection-and-query-seams-in-works-plan.md` |
| 4.15 | `4-15-adopt-sdk-reminder-process-and-command-seams-in-works` | `done` | `spec-4-15-adopt-sdk-reminder-process-and-command-seams-in-works.md` | `story-adopt-sdk-reminder-process-and-command-seams-in-works-plan.md` |
| 4.16 | `4-16-prove-platform-works-parity-and-rollback` | `done` | `spec-4-16-prove-platform-works-parity-and-rollback-2.md` | `story-prove-platform-works-parity-and-rollback-plan.md` |
| 5.1 | `5-1-make-progress-and-event-ordinals-overflow-safe` | `done` | `5-1-make-progress-and-event-ordinals-overflow-safe.md` | `story-make-progress-and-event-ordinals-overflow-safe-plan.md` |
| 5.2 | `5-2-make-the-lifecycle-authority-executable-and-singular` | `done` | `5-2-make-the-lifecycle-authority-executable-and-singular.md` | `story-make-the-lifecycle-authority-executable-and-singular-plan.md` |
| 5.4 | `5-4-derive-durable-catalog-completeness-from-contracts` | `done` | `spec-5-4-derive-durable-catalog-completeness-from-contracts-2.md` | `story-derive-durable-catalog-completeness-from-contracts-plan.md` |
| 5.3 | `5-3-preserve-re-estimate-overrun-and-enforce-bounded-act-notes` | `done` | `5-3-preserve-re-estimate-overrun-and-enforce-bounded-act-notes.md` | `story-preserve-re-estimate-overrun-and-enforce-bounded-act-notes-plan.md` |
| 5.5 | `5-5-enforce-the-obligation-bound-without-rewriting-history` | `in-progress` | `spec-5-5-enforce-the-obligation-bound-without-rewriting-history.md` | `story-enforce-the-obligation-bound-without-rewriting-history-plan.md` |

## Inventory retained at its current path

- `_bmad-output/test-artifacts/` (9 files). TEA owns these.
- `_bmad-output/story-automator/` (8 files). This is separate automation history with no Method destination.
- `_bmad-output/implementation-artifacts/evidence/`. Retain the full packet tree for the path and integrity reasons stated above.
- These remaining unnumbered implementation files stay under `_bmad-output/implementation-artifacts/`. Standalone specs remain direct build input. Result files, review prompts, and the historical ledger archive are not ticket inputs:

  - `bmad-build-auto-result-1-5-link-a-conversation-after-creation.md`
  - `bmad-build-auto-result-claim-conflict-proof-docs.md`
  - `bmad-build-auto-result-domain-event-processing-hardening.md`
  - `bmad-build-auto-result-projection-payload-contract-coverage.md`
  - `deferred-work-archive.md`
  - `review-prompt-acceptance-auditor.md`
  - `review-prompt-blind-hunter.md`
  - `review-prompt-edge-case-hunter.md`
  - `review-prompt-verification-gap-story-4-8.md`
  - `spec-adopt-chatbot-terminal-refusal-sdk.md`
  - `spec-analyzer-severity-policy-alignment.md`
  - `spec-bound-tenants-api-gateway-transport.md`
  - `spec-bound-tenants-authority-invocation.md`
  - `spec-bound-tenants-bootstrap-command-transport.md`
  - `spec-bound-whats-next-related-reads.md`
  - `spec-bound-works-projection-query-reads.md`
  - `spec-cascade-transition-only-indexing.md`
  - `spec-claim-conflict-proof-docs.md`
  - `spec-claim-conflict-runtime-proof.md`
  - `spec-coordinate-platform-startup-stall-fixture.md`
  - `spec-dapr-subscription-operations-hardening.md`
  - `spec-dapr-subscription-topology-hardening.md`
  - `spec-diagnose-frontcomposer-live-transport.md`
  - `spec-domain-event-processing-hardening.md`
  - `spec-dw-68-shard-runtime-index-watermarks.md`
  - `spec-enroll-chatbot-routing-catalog.md`
  - `spec-envelope-canonical-sequencing.md`
  - `spec-envelope-persistence-proof-hardening.md`
  - `spec-five-deferred-architecture-guards.md`
  - `spec-five-deferred-build-governance.md`
  - `spec-five-deferred-contract-and-proof-integrity.md`
  - `spec-five-deferred-conversation-boundaries.md`
  - `spec-five-deferred-date-reminder-correctness.md`
  - `spec-five-deferred-development-assurance.md`
  - `spec-five-deferred-epic-context.md`
  - `spec-five-deferred-evidence-admission.md`
  - `spec-five-deferred-guard-qualification.md`
  - `spec-five-deferred-history-admission.md`
  - `spec-five-deferred-host-boundaries.md`
  - `spec-five-deferred-host-migration-qualification.md`
  - `spec-five-deferred-hosting-verification.md`
  - `spec-five-deferred-ingress-authority.md`
  - `spec-five-deferred-planning-evidence.md`
  - `spec-five-deferred-process-recovery-policy.md`
  - `spec-five-deferred-producer-recovery-qualification.md`
  - `spec-five-deferred-projection-and-cli-checks.md`
  - `spec-five-deferred-projection-replay-checks.md`
  - `spec-five-deferred-proof-requalification.md`
  - `spec-five-deferred-rebuild-admission.md`
  - `spec-five-deferred-recovery-admission.md`
  - `spec-five-deferred-release-authority.md`
  - `spec-five-deferred-reminder-delivery.md`
  - `spec-five-deferred-reminder-outcomes.md`
  - `spec-five-deferred-reminder-recovery-policy.md`
  - `spec-five-deferred-runtime-safeguards.md`
  - `spec-five-deferred-sdk-boundary-verification.md`
  - `spec-five-deferred-sdk-recovery-replacements.md`
  - `spec-five-deferred-serialization-evidence-fixes.md`
  - `spec-five-deferred-telemetry-boundaries.md`
  - `spec-five-deferred-tracking-integrity.md`
  - `spec-five-deferred-verification-reliability.md`
  - `spec-five-deferred-verifier-inputs.md`
  - `spec-five-deferred-verifier-safeguards.md`
  - `spec-fix-tenants-aspire-dependency-classification.md`
  - `spec-fix-tenants-noncanonical-service-fixture.md`
  - `spec-implement-works-ci-cd.md`
  - `spec-kernel-governance-drift-hardening.md`
  - `spec-kernel-transitive-dependency-guard.md`
  - `spec-measure-ordinary-projection-delivery.md`
  - `spec-measure-sharded-projection-reads.md`
  - `spec-measure-terminal-queue-membership.md`
  - `spec-measure-works-recovery-catalog.md`
  - `spec-migrate-folders-declared-idempotency.md`
  - `spec-migrate-timesheets-endpoint-authentication.md`
  - `spec-msbuild-dependency-discovery.md`
  - `spec-negative-reestimate-replay-guard.md`
  - `spec-pin-sdk-for-package-consumers.md`
  - `spec-preserve-active-source-mapping-authority.md`
  - `spec-preserve-sdk-terminal-refusals.md`
  - `spec-preserve-tenants-legacy-ci-profile.md`
  - `spec-preserve-tenants-owner-source-endpoint.md`
  - `spec-preserve-tenants-retry-credentials.md`
  - `spec-probe-cancellation-propagation.md`
  - `spec-projection-payload-contract-coverage-2.md`
  - `spec-projection-payload-contract-coverage.md`
  - `spec-projection-write-ordering-guard.md`
  - `spec-prove-real-store-rebuild-abort.md`
  - `spec-provide-works-preview-model-custody.md`
  - `spec-publisher-envelope-fixture-coupling.md`
  - `spec-qualify-dispatcher-rebuild-checkpoints.md`
  - `spec-qualify-native-solution-target-selection.md`
  - `spec-qualify-platform-gateway-rebuild-abort.md`
  - `spec-qualify-platform-public-sdk-3-132-1.md`
  - `spec-qualify-process-sweep-serialization.md`
  - `spec-qualify-reminder-actor-turn-deadline.md`
  - `spec-qualify-reminder-discovery-restore.md`
  - `spec-qualify-single-owner-date-await-capacity.md`
  - `spec-qualify-stalled-reminder-registration.md`
  - `spec-qualify-tenants-public-sdk-3-132.md`
  - `spec-qualify-unbound-query-caller-identity.md`
  - `spec-qualify-unpaged-queue-responses.md`
  - `spec-reconcile-works-ci-cd-intent-gaps.md`
  - `spec-recovery-edge-case-test-hardening.md`
  - `spec-reduce-works-ci-duration.md`
  - `spec-reestimate-replay-unit-hardening.md`
  - `spec-refuse-stale-persisted-rollups.md`
  - `spec-reject-runnable-host-package-dependency.md`
  - `spec-release-dependency-refresh-2026-11-16.md`
  - `spec-relocate-submodules-under-references.md`
  - `spec-repair-chatbot-authentication-boundary.md`
  - `spec-repair-folders-http-fixtures.md`
  - `spec-repair-timesheets-release-tooling.md`
  - `spec-repair-works-release-gates.md`
  - `spec-resolve-platform-builds-in-umbrella-ci.md`
  - `spec-restore-operator-audit-source.md`
  - `spec-restore-valid-sdk-ci-activation.md`
  - `spec-resume-parent-after-early-child-completion.md`
  - `spec-retire-obsolete-works-release-scripts.md`
  - `spec-rollup-contract-drift-hardening.md`
  - `spec-rollup-exposed-count-invariant.md`
  - `spec-rollup-tenant-isolation-gate.md`
  - `spec-scoped-shared-works-pubsub.md`
  - `spec-shared-rollup-reconciliation.md`
  - `spec-stabilize-operations-bootstrap-refusal.md`
  - `spec-sync-upgrade-and-release-workspace.md`
  - `spec-upgrade-tenants-public-sdk.md`
  - `spec-v1-catalog-count-reconciliation.md`

## Outside-store reference inventory

The entries below match a legacy source path outside the migration scope. On execution, resolve each against the approved move map and distinguish broken references from ones to intentionally retained files or illustrative examples. Do not edit them under this plan.

- `.agent/skills/bmad-loop-resolve/SKILL.md` — lines 36.
- `.agent/skills/bmad-workflow-builder/assets/sample-customize-product-brief.toml` — lines 27.
- `.agents/skills/bmad-loop-resolve/SKILL.md` — lines 36.
- `.agents/skills/bmad-workflow-builder/assets/sample-customize-product-brief.toml` — lines 27.
- `.claude/skills/bmad-workflow-builder/assets/sample-customize-product-brief.toml` — lines 27.
- `.github/copilot-instructions.md` — lines 123.
- `AGENTS.md` — lines 123.
- `CLAUDE.md` — lines 123.
- `docs/boundary-decision-record.md` — lines 16, 18, 374, 376, 378, 380, 382, 384, 390, 394.
- `docs/development-assurance.md` — lines 84.
- `docs/eventstore-api-surface-constraints.md` — lines 26, 357, 361, 365.
- `docs/platform-hosting-cutover.md` — lines 3, 5, 7, 9, 17, 50, 72.
- `docs/sdk-boundary-verification.md` — lines 3.
- `docs/sdk-projection-query-adoption.md` — lines 25, 134, 136.
- `docs/sdk-reminder-process-adoption.md` — lines 53, 57, 75, 79, 89, 159.

## Migration result and checklist

The approved migration is complete in the local repository. `initiative-works` is active in the personal BMad configuration. BMad reports five epics and 37 stories, with 35 `done` and only 4.9 and 5.5 `in-progress`. The backlog is empty. The two open stories retain their recorded baseline revisions and review histories.

| Check | Result |
| --- | --- |
| 1. Source reconciliation | Passed. All 10,431 original output files or links have an approved destination or retained path. There were 185 moves. All 10,102 files in the retained proof tree compare byte-for-byte with the backup. |
| 2. Document and folder shape | Passed. The initiative, backlog, and archive roots exist. The adopted document folders have matching entry points or routers. Five historical spine symlinks resolve to the migrated spine. |
| 3. Versions | Passed. Original planning versions and run companions are accounted for. Twenty superseded numbered records are verbatim in `archive-v6/`, with their histories joined into the corresponding plans. |
| 4. Board status | Passed. `tickets.py status` resolved the same five-epic tree via both its explicit path and the active initiative. Its 35 done and two in-progress stories match the archived sprint tracker. It found no undeclared or unpinned dependencies or ordering conflicts. |
| 5. Story joins | Passed. `tickets.py find <initiative> <epic.story>` resolved all 37 expected plans and no pulled story files. |
| 6. Status, revision, and retrospectives | Passed with the baseline exceptions below. All 37 plans have a build type and preserved status. Thirty-one primary baselines resolve to Git commits. Four retrospectives sit beside their epic. Epic 1 kept `accepted-with-open-items`, Epic 2 kept `rejected`, and Epics 3 and 4 retain reports with no invented verdict. |
| 7. Requirement trace | Passed. `tickets.py trace` returned `clean: true` for the initiative and each epic, with no uncovered or dangling requirements, mismatched coverage, or missing plan citations. The v6 forward candidates remain non-executable. |
| 8. Prerelease spec folders | No eligible prerelease specs or `CAP-*` migrations were found. Neither v7 preview-layout detection rule matches the migrated tree. |
| 9. Live paths | Passed within scope. The audit checked 1,451 local link and structured path references. It found no migration-caused failures. The 122 unresolved references already existed across eight historical reports or review records, principally links to retired Works hosts or older sibling source layout. Changed-target references outside the store are listed below. Links inside archived or retained files were excluded as agreed. |
| 10. Active initiative | Passed. Merged config resolves `_bmad-output` and `initiative-works`, and the default ticket command opens this initiative. |
| 11. Module output paths | Passed. The design system points to the migrated UX `DESIGN.md`. TEA still uses `_bmad-output/test-artifacts`. The installer-managed configuration did not change. |
| 12. Git store | Passed. The store is still in the same repository with no nested Git store or submodule changes. Nothing was pushed. |
| 13. Backup and history | Passed. The full backup was checked before the moves and remains ignored and uncommitted. Git follows 182 moves to their old histories directly. Three paths were identical symlinks, so Git's heuristic could not identify the original filename uniquely. For each of those, the named original was verified in the prior tree and its symlink blob matched the destination in the 100%-rename checkpoint. |
| 14. Decisions and reporting | Passed. The approved scope, source inventory, exceptions, and results are recorded here. |

The selected primary records for 4.8, 4.16, 5.1, 5.2, 5.3, and 5.4 did not record a trustworthy baseline for that build. Any baseline recorded by a prior build is still in its archived original and the plan's Prior builds section. It was not substituted for the primary baseline.

| Outside-store file left unchanged | Reference to update separately |
| --- | --- |
| `.github/copilot-instructions.md`, `AGENTS.md`, `CLAUDE.md` | Line 123 in each still describes the former planning and implementation artifact folders. |
| `docs/sdk-projection-query-adoption.md` | Line 25 names the former deferred-work ledger path. The current ledger is `_bmad-output/initiative-works/deferred-work.md`. |

Local checkpoints are `6019bece` (baseline), `d2a35904` (byte-identical moves), `09bd1098` (ticket tree), `3c2e2732` (live links and entry points), `df3ddc22` (configuration), and `29b74b0c` (verified plan traces and context references). The final report is recorded separately. All migration commit messages used the repository's shared validator. No product build or runtime qualification was rerun for this artifact-only migration.

The backup `.v6-v7-migration-backup-20261204-1950/` is yours to keep or delete once you are satisfied with the migrated artifacts. The former sprint tracker and epic breakdown remain verbatim in `initiative-works/archive-v6/`.

Sofia (`bmad-agent-po`) now owns the v7 ticket tree workflow in place of `bmad-sprint-planning`, `bmad-create-epics-and-stories`, `bmad-ticket`, `bmad-spec`, and `bmad-correct-course`. Use `bmad-build` to resume an entry without pulling a standalone story file first. Use `bmad-project-context` separately to refresh the root instructions for the new layout.

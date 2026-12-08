---
type: migration
status: done
created: 2026-12-08
---

# TEA story-output migration to v7 ticket keys

The user approved the migration and local commits on 2026-12-08. The approved scope is the single historical Automate summary for Works Story `1.1`. The summary also describes candidate coverage for Story `1.2`, but explicitly calls that work a secondary target to prepare later and identifies `1.1` as the implemented automation target. There is no separate `1.2` output to move.

## Adopted set journal

| Source | Destination | Disposition | State |
| --- | --- | --- | --- |
| `_bmad-output/test-artifacts/automation-summary.md` | `_bmad-output/test-artifacts/automate/automation-summary-story-works--e1-s1.md` | Adopt | `rewritten` |

- Ticket ref: `1.1` in `_bmad-output/initiative-works/tickets/epic-create-and-integrate-a-tenant-safe-work-kernel` — Set Up Initial Project from Starter Template.
- Evidence: the source names Story `1.1` in “Selected Automation Target” and in its generated-test handoff. The source addition, `0fe247f1`, explicitly names Story `1.1`. The [Method migration record](../migration-v6-v7/migration-v6-v7.md) maps `1.1` and `1-1-set-up-initial-project-from-starter-template` to the ticket. The [epic ticket registry](../initiative-works/tickets/epic-create-and-integrate-a-tenant-safe-work-kernel/tickets/tickets.toml) has that exact `v6_key` for entry `1`. `tickets.py find` on the explicit container returns `1.1`, done, with no separate story leaf. The TEA story-identity contract therefore yields `works--e1-s1`.
- Verified backup: `.tea-v7-migration-backup-20261208-0922/test-artifacts/` contains all nine original files with matching SHA-256 digests, including the generated tests and temporary outputs. The backup has a `*` ignore rule and must not be staged or committed.

## Proposed identity changes

| Field | Before | After |
| --- | --- | --- |
| `runScope` | Absent | `story` |
| `storyId` | Absent in frontmatter; `1.1` in the summary | `1.1` |
| `storyKey` | Absent in frontmatter; Method records the legacy key `1-1-set-up-initial-project-from-starter-template` | `works--e1-s1` |
| `runKey` | Absent | `story-works--e1-s1` |
| `ticketRef` | Absent | `1.1 @ _bmad-output/initiative-works/tickets/epic-create-and-integrate-a-tenant-safe-work-kernel` |
| `storyFile` | Absent | Empty string, because the ticket is an inline entry |
| Summary's own path under “Files Created or Updated” | `_bmad-output/test-artifacts/automation-summary.md` | `_bmad-output/test-artifacts/automate/automation-summary-story-works--e1-s1.md` |
| `migratedFrom` | Absent | The original path, the documented story ID and legacy key, and the absence of the prior checkpoint identity fields |
| `resolvedSources` | Absent | One row per original citation with `original`, `current` (empty if unresolved), and `status` |

The report has no standalone target ID or label fields. Its target descriptions, citations in `inputDocuments`, step state, historical evidence, and outcome will be preserved. The run is a completed historical checkpoint (`lastStep: step-04-validate-and-summarize`), so no unfinished Automate work will be resumed. The generated-test files, temporary outputs, ticket store, and unrelated changes remain untouched.

## Citation resolution

Original citation strings will stay verbatim. Current locations below identify the source's home, not the original revision of its contents. “Resolved” for the five Works documents comes from the Method move record; for the three sibling project-context files, the historical submodule snapshot contains the cited document and the same path exists under the corresponding root-declared `references/` submodule today.

| Original citation | Resolution |
| --- | --- |
| `_bmad/tea/config.yaml` | unresolved — retired installer config; current settings are not the historical input |
| `_bmad-output/planning-artifacts/prds/prd-works-2026-06-14/prd.md` | resolved → `_bmad-output/initiative-works/prd-works-2026-06-14/prd-works-2026-06-14.md` |
| `_bmad-output/planning-artifacts/architecture.md` | resolved → `_bmad-output/initiative-works/architecture-works/architecture-works.md` |
| `_bmad-output/planning-artifacts/epics.md` | resolved → `_bmad-output/initiative-works/archive-v6/epics.md` |
| `_bmad-output/planning-artifacts/implementation-readiness-report-2026-06-15.md` | resolved → `_bmad-output/initiative-works/implementation-readiness-report-2026-06-15/implementation-readiness-report-2026-06-15.md` |
| `_bmad-output/implementation-artifacts/sprint-status.yaml` | resolved → `_bmad-output/initiative-works/archive-v6/sprint-status.yaml` |
| `Hexalith.Conversations/_bmad-output/project-context.md` | resolved → `references/Hexalith.Conversations/_bmad-output/project-context.md` |
| `Hexalith.EventStore/_bmad-output/project-context.md` | resolved → `references/Hexalith.EventStore/_bmad-output/project-context.md` |
| `Hexalith.FrontComposer/_bmad-output/project-context.md` | resolved → `references/Hexalith.FrontComposer/_bmad-output/project-context.md` |
| `Hexalith.Parties/_bmad-output/project-context.md` | unresolved — no current copy of the cited project-context file at its relocated module path |
| `Hexalith.Projects/_bmad-output/project-context.md` | unresolved — no current copy of the cited project-context file at its relocated module path |
| `Hexalith.Tenants/_bmad-output/project-context.md` | unresolved — no current copy of the cited project-context file at its relocated module path |
| `.agents/skills/bmad-testarch-automate/knowledge/core/test-levels-framework.md` | unresolved — historical citation path and its exact relocation could not be verified |
| `.agents/skills/bmad-testarch-automate/knowledge/core/test-priorities-matrix.md` | unresolved — historical citation path and its exact relocation could not be verified |
| `.agents/skills/bmad-testarch-automate/knowledge/core/data-factories.md` | unresolved — historical citation path and its exact relocation could not be verified |
| `.agents/skills/bmad-testarch-automate/knowledge/core/selective-testing.md` | unresolved — historical citation path and its exact relocation could not be verified |
| `.agents/skills/bmad-testarch-automate/knowledge/core/ci-burn-in.md` | unresolved — historical citation path and its exact relocation could not be verified |
| `.agents/skills/bmad-testarch-automate/knowledge/core/test-quality.md` | unresolved — historical citation path and its exact relocation could not be verified |
| `.agents/skills/bmad-testarch-automate/knowledge/playwright-utils/overview.md` | unresolved — historical citation path and its exact relocation could not be verified |
| `.agents/skills/bmad-testarch-automate/knowledge/playwright-utils/api-request.md` | unresolved — historical citation path and its exact relocation could not be verified |
| `.agents/skills/bmad-testarch-automate/knowledge/playwright-utils/network-recorder.md` | unresolved — historical citation path and its exact relocation could not be verified |
| `.agents/skills/bmad-testarch-automate/knowledge/playwright-utils/auth-session.md` | unresolved — historical citation path and its exact relocation could not be verified |
| `.agents/skills/bmad-testarch-automate/knowledge/playwright-utils/intercept-network-call.md` | unresolved — historical citation path and its exact relocation could not be verified |
| `.agents/skills/bmad-testarch-automate/knowledge/playwright-utils/recurse.md` | unresolved — historical citation path and its exact relocation could not be verified |
| `.agents/skills/bmad-testarch-automate/knowledge/playwright-utils/log.md` | unresolved — historical citation path and its exact relocation could not be verified |
| `.agents/skills/bmad-testarch-automate/knowledge/playwright-utils/file-utils.md` | unresolved — historical citation path and its exact relocation could not be verified |
| `.agents/skills/bmad-testarch-automate/knowledge/playwright-utils/burn-in.md` | unresolved — historical citation path and its exact relocation could not be verified |
| `.agents/skills/bmad-testarch-automate/knowledge/playwright-utils/network-error-monitor.md` | unresolved — historical citation path and its exact relocation could not be verified |
| `.agents/skills/bmad-testarch-automate/knowledge/playwright-utils/fixtures-composition.md` | unresolved — historical citation path and its exact relocation could not be verified |
| `.agents/skills/bmad-testarch-automate/knowledge/contract-testing.md` | unresolved — historical citation path and its exact relocation could not be verified |
| `.agents/skills/bmad-testarch-automate/knowledge/playwright-cli.md` | unresolved — historical citation path and its exact relocation could not be verified |

## Conflicts and unresolved sets

- No destination collision and no competing output for this key in Automate.
- No unresolved story-output sets. Unresolved citations in the table are retained as historical references and will not be followed.

## Apply and verify after approval

Commit the approved plan, record a rename-only commit using `git mv`, then commit the metadata rewrite and verification results. Keep the backup and any unrelated working-tree changes out of those local commits. Do not push. Check the migrated path, history, unique key, identity and preserved content against the backup, resolution rows, and repeat-run and restart behavior from the migration checklist. Record inapplicable checks with the reason and mark the plan `done` after verification.

## Verification results

| Checklist item | Result |
| --- | --- |
| Planned path and no overwrite | Passed. The old path is absent, the new path exists, and all eight other original artifacts match the backup byte-for-byte. The rename commit contains the original summary bytes. |
| Git history and backup exclusion | Passed. The move is a `100%` rename and `git log --follow` reaches the original commit `0fe247f1`. The backup is ignored and excluded from the scoped commit paths. |
| Unique key and preservation paths | Passed. There is one Automate summary for `works--e1-s1`; no conflicts called for a preserved copy. |
| Identity and historical content | Passed. The path, `runKey`, `storyKey` and `ticketRef` match `tickets.py find`. Original progress, outcome and evidence match the backup, except for the approved self-path update. |
| Resume of in-progress Automate checkpoint | Not applicable. This checkpoint was already completed, as recorded by its unchanged final `lastStep`. No test workflow was rerun. |
| Original citations | Passed. All 31 match the backup verbatim. Each has a resolution row; the 8 resolved locations exist and 23 remain explicitly unresolved. |
| Conflict-preserved files | Not applicable. There were no collisions or conflicts. |
| Re-entry and migration resume | Passed. A separate invocation resumed the existing journal after the rename-only commit and rewrote the one pending summary. Two read-only detection runs after completion found no remaining pre-v7 story-output sets and left the completed plan and artifacts byte-identical. |
| Backup completeness | Passed. The ignored backup retains all nine original files with their verified SHA-256 digests. |

One summary was adopted. No story-output sets were left unresolved. The 23 unlocated citations remain in the adopted summary with their original text.

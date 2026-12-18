---
epic: epic-assign-discover-and-operate-work-reliably
date: 2026-12-08
verdict: accepted-with-open-items
criteria: declared
headless: false
---

# Epic 4 retrospective closeout — Stories 4.7–4.16

## Epic summary

Epic 4 delivered the binding, Claim, queue, and runtime baseline recorded in the [June retrospective below](#epic-4-retrospective--shared-work-execution-and-builder-runtime-validation). Stories 4.7–4.16 turned the original recovery seams into live Development behavior, moved generic runtime mechanics into EventStore, and qualified Platform hosting before removing the Works-owned AppHost and ServiceDefaults. The [epic](epic-assign-discover-and-operate-work-reliably.md) distinguishes original delivery acceptance from amended forward requirements. The June record is retained verbatim as history. Its status and roadmap comments are not current.

`tickets.py status` returned **16 done, none built-only or unfinished**. `tickets.py trace` mapped R1–R6 with no uncovered IDs, dangling references, or missing plan links. C1, C2, and C4 are declared constraints. There are no declared OKRs. This measures mapping, not proof of implementation.

| Done | Plan and retained evidence | Works Git evidence |
|---|---|---|
| 4.7 — Live Reactor dispatch | [Plan](tickets/story-trigger-reactor-translators-from-the-live-event-stream-plan.md). Live parent cascade, child-completion resume, and restart/replay with one logical effect. | `9526c31..ff329ccc` |
| 4.8 — Durable date reminders | [Plan](tickets/story-register-and-reconcile-date-reminders-durably-plan.md). Steady Scheduler firing without restart, missing overdue and future reminder recovery from durable intent, and transport controls. | `ff329ccc..18e94d38`, recovered from the archived shared baseline and the 4.7 merge and 4.8 closeout |
| 4.9 — Platform hosting cutover | [Plan](tickets/story-migrate-works-hosting-to-the-platform-boundary-plan.md) and [December qualification](evidence-notes/story-4-9-december-qualification.json). Pre-cutover proof, host removal, and post-cutover parity and restore. | Plan starts at `18e94d38`. Cutover product window `69678196..46000faa` contains removal in `e1b3518d`. Separate closeout `82178c7c^..82178c7c`. |
| 4.10 — SDK projection fence | [Plan](tickets/story-publish-eventstore-projection-delivery-and-rebuild-fence-plan.md). EventStore 3.108.1 proof includes package-only R3–R4, concurrent capture, crash/conflict recovery, and a 10,000-member stage. | `78e6b253..0835538f`. Producer changes are in EventStore, not Works. |
| 4.11 — SDK typed reminders | [Plan](tickets/story-publish-eventstore-typed-reminder-reconciliation-plan.md) and [3.117.1 replay](../../../implementation-artifacts/evidence/story-4-11-public-3.117.1-2026-10-08/REPLAY.md). Replay covers stale, lost, duplicate and restarted reminder delivery. | `613a96c1..ff35795d`, root pointer/evidence window |
| 4.12 — SDK checkpointed recovery | [Plan](tickets/story-publish-eventstore-checkpointed-process-and-recovery-runtime-plan.md). Focused recovery and stream tests and isolated consumers bind the local producer proof. The adopted public consumer is verified downstream in 4.15. | `ff35795d..8708bb93`, root pointer/evidence window |
| 4.13 — SDK trusted effects | [Plan](tickets/story-publish-eventstore-trusted-effect-submission-plan.md). Named public 3.109.0 package inventory and synthetic persisted receipt proof distinguish publication from live Platform acceptance. | `c3badb0f..55480c0c`, overlapping producer/pointer window |
| 4.14 — SDK projection/query adoption | [Plan](tickets/story-adopt-sdk-projection-and-query-seams-in-works-plan.md) and [consumer matrix](../../../implementation-artifacts/evidence/story-4-14/matrix-audit-final-2026-10-14.md). Six rows on a local candidate, not an independent public release or production qualification. | `8708bb93..8679d7d7` |
| 4.15 — SDK reminder/process/command adoption | [Plan](tickets/story-adopt-sdk-reminder-process-and-command-seams-in-works-plan.md) and [public consumer evidence](../../../implementation-artifacts/evidence/story-4-15/public-3.123.0-final-2026-10-16/implementation.md). Persisted callback, cascade, child resume, receipt, checkpoint and restore cases. Later journal correction was qualified by 4.16. | `8679d7d7..1ab960c7`, interleaved with 4.16 |
| 4.16 — Platform parity and complete rollback | [Plan](tickets/story-prove-platform-works-parity-and-rollback-plan.md) and [3.126.0 canonical packet](../../../implementation-artifacts/evidence/story-4-16/public-3.126.0-2026-10-19/README.md). LocalScaffold passed. Full Agents recorded the expected dependency refusal and is not qualified by the packet. | `11628b71..69678196`, recovered original baseline and last pre-cutover correction |

Inventory includes all 16 ticket entries and plan links, the original June evidence for 4.1–4.6, the [prerequisite index](evidence-notes/story-4-9-pre-cutover-evidence.md), the [route catalog design](evidence-notes/story-4-9-route-catalog-design.md), and the [architecture companion](../../architecture-works/architecture-works.md). The tree points at plans, not separate pulled story files. Git evidence was collected per range. Ranges include interleaved work, so counts are not attributed to individual stories, added across overlapping windows, or substituted for producer diffs. The large cutover window measures 29 of 31 merges on the first-parent spine. Merge file churn was not added to non-merge file churn. No story session transcripts were available, so process lessons below are limited to what plan reviews, Git and evidence packets show.

## Findings

| View | Finding and evidence | Disposition and prevention |
|---|---|---|
| Architecture delta / deletion | `e1b3518d` removed the Works-owned topology projects after the recorded pre-cutover proof. [WorksHost](../../../../src/Hexalith.Works/Runtime/WorksHost.cs) uses SDK domain-service registration. Works still owns domain folds and translations, while Platform owns composition and EventStore owns delivery, reminders, checkpoints and receipts. The retained topology is an archive for fleet rollback. [Cutover record](../../../../docs/platform-hosting-cutover.md) | Accept as-is. Keep the executable/domain adapter boundary and the versioned rollback input explicit. Never treat the archive as a second supported host. |
| Duplication / code size | The SDK replaced parallel active legacy and SDK paths. The current [projection](../../../../docs/sdk-projection-query-adoption.md) and [recovery](../../../../docs/sdk-reminder-process-adoption.md) guides specify one active path and reject disabled SDK mode. The larger adopted production files inspected were the 341-line rebuild handler, 306-line index shard implementation, and 246-line process translator. They separate orchestration, indexed storage, and domain translation. This was a targeted check, not an exhaustive similarity scan. | Accept as-is. Keep operation-specific types and do not infer a class design defect from line growth alone. |
| Spec reconciliation / query authority | The qualified delegated path and negative cases are real, but the live Platform matrix does not exercise a successful coordinator query. Both Works operations still lack mandatory binding to the gateway’s authenticated caller in the default composition. A passing characterization test records the gap, not its closure. [Query adoption limits](../../../../docs/sdk-projection-query-adoption.md) and [deferred ledger](../../deferred-work.md#deferred-work) | Defer to the Works and Platform owners as an initiative acceptance item. Require caller binding on both operations, and prove that missing or mismatched binding is refused before reads. Give the coordinator an explicit, independently authorized contract. |
| Spec reconciliation / forward Works behavior | The dedicated Handoff act and active-item detail/roll-up rule are forward requirements. The historical handoff reuses Assign, and detail authorization currently limits ordinary callers to Queued or own Assigned items. Registry-owned attachment and child creation are still the AD-21 target. [Aggregate](../../../../src/Hexalith.Works.Server/Aggregates/WorkItemAggregate.cs), [detail handler](../../../../src/Hexalith.Works/Queries/GetWorkItemQueryHandler.cs), [PRD §9](../../prd-works-2026-06-14/prd-works-2026-06-14.md), and [AD-21](../../architecture-works/architecture-works.md#ad-21-target-assumption--the-work-tree-registry-is-the-sole-topology-authority) | Defer to Sofia’s initiative decision. Use separate forward acceptance gates. Do not mark the historical implementations as equivalent to the amended contracts. |
| Verification-gap / rebuild | The live gateway lane proves Commit and catch-up. The real-store test proves coordinator Abort and catch-up separately. The ledger’s gateway-mediated Abort is still open. The earlier 5.5.1 failure does not establish a failure on 6.0.0. [December qualification](evidence-notes/story-4-9-december-qualification.json) and [gateway investigation](../../../implementation-artifacts/spec-qualify-platform-gateway-rebuild-abort.md) | Defer to the existing EventStore/Platform requalification item. Name verifier entry point, operation and producer in every proof claim. |
| Adversarial / proof precision | The [Abort test](../../../../tests/Hexalith.Works.IntegrationTests/WorksRealStoreRebuildAbortTests.cs) issues deliveries while the Abort task is in flight, then catches up before reconstructing the coordinator. It does not assert an overlap at a specific durable phase, restart the host before catch-up, or compare every family document. The [rollback check](../../../../tests/Hexalith.Works.IntegrationTests/WorksPlatformRollbackChecks.cs) matches the item ID in serialized output instead of the exact result field and status. | Defer oracle hardening to the next qualification. Name the measured state and transition precisely. |
| Adversarial / evidence discovery | The [cutover guide](../../../../docs/platform-hosting-cutover.md) still opens with October 3.126.0 packets and pre-review wording. The current 6.0.0 result is in the story’s December section. The fleet restores persisted data and authority configuration, while the retained host issues fresh ephemeral certificates. | Defer guide reconciliation. Date the current result and distinguish restored configuration from reissued certificates. |
| Edge-case / recovery configuration | [WorksRecoveryExtensions](../../../../src/Hexalith.Works/Runtime/WorksRecoveryExtensions.cs) accepts an absolute non-HTTP URI even though the SDK recovery transport uses HTTP. This is a retained configuration gap, not an observed cutover regression. | Defer configuration hardening. Validate both recovery address sources using the same HTTP(S) rule as the Parties client. |
| Pattern divergence / notification | SDK projection persistence does not activate the historical optional change-notification seam. The canonical host has no active notifier. This is separate from durable queue serving. [Notification status](../../../../docs/sdk-projection-query-adoption.md#projection-change-notification-status) | Accept as-is for this cutover. A later adapter needs its own transport and acceptance criteria. |

The code review used adversarial, edge-case and verification-gap lenses on the cross-story Works query, recovery, hosting and proof seams. It did not re-review the full historical upstream implementation or every interleaved root commit. Findings shared by several lenses are recorded once. Defense and evidence boundaries are reported without reproducing the authorization gap.

## Behavior verification

- **Retained live proof.** The October 4.16 packet ran Platform against public EventStore 3.126.0 before removal. The December closeout reused a successful actual Release CI-entry-point run after exact input recheck. Works `46000faa`, Platform `2320407`, Builds `53afd9e9`, EventStore 6.0.0 producer `c1faa0b` and Dapr 1.19.3 are the recorded inputs. The raw retained ledger and XML agree with the [tracked summary](evidence-notes/story-4-9-december-qualification.json). All 11 AD-20 rows and 44 proofs passed with complete-fleet restore, 193 Platform Release and 457 supporting Works tests, and no skipped required lane. Restore included retained-host delegated queries, receipt replay and a subscriber retry without duplicate effect. Explicit producer-root Debug builds passed for both consumers, and Platform Debug passed 193/193. This is not a new combined full run, a no-override Debug qualification, or proof of a later Builds revision.
- **Fresh focused live check.** Rebuilt the Release integration project from disposable exports of the qualified Works and its pinned Builds, Platform and Parties inputs. Passed the repository’s real Dapr/Redis `scripts/measure-projection-delivery.py --scenario aborted-rebuild` with 1 passed and no skips. Generation 1 remained served after coordinator Abort and catch-up when read by a reconstructed coordinator. A subsequent rebuild promoted generation 3 and the real/reference digests for the selected queue, pending-date entries and checkpoints matched. The export build used `-p:MinVerVersionOverride=1.0.0` because source exports lack Git ancestry, and reported 19 warnings and zero errors. XML SHA-256 `1f2ab91467398e080f32f98a88f85abb43ab66793f9a280eb90328f01e143ecf`. This does not exercise gateway-controlled Abort, a host restart before coordinator catch-up, or a full fleet rerun.
- **Retained artifact check.** `verify-history.py` [rechecked the historical packets](../../../implementation-artifacts/evidence/five-deferred-producer-recovery-2026-10-28/verify-history.py) with exit 0, 87 bound inputs, two named producers, 88 proof kinds and retained source Debug restart/callback evidence. This was an integrity check, not a live run.

## Previous-retro follow-through

| Epic 3 action and owner | What landed |
|---|---|
| Reconcile test counts before review — Amelia | Partial. The [4.7 plan](tickets/story-trigger-reactor-translators-from-the-live-event-stream-plan.md) records count corrections during review. December uses raw, hash-bound XML per lane. |
| Make QA gap-filling explicit — Dana | Partial. 4.7 records layered review and added QA facts, but this did not eliminate later coverage corrections. |
| Resolve or document the sandbox test workaround — Charlie | Landed. [Repository guidance](../../../../AGENTS.md) records direct xUnit execution, and the 4.8 plan records direct Release checks. |
| Reconcile EventStore projection semantics before adoption — Charlie | Landed for the current host through the shared-family fence and selected-generation reads. [SDK adoption](../../../../docs/sdk-projection-query-adoption.md) |
| Decide the depth-default and cross-tenant ancestor diagnostic issues — Amelia | No resolution found. The [command](../../../../src/Hexalith.Works.Contracts/Commands/SpawnChild.cs) still declares its literal default, and the [guard](../../../../src/Hexalith.Works.Server/Aggregates/WorkTreeAttachmentGuard.cs) reuses the parent discriminator for a foreign ancestor. The refusal remains fail-closed. |
| Resolve FrontComposer and Parties gitlink drift — Administrator | Neither original path was dirty at this check. A separate local Builds checkout mismatch was observed and left untouched. |
| Refresh README and changelog — Paige | Landed as a documentation sweep, and the [current readme](../../../../README.md) and [cutover guide](../../../../docs/platform-hosting-cutover.md) describe the Platform-owned host. Use the December closeout for current qualification over stale historical notes. |

The June Epic 4 asks for infrastructure-equipped execution, indexed recovery discovery, and steady-state reminders have corresponding 4.7/4.8 and replacement Platform/SDK proof. Its notifier deferral remains open. Never carry the June host or the six-story completion count forward as current evidence.

## Action items

1. **Sofia, with Works and Platform owners.** Carry bound query authority and the explicit coordinator and active-item access rules into the initiative acceptance decision. Keep the current limitation separate from the qualified Development baseline.
2. **EventStore and Platform maintainers.** Keep gateway-mediated Abort on its existing deferred item. Close it only with a full persisted gateway Abort and subsequent ordinary-delivery check against a named released SDK.
3. **Amelia and Dana.** In the next live proof, bind every acceptance claim to its exact authority, entry point, source graph and XML or persisted result. A green run must distinguish positive admission, default denial, and tests that deliberately characterize an open defect.
4. **Paige.** Index the December qualification from the cutover guide and label the October packets as historical. Distinguish restored configuration and policy from reissued certificates.
5. **Amelia.** Track startup validation for unsupported recovery gateway URI schemes as maintenance. Verify both configured address sources with the same HTTP(S) rule.

## Decision records

No new ADR proposed. The hard-to-reverse ownership, generation fence, trusted-effect and full-fleet rollback choices are already recorded in [the architecture spine](../../architecture-works/architecture-works.md), [boundary decision record](../../../../docs/boundary-decision-record.md), and [cutover record](../../../../docs/platform-hosting-cutover.md). The deferred authorization and gateway Abort items are not decisions to apply in this retrospective.

## Acceptance verdict

**accepted-with-open-items** against Epic 4’s declared delivery criteria and its historical-versus-forward scope note. All 16 tickets are done. The evidence supports uniform binding and single-winner Claim, deterministic queue serving on the qualified path, durable reminder/process recovery, and the demonstrated Platform boundary and complete-fleet rollback. The acceptance is of the qualified disposable Development baseline, not a claim that the full amended initiative requirements, broad caller-provenance contract, live coordinator admission, or production/real-data gates passed. The tracked forward items neither rewrite the original builds nor get waived by closing their delivery record.

## Open questions

The owner decision still needed for the forward query contract is how to provide an independently bound coordinator path while retiring legacy unbound admission. Record the separately missing Registry and dedicated Handoff behavior in the parent plan. Snapshot-only recovery (DW-96) is already in the [Epic 5 follow-up](../../../backlog/story-harden-epic-5-recovery-lifecycle-and-governance-follow-ups.md). It was excluded from the scoped rollback/re-upgrade proof and should not be duplicated here.

---

# Epic 4 Retrospective — Shared Work Execution and Builder Runtime Validation

- **Project:** Hexalith.Works
- **Date:** 2026-06-17
- **Facilitator:** Amelia (Senior Software Engineer)
- **Project Lead:** Administrator
- **Mode:** Autonomous (YOLO) — synthesized from sprint-status, story records 4.1–4.6, dev notes, senior reviews, `../../tests/test-summary.md`, `architecture.md`, the PRD, and `epics.md`.
- **Retrospective type:** Second recorded retrospective. Follows up directly against `../epic-coordinate-durable-work-trees-and-sagas/epic-coordinate-durable-work-trees-and-sagas-retrospective.md` (the first recorded retro). Epic 1/2 retros were `optional` and never run.
- **Milestone:** Epic 4 is the **final epic** of the v1 roadmap (FRs FR-17–FR-20, FR-24, FR-25). With it complete, the planned MVP domain slice — pure kernel + runtime proof — is delivered. There is no Epic 5 defined; "what's next" below is roadmap-level (runtime hardening + Theme 3–6 productization), not an existing epic.

---

## 1. Epic Summary & Metrics

Epic 4 shifted the module from a **pure-domain** slice to **runtime validation**. It delivered the uniform `ExecutorBinding` executor model (system / internal / external parties through one shape), symmetric assign / reassign / hand-off, single-claim-wins concurrency, the tenant "what's next" queue read side, and — critically — the first Aspire-hosted proofs of the command/event pipeline (4.5) and reminder/reactor recovery (4.6). Story 4.6 is where the **entire deferred runtime layer of Epics 2 + 3** finally landed: Dapr actor reminders, reminder reconciliation, cascade dispatch, checkpoint persistence/replay, and AppHost restart recovery.

| Story | Title | Status | Net tests after story | Review outcome |
|---|---|---|---|---|
| 4.1 | Bind Work to a Uniform Party Executor | done | 528 | Approved (3 Medium, fixed) |
| 4.2 | Assign, Reassign, and Hand Off Work | done | 549 | Approved (0 findings) |
| 4.3 | Claim Queued Work with Single-Claim-Wins | done | 562 | Approved (2 Medium / 2 Low) |
| 4.4 | Resolve the Tenant's What's Next Queue | done | 599 | Approved (1 Low, auto-fixed) |
| 4.5 | Prove the Command/Event Pipeline Under Aspire | done | 608 + 1 skip | Approved (1 Med / 2 Low fixed, 1 Low deferred) |
| 4.6 | Prove Reminder and Reactor Recovery | done | 620 + 2 skip | Changes Requested → Approved (1 CRITICAL + 1 Med + 2 Low, all resolved) |

**Delivery metrics**

- Stories completed: **6 / 6 (100%)**.
- Test suite growth: **481 → 620 green** (+139 across the epic), plus **2 gated Tier-3 Aspire lanes** that `Assert.Skip` in a headless sandbox. Final split: UnitTests **483** / IntegrationTests **95** (93 green + 2 skip) / ArchitectureTests **41** / PropertyTests **3** (FsCheck, 100 cases each).
- Build health: **0 warnings / 0 errors** at every story boundary (Release is warnings-as-errors).
- Serialization catalog: **frozen at 36** for the *entire epic* — 14 events + 14 commands + 8 rejections. Epic 4 added **zero** durable polymorphic types; reminders, checkpoints, and read-model records are deliberately non-durable. Golden corpus byte-compatible throughout.
- Production incidents: **0** (no production deployment; runtime is proof-only under Aspire).
- Reviews: **6 / 6 ultimately Approved.** One CRITICAL (Story 4.6, a false-completion claim — fixed in a review follow-up). All other findings Medium/Low, predominantly bookkeeping, log-context, and efficiency, all resolved.

**Quality & technical health**

- Kernel purity held: `Contracts`, `Server`, `Projections`, and `Hexalith.Works.Reactor` stayed free of Dapr actors, clocks, timers, logging, network/filesystem I/O, and EventStore gateway/runtime APIs across all six stories. The new runtime code is confined to the runnable host `src/Hexalith.Works` and the AppHost.
- Dependency direction held: `Projections` references only `Contracts` (+ `EventStore.Contracts`); the EventStore `EventStoreAggregate<TState>` runtime base is subclassed **only** at the host edge (`WorkItemEventStoreAggregate`), never in `Server` (fitness-asserted).
- Schema evolution stayed strictly additive: no `V2`, no renames, catalog never grew.
- New governance fitness tests landed: `RuntimeAdapterGovernanceTests` (Dapr/clock/store/gateway confinement) and a hardened `ScaffoldGovernanceTests` (reminder/recovery ownership; relational-operator ban on the ordered `AuthorityLevel`).

---

## 2. Participants

Roles reconstructed from the story records (all six implemented by dev agents under autonomous senior review; reviews signed by Jérôme Piquot / "Administrator"):

- Amelia (Senior Software Engineer) — facilitating, dev execution.
- Alice (Product Owner) — scope / FR coverage.
- Charlie (Senior Dev) — architecture, purity guard, runtime-adapter boundary.
- Dana (QA Engineer) — the now-standard QA gap-filling pass.
- Administrator (Project Lead) — review authority.

---

## 3. What Went Well

1. **"Verify, don't re-implement" reached its peak.** Stories 4.2 and 4.3 shipped with **zero production-code changes** — each opened with a Task 1 reconciliation that *proved* the uniform assign/requeue/claim surface and the expected-version substrate already satisfied the new ACs, then closed the work with behavioral-proof tests, a fitness guard, and a decision-record note. 4.1 was near-zero (validation hardening only). This is the SM-C1/SM-C2 discipline ("don't grow the kernel; don't over-fit") working exactly as designed.

2. **The catalog stayed frozen at 36 for an entire runtime epic.** Single-claim-wins reused the existing `WorkItemTransitionRejected(InProgress, "Claim")` instead of inventing `ClaimRejected`/`ConcurrencyRejected` (DC1). The what's-next read model (`WhatsNextItem`) and every reminder/checkpoint record are plain STJ types, not `[PolymorphicSerialization]` catalog entries. Runtime behavior was added without expanding the durable wire contract at all.

3. **Deterministic concurrency and recovery proofs, not timing races.** 4.3 proved single-claim-wins by handling two claims against the same observed version (winner advances state, loser re-handles to a rejection) plus an FsCheck convergence property (K claims, any order → exactly one accepted) — no threads, no sleeps. 4.6 proved reminder reconciliation and mid-cascade restart replay deterministically with fakes + injected `TimeProvider`, keeping the live Tier-3 lane as a *separate* gated proof rather than the primary coverage.

4. **The QA gap-filling pass became routine, not remedial.** Every story ran `bmad-qa-generate-e2e-tests` as an expected step (4.1 +12, 4.2 +2, 4.3 +1, 4.4 +9) — directly applying Epic 3's Action Item 2. Gaps were closed *before* review, and the gaps that showed up were exactly where Epic 3 predicted: ordering edge cases, cross-tenant negatives, and "is this a fresh raw act or a NoOp?" assertions.

5. **Kernel purity survived the hardest test — the runtime layer.** Date resumes go through a Dapr `DateReminderActor` with deterministic reminder names; cascade recovery uses bounded checkpoint records and a re-readable descendant source — all in `src/Hexalith.Works`, with the aggregate still clock-free and infrastructure-free. The pure `TerminalCascadeTranslator`/`ChildCompletionResumeTranslator` were consumed unchanged; every domain decision still round-trips through `Handle`.

6. **The EventStore adapter-edge pattern was found and documented cleanly.** 4.5 discovered that `AssemblyScanner` only finds concrete `EventStoreAggregate<TState>` subclasses, so the host provides a thin `WorkItemEventStoreAggregate` (14 `Handle` wrappers delegating verbatim to the pure kernel) decorated `[EventStoreDomain("work")]`. The kernel was not touched; the boundary is fitness-asserted.

---

## 4. What Was Challenging

1. **A CRITICAL false-completion claim in the load-bearing story.** Story 4.6's first pass marked Tasks 6 & 9 done while the gated Tier-3 Aspire reminder-recovery lane (`WorksReminderRecoveryPipelineSmokeTests`) was **never authored** — the deterministic logic was proven, but the live restart proof did not exist. Review caught it, the tasks were reopened, and the lane was written (park on `DateReached` → restart AppHost against the same Redis → reissue via the production `DateResume.BuildSubmission` factory → prove exactly one `WorkItemResumed`, idempotent). This is the single most important finding of the epic: in the one story that concentrated all deferred runtime work, the most complex acceptance proof was the one quietly skipped.

2. **Test-count bookkeeping drift — still recurring, though improving.** Epic 3's #1 finding persisted: 4.1 carried stale verification counts (recorded 516, never mentioned the QA pass that reached 528) and 4.3 mis-reported 448/561/+12 vs the actual 449/562/+13 (review findings M1/M2). The good news: 4.2, 4.4, and 4.5 were clean and reviewer-verified to match exactly. Epic 3 Action Item 1 is **partially** honored — the discipline is better but not yet zero-drift.

3. **The substrate cannot do tenant-wide / domain-wide discovery yet.** Both 4.5 and 4.6 hit the same wall: EventStore's `StreamsController` rejects a null `AggregateId` (per-aggregate stream reads only), even though `StreamReadRequest.AggregateId` is contract-optional. So reminder reconciliation cannot auto-discover all pending `DateReached` awaits across a tenant, and cross-aggregate rolled-remaining cannot be assembled in a single `/project` dispatch. Both were documented as honest substrate limitations (not faked) and worked around via per-aggregate reads + the deterministic command factory.

4. **Two live proofs only run with infrastructure that the sandbox lacks.** The command-pipeline lane (4.5) and the reminder-recovery lane (4.6) both `Assert.Skip` when Redis :6379 / Dapr placement :50005 / scheduler :50006 are absent. The deterministic adapter tests cover the *decision logic*, but the end-to-end persist-then-publish and restart→reissue round-trips have not been exercised in CI — only locally with `dapr init`. This is the Epic 3 `dotnet test` friction's larger cousin: the runtime stories are inherently infrastructure-bound.

5. **`IProjectionChangeNotifier` is inert in the DomainService SDK.** It is registered only in `Hexalith.EventStore.Server`, so `GetService<IProjectionChangeNotifier>()` is always `null` in the Works host and the notify-on-change call never fires live. The change-detection *decision* (did this delivery change a tenant's what's-next set/order?) is computed and the call is null-tolerant, but live SignalR-style notification is still unwired (deferred, documented in 4.5 DC3).

6. **Submodule pointer drift carried from Epic 3 and grew.** Epic 3 retro's D6 (FrontComposer/Parties gitlink drift) was never cleaned. At Epic 4 retro time `git status` shows **six** modified submodules (`Hexalith.Builds`, `.Commons`, `.EventStore`, `.FrontComposer`, `.PolymorphicSerializations`, `.Tenants`). Some of this is now *intentional* — 4.5 deliberately aligned to the checked-out EventStore submodule — but it has never been committed/resolved, so it appears in every story's working tree.

---

## 5. Key Insights

- **The pure-core / deferred-runtime bet paid off end-to-end.** Three epics of "build the pure decision, name the deferred seam" converged in Story 4.6 with the kernel still clock-free and the catalog still 36. The reactor translators written in Epic 3 were dispatched in Epic 4 unchanged. Good invariants (terminal no-op idempotency, deterministic reminder names) meant recovery needed *no* new dedup machinery — duplicate resumes and duplicate terminal commands are simply no-ops at `Handle`.
- **Idempotency designed once is the load-bearing pattern for recovery.** "At-least-once dispatch + idempotent target commands + checkpoint-after-attempt" is the whole recovery story. Because the aggregate already no-ops a second resume/terminal, replay-after-crash is *safe by construction* rather than by a recovery-specific mechanism.
- **Honesty about substrate limits is a feature.** Twice the team hit an EventStore gateway boundary and chose to document it and prove the decision logic deterministically rather than fake a tenant-wide scan. The retro endorses this: a documented limitation with deterministic coverage beats a green-but-hollow integration test.
- **The biggest residual risk is exactly where coverage is thinnest.** The two highest-value end-to-end behaviors (live persist-then-publish, live restart→reissue) are the two that skip in CI. The deterministic lanes are strong, but the live lanes need to actually run somewhere before this is called production-ready.

---

## 6. Epic 3 Retrospective Follow-Through

Cross-referencing the seven Epic 3 action items and the carried D1–D6 debt against Epic 4 execution:

| Epic 3 commitment | Status in Epic 4 | Evidence |
|---|---|---|
| **A1** — Test counts: single source of truth, reconcile Dev Record before review | ⏳ **Partial** | 4.2/4.4/4.5 clean & reviewer-verified; 4.1 stale counts and 4.3 M1/M2 drift still occurred. Better, not eliminated. |
| **A2** — QA gap-filling as an explicit expected step | ✅ **Done** | Every story ran `bmad-qa-generate-e2e-tests` as routine (4.1 +12, 4.2 +2, 4.3 +1, 4.4 +9). |
| **A3** — Resolve/document `dotnet test` sandbox workaround | ✅ **Done** | `DOTNET_CLI_HOME=/tmp` restore/build + direct xUnit v3 binary execution is the standard verification command in every story and `README.md`. |
| **A4** — Reconcile the EventStore projection model (High; blocks 4.5/4.6) | ✅ **Substantially done** | `docs/eventstore-api-surface-constraints.md` now carries detailed 4.5/4.6 sections: bespoke `/project` handler, `IReadModelStore`, `WhatsNextQueryHandler` wired; cross-aggregate roll-up + tenant-wide reads documented as deferred substrate limits. |
| **A5** — Decide D2 (cross-tenant-ancestor rejection) and D1 (single-source depth default) | ❌ **Not addressed** | No Epic 4 story touched the work-tree shape, so the natural occasion never arose. D1/D2 remain open. |
| **A6** — Clean up D6 submodule drift | ❌ **Not done (grew)** | Now six modified submodules; partly intentional (Aspire 13.4.5 alignment) but never committed/resolved. |
| **A7** — Refresh `README.md` / `CHANGELOG.md` (done in Epic 3 §11) | 🟡 **Re-drifted** | Epic 4 added a runnable host, a new Aspire pin, and the runtime layer; `CHANGELOG.md` still lists the runtime layer as *deferred/planned*. Re-addressed in this epic's §11 sweep. |

**Carried debt status:** D1, D2, D3 (depth foot-gun), D4 (roll-up traversal cost), D5 (await dual-field) remain as in Epic 3 (untouched — no tree/await work this epic). D6 grew. Newly surfaced items E1–E5 below.

---

## 7. Technical Debt (entering post-Epic-4 / runtime hardening)

| # | Item | Origin | Severity | Status |
|---|---|---|---|---|
| E1 | EventStore `StreamsController` rejects null `AggregateId`, so reminder reconciliation cannot auto-discover pending `DateReached` awaits tenant-wide/domain-wide. Recovery reissues via the deterministic `DateResume` factory on a per-aggregate basis instead. | 4.6 | Medium | Open (documented substrate limit) |
| E2 | Cross-aggregate "rolled remaining" can't be assembled within one `/project` dispatch (per-aggregate stream delivery); tenant set converges via idempotent per-item merges across dispatches. Full multi-aggregate convergence proven only by the gated Tier-3 lane. | 4.5 | Medium | Open (documented substrate limit) |
| E3 | `IProjectionChangeNotifier` is null in the DomainService SDK — live change notification never fires in the Works host; only the change *decision* is computed. | 4.5 | Medium | Open (deferred) |
| E4 | Two Tier-3 Aspire lanes (`WorksCommandPipelineSmokeTests`, `WorksReminderRecoveryPipelineSmokeTests`) skip without Docker + `dapr init` + placement/scheduler. Live persist-then-publish and restart→reissue have not run in CI. | 4.5 / 4.6 | Medium | Open (needs an infra-equipped lane) |
| E5 | Reminders are registered only by the **startup reconciliation** pass, not at suspend time via a steady-state subscriber ("reconciliation-on-recovery only"). Fresh date-suspended items get a reminder only after a host restart/reconcile. | 4.6 | Low | Intentional (documented decision) |
| D1 | `SpawnChild.MaxDepth = 32` literal duplicates `WorkTreeDepthPolicy.DefaultMaxDepth`; doc-comment sync only. | 3.2 | Low | Open |
| D2 | Cross-tenant *ancestor* reuses `WorkItemCannotReferenceParentFromAnotherTenant` — imprecise diagnostic. | 3.1 | Low | Open |
| D3 | `WorkTreeAttachmentFacts.ProposedParentDepth` defaults to `1` — deep-parent foot-gun. | 3.1 | Low | Open |
| D4 | Roll-up read model recomputes via three independent full-subtree traversals per `Get`/`Snapshot`. | 3.4 | Low | Accepted |
| D5 | `WorkItemSuspended` retains both the `AwaitConditions` set and a legacy single `AwaitCondition`. | 3.5 | Low | Intentional |
| D6 | Submodule pointer drift — now six modified root submodules; partly intentional (Aspire 13.4.5), never committed. | 3.2 / 4.5 | Medium | Open |

---

## 8. Next Steps — No Epic 5; Roadmap-Level Preparation

Epic 4 closes the defined roadmap (Epics 1–4). There is **no Epic 5 in `epics.md`**, so there is no next-epic dependency analysis to run. The meaningful "what's next" is two-fold:

1. **Make the runtime proof real (highest value).** Stand up an infrastructure-equipped lane (Docker + `dapr init` + placement/scheduler) so the two Tier-3 lanes (E4) actually execute, converting the deterministic-only proofs of persist-then-publish and restart→reissue into observed end-to-end runs.
2. **Theme 3–6 productization (post-v1, explicitly out of scope so far).** UI / web shell / SignalR surface, executor routing & eligibility (`IExecutorRouter` impl), `AuthorityLevel` enforcement, MCP/chatbot/email adapters, cost governance. These were deferred by design across all four epics and would be the substance of any future roadmap.

If a future epic is planned, the standing inputs it should account for are E1–E3 (substrate read-surface limits) and the live-lane gap (E4) — none of which contradicts existing plans; they are forward constraints, not defects.

---

## 9. Action Items

**Process**

1. **Close the test-count drift for good.** Reconcile the Dev Agent Record against `../../tests/test-summary.md` as the final step before requesting review; treat a count mismatch as a blocking self-check. Owner: Amelia (Dev). Success: zero test-count findings in future reviews. *(Carryover of Epic 3 A1 — partially done.)*
2. **Require the named, authored proof for every "live/restart/recovery" AC before claiming the task done.** A deterministic test does not satisfy an AC that asks for an end-to-end live proof; the gated lane must at least exist and skip cleanly. Owner: Amelia (Dev) / Dana (QA). Success: no repeat of the 4.6 C1 false-completion class of finding. *(New — direct from the only CRITICAL of the epic.)*

**Technical**

3. **Stand up an infra-equipped test lane (E4)** so `WorksCommandPipelineSmokeTests` and `WorksReminderRecoveryPipelineSmokeTests` run rather than skip. Owner: Charlie. Priority: High.
4. **Decide whether to pursue the EventStore domain-wide stream-read seam (E1/E2)** — either enable `StreamsController` null-`AggregateId` reads upstream or formalize the per-aggregate reconciliation as the supported model. Owner: Charlie. Priority: Medium.
5. **Resolve the submodule drift (D6).** Commit the intentional Aspire 13.4.5 / EventStore alignment and revert or commit the rest so `git status` is clean between stories. Owner: Administrator. Priority: Medium.

**Documentation**

6. **Reconcile `architecture.md`, `README.md`, and `CHANGELOG.md` with the realized Epic 4 implementation** — the runnable `src/Hexalith.Works` host, the Aspire 13.4.5 pin, and the now-delivered runtime layer. Owner: Paige (Tech Writer). *(Addressed in the post-retro sweep — see §11.)*

---

## 10. Readiness Assessment

| Dimension | Status | Note |
|---|---|---|
| Story completion | ✅ Complete | 6/6 done, all reviewed/approved. |
| Testing & quality | ✅ Strong (deterministic) / 🟡 (live) | 620 green + 2 skipped, 0 warnings. Deterministic coverage genuinely generated; two live Tier-3 lanes never executed in CI (E4). |
| Deployment | ⚪ N/A | No production deployment; runtime is Aspire proof-only by design. |
| Stakeholder acceptance | ✅ Per-story | Each story approved under senior review; 4.6 only after the CRITICAL was fixed. |
| Technical health | 🟡 Watch | Kernel clean and catalog frozen; carried Low debt (D1–D5) + new Medium runtime/substrate items (E1–E4) + Medium submodule drift (D6). |
| Unresolved blockers | 🟡 Two classes | Substrate read-surface limits (E1/E2) and unexecuted live lanes (E4). Neither blocks the *domain*; both bound the *runtime proof*. |

**Significant discovery for any future planning:** the realized architecture diverged from the planning `architecture.md` in three concrete, verifiable ways — a new runnable host project (`src/Hexalith.Works`) that the v1 project-set table omits, the Aspire pin moving 13.4.3 → 13.4.5, and the runtime folders (`Reminders/`, `Recovery/Cascade/`, `Runtime/`) landing under that host rather than expanding `Hexalith.Works.Reactor`. These are not defects — they are the correct adapter-edge realization of the "reactor outside the kernel" decision — but the architecture document predates them. They are reconciled in §11.

---

## 11. Post-Retro Documentation Sweep

Per Action Item 6, every candidate doc was verified by reading its current content and comparing it
line-by-line against the actual Epic 4 implementation code and project layout. Updates were applied
**only** where a real doc-vs-code discrepancy was confirmed; proposed updates were **discarded** where the
doc already matched the code.

**Verified accurate — no change needed (proposed update discarded because code matches docs):**

| Doc | Verified against | Verdict |
|---|---|---|
| `README.md` | `Directory.Build.props` root submodules; build/test commands; AppHost existence | Submodule-init lists exactly the three referenced root submodules; `dotnet test` + direct-binary sandbox fallback both valid; the "Works-specific Aspire host" mention is correct. (No AppHost-run section = incompleteness, not an error.) |
| `docs/boundary-decision-record.md` | `ExecutorBinding.cs`, `src/Hexalith.Works/` | Notes for all of 4.1–4.6 present; `PartyId`-only references, no executor-kind discriminator, `AuthorityLevel` carried-not-enforced, EventStore-owns-concurrency, runtime-at-host-edge all match code. |
| `docs/whats-next-projection.md` | `WhatsNextQueueProjection.cs`, `WhatsNextOrdering.cs`, `WhatsNextQueryAuthorization.cs`, `WhatsNextItem.cs`, `WhatsNextProjectionChange.cs` | Eligible set `{Queued, Assigned}`, Priority→DueDate→identity ordering (both-null last), read-model fields, change-signal seam, plain non-polymorphic record (catalog 36) all match. |
| `docs/lifecycle-transition-matrix.md` | `WorkItemLifecycle.cs`, `WorkItemState` `Apply` | 9-state matrix, claim/assign/requeue/terminal cells, and the 4.2/4.3 notes are 1:1 with the code switch. |
| `docs/eventstore-api-surface-constraints.md` | `src/Hexalith.Works/` (Program.cs, aggregate wrapper, Reminders/, Recovery/, Runtime/), `Directory.Packages.props`, `StreamsController` | Story 4.5/4.6 sections accurate: aggregate wrapper + 14 `Handle`s, `/project` dispatcher, deterministic reminders, cascade checkpoints, the 13.4.5 pin, and the per-aggregate stream-read limit all confirmed. |
| `docs/work-roll-up-projection.md` | `WorkItemRollUpProjection.cs` et al. | Epic 3 roll-up rules (terminal-zero, own vs rolled, unit-mismatch fail-closed, tenant equality per hop) still hold; Epic 4 did not touch them. |
| `docs/work-tree-shape-guard.md` | `WorkTreeAttachmentGuard.cs`, `WorkTreeDepthPolicy.cs`, `TerminalCascadeTranslator.cs` | Guard precedence, default max depth 32, `SpawnChild.MaxDepth = 32` duplication (D1), and the pure cascade translator all still match. |

**Updated for verified discrepancies (doc contradicted the code/layout):**

| Doc | Discrepancy found vs code | Update applied |
|---|---|---|
| `architecture.md` — v1 project-set table | The table omitted the runnable adapter-edge host `Hexalith.Works` (exists at `src/Hexalith.Works/`, the only project allowed to reference EventStore runtime / Dapr / ASP.NET). | Added a `Hexalith.Works` row describing the host and its runtime folders; noted the AppHost does not fork `ServiceDefaults`. |
| `architecture.md` — Aspire version (3 places) | Pinned at `13.4.3` in the stack table, the Infrastructure section, and the tech-stack summary, but `Directory.Packages.props` pins **13.4.5** (forced by `Hexalith.EventStore.Aspire`). | Updated all three to `13.4.5` with the EventStore-alignment reason. |
| `architecture.md` — reactor-placement note | Said runtime dispatch/checkpoint/reminder wiring "remain deferred to Epic 4 (Story 4.6)". | Marked **realized**; clarified the runtime landed in `src/Hexalith.Works`, not in `Hexalith.Works.Reactor` (which stays pure). |
| `architecture.md` — directory tree (`Reactor/` node) | Showed `WorkItemReactor.cs` + `Dispatch/`/`Cascade/`/`Timer/` "Dapr-bound" folders that do not exist; the Reactor is pure (only translator files). | Replaced with the actual pure translator files; inserted the `src/Hexalith.Works/` host node with `Reminders/`, `Recovery/Cascade/`, `Runtime/`, `Projections/`, `Queries/`. |
| `architecture.md` — directory tree (`Projections/` node) | Listed `Abstractions/`/`Handlers/`/`Actors/`/`Services/`/`Configuration/` (don't exist) and a `Services/` "rebuild (shadow+swap)" claim that contradicts the checkpoint-per-aggregate model. | Corrected to the actual `Strategies/` + `Models/`; noted online rebuild is checkpoint-per-aggregate in the EventStore substrate, not shadow+swap. |
| `architecture.md` — `AppHost.cs` comment | Said it "wires kernel + reactor + reminders + topology"; the host actually composes via cross-repo `IProjectMetadata`, and reminders/cascade/recovery live in the Works host. | Corrected to "orchestrates topology: EventStore + shared state store + the Works host". |
| `CHANGELOG.md` | The Epic 4 capabilities were absent from "Added", and "Deferred" still listed the runtime/durable layer as "planned for Epic 4 (Story 4.6)" — but it shipped. | Added six Epic 4 "Added" entries (uniform binding, assign/handoff, single-claim-wins, what's-next queue, Aspire pipeline host, runtime layer); replaced the stale "Deferred" note with what genuinely remains deferred (live Tier-3 lanes, substrate read-surface limits, Theme 3–6 surfaces). |

---

*Retrospective generated autonomously from sprint-status, story records 4.1–4.6, dev notes, senior reviews, `../../tests/test-summary.md`, `architecture.md`, the PRD, and `epics.md`. No time-based estimates are included by design.*

---
epic: epic-assign-discover-and-operate-work-reliably
date: 2026-06-17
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

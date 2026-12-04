---
epic: epic-coordinate-durable-work-trees-and-sagas
date: 2026-06-17
---

# Epic 3 Retrospective — Work Tree Roll-Up and Durable Await

- **Project:** Hexalith.Works
- **Date:** 2026-06-17
- **Facilitator:** Amelia (Senior Software Engineer)
- **Project Lead:** Administrator
- **Mode:** Autonomous (YOLO) — synthesized from sprint-status, story records, dev notes, reviews, architecture, PRD, and epic definitions.
- **Retrospective type:** First recorded retrospective in this repository. Epic 1 and Epic 2 retrospectives were marked `optional` in `../../archive-v6/sprint-status.yaml` and were not run, so there is no prior Works retro to follow up against. Continuity below is reconstructed from the story records of Epics 1–3.

---

## 1. Epic Summary & Metrics

Epic 3 delivered the full **pure-domain** slice of the work tree: tenant-safe tree shape, child spawning, recursive remaining-effort roll-up, heterogeneous-unit safety, suspend/resume on await-conditions, and terminal cascade through active descendants. Every runtime/durable half (Dapr dispatch, reminders, checkpoint persistence, Aspire recovery) was deliberately deferred to Epic 4 (Story 4.6).

| Story | Title | Status | Net tests after story |
|---|---|---|---|
| 3.1 | Guard Tenant-Safe Work Tree Shape | done | 351 |
| 3.2 | Spawn Child Work from a Parent | done | 386 |
| 3.3 | Maintain Recursive Roll-Up with Per-Child Sequence | done | 404 |
| 3.4 | Preserve Heterogeneous Unit Subtotals | done | 416 |
| 3.5 | Suspend and Resume on Await-Conditions | done | 457 |
| 3.6 | Cascade Terminal Work Through Active Descendants | done | 481 |

**Delivery metrics**

- Stories completed: **6 / 6 (100%)**.
- Test suite growth: **332 → 481 green** (+149 across the epic), split UnitTests 389 / IntegrationTests 63 / ArchitectureTests 28 / PropertyTests 1 (FsCheck 100 generated cases).
- Build health: **0 warnings / 0 errors** at every story boundary (Release build is warnings-as-errors).
- Serialization catalog: **31 → 36** durable payloads (14 events + 14 commands + 8 rejections).
- Production incidents: **0** (no runtime deployed yet — pure-domain slice).
- Review outcomes: **6 / 6 Approved.** One CRITICAL finding (Story 3.3, auto-fixed); remaining findings were Medium/Low, predominantly documentation and record-keeping.

**Quality & technical health**

- Kernel purity (`P0_WorkItemKernelRemainsPure`) held green across all six stories — no clock, RNG, I/O, Dapr, or EventStore envelope access in `Handle`/`Apply`.
- Dependency direction (`DependencyDirectionTests`) held: `Contracts` → only `EventStore.Contracts`; `Server`/`Projections`/`Reactor` reference inward to `Contracts` only.
- Schema evolution stayed strictly additive (no `V2`, no renames, backward-compatible deserialization of older payloads).

---

## 2. Participants

Roles reconstructed from the story records (all six stories implemented by GPT-5 / GPT-5 Codex dev agents under autonomous senior review):

- Amelia (Senior Software Engineer) — facilitating, dev execution.
- Alice (Product Owner) — scope/FR coverage.
- Charlie (Senior Dev) — architecture & purity guard.
- Dana (QA Engineer) — coverage gap-filling passes.
- Administrator (Project Lead) — review authority (Jérôme Piquot signed reviews for 3.4–3.6).

---

## 3. What Went Well

1. **A pure, caller-fed design pattern that compounded.** Story 3.1's `WorkTreeAttachmentGuard` (validate from caller-supplied facts, zero I/O) became the reusable foundation that 3.2 (`SpawnChild`) consumed unchanged. The same "pure mechanical translator" shape from 3.5 (`ChildCompletionResumeTranslator`) was mirrored by 3.6 (`TerminalCascadeTranslator`) — added additively, **with no fitness-guard relaxation**.
2. **"Verify, don't re-implement" reconciliation.** Stories 3.4 and 3.6 both opened with a Task 1 reconciliation that *proved* prior stories already satisfied much of the new ACs, avoiding speculative scope. Story 3.6 needed **no production code change** to the aggregate or lifecycle — existing terminal idempotency + roll-up zeroing already made cascade idempotent. This honored the SM-C1/SM-C2 counter-metrics (don't grow the kernel; don't over-fit deferred themes).
3. **Lessons propagated across stories.** Story 3.3's CRITICAL (a property test using one fixed tree while claiming to generate trees) was directly applied in 3.4, which was explicitly directed to *genuinely generate* varied unit combinations and the degraded case. 3.5/3.6 property/translator tests followed suit.
4. **Defense-in-depth on tenant safety and unit safety.** Tenant equality is re-checked at every roll-up traversal hop and again in the cascade translator; unit-mismatch is guarded on the write side (command rejection) *and* mirrored read-side (fail-closed "refuse + retain + flag", never coerce).
5. **Clean architectural boundaries held under pressure.** Even when a "logging" requirement (3.4 AC#5) collided with a Contracts-only projection, the team produced `RollUpProjectionDiagnostic` as pure metadata-only data for a future adapter rather than injecting `ILogger` into the kernel.

---

## 4. What Was Challenging

1. **Test-count bookkeeping drift — the dominant recurring finding.** Dev Agent Record counts drifted from `../../tests/test-summary.md` in **3.2** (375→386), **3.3**, **3.4** (332/27→335/28), **3.5** (stale debug log), and **3.6** (dev claim 477 vs review 481). Each was caught at review (Medium/Low) and corrected. The numbers were never *wrong in the suite* — only mis-recorded in the narrative.
2. **Dev pass under-covers; a QA gap-filling pass is consistently required.** Every story needed a follow-up QA pass to reach approval: 3.1 (+4), 3.2 (+11), 3.4 (+3), 3.5 (**+22**). The first implementation pass repeatedly left coverage gaps (notably property-generator breadth and boundary cases).
3. **`dotnet test` is unusable in the sandbox.** Across all six stories, Microsoft.Testing.Platform named-pipe permissions block solution-level `dotnet test`; the reliable path is restore → build → run the xUnit v3 binaries directly under `bin/Release/net10.0/`. This friction is carried from Epic 2 and will directly impede Epic 4's runtime/integration-heavy stories (4.5, 4.6).
4. **Constants that cannot be physically shared across the purity boundary.** `SpawnChild.MaxDepth = 32` (Contracts) duplicates `WorkTreeDepthPolicy.DefaultMaxDepth = 32` (Server) because Contracts cannot reference Server. The mitigation is a doc-comment sync requirement only — a standing drift risk.
5. **EventStore projection-model mismatch surfaced but unresolved.** Story 3.3 noted the live EventStore source exposes a stateless full-replay `/project` seam via `IDomainProjectionHandler`, while the architecture/`docs/eventstore-api-surface-constraints.md` describe checkpoint-per-aggregate pausable rebuild. The pure projection logic was built first and runtime adapter wiring deferred — but the two models must be reconciled before any Epic 4 projection adapter lands.

---

## 5. Key Insights

- The pure-core / deferred-runtime split is paying for itself: each story shipped a fully tested domain behavior whose runtime counterpart is a separate, named, deferred seam. The risk is that **all** of that deferred runtime work is now concentrated in Epic 4 — especially Story 4.6.
- Idempotency designed once (terminal no-op in the lifecycle table) removed the need for a cascade-specific dedup mechanism entirely. Good invariants reduce later code.
- The single source of truth discipline works: `docs/lifecycle-transition-matrix.md` is mirrored 1:1 by `WorkItemLifecycle.cs`, and 3.6 explicitly refused to add a second cascade transition table.

---

## 6. Carried Technical Debt (entering Epic 4)

| # | Item | Origin | Severity | Status |
|---|---|---|---|---|
| D1 | `SpawnChild.MaxDepth = 32` literal duplicates `WorkTreeDepthPolicy.DefaultMaxDepth`; kept in sync by doc comment only. | 3.2 | Low | Open |
| D2 | Cross-tenant *ancestor* reuses `WorkItemCannotReferenceParentFromAnotherTenant` with the ancestor placed in the `Parent` field — imprecise diagnostic. Decision on a dedicated rejection was deferred to 3.2 and not actioned. | 3.1 | Low | Open |
| D3 | `WorkTreeAttachmentFacts.ProposedParentDepth` defaults to `1` — a foot-gun for deep-parent callers who forget to pass real depth (would under-count and bypass max-depth). | 3.1 | Low | Open |
| D4 | Roll-up read model recomputes value, `Degraded`, and diagnostics via three independent full-subtree traversals per `Get`/`Snapshot` (O(N·subtree)); memoization deferred. | 3.4 | Low | Accepted |
| D5 | `WorkItemSuspended` retains both the new `AwaitConditions` set and a legacy single nullable `AwaitCondition` — value-inequality between migrated-legacy and new-path events. Harmless (`Apply` reads only the set); required by backward-compat. | 3.5 | Low | Intentional |
| D6 | Unrelated submodule pointer drift for `Hexalith.FrontComposer` and `Hexalith.Parties` left in the working tree. **Still present in `git status` at retro time.** | 3.2 | Medium | Open |

---

## 7. Next Epic Preview — Epic 4: Shared Work Execution and Builder Runtime Validation

Epic 4 (Stories 4.1–4.6, currently `backlog`) shifts from pure domain to **runtime validation**: uniform party executor binding, assign/reassign/hand-off, single-claim-wins, the tenant "what's next" queue, and — critically — proving the command/event pipeline and reminder/reactor recovery under the Aspire host.

**Dependencies on Epic 3 work**

- **4.1 (Uniform Party Executor):** builds on `ExecutorBinding` / `PartyId` (already carried; `AuthorityLevel` carried-not-enforced).
- **4.3 (Single-Claim-Wins):** depends on translating EventStore's ETag-based `ConcurrencyConflictException` into a Works domain rejection (per `docs/eventstore-api-surface-constraints.md`) — there is no `expectedVersion` append API. `Claim` is already the single `InProgress`-entry act in the lifecycle table.
- **4.4 (What's Next queue):** consumes the roll-up read models and the both-null "sorts last" schedule fact established in Epic 2/3.
- **4.5 (Prove pipeline under Aspire) & 4.6 (Prove reminder/reactor recovery):** these are where **the entire deferred runtime layer of Epics 2 + 3 lands** — runtime cascade dispatch, await-condition reminders (`DateReached`/`ExternalSignal` timers), checkpoint persistence, reminder reconciliation, AppHost restart recovery, and the projection runtime adapter (`IDomainProjectionHandler`).

**Preparation gaps**

- The deferred-runtime backlog is concentrated in 4.6. It carries cascade dispatch, await reminders, checkpoint-rebuild alignment, and recovery proof simultaneously — a sequencing/risk hotspot.
- The EventStore projection model (stateless full-replay seam vs checkpoint-per-aggregate rebuild) must be reconciled before 4.5/4.6 wiring.
- The `dotnet test` sandbox blocker must be resolved or have a sanctioned workaround before 4.5/4.6, which are inherently integration/runtime tests.

---

## 8. Action Items

**Process**

1. **Treat `../../tests/test-summary.md` as the single source of truth for counts; reconcile the Dev Agent Record against it before requesting review.** Owner: Amelia (Dev). Success: zero test-count findings in Epic 4 reviews.
2. **Make a QA gap-filling pass an explicit, expected step of each story, not a remediation.** Owner: Dana (QA). Success: first review pass finds no missing-coverage CRITICAL/HIGH.
3. **Resolve or document a sanctioned workaround for `dotnet test` in the sandbox before Epic 4 kickoff.** Owner: Charlie (Senior Dev). Success: 4.5/4.6 integration tests run through a documented, repeatable command.

**Technical**

4. **Reconcile the EventStore projection model** (stateless full-replay `/project` vs checkpoint-per-aggregate rebuild) and update `docs/eventstore-api-surface-constraints.md` + architecture wording before any projection adapter lands. Owner: Charlie. Priority: High (blocks 4.5/4.6).
5. **Decide D2** (dedicated cross-tenant-ancestor rejection vs reuse) and **D1** (single-source the depth default) during 4.x tree-touching work. Owner: Amelia. Priority: Low.
6. **Clean up the D6 submodule pointer drift** (`Hexalith.FrontComposer`, `Hexalith.Parties`) so it stops appearing in every story's working tree. Owner: Administrator. Priority: Medium.

**Documentation**

7. **Refresh outward-facing docs that predate the domain kernel** — `README.md` (still says "scaffold"; build/test instructions incomplete) and `CHANGELOG.md` (only lists the scaffold). Owner: Paige (Tech Writer). (Addressed in the post-retro documentation sweep — see §11.)

---

## 9. Critical Path Before Epic 4

1. **Reconcile EventStore projection model** (Action 4) — blocks 4.5/4.6 projection adapter wiring.
2. **Resolve `dotnet test` sandbox blocker** (Action 3) — blocks runtime/integration proof in 4.5/4.6.
3. **Sequence Story 4.6's deferred-runtime backlog** — it concentrates cascade dispatch + await reminders + checkpoint rebuild + recovery proof; consider whether any sub-slice should move earlier (e.g., reminder seam alongside 4.3/4.4).

---

## 10. Readiness Assessment

| Dimension | Status | Note |
|---|---|---|
| Story completion | ✅ Complete | 6/6 done, all reviewed/approved. |
| Testing & quality | ✅ Strong | 481 green, 0 warnings; coverage genuinely generated, not placeholder. |
| Deployment | ⚪ N/A | Pure-domain slice; no runtime deployed. Runtime proof is Epic 4. |
| Stakeholder acceptance | ✅ Per-story | Each story approved under senior review. |
| Technical health | 🟡 Watch | Kernel clean; carried Low debt (D1–D5) + Medium submodule drift (D6); EventStore model reconciliation outstanding. |
| Unresolved blockers | 🟡 Two | `dotnet test` sandbox blocker and EventStore projection-model mismatch — both must clear before Epic 4's runtime stories. |

**Significant discovery for Epic 4 planning:** Epic 4 (specifically 4.6) inherits the *entire* deferred runtime surface of Epics 2 and 3. This is not a defect in Epic 3 — it is the planned consequence of the pure-core/deferred-runtime strategy — but it means Epic 4 should be planned with explicit attention to (a) the EventStore projection-model reconciliation and (b) de-concentrating Story 4.6. No Epic 3 deliverable contradicts the existing Epic 4 plan; the plan is sound but 4.6 is load-bearing.

---

## 11. Post-Retro Documentation Sweep

Per the retro's documentation action item, every implementation doc was verified by reading the
current doc content and comparing it line-by-line against the actual Epic 3 implementation code.

**Verified accurate — no change needed (proposed update discarded because code matches docs):**

| Doc | Verified against | Verdict |
|---|---|---|
| `docs/lifecycle-transition-matrix.md` | `WorkItemLifecycle.cs` | Transition matrix, per-state cancel/expire (AR-13), and idempotent no-op list are **1:1** with the code `switch`. |
| `docs/work-tree-shape-guard.md` (guard) | `WorkTreeAttachmentGuard.cs`, `WorkTreeDepthPolicy.cs` | Precedence (tenant → second-parent → cycle → depth), root depth = 1, default max depth 32, uncapped breadth all match. |
| `docs/work-tree-shape-guard.md` (cascade) | `TerminalCascadeTranslator.cs`, `CascadeDescendant.cs` | Cancelled→Cancel, Expired→Expire, fail-closed tenant equality, terminal-skip, input-order all match. |
| `docs/work-roll-up-projection.md` | `WorkItemRollUpProjection.cs`, `WorkItemRollUp.cs`, `RolledRemaining.cs`, `RollUpProjectionDiagnostic.cs` | Per-child-sequence LWW, tenant-equality per hop, terminal-zero, single-rolled-only-when-one-unit, metadata-only diagnostics, `Degraded` flag all match. |
| `docs/boundary-decision-record.md` | `src/` ports & value objects | Epic 3 added coordination facts only; no new sibling reference and no boundary change. |
| `docs/eventstore-api-surface-constraints.md` | EventStore usage | Forward-cautionary note still accurate; projection runtime adapter not yet wired, so nothing is contradicted (reconciliation is Action 4). |

**Updated for verified discrepancies:**

| Doc | Discrepancy found vs code | Update applied |
|---|---|---|
| `README.md` | Submodule init listed only `Hexalith.EventStore` + `Hexalith.Tenants`, but the build also requires `Hexalith.PolymorphicSerializations` (the `[PolymorphicSerialization]` source generator) per `Directory.Build.props` — following the README would fail the build. Also called the solution a "scaffold" and showed only one of four test projects. | Added `Hexalith.PolymorphicSerializations` to the init command; replaced "scaffold" with "solution"; listed all four test projects and the sandbox named-pipe workaround. |
| `CHANGELOG.md` | "Unreleased" listed only the scaffold, omitting the entire work-item kernel, lifecycle, burn-down, roll-up, await/resume, and cascade delivered across Epics 1–3. | Added a capability-grouped `Added` list (Epics 1–3) plus a `Deferred` note for the Epic 4 runtime layer. |
| `architecture.md` | The "v1 project set" table omitted `Hexalith.Works.Reactor`, even though Epic 3 resolved open decision **D-1** by creating it as a dedicated pure-translator project. | Added a `Hexalith.Works.Reactor` row and recorded the D-1 resolution in the reactor placement note. |

---

## 12. Next Steps

1. Review this retrospective and the documentation sweep results.
2. Clear the two critical-path blockers (EventStore projection model; `dotnet test` sandbox).
3. Resolve D6 submodule drift.
4. Begin Epic 4 planning with explicit de-concentration of Story 4.6's runtime backlog.

---

*Retrospective generated autonomously from sprint-status, story records 3.1–3.6, dev notes, senior reviews, `architecture.md`, the PRD, and `epics.md`. No time-based estimates are included by design.*

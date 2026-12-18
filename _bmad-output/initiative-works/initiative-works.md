---
type: initiative
title: Hexalith.Works
status: in-progress
sources:
- _bmad-output/initiative-works/prd-works-2026-06-14/prd-works-2026-06-14.md
- _bmad-output/initiative-works/brief-works-2026-06-14/brief-works-2026-06-14.md
- _bmad-output/initiative-works/sprint-change-proposal-2026-06-15/sprint-change-proposal-2026-06-15.md
- _bmad-output/initiative-works/sprint-change-proposal-2026-06-26/sprint-change-proposal-2026-06-26.md
- _bmad-output/initiative-works/sprint-change-proposal-2026-07-21/sprint-change-proposal-2026-07-21.md
- _bmad-output/initiative-works/sprint-change-proposal-2026-09-05/sprint-change-proposal-2026-09-05.md
- _bmad-output/initiative-works/sprint-change-proposal-2026-09-06/sprint-change-proposal-2026-09-06.md
- _bmad-output/initiative-works/sprint-change-proposal-2026-09-13/sprint-change-proposal-2026-09-13.md
- _bmad-output/initiative-works/sprint-change-proposal-2026-09-14/sprint-change-proposal-2026-09-14.md
- _bmad-output/initiative-works/sprint-change-proposal-2026-09-15/sprint-change-proposal-2026-09-15.md
- _bmad-output/initiative-works/sprint-change-proposal-2026-11-20/sprint-change-proposal-2026-11-20.md
- _bmad-output/initiative-works/sprint-change-proposal-2026-11-21/sprint-change-proposal-2026-11-21.md
- _bmad-output/initiative-works/archive-v6/epics.md
companions:
- _bmad-output/initiative-works/architecture-works/architecture-works.md
- _bmad-output/initiative-works/ux-works-2026-06-14/DESIGN.md
- _bmad-output/initiative-works/ux-works-2026-06-14/EXPERIENCE.md
---

# Hexalith.Works

## Description

Coordinate obligations, effort, responsibility, scheduling, and durable work trees in the Hexalith ecosystem. Works owns the coordination facts and references sibling-owned data by ID.

## Outcome

Builders and Executors can create and advance tenant-scoped work, recover durable coordination after interruption, and operate it through Platform without expanding the domain boundary.

## Requirements

- R1 (FR-1): A builder or Executor can create a root Work Item with at minimum an Obligation description and a Tenant context, optionally supplying an initial Estimated effort (+Unit), Schedule, and Executor Binding. Ordinary creation cannot supply a parent reference; child creation is an origin-restricted Reactor act under FR-16.
- R2 (FR-2): A Work Item holds a human-readable Obligation description and an optional reference to an Expectation resolved via the `IExpectationResolver` port.
- R3 (FR-3): A Work Item carries Estimated, Done, and Remaining effort, each tagged with the item's Unit.
- R4 (FR-4): A Work Item carries a Priority and an optional Due Date that establish its standing in a contended queue.
- R5 (FR-5): A Work Item references at most one parent and zero-or-more children, and may hold one or more Await-Conditions while Suspended. The edge behind each reference is owned by the Work-Tree Registry; only durable child-creation evidence makes the edge `Attached` and authoritative, after which the parent records its child-reference bookkeeping. *(Amended 2026-09-13 — supersedes the 2026-09-08 ChildSpawned-first attachment rule.)*
- R6 (FR-6): The aggregate enforces a defined set of legal transitions. The forward path is `Created → Assigned | Queued → InProgress → Suspended → InProgress → Completed`; in addition, `Assigned ↔ Queued` is bidirectional (FR-18), Cancelled and Expired are reachable from every non-terminal state, and terminal Rejected is reachable only from `Assigned` with `Requeue = false` (FR-10).
- R7 (FR-7): Each state change and progress fact is recorded as a past-tense Domain Event capturing the acting Party, timestamp, and verbatim payload.
- R8 (FR-8): An Executor can report progress in the item's Unit; the item completes either when Remaining reaches 0 through progress or when the Executor explicitly completes it. *(Amended 2026-09-08 — product decision on completion semantics; was "complete by Remaining=0".)*
- R9 (FR-9): Any tenant member (authority carried-not-enforced in v1 — FR-19) can re-estimate remaining effort and change Priority/Due Date as first-class facts. *(Amended 2026-09-08; was "An authorized Executor".)*
- R10 (FR-10): A Work Item can terminate abnormally via Cancel or Expire; a bound Executor can Reject an assignment.
- R11 (FR-11): The system maintains a Roll-Up projection where each Work Item exposes its own Remaining and its subtree-rolled Remaining. The single-item access rule in §9 governs both values. *(Amended 2026-11-20.)*
- R12 (FR-12): The Roll-Up does not silently sum incompatible Units.
- R13 (FR-13): Attaching a child enforces an acyclic, single-parent, single-tenant tree within a bounded depth. The guard is enforced by the **Work-Tree Registry** when the edge is reserved, evaluated against the registry's own state (no staleness window); the Work Item re-asserts the registry-supplied ancestry/depth facts when it records the spawn, as an assertion check, not as the authority. *(Amended 2026-09-08 — AD-21; was "Spawning enforces …".)*
- R14 (FR-14): An `InProgress` Work Item can suspend on one or more valid, non-null typed Await-Conditions. An empty collection or an invalid member cannot suspend the item. *(Amended 2026-11-20 under the September 15 decision.)*
- R15 (FR-15): The Reactor (FR-26) submits Resume commands. When several triggers are eligible, the first matching Resume committed in the Work Item’s serialized command order wins. Collection position, message timestamp and wall-clock arrival confer no priority. *(Amended 2026-11-20.)*
- R16 (FR-16): A Work Item can gain one or more children, optionally suspending itself awaiting them. The **public act is the Work-Tree Registry's reserve command**, which carries the complete child-creation payload verbatim (Obligation, optional Estimated/Unit, Schedule, Executor Binding, Conversation reference, and whether the parent suspends awaiting the child). The Registry authorizes creation, the Reactor submits the origin-restricted child Create (FR-1), durable child-creation evidence makes the edge `Attached`, and only then does the Reactor submit the parent’s `SpawnChild` to record the child and apply the reserved suspension choice. `SpawnChild` is not builder-facing and never makes the edge authoritative. *(Amended 2026-09-13 — aligned with the latest AD-21 sequence.)*
- R17 (FR-17): A Work Item can be bound to an Executor and moved to a different Executor regardless of executor kind. `Assign`/reassign is the operation before work starts; the dedicated `Handoff` act is its auditable active-work counterpart.
- R18 (FR-18): A Work Item can be pushed (assigned to a specific Executor) or pulled (placed in a shared queue and claimed), and can move between modes.
- R19 (FR-19): The Executor Binding carries an AuthorityLevel describing what the Executor may do; v1 stores it as part of the contract without branching on its value. v1 nevertheless enforces the actor-to-binding and trusted-origin relationships in §9.
- R20 (FR-20): The system exposes a read-side query returning a tenant's claimable/assigned Work Items ordered by Priority then Due Date, in two views: **an Executor's next work** and **the tenant's coordination view**. *(Consumer named 2026-09-08.)*
- R21 (FR-21): Identities, dialogue, persistence, isolation, and IDs are Reference Value Objects resolved on demand from the owning module.
- R22 (FR-22): The domain depends on `IExpectationResolver` and `IExecutorRouter` as ports, with a no-LLM `IExpectationResolver` implementation shipped in v1.
- R23 (FR-23): v1 includes a written owns-vs-references boundary decision record as a tracked artifact.
- R24 (FR-24): Works exposes the canonical EventStore domain-service host, and a platform-owned Aspire AppHost composes Works with EventStore and shared infrastructure for local manual and automated testing. *(Amended 2026-09-05: was "Run the kernel under an Aspire host" owned by Works — sprint-change-proposal-2026-09-05 §4.1.)*
- R25 (FR-25): The kernel is exercisable through its command/event pipeline in automated tests without production adapters.
- R26 (FR-26): The **Reactor** performs every behavior that spans more than one aggregate: the FR-16 child-creation sequence, resuming a parent when its child completes (FR-15), cascading termination through a subtree (FR-10), and issuing date or expiry reminders (FR-10, FR-15). It is a mechanical process manager that translates Domain Events into commands and lives outside the `WorkItem` and Work-Tree Registry aggregates. The aggregates' `Handle` stays pure and single-aggregate (§9); the Reactor is the one place a cross-aggregate step may be taken. *(Amended 2026-09-14 — aligns the summary with FR-16's adopted sequence.)*

## Constraints

- C1 (PRD §10): Keep Works domain-centric. Use the EventStore domain-service SDK and Platform-owned hosting, with no Works-owned AppHost, direct Dapr integration, or duplicated sibling capability.
- C2 (PRD §§4, 8, 10): Maintain tenant isolation, authenticated actor provenance, historical replay, stable discriminators, and compatible durable contracts.
- C3 (PRD §§5, 6): Keep Works v1 out of UI, MCP/CLI/email adapters, routing and cost engines, and sibling-owned stores.
- C4 (PRD §§9–11): Verify traceable behavior through focused kernel, architectural, and persisted runtime gates.

## Done when

- The v1 work item lifecycle, effort semantics, scheduling, and executor binding meet the PRD’s functional and negative cases.
- Durable tree, Roll-Up, and Saga behavior is recoverable and tenant-safe.
- Platform topology and persisted proofs satisfy the applicable operational, authorization, compatibility, and rollback gates.
- The migrated planning record distinguishes delivered acceptance from forward requirements.

## Boundaries

v1 covers the coordination kernel and thin domain boundary. User interfaces, agent or operator channel adapters, and production routing stay with their owning modules.

## References

- prd — `_bmad-output/initiative-works/prd-works-2026-06-14/prd-works-2026-06-14.md`
- architecture — `_bmad-output/initiative-works/architecture-works/architecture-works.md`
- design — `_bmad-output/initiative-works/ux-works-2026-06-14/DESIGN.md`
- experience — `_bmad-output/initiative-works/ux-works-2026-06-14/EXPERIENCE.md`
- historical forward requirement map and acceptance — `_bmad-output/initiative-works/archive-v6/epics.md`
- historical status and action items — `_bmad-output/initiative-works/archive-v6/sprint-status.yaml`
- current deferred-work ledger — `_bmad-output/initiative-works/deferred-work.md`
- path-bound historical evidence — `_bmad-output/implementation-artifacts/evidence`

## Notes

- Proof packets remain at their original paths. Historical acceptance is carried forward without marking more work complete.
- Decision: 2026-12-08 — Adopted the 12 historical upstream sources (`brief-works-2026-06-14`, 10 applied `sprint-change-proposal-*` docs, and `archive-v6/epics.md`) into `sources:`. Explicitly retained the remaining 9 non-companion historical runs (`brainstorming-session-2026-06-14-0910`, `implementation-readiness`, `implementation-readiness-report-2026-06-15`, superseded `architecture-works-2026-09-06` and `architecture-works-2026-09-08`, and `architecture-validation-2026-09-05`/`09-08`/`09-12`/`11-21`) in place without sweeping them into `companions:` so existing cross-references stay intact.
- Decision: 2026-12-08 — Closed Epic 5 (`status: done`) and routed its six Dev retro follow-ups (A1–A6) to `_bmad-output/backlog/story-harden-epic-5-recovery-lifecycle-and-governance-follow-ups.md`. Kept Epic 4 (`epic-assign-discover-and-operate-work-reliably`) and `initiative-works` `in-progress` pending a `bmad-retrospective` over Stories 4.7–4.16 before final Epic 4 and initiative closeout.
- Action item: Epic 1 — Charlie (Senior Dev) (done 2026-12-08) — Kernel source-not-package guarantee restored (`HexalithCommonsFromSource=true` in `Directory.Build.props`, enforced by `DependencyDirectionTests.P0_ExternalHexalithDependenciesUseDebugSourceAndReleasePackages` and `scripts/verify-source-debug.py`).
- Action item: Epic 1 — Amelia (Dev) (done 2026-12-08) — Architecture-fitness SDK pin aligned with `global.json` (`11.0.100`, `P0_GlobalJsonPinsSdkAndTestRunnerWithoutPlatformHostingSdk` green).
- Action item: Epic 1 — Winston (Architect) (open) — Decide one malformed-payload policy and make it uniform across aggregate, projection descriptors and decoder; Apply(ConversationLinked) throws where Apply(ReEstimated) tolerates. Add JsonRequired to ConversationLinked.ConversationCorrelationId and a fitness test that no Apply overload throws on a null value-object member.
- Action item: Epic 1 — Charlie (Senior Dev) (partial — remaining: `Status==Unknown` early-return in `EnsureEstablishedIdentityMatches`; all 15 `WorkItemEventStoreAggregate.Handle` wrappers now validate identity, and the hardcoded `"LinkConversation"` message is routed to backlog story 1 / A6).
- Action item: Epic 1 — Winston (Architect) (open) — Re-open DW-6: ConversationCorrelationId was closed as opaque on the condition that key or topic adoption would define validation; Story 1.5 made it an exact-equality conflict key. Normalize and cap it, and test that a padded retry links idempotently.
- Action item: Epic 1 — Amelia (Dev) (partial — remaining: delete or supersede stale `_bmad-output/implementation-artifacts/bmad-build-auto-result-1-5-link-a-conversation-after-creation.md` reading `status: blocked`; DW attribution and Story 1.5/4.8 audit were repaired in `spec-five-deferred-tracking-integrity.md`).
- Action item: Epic 1 — Administrator (done 2026-12-08) — Superseded by v7 migration: Epics 1–3 are `done`, legacy `sprint-status.yaml` archived under `archive-v6/`, and action items tracked here.
- Action item: Epic 1 — Dana (QA) (partial — remaining: `.slnx` filesystem glob set-equality in `ScaffoldGovernanceTests` and per-csproj `TreatWarningsAsErrors` check in `BuildConfigurationTests`; `TimeProvider` is now banned in `RuntimeAdapterGovernanceTests`).
- Action item: Epic 1 — Dana (QA) (open) — Replace the sibling-data denylist with a structural check: ShouldNotContain(displayName) is ordinal so partyDisplayName defeats it, and the NFR-11 guard matches only typeof(Expectation) exactly.
- Action item: Epic 1 — Winston (Architect) (partial — remaining: enable `GenerateDocumentationFile` beyond `Contracts` and settle repo-wide `.gitattributes` line endings; `NuGetAudit` policy and test are closed).
- Action item: Epic 1 — Paige (Tech Writer) (open) — Align the two boundary seams: IExecutorRouter is declared abstraction-only and fitness-guarded while IExpectationResolver is described as delivered but is reachable from no command and registered nowhere. Also record or drop the existing-correlation disclosure in WorkItemConversationLinkRejected.
- Action item: Epic 1 — Administrator (done 2026-12-08) — Epic 1 and Epic 2 retrospectives were run on 2026-09-13 and remaining lens findings carried into `deferred-work.md`.
- Action item: Epic 2 — Amelia (Dev) (done 2026-12-08) — Delivered by Story 5.1 (overflow-safe progress and `NextSequence` ordinal preflight; accepted in Epic 5 retro).
- Action item: Epic 2 — Charlie (Senior Dev) (done 2026-12-08) — Delivered by Story 5.2 (singular executable `WorkItemLifecycle` and mechanical `docs/lifecycle-transition-matrix.md` verification; accepted in Epic 5 retro).
- Action item: Epic 2 — Dana (QA) (done 2026-12-08) — Delivered by Story 5.4 (assembly-derived `DurableContractDiscovery` / `WorkItemDurableCatalog` completeness and golden corpora; accepted in Epic 5 retro).

## Completion decision for 2026-12-08

Decision: Close Epic 4’s delivered Development baseline after its [accepted-with-open-items retrospective](tickets/epic-assign-discover-and-operate-work-reliably/epic-assign-discover-and-operate-work-reliably-retrospective.md). Keep `initiative-works` **in progress and proceed to Epic 6+ planning**. All five historical epics are done and R1–R26 have a trace mapping. That is not evidence that the full amended v1 requirements have shipped. The lifecycle baseline, persisted Development hosting and rollback, and migrated planning record are supported by the Epic 4 and [Epic 5](tickets/epic-stabilize-the-work-item-contract-and-planning-record/epic-stabilize-the-work-item-contract-and-planning-record-retrospective.md) closeouts. Two v1 outcomes still prevent initiative closure:

- **Authoritative work trees and child recovery** (R1, R5, R13, R16, R26). Make the [AD-21 Work-Tree Registry](architecture-works/architecture-works.md#ad-21-target-assumption--the-work-tree-registry-is-the-sole-topology-authority) the sole attachment authority. Prove one winner in a competing-parent race, exact fenced child creation and attachment, parent termination ordering, and once-logical attach and resume across restart and replay. The delivered parent-stream path is not a substitute for registry arbitration. Start Epic 6 planning with this capability because the other tree claims depend on the authoritative edge.
- **Verified executor and query authority** (R11, R17–R20, C2). Plan this as a separate outcome, not a second hosting migration. Prove the dedicated Handoff from the authenticated outgoing executor and actor-to-binding rules, the current executor’s active-item and Roll-Up access after Claim or Handoff, denial to the former executor even with a delayed projection, and independently authorized coordinator access without widening queue eligibility. Bind both Works queries to the authenticated caller and prove negative cases before state reads. The [PRD](prd-works-2026-06-14/prd-works-2026-06-14.md) defines these behaviors and the [query adoption guide](../../docs/sdk-projection-query-adoption.md) records the current gap. Treat caller binding as an immediate owner priority even if the Registry is the first epic planned.

The [Epic 5 maintenance backlog](../backlog/story-harden-epic-5-recovery-lifecycle-and-governance-follow-ups.md) keeps snapshot-only recovery and its other follow-ups. The [deferred ledger](deferred-work.md) retains gateway-mediated Abort for the next exact-input Platform requalification. These are not new epics by themselves. Production and real-data admission, notification transport, UI, channel adapters, routing and cost governance remain separate from this Works v1 decision. The split above is a planning recommendation. No new epic or story has been started or added to the board.

---
epic: epic-advance-work-through-a-trustworthy-lifecycle
date: 2026-09-13
verdict: rejected
criteria: declared
headless: false
---

# Epic 2 Retrospective

## Epic summary

Epic 2 originally delivered **Reliable Single-Item Lifecycle and Burn-Down** through five stories. All five are `done`; `detect-epic --epic 2` returned `story_count: 5`, an empty `pending_stories` list, and `epic-2-retrospective: optional` (`_bmad-output/initiative-works/archive-v6/sprint-status.yaml`).

- **Diff range:** `fb757f2952ab2cd54e997d345df03918ad33d7d0^..c1ba6bb79ed18c749e9690d922c4afa86dd276ea`, including the first story commit. The range contains five non-merge commits and no merge commits. The bundled evidence script attributed them one-to-one to Stories 2.1 through 2.5 by the `story-2.N` commit subjects.
- **Story 2.1:** `fb757f2` — Define the lifecycle state machine (`_bmad-output/initiative-works/tickets/epic-advance-work-through-a-trustworthy-lifecycle/tickets/story-define-the-lifecycle-state-machine-plan.md`, baseline `6ea70b7`).
- **Story 2.2:** `ccf73c5` — Record raw-act events and replay state (`_bmad-output/initiative-works/tickets/epic-advance-work-through-a-trustworthy-lifecycle/tickets/story-record-raw-act-events-and-replay-state-plan.md`, baseline `fb757f2`).
- **Story 2.3:** `cbf1cba` — Report progress with unit-tagged burn-down (`_bmad-output/initiative-works/tickets/epic-advance-work-through-a-trustworthy-lifecycle/tickets/story-report-progress-with-unit-tagged-burn-down-plan.md`, baseline `ccf73c5`).
- **Story 2.4:** `1814301` — Re-estimate and reschedule work (`_bmad-output/initiative-works/tickets/epic-advance-work-through-a-trustworthy-lifecycle/tickets/story-re-estimate-and-reschedule-work-plan.md`, baseline `cbf1cba`).
- **Story 2.5:** `c1ba6bb` — Complete, cancel, reject, and expire work (`_bmad-output/initiative-works/tickets/epic-advance-work-through-a-trustworthy-lifecycle/tickets/story-complete-cancel-reject-and-expire-work-plan.md`, baseline `1814301`).

### Evidence inventory

- **Declared criteria:** available in the five story artifacts and in the contemporaneous Epic 2 specification at commit `c1ba6bb`, `_bmad-output/initiative-works/archive-v6/epics.md:533-719`. The current uncommitted planning rewrite defines a materially different seven-story Epic 2 at `_bmad-output/initiative-works/archive-v6/epics.md:433-755`; it is analyzed as planning drift, not substituted retroactively for the delivered criteria.
- **Architecture and PRD:** available at `_bmad-output/initiative-works/architecture-works/architecture-works.md` and `_bmad-output/initiative-works/prd-works-2026-06-14/prd-works-2026-06-14.md`, with later uncommitted reconciliation artifacts present.
- **Sprint status:** available and parseable. Its current working-tree changes, including Epic 1 retrospective actions, pre-date this run and are preserved.
- **Previous retrospective:** `_bmad-output/initiative-works/tickets/epic-create-and-integrate-a-tenant-safe-work-kernel/epic-create-and-integrate-a-tenant-safe-work-kernel-retrospective.md` and its 13 open action items in `../../archive-v6/sprint-status.yaml` are available for follow-through.
- **Session evidence:** the orchestration log is available at `_bmad-output/story-automator/orchestration-1-20260615-182114.md:169-219`. Raw monitor/parser outputs were repeatedly unavailable or cleaned up, as recorded at lines 173-215, so process analysis is limited to that durable summary rather than reconstructed session reasoning.
- **Historical validation:** each story artifact records a clean Release build and direct execution of all four test projects; the final Story 2.5 record reports 332/332 passing tests at `_bmad-output/initiative-works/tickets/epic-advance-work-through-a-trustworthy-lifecycle/tickets/story-complete-cancel-reject-and-expire-work-plan.md:356-411`. Current-state behavior is verified separately below.

## Findings

Disposition is stated for every finding. “Fix now” means a proposed remediation or reconciliation
action below; this retrospective does not apply product-code or planning changes.

### A. Spec-to-implementation reconciliation

**A1 — the delivered progress path violates its overflow-safe clamping criterion.** Story 2.3 AC 1–3
requires Remaining never to fall below zero and positive over-progress to clamp at zero and complete.
`WorkItemEffort.Report` first evaluates `Done + doneDelta` and only then calls `Math.Min`
(`src/Hexalith.Works.Contracts/ValueObjects/WorkItemEffort.cs:28-35`). Decimal addition throws when the
sum exceeds `decimal.MaxValue`; therefore a valid positive report against a sufficiently large effort
throws instead of returning the promised clamped result. `git blame` attributes the expression to
Story 2.3 commit `cbf1cba`, and the existing boundary test uses only `7 + 5`
(`tests/Hexalith.Works.UnitTests/WorkItemProgressTests.cs:160-169`). — **fix now; blocking.**

**A2 — the declared “one lifecycle authority” is not actually one authority.** Story 2.1 AC 6 says
later lifecycle stories must reference the matrix rather than choose behavior locally. The matrix
calls itself the single source of truth (`docs/lifecycle-transition-matrix.md:3-11`), but
`ReportProgress`, `ReEstimate`, and `RescheduleWorkItem` each implement their own status policy in
`WorkItemAggregate` (`:277-280`, `:328-331`, `:364-367`) instead of consulting
`WorkItemLifecycle.Decide`. Even for the nine acts that do consult the table, handlers branch only on
`LifecycleOutcome.Decision`; no production code consumes its `Target` value
(`src/Hexalith.Works.Server/Aggregates/LifecycleOutcome.cs:22-31`). A table/handler target mismatch can
therefore compile and pass the current tests. — **fix now; blocking.**

**A3 — current planning material is not a trustworthy description of the delivered epic.** At
`c1ba6bb`, Epic 2 was the five-story delivery recorded in sprint status. The current uncommitted
`epics.md:433-755` instead defines seven differently scoped stories and names contracts not present in
source (`CorrectProgress`, `ProgressCorrected`, `WorkItemReopened`, and a dedicated handoff act). That
rewrite may be a valid future plan, but it cannot serve as the as-built record without an explicit
mapping and provenance boundary. — **fix now (spec reconciliation).**

**A4 — the post-epic requirements disagree on downward re-estimation and add unimplemented bounds.**
Current PRD FR-8/FR-9 says a downward re-estimate leaves `Done > Estimated` visible as overrun
(`prd.md:216,225`), whereas architecture AD-17 says ReEstimate clamps Done (`architecture.md:264-275`)
and current code/tests do clamp it (`WorkItemEffort.cs:38-45`;
`WorkItemReEstimateTests.cs:80-96`). The PRD also added a 1,000-character optional-note bound on
2026-09-08 (`prd.md:197-205`), but the three Epic 2 handlers persist `command.Note` without a bound
(`WorkItemAggregate.cs:300-307,345-354,370-378`). These later requirements are not retroactive Epic 2
acceptance criteria; they are unresolved forward-planning decisions. — **fix now (spec reconciliation
and story the chosen behavior).**

### B. Architecture delta

**B1 (win) — Epic 2 widened only the intended contract edge and introduced no Works-layer cycle.**
The epic added the PolymorphicSerializations library and generator to `Contracts`; `Server` remained a
single-edge consumer of `Contracts`. Current evaluated references and the exact allowlists in
`DependencyDirectionTests.cs:7-47` retain that shape. — **accept as-is.**

**B2 (later remediation) — the temporary dependency warning suppression did not survive.** At
`c1ba6bb`, the two new Polymorphic project references carried
`AdditionalProperties="TreatWarningsAsErrors=false"`. Current
`src/Hexalith.Works.Contracts/Hexalith.Works.Contracts.csproj:11-13` no longer disables that property;
only the pre-existing EventStore reference scopes `NuGetAudit=false`. — **accept as-is; resolved after
the epic.**

### C. Duplication, pattern divergence, and size

**C1 — matrix, handlers, prose, and tests duplicate the transition policy.** The nine-act switch lives
in `WorkItemLifecycle.cs:21-77`; three more act policies live in `WorkItemAggregate`; the Markdown
matrix repeats all outcomes; and `WorkItemLifecycleTests.cs:42-156` hand-copies the table again. The
fitness test only checks that status and command tokens occur somewhere in the document
(`LifecycleTransitionMatrixDocTests.cs:36-66`), not that cells equal executable policy. This is the
mechanism behind A2. — **fix now with A2.**

**C2 — the catalog is complete today but its completeness proof is circular.** The shared catalog is
a hand-authored 40-item list with a hand-authored `Count = 40`
(`tests/Hexalith.Works.IntegrationTests/WorkItemV1Catalog.cs:15-92`). Registration asserts that same list
against that same count and merely requires the global resolver to contain *at least* 40 derived types
(`WorkItemSerializationRegistrationTests.cs:25-39`). The two golden corpora bind fixtures
bidirectionally to catalog entries, which is strong for listed payloads, but a new decorated contract
omitted from the list can leave the suite green. — **fix now (verification gate).**

**C3 — high churn produced large files, but not an evidenced god class.** The epic changed 83 files
(+6,576/−76). `WorkItemAggregate` received +291 lines during the range and is now 515 lines;
`WorkItemState` received +117 and is now 252. Both remain cohesive around command decisions and replay
respectively. The actionable issue is duplicated policy, not size alone. — **accept as-is; monitor
after A2.**

**C4 — `AttemptedAct` uses two naming grammars.** Lifecycle-table rejections persist short act names
such as `Assign` and `Complete`, while progress/planning/link rejections persist command type names such
as `ReportProgress` and `RescheduleWorkItem` (`WorkItemAggregate.cs:162-179,266,280,331,367,410`). The
Story 2.5 review already recorded this at `orchestration-1-20260615-182114.md:215`. These are now durable
diagnostic values; renaming existing values would itself be a compatibility change. — **accept as-is
for v1, but freeze the mapping as part of A2's tests.**

### D. Independent review lenses

The required review ran three independent lenses over the exact epic diff and commit-subject claims:
adversarial critique, edge cases, and verification gaps. Reports were rechecked against current source;
stale reports were dropped rather than converted into actions.

**D1 — sequence ordinals have unchecked exhaustion boundaries.** `NextSequence` performs
`(state?.Sequence ?? 0) + 1` (`WorkItemAggregate.cs:478-482`). At `long.MaxValue` it wraps; the two-event
progress-completion and spawn-suspend paths can wrap their second event from `long.MaxValue - 1`
(`:118-145`, `:299-315`). That breaks Story 2.2's ordering premise rather than failing explicitly.
There is no maximum-sequence test. — **fix now with A1 as numeric-boundary hardening.**

**D2 — aggregate identity is checked on only one command path.** Of the 15 adapter wrappers, only
`LinkConversation` accepts a `CommandEnvelope` and compares its domain/tenant/aggregate identity
(`src/Hexalith.Works/WorkItemEventStoreAggregate.cs:108-123`); only that pure handler checks established
state identity (`WorkItemAggregate.cs:381-419,491-501`). This is already tracked precisely by
`epic-1-retro-item-4-extend-the-envelope-payload-identity-che`; no duplicate Epic 2 action is added.
— **defer to the existing tracked item.**

**D3 — three focused regression gaps remain.** ReEstimate success is tested only from `InProgress`,
although the documented policy accepts all five live statuses
(`WorkItemReEstimateTests.cs:22-265` versus `docs/lifecycle-transition-matrix.md:101-121`); the exhaustive
lifecycle matrix does not assert `AttemptedAct` for its rejected cells
(`WorkItemLifecycleTests.cs:579-599`); and C2's catalog membership is not derived from the Contracts
assembly. — **fix now through A2/C2.**

**D4 (wins from later hardening) — several diff-only reports no longer hold.** Current source rejects a
duplicate `CreateWorkItem` (`WorkItemAggregate.cs:18-25`), rejects nonzero initial Done (`:34-36`),
retains effort while consuming corrupted negative/mismatched `ReEstimated` events
(`WorkItemState.cs:183-200`), validates unknown executor enum sentinels
(`ExecutorBinding.cs:13-32`), and freezes rejection payloads in both writer and compatibility corpora.
Those reports described the historical diff boundary but are not current findings. — **accept as-is;
later remediation verified.**

### E. Delivery process

**E1 — fallback recovered stalled sessions, but evidence durability was weak.** Stories 2.1 and 2.2
completed on first attempts. Stories 2.3–2.5 repeatedly stalled in create/dev/automation and succeeded
after switching agents (`orchestration-1-20260615-182114.md:187-215`). The durable summary preserved the
outcome, but raw monitor/parser outputs were unavailable or cleaned throughout. — **accept the fallback;
defer evidence-retention improvement to normal orchestration maintenance.**

**E2 — the original retrospective silently disappeared.** The orchestrator logged Epic 2's retro as
skipped after a non-blocking timeout and immediately continued to Epic 3
(`orchestration-1-20260615-182114.md:218-220`). This is already covered by
`epic-1-retro-item-13-escalate-a-skipped-retrospective-instead`; no duplicate action is added.
— **defer to the existing tracked item.**

## Behavior verification

- `dotnet build Hexalith.Works.slnx --configuration Release --no-restore -m:1 -v minimal` — **passed**.
- `tests/Hexalith.Works.UnitTests/bin/Release/net10.0/Hexalith.Works.UnitTests` — **568 passed**.
- `tests/Hexalith.Works.PropertyTests/bin/Release/net10.0/Hexalith.Works.PropertyTests` — **3 passed**
  (100 generated cases per property).
- Eight Epic 2-focused integration classes, run through the direct xUnit v3 executable — **45 passed**:
  lifecycle contract flow, progress, re-estimate/reschedule, raw-act additivity, polymorphic
  registration, both golden corpora, and canonical sequencing.
- The full deterministic integration lane (all integration tests except the five Docker/Aspire smoke
  classes) — **314 passed**.
- `Hexalith.Works.ArchitectureTests` — **236 passed, 1 failed**. The failure is
  `BuildConfigurationTests.P0_GlobalJsonPinsSdkTestRunnerAndAspireSdk`: the test expects SDK `10.0.400`
  while `global.json:3` pins `10.0.401`. This is the pre-existing
  `epic-1-retro-item-2-turn-the-architecture-fitness-gate-green`, not an Epic 2 regression.
- A direct Aspire start reached Dapr orchestration only after the first restore attempt timed out. One
  start then failed before Works became available because Dapr Sentry could not add
  `/var/run/dapr/credentials` (`no space left on device` inside the container), despite free host disk
  and inodes. An initial unfiltered integration run also observed transient `eventstore` startup
  failures in two reminder-smoke facts. Both exact facts were rerun in a retained xUnit session and
  **passed 2/2** through real Aspire/Dapr scheduler and restart behavior (469.263 s). All AppHosts and
  sidecars were then confirmed stopped. This transient environment failure is recorded but is not an
  Epic 2 product finding.

## Previous-retro follow-through

Every open Epic 1 action was checked. Status proposals are evidence-based only; sprint status remains
unchanged unless the user explicitly confirms a transition.

| Previous action selector | Current evidence | Status argued for |
|---|---|---|
| `epic-1-retro-item-1-restore-the-kernel-source-not-package-gu` | No `HexalithCommonsRoot`/from-source property exists; restored kernel assets still resolve `Hexalith.Commons.UniqueIds/2.30.0` from `lib/net10.0`. | no transition |
| `epic-1-retro-item-2-turn-the-architecture-fitness-gate-green` | Architecture suite still fails on `global.json` 10.0.401 versus the test's 10.0.400 (`BuildConfigurationTests.cs:11-20`). | no transition |
| `epic-1-retro-item-3-decide-one-malformed-payload-policy-and` | `Apply(ConversationLinked)` throws for null while `Apply(ReEstimated)` retains state and consumes the sequence (`WorkItemState.cs:183-215`). | no transition |
| `epic-1-retro-item-4-extend-the-envelope-payload-identity-che` | Only `LinkConversation` has an envelope-aware wrapper (`WorkItemEventStoreAggregate.cs:108-123`). | no transition |
| `epic-1-retro-item-5-re-open-dw-6-conversationcorrelationid-w` | `ConversationCorrelationId` still stores the supplied non-whitespace value without trim or length cap (`ConversationCorrelationId.cs:3-11`). | no transition |
| `epic-1-retro-item-6-reconcile-epics-md-with-the-as-built-epi` | The uncommitted `epics.md` rewrite demonstrates work, but still replaces the as-built Epic 1 and Epic 2 decompositions rather than mapping them; Obligation still has no 4,000-character bound. | `in-progress` proposed, awaiting confirmation |
| `epic-1-retro-item-7-fix-three-artifact-provenance-defects-re` | Deferred entries now cite Story 4.8, but `../../../implementation-artifacts/bmad-build-auto-result-1-5-link-a-conversation-after-creation.md:1-10` still says `blocked`. | `in-progress` proposed, awaiting confirmation |
| `epic-1-retro-item-8-repair-the-action-item-channel-sprint-st` | `action_items` now exists, but epics 1–3 remain `in-progress` despite all their stories being `done` (`../../archive-v6/sprint-status.yaml:48-70`). | `in-progress` proposed, awaiting confirmation |
| `epic-1-retro-item-9-close-three-guards-that-assert-less-than` | `TimeProvider` is now banned (`RuntimeAdapterGovernanceTests.cs:104-121`); the `.slnx` test still checks only that no csproj is a `<File>`, not set equality (`ScaffoldGovernanceTests.cs:100-115`). | `in-progress` proposed, awaiting confirmation |
| `epic-1-retro-item-10-replace-the-sibling-data-denylist-with-a` | The NFR-11 reflection guard still matches only properties whose type is exactly `Expectation` (`BoundaryPortTests.cs:70-91`); no structural replacement was found. | no transition |
| `epic-1-retro-item-11-fix-build-configuration-debts-epic-1-cre` | Root `NuGetAudit` remains false, no root `GenerateDocumentationFile` exists, and no `.gitattributes` exists (`Directory.Build.props:11-18`). | no transition |
| `epic-1-retro-item-12-align-the-two-boundary-seams-iexecutorro` | The resolver has one Server implementation but no production registration/use was found; the router remains intentionally implementation-free; the rejection still discloses both correlation IDs. | no transition |
| `epic-1-retro-item-13-escalate-a-skipped-retrospective-instead` | This human-invoked retrospective repairs the missing artifact, but no orchestration change that escalates future skipped retros was found. | no transition |

## Action items

All items below are proposals for the normal planning/dev loop; no product code or project contract was
changed by this retrospective.

1. **Make progress and payload sequencing overflow-safe.** Compare progress delta with Remaining before
   addition (or use an equivalent saturating operation), define explicit sequence-exhaustion behavior
   for one- and two-event results, and add `decimal.MaxValue`, `long.MaxValue`, and
   `long.MaxValue - 1` tests. **Owner:** Amelia (Dev). **Sources:** A1, D1.
2. **Make the lifecycle authority executable and singular.** Move progress/planning status decisions
   behind the shared policy; make handlers verify/use `LifecycleOutcome.Target`; mechanically compare
   or generate the Markdown matrix; add all-live-status ReEstimate coverage and assert the durable
   `AttemptedAct` mapping for every rejection. **Owner:** Charlie (Senior Dev). **Sources:** A2, C1, C4,
   D3.
3. **Reconcile Epic 2's planning contract before implementing the rewritten scope.** Preserve an
   explicit as-built five-story mapping, label the seven-story material as future/replacement scope,
   decide whether downward re-estimation preserves overrun or clamps Done, and story the chosen
   1,000-character note policy plus any new correction/handoff contracts. **Owner:** John (PM), with
   Winston (Architect) for AD-17. **Sources:** A3, A4.
4. **Derive durable-catalog completeness from the Contracts assembly.** Fail when a decorated command,
   success event, or rejection has no catalog sample, stable discriminator, and both required golden
   representations; keep fixture↔catalog checks bidirectional. **Owner:** Dana (QA). **Source:** C2,
   D3.

Existing Epic 1 items 2, 4, and 13 remain the owners for the SDK gate, cross-command identity, and
skipped-retro escalation respectively; they are intentionally not duplicated here.

## Acceptance verdict

**Rejected — declared criteria.** All five stories are marked `done`, and the current Release build,
568 unit tests, 3 property tests, and 45 focused integration tests pass. Those green paths do not cover
two unresolved failures against the declared criteria:

1. Story 2.3's promised positive-delta clamping can throw on decimal overflow before clamping (A1).
2. Story 2.1's explicit requirement that later lifecycle behavior use one authority is contradicted by
   three local handler policies and a token-only documentation gate (A2/C1).

Unchecked sequence exhaustion (D1) is an additional blocking ordering risk. With no human override,
the retrospective rules require a rejected verdict while a blocking criterion failure remains. The
`epic-2-retrospective` sprint key will still become `done`; that key records that this retrospective
ran, not that the epic passed.

## Open questions

1. Which current rule is intended for a downward re-estimate: preserve cumulative Done above Estimated
   as visible overrun (PRD), or clamp Done to Estimated (AD-17 and current code)?
2. Is the uncommitted seven-story Epic 2 a future re-baseline, or should it preserve the delivered
   five-story history and introduce the new correction/handoff work under new story identifiers?
3. Should prior Epic 1 action items 6, 7, 8, and 9 move from `open` to `in-progress` based on the partial
   evidence above? No status will change without explicit confirmation.

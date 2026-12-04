---
epic: epic-create-and-integrate-a-tenant-safe-work-kernel
date: 2026-09-13
verdict: accepted-with-open-items
criteria: declared
headless: false
---

# Epic 1 Retrospective — Create a Trustworthy Work Item Kernel

## Epic summary

**Epic:** 1 — Create a Trustworthy Work Item Kernel
**Detection:** `sprint_status.py detect-epic --epic 1` → `story_count: 5`, `pending_stories: []`, `retro_key: epic-1-retrospective`, `retro_status: optional`.
**Unfinished stories accepted over:** none — every Epic 1 story key is `done`.

### Stories

| Key | Artifact | Status | Implementation commit |
|---|---|---|---|
| `1-1-set-up-initial-project-from-starter-template` | `1-1-...md` (317 l, `baseline_commit: 0fe247f`) | done | `beba4f2`, `37b65f5` |
| `1-2-create-a-tenant-scoped-work-item` | `1-2-...md` (277 l, `baseline_commit: 37b65f5`) | done | `5f3e497` |
| `1-3-reference-sibling-modules-without-copying-data` | `1-3-...md` (250 l, `baseline_commit: 5f3e497`) | done | `b0687e2` |
| `1-4-expose-boundary-ports-and-decision-record` | `1-4-...md` (276 l, `baseline_commit: b0687e2`) | done | `6ea70b7` |
| `1-5-link-a-conversation-after-creation` | `spec-1-5-...md` (141 l, `baseline_commit: 33a27e2`) | done | `0b38153` |

### Diff ranges

Epic 1 has **two disjoint ranges** — stories 1.1–1.4 were built in one unattended run on 2026-06-15/16; story 1.5 was added by the 2026-09-05 correct-course and built on 2026-09-06, three months later.

- **Range A (1.1–1.4):** `0fe247f..6ea70b7` — 6 commits, 0 merges. 69 files, +3,622 code/config lines.
- **Range B (1.5):** `33a27e2..0b38153` — 1 commit, 0 merges. 41 files, +1,051 / −58.

Unattributed commits inside Range A: `beba4f2` (scaffold — Story 1.1 work, subject carries no story id) and `6e05d42` (ProjectReference-over-PackageReference guideline).

### Evidence inventory

| Evidence | Available | Source |
|---|---|---|
| Epic spec (as-built) | ✅ | `_bmad-output/initiative-works/archive-v6/epic-1-context.md` |
| Epic spec (`epics.md`) | ⚠️ see findings | HEAD copy is an unfilled template; working tree carries an uncommitted re-decomposition |
| Story artifacts 1.1–1.4 | ✅ | `_bmad-output/implementation-artifacts/1-{1..4}-*.md` |
| Story artifact 1.5 | ⚠️ | `spec-1-5-...md` (stories-mode spec, not the sprint-mode story key filename) |
| Commits / diff | ✅ | `git_evidence.py` over both ranges |
| Sprint status | ✅ | `_bmad-output/initiative-works/archive-v6/sprint-status.yaml` |
| Previous retro | n/a | Epic 1 is the first epic; epic-3 and epic-4 retros exist (run out of order) |
| `action_items` in sprint status | ❌ absent | No `action_items:` key exists in the file at all |
| Session logs | ⚠️ partial | `_bmad-output/story-automator/*` (Range A); `bmad-build-auto-result-1-5-*.md` (Range B, status `blocked`) |

## Findings

Every finding carries its source. Findings are grouped by aggregate view, then by review lens.
Disposition codes: **fix now** / **defer** / **accept as-is**.
Sections A–D are the aggregate views, F–H the review lenses. Section **E** is the live build-and-test
evidence and lives under **Behavior verification** below, where its one finding (E1) has its context.

### A. Spec-to-implementation reconciliation

**A1 — `epics.md` has never held Epic 1's real decomposition.** The committed copy is an unfilled
template: below `## Epic List` it contains only `## Epic {{N}}: {{epic_title_N}}` and
`### Story {{N}}.{{M}}: {{story_title_N_M}}` placeholders (`git show HEAD:_bmad-output/initiative-works/archive-v6/epics.md`,
lines 259/265). The working-tree copy (uncommitted, +1,857 / −280) now describes a *different* Epic 1:
four stories — 1.1 "Integrate Through a Stable Headless Contract", 1.2 "Create and Rehydrate a
Tenant-Scoped Work Item", 1.3 "Link a Conversation Without Owning Dialogue", 1.4 "Preserve Durable
Contract Compatibility" (`epics.md:261,299,342,385`). As built, Epic 1 was five differently-titled
stories (`../../archive-v6/sprint-status.yaml:49-53`; `../../archive-v6/epic-1-context.md:9-15`). The only artifact recording what Epic 1
actually was is `../../archive-v6/epic-1-context.md`, which is a compiled context file, not the project's epic spec of
record. — *disposition: fix now (spec reconciliation).*

**A2 — The re-decomposed Epic 1 carries an acceptance criterion the shipped code does not meet.**
Working-tree `epics.md` Story 1.2 requires "an Obligation of 1 to 4,000 characters" and a domain
rejection for "an empty, whitespace-only, or longer-than-4,000-character Obligation". No such bound
exists: `grep -rn "4000\|4_000\|MaxLength" src tests --include=*.cs` returns nothing, and
`src/Hexalith.Works.Contracts/ValueObjects/Obligation.cs:9` validates only
`ArgumentException.ThrowIfNullOrWhiteSpace(description)`. Provenance: the bound entered the PRD on
2026-09-08 (`prds/prd-works-2026-06-14/.memlog.md`, "item 6 autofix batch (17) … Obligation <=4000 and
note <=1000 bounds") — three months after Epic 1 shipped and two days after Story 1.5. This is the spec
moving forward, not an Epic 1 regression, but it is an open and currently unstoried gap sitting inside
Epic 1's territory. — *disposition: fix now (needs a story or an explicit deferral).*

**A3 — Story 1.5 is `done` with no story artifact under its sprint key, and its build-auto result says
`blocked`.** `../../archive-v6/sprint-status.yaml:53` reads `1-5-link-a-conversation-after-creation: done`, but no
`1-5-*.md` exists in `_bmad-output/implementation-artifacts/`. The artifacts are
`tickets/story-link-a-conversation-after-creation-plan.md` (stories-mode frontmatter, `status: 'done'`,
`baseline_commit: '33a27e2…'`) and `../../../implementation-artifacts/bmad-build-auto-result-1-5-link-a-conversation-after-creation.md`,
whose frontmatter reads `status: blocked` with "Blocking condition: dirty working tree…". The work did
land (`0b38153`), so the `blocked` artifact is stale and contradicts both the spec and sprint status.
Epic 1 is therefore a *mixed-mode* epic: four sprint-mode stories and one stories-mode spec.
— *disposition: fix now (delete or supersede the stale result artifact).*

**A4 — Story 1.5's deferred-work entries record Story 4.8's debt under Story 1.5's provenance.** All
four entries `0b38153` added to `../../deferred-work.md` carry
`source_spec: …/spec-1-5-link-a-conversation-after-creation.md`, yet every one describes concurrent
Story 4.8 topology work — Dapr placement/scheduler ports, mTLS `controlPlaneTrustDomain`, and the
scheduler's `--etcd-client-listen-address=0.0.0.0`. Their own text says "the concurrent Story 4.8".
Story 1.5 is a pure domain act that changed no hosting file. — *disposition: fix now (re-attribute).*

**A5 — No epic ever transitioned to `done`.** `sprint-status.yaml:48,55,62,70` all read `in-progress`,
although every story in epics 1, 2 and 3 is `done`. The file's own rule (line 14) says
"in-progress -> done: Manually when all stories reach 'done' status". — *disposition: fix now.*

**A6 — Epic 1 shipped two projects the ecosystem baseline forbids a domain module to ship, and the
deviation is three months old and still open.** `beba4f2` created
`src/Hexalith.Works.AppHost/` and `src/Hexalith.Works.ServiceDefaults/`, against
`references/Hexalith.AI.Tools/hexalith-llm-instructions.md:131-134` ("A domain module **must not** ship
its own `*.AppHost`, `*.Aspire`, or `*.ServiceDefaults` project, and must not re-implement … telemetry
sources, health checks …"). `ServiceDefaults/Extensions.cs` implements exactly the named categories:
`ConfigureOpenTelemetry`, `AddDefaultHealthChecks`, `MapDefaultEndpoints` (`/health`, `/alive`,
`/ready`) at lines 36, 64, 94. The deviation was *recorded*, not drifted — `../../archive-v6/epic-1-context.md:44` says
"do not remove them as part of Epic 1 work — Story 4.9 owns removal", and Story 1.1's artifact opens
with a "Superseded hosting target (approved 2026-09-05)" banner. But Story 4.9 is still `backlog`
(`../../archive-v6/sprint-status.yaml:79`), both projects still exist, and the real runtime host now contradicts the
AppHost: `src/Hexalith.Works/Hexalith.Works.csproj:26-30` states a domain module must NOT fork its own
ServiceDefaults and refuses the reference, while `src/Hexalith.Works.AppHost/Hexalith.Works.AppHost.csproj:17`
still takes it. — *disposition: defer (owned by Story 4.9), but the age is the finding.*

**A7 — `NuGetAudit=false` was set in Epic 1, flagged by Epic 1's own review for revisit, and never
revisited.** `Directory.Build.props:15` (created in `beba4f2`) disables package vulnerability auditing
repo-wide. Story 1.1's Review Findings patch says: "Revisit `NuGetAudit=false` … once references build
— re-enabling audit under `TreatWarningsAsErrors=true` can turn a package advisory into a build error,
so verify before flipping." It is still `false`, and unlike Epic 1's other deferrals it was never
entered into the `../../deferred-work.md` ledger. — *disposition: fix now.*

**A8 — The XML-documentation rule has no enforcement gate, and Epic 1 is where the build configuration
was authored.** `Directory.Build.props` (created `beba4f2`) sets `TreatWarningsAsErrors=true` but never
`GenerateDocumentationFile`, so CS1591 is never emitted; `.editorconfig` configures no SA16xx/CS1591
rule and `EnforceCodeStyleInBuild` is unset. The ecosystem rule requires XML docs on all public,
protected and internal members. This is the root cause behind finding C1 below. — *disposition: fix now.*

**A9 (win) — Epic 1's ports, decision record and catalog all held.** `IExpectationResolver`,
`IExecutorRouter`, `Expectation` and `ExpectationReference` are unchanged since 2026-06-16;
`LiteralExpectationResolver` is still the only resolver; `IExecutorRouter` still has zero
implementations and is now guarded by two independent fitness tests
(`BoundaryPortTests.cs:49-52`, `RuntimeAdapterGovernanceTests.cs:227-230`).
`docs/boundary-decision-record.md` grew 100 → 343 lines and was last updated 2026-09-08. The contract
catalog stands at exactly 15 commands / 15 success events / 10 rejections — the end state Story 1.5's
frozen spec named.

**A10 (win) — Epic 1's review deferrals were captured in a ledger and later closed.** DW-1, DW-2, DW-3
(from Story 1.1's review) and DW-4, DW-5 (from Story 1.3's review) are all `status: done` (2026-08-27,
via `bmad-loop` sweep bundles); DW-6 was closed by an explicit human decision on 2026-09-01. Notably
DW-1 — the transitive-blind kernel-purity test Epic 1 knowingly shipped — was resolved by replacing the
csproj text scan with a `obj/project.assets.json` closure walk
(`tests/…/FitnessTests/KernelDependencyPolicy.cs:406,1224`).

### B. Architecture delta

**B1 — The scaffold's first commit shipped the entire build graph gated off, and the fitness tests
stayed green through it.** At `beba4f2`, `Contracts`' only `ProjectReference` carried
`Condition="'$(EnableEventStoreContractsReference)' == 'true'"` — a property defined nowhere — and the
AppHost's whole topology `ItemGroup` carried `Condition="'$(EnableAppHostProjectReferences)' == 'true'"`
defaulted to `false` (`beba4f2:src/Hexalith.Works.Contracts/Hexalith.Works.Contracts.csproj:11`;
`beba4f2:src/Hexalith.Works.AppHost/Hexalith.Works.AppHost.csproj:7,12`). The realized build graph was
empty. Compounding it, 11 of 12 projects were registered in the `.slnx` as passive `<File>` entries
rather than `<Project>`, so `dotnet build Hexalith.Works.slnx` compiled only the AppHost
(`beba4f2:Hexalith.Works.slnx:51-62`). Both were caught by Story 1.1's own code review and fixed inside
Range A; `6ea70b7` has zero `Condition` attributes on any `ProjectReference`, all entries are
`<Project>`, and a new `P0_SlnxRegistersWorksProjectsAsBuildableProjects` test pins it
(`6ea70b7:ScaffoldGovernanceTests.cs:104`). — *disposition: accept as-is (found and fixed in-epic; the
lesson is B2).*

**B2 — Two fitness-test files answer the same question with contradictory methodology.**
`DependencyDirectionTests.ProjectReferenceNames` deliberately filters out any reference carrying a
`Condition` so it reflects the realized build graph
(`6ea70b7:DependencyDirectionTests.cs:114,136-148`). `ScaffoldGovernanceTests.P0_WorkItemServerDependsOnlyOnContracts`
asserts the same Server allowlist by loading raw XML with no condition handling
(`6ea70b7:ScaffoldGovernanceTests.cs:223-243`). A conditioned reference added to `Server.csproj` would
be counted present by one test and absent by the other. The raw-XML variant is still there today,
unchanged in substance (`ScaffoldGovernanceTests.cs:282-298`), even though the sibling purity test was
rewritten to walk `project.assets.json`. — *disposition: fix now.*

**B3 — Epic 1 knowingly shipped a kernel-purity test that could not see the violation it existed to
prevent.** `P0_KernelProjectsStayInfrastructureFree` read the *direct* csproj text and substring-matched
eight literals (`6ea70b7:ScaffoldGovernanceTests.cs:119-153`), so a `ProjectReference` to
`Hexalith.EventStore.Client` — which carries `Dapr.Client` — would have passed undetected. Story 1.1's
Dev Notes say so explicitly: "the test will stay green while purity is silently violated … do not let
the green fitness test create a false sense of purity in 1.2." The trap was never sprung: `Works.Server`
has exactly one `ProjectReference` (`Works.Contracts`) at all six Range-A commits and still does. The
gap was carried as DW-1 and closed 2026-08-27. — *disposition: accept as-is (closed).*

**B4 — `Reactor` was declared a kernel project by one artifact and an adapter by the test that
enforces kernel purity.** `P0_KernelProjectsStayInfrastructureFree` enumerated
`["Hexalith.Works.Contracts", "Hexalith.Works.Server", "Hexalith.Works.Projections"]` — Reactor absent
(`6ea70b7:ScaffoldGovernanceTests.cs:122-128`) — while Story 1.1's Dev Notes classify Reactor as adapter
ring. Reactor's direction was pinned separately (`DependencyDirectionTests.cs:10`), so nothing was
unguarded, but the two artifacts disagreed on what "kernel" means. Reactor is classified governed-kernel
today (`KernelDependencyPolicy.cs:10-22`). — *disposition: accept as-is (resolved by later work).*

**B5 — A fourth adapter-ring project appeared one day after Epic 1 closed and absorbed the dependency
Epic 1 deferred.** `src/Hexalith.Works/` was added by `d5cf5c7` (2026-06-17, Story 4.5). It uses
`Microsoft.NET.Sdk.Web`, references all four Epic-1 kernel/adapter projects plus
`Hexalith.EventStore.DomainService`, and pulls `Dapr.AspNetCore`, `Dapr.Actors`,
`Dapr.Actors.AspNetCore` (`src/Hexalith.Works/Hexalith.Works.csproj:1,17-40`). Epic 1's declared adapter
ring was `Reactor`, `AppHost`, `ServiceDefaults` — this is an undeclared fourth member, and it now holds
the actor and subscription plumbing (`Reminders/DateReminderActor.cs`,
`Runtime/Events/WorksDomainEventEndpointExtensions.cs`). Epic 1's kernel boundary held *because* this
project took the infrastructure. — *disposition: accept as-is (records why the bet paid off).*

**B6 (win) — No cycle, and the kernel's transitive closure was genuinely infrastructure-free.** The
12-project graph at `6ea70b7` is a DAG; Contracts is a sink within Works and AppHost the only fan-out
node. At Epic 1's pinned EventStore submodule commit (`48d5126e`),
`Hexalith.EventStore.Contracts` referenced only `Hexalith.Commons.UniqueIds` — no Dapr, Aspire, ASP.NET
or EventStore.Client. Central package management held (no inline `Version=` anywhere), as did the
ProjectReference-not-PackageReference rule for Hexalith libraries.

**B7 (win) — Most of Epic 1's structure survived unchanged.** `Server → Contracts` only,
`Reactor → Contracts` only, `Projections → Contracts` only, `Testing` under `../../tests/` referencing
Contracts, `.slnx` not `.sln`, and the forbidden-project-fragment guard (no `.UI`/`.Mcp`/portal/
`.Security`/`.Routing`/`.Llm`/`.CostGovernance`/`.Email`/`.Channel`) are all still in force today
(`ScaffoldGovernanceTests.cs:22-34`). What changed was additive: submodules moved under `references/`
(`a31007e`), Contracts gained `Hexalith.PolymorphicSerializations` + its analyzer, and the test projects
widened their references.

### C. Duplication, pattern divergence and size

**C1 — XML documentation is absent from 20 of the 27 public types Range A added, covering 71 public
members.** Undocumented declarations include `Commands/CreateWorkItem.cs:5`,
`Events/WorkItemCreated.cs:6`, both Range-A rejections, `State/WorkItemState.cs:8` (16 undocumented
members on its own), all 14 value objects except `Channel`, and
`Server/Aggregates/WorkItemAggregate.cs:10`. No Range-A positional record carries `<param>` tags, which
the ecosystem rule requires. Range B reversed this completely: `LinkConversation.cs:6-11`,
`ConversationLinked.cs:7-14` and `WorkItemConversationLinkRejected.cs:7-13` all carry full `<summary>`
plus `<param>` tags. Root cause is A8 — nothing enforces it. — *disposition: fix now (the gate, A8);
defer (backfilling Range A's docs).*

**C2 — Value-object validation is written five different ways across 14 sibling files added in the
same range.** At `6ea70b7`: `ArgumentException.ThrowIfNullOrWhiteSpace` (6 files),
`ArgumentNullException.ThrowIfNull` (3), `ArgumentOutOfRangeException.ThrowIfNegative`
(`WorkItemEffort.cs:7-8`), hand-rolled `if`/`throw` with a custom message (`ExecutorBinding.cs:8-13`,
`WorkItemEffort.cs:10-13`), and no validation at all (`WorkItemSchedule.cs:3`). String normalization
diverges the same way: `Obligation.cs:10` and `ExpectationReference.cs:19` trim;
`ConversationCorrelationId.cs:8`, `Unit.cs:8` and `Expectation.cs:19` store raw. — *disposition: defer.*

**C3 — The `AggregateIdentity` validation trick is re-derived three times with three different private
constant vocabularies.** `PartyId.cs:7-8,13` uses `SampleTenantId="tenant"` / `Domain="party"`;
`WorkItemId.cs:7-8,13` uses `SampleTenantId="tenant"` / `Domain="work"`; `TenantId.cs:7-8,13` uses
`Domain="work"` / `SampleAggregateId="sample"`; `WorkItemState.cs:10` declares a fourth copy of
`Domain`. Each constructs a throwaway `AggregateIdentity` purely to borrow its validation.
— *disposition: defer.*

**C4 — Rejection-event naming uses two grammars, split across Epic 1's own two ranges.** Range A named
rejections as negated verb phrases (`WorkItemCannotBeCreatedWithoutObligation`,
`WorkItemCannotReferenceParentFromAnotherTenant`); Range B used the `…Rejected` suffix the rest of the
catalog settled on (`WorkItemConversationLinkRejected.cs:15`). Today 7 of 10 rejections use
`…Rejected`/`…Exceeded` and 3 use `WorkItemCannot…` — the two Epic-1 Range-A ones plus one sibling.
Renaming is a durable-discriminator change and is therefore forbidden by Story 1.4's own compatibility
rule. — *disposition: accept as-is (frozen by the additive-contract policy); record so later retros stop
re-flagging it.*

**C5 — Root discovery is genuinely shared; everything downstream of it is copy-pasted.**
`RepositoryRoot.cs` is used by all five fitness classes that need a root — no re-implementation
(`6ea70b7`). But `IsBuildOutput` exists as two character-identical copies
(`ScaffoldGovernanceTests.cs:251-253`, `DependencyDirectionTests.cs:157-159`), `ProjectNameFromReference`
as two copies differing only by a trailing `!`, the csproj glob-and-filter chain at four sites, and
`File.ReadAllText` at eight sites — two of which re-read the same file once per banned symbol inside a
`SelectMany` (`ScaffoldGovernanceTests.cs:188,216`). Partly converged since:
`KernelDependencyPolicy.IsBuildOutput` now exists and two callers delegate, while
`DependencyDirectionTests.cs:459` still globs directly. — *disposition: defer.*

**C6 — The shared fixture project was an empty shell for the whole of Range A, and Range B
re-implemented a fixture it already referenced.** At `6ea70b7`, `tests/Hexalith.Works.Testing/` held one
8-line marker class, `UnitTests.csproj:20` did not reference it, yet
`ScaffoldGovernanceTests.cs:19-26` asserted it must exist. The real `WorkItemStateBuilder` arrived in
Story 2.1 (`fb757f2`). Three months later Story 1.5 wrote a private
`InStatus(WorkItemStatus, ConversationCorrelationId?)` replaying the same nine-status ladder
(`WorkItemLinkConversationTests.cs:215-282`) while the project *did* reference the shared builder
(`UnitTests.csproj:23`) and 13 sibling test files were already consuming it. Story 1.5 also re-declared
the same fixture constants in three new files under three different names, when
`WorkItemV1Catalog.cs:27-42` already exposed them. — *disposition: fix now (consolidate 1.5's fixtures).*

**C7 — `WorkItemAggregate.cs`'s size is almost entirely later epics' doing.** 52 lines at `6ea70b7`,
460 by `33a27e2`, 515 at `0b38153`, 515 today. Epic 1 authored 107 of 515 lines (21%); `WorkItemState.cs`
78 of 252 (31%). The file is today one non-partial `public static class` holding 15 `Handle` overloads
covering the whole lifecycle plus 8 private helpers, with no XML documentation on any of them
(`src/Hexalith.Works.Server/Aggregates/WorkItemAggregate.cs:10,12,71,…,457`). Only two of the 15
handlers are Epic 1's (`CreateWorkItem` at :12, `LinkConversation` at :381). It is a genuine
single-responsibility class (command → `DomainResult`) that has grown to the edge of comfortable
reading. — *disposition: defer (not Epic 1's debt; flag for whoever next touches it).*

**C8 — Test method naming uses three grammars, two of them inside one project.** `ArchitectureTests`
mixes `P0_`/`P1_`+PascalCase (`ScaffoldGovernanceTests.cs:44`) with
`Subject_camelCaseSentence` (`BoundaryPortTests.cs:21`,
`BoundaryDecisionRecordTests.cs:26`); the domain test projects are uniformly
`Subject_snake_case_sentence`; the two scaffold placeholders are plain PascalCase. Range B is uniformly
snake_case. — *disposition: defer.*

**C9 — `Hexalith.Works.PropertyTests` contained no property test.** At `6ea70b7` its only test asserts
an assembly name: `typeof(Gen<int>).Assembly.GetName().Name.ShouldBe("FsCheck")`
(`ScaffoldPropertyTests.cs:9-13`); `ScaffoldIntegrationTests.cs:7-11` is the same pattern. This was
recorded as DW-3 and is now closed — real FsCheck `Prop.ForAll` coverage exists at
`WorkItemRollUpConvergencePropertyTests.cs:22-52`. — *disposition: accept as-is (closed).*

**C10 — Private static readonly fixture fields are PascalCase throughout, against the `_camelCase`
rule.** 9 sites in Range A, 15 in Range B; `.editorconfig:29-38` declares the underscore rule at
`severity = warning` with `applicable_accessibilities = private` and no modifier restriction. No
`_`-prefixed field appears anywhere in Epic 1's added files. — *disposition: accept as-is (PascalCase
for `static readonly` constants-in-all-but-name is a defensible reading; record it).*

**C11 (win) — Conventions that held with zero violations.** One public type per file; file-scoped
namespaces; Allman braces; `I`-prefixed interfaces and `Async`-suffixed async methods; Shouldly
everywhere with zero raw `Assert.` calls; `[Theory]` always paired with `[InlineData]`;
`ArgumentNullException.ThrowIfNull` on every `WorkItemState.Apply` overload. Critically, **zero**
`Guid.TryParse`/`Guid.Parse` on identity fields — the only occurrences are string literals inside the
fitness guard that forbids them (`ScaffoldGovernanceTests.cs:205`). Epic 1 added no logging at all, so
the `LoggerMessageAttribute` rule was never in play.


### D. Process (from the session logs)

Range A ran unattended under `_bmad-output/story-automator/orchestration-1-20260615-182114.md`. That
log is the most informative evidence in this retrospective.

**D1 — Epic 1's retrospective was triggered on 2026-06-16 and silently skipped.** The log reads:
"2026-06-16T13:34:20Z - Epic 1 complete: all stories done; triggering retrospective." immediately
followed by "2026-06-16T13:39:54Z - Epic 1 retrospective skipped: retro session stayed idle/no progress
and was cleaned up; continuing to next story." (`orchestration-1-20260615-182114.md:170-171`). Epics 3
and 4 got theirs the next day (`../epic-coordinate-durable-work-trees-and-sagas/epic-coordinate-durable-work-trees-and-sagas-retrospective.md`, `../epic-assign-discover-and-operate-work-reliably/epic-assign-discover-and-operate-work-reliably-retrospective.md`); Epic 1 and
Epic 2 did not. This is why Epic 1's retrospective is being run three months late, and why
`epic-1-retrospective` and `epic-2-retrospective` are still `optional` in sprint status
(`sprint-status.yaml:54,61`). The skip was logged but never escalated — nothing downstream treated a
missing retrospective as a condition to act on. — *disposition: fix now (process).*

**D2 — Three of Epic 1's four Range-A stories exhausted the 5-cycle review loop, and not one of those
15 cycles was spent on review findings.** Stories 1.1, 1.2 and 1.3 each ran review cycles 1/5 through
5/5 with the identical outcome — "idle prompt visible" or "monitor stalled, sprint-status remained
review" — then "Review loop exceeded max cycles; orchestration paused for decision"
(`orchestration-1-20260615-182114.md:124-128, 138-142, 153-157`). Each was recovered by hand or by a
Codex fallback review (`:130, :144-145, :159-160`). These are the only three review-loop exhaustions in
the entire 21-story run, and all three are Epic 1's. The loop was burning its budget on a stalled
harness, not on unresolved findings — but from the outside the two are indistinguishable, which is the
actual defect. — *disposition: fix now (process).*

**D3 — Epic 1 ran on the fallback model for almost every step, and Story 1.4 was the first story in the
run to complete clean.** For stories 1.1–1.3, `create`, `dev` and `automate` each failed on attempt 1
with `claude` and succeeded on attempt 2 with `codex` (`:119-120, 122-123, 132-137, 147-152`). Story 1.4
succeeded on attempt 1/5 for create, 1/5 for dev, 1/3 for automate and 1/5 for review
(`:162-168`). The run's own learnings file records the pattern: "early create/dev/review sessions often
returned to an idle prompt without producing the required artifact or sprint-status update. Codex
fallback reliably completed many stalled create/dev steps." (`learnings.md`). Epic 1 absorbed the
harness's shakedown cost for the whole 21-story run. — *disposition: accept as-is (record).*

**D4 — For most of Epic 1 the orchestrator could not read its own session output and fell back to
verifying against source.** "Parser returned invalid JSON, source verification used" (`:120`),
"Parser output unavailable because monitor output file was missing" (`:135, 136, 137, 144, 150, 152,
163, 165, 166`). The recovery was the right one — `learnings.md` elevates it to a recommendation ("treat
child-session text as advisory until sprint-status, story files, and tests agree") — but it means
Epic 1's completion signals were reconstructed from artifacts rather than observed. — *disposition:
accept as-is (the fallback is now the documented default).*

**D5 — Root-submodule gitlink drift was present throughout Epic 1 and is still present today.** The
Range-A diff carries a `Hexalith.FrontComposer` gitlink change (+1/−1) inside Story 1.3's commit, and
`learnings.md` records "Selective staging was required throughout because unrelated root submodule
gitlink drift was present." Epic 3's retro raised it as D6 and Action Item 6; Epic 4's retro recorded it
as "Not done (grew)" with six modified submodules. Today `git status` shows three
(`references/Hexalith.Builds`, `references/Hexalith.Commons`, `references/Hexalith.EventStore`) — so it
has shrunk but has now survived three retrospectives. — *disposition: defer (owned outside Epic 1, but
this is its third recurrence).*

### F. Diff-scope review — Adversarial lens

Run via `bmad-review` over the staged two-range diff. 21 findings returned; each was re-checked against
the primary source before being recorded here. **CONFIRMED** = I reopened the file and the claim holds.

**F1 (CONFIRMED) — As shipped, Epic 1's `CreateWorkItem` had no duplicate-create guard, and a second
create would have reset a live Work Item.** At `6ea70b7`, `Handle(CreateWorkItem, command, state)` used
its `state` parameter for exactly one thing — `state is null ? 1 : 2` — and never inspected
`state.Status`. `Apply(WorkItemCreated)` assigns every field unconditionally, so an at-least-once
redelivery against an established item would have emitted a second `WorkItemCreated` and reset its
status, obligation, effort, schedule, parent, binding and conversation. Every Range-A test passed `null`
for `state`, so no test could see it. The current code rejects when `CurrentStatus(state) != Unknown`
(`WorkItemAggregate.cs:19-25`) — added by a later story with no reference back to Epic 1. Nothing was
running in production during the window, so no data was harmed. — *disposition: accept as-is (already
fixed); the lesson is the process rule below.*
**Upstream lesson:** a handler that takes a nullable state must have at least one test per branch of
that parameter. Epic 1's review layers (Blind Hunter, Edge Case Hunter, Acceptance Auditor) all passed
this.

**F2 (CONFIRMED) — Epic 1 silently discarded caller-supplied `InitialEffort.Done`; the policy was later
reversed at the cost of a new durable type.** `NormalizeInitialEffort` at `6ea70b7` rebuilt any effort
with non-zero `Done` as `new WorkItemEffort(effort.Estimated, effort.Unit)` — dropping the value without
telling the caller — and a test pinned the coercion as intended. The current rule is refuse-don't-coerce,
realized by the `WorkItemInitialEffortRejected` rejection event. A private static helper made a
data-loss decision that later had to be unmade on a published contract. — *disposition: accept as-is
(reversed); record the lesson.*

**F3 (CONFIRMED) — `Apply(ConversationLinked)` throws on a malformed payload while its siblings tolerate
one, so a single bad event makes the aggregate permanently unloadable.**
`WorkItemState.cs:210-216` calls `ArgumentNullException.ThrowIfNull(e.ConversationCorrelationId)`.
`Apply(ReEstimated)` two overloads above (`:183-195`) does the opposite — it guards with
`if (e.Estimated >= 0)`, skips the bad value, and still consumes the ordinal. The projection layer also
takes the tolerant path: `WorkItemProjectionEventDecoder.cs:59-63` parks a malformed event. So three
layers written across three epics encode three different malformed-payload policies, and the aggregate's
is the only one that faults. There is no documented recovery path for a poisoned aggregate.
A Range-B test (`WorkItemLinkConversationTests.Null_conversation_link_replay_is_malformed_and_does_not_consume_its_ordinal`)
pins the throw as correct, so this is a deliberate choice — but it is deliberate in one place only.
— *disposition: fix now (decide one policy and make it uniform, or document why link is special).*

**F4 (CONFIRMED) — Story 1.4's expectation seam is unreachable from any command.**
`CreateWorkItem` declares `string? Obligation` and no `ExpectationReference` parameter
(`Commands/CreateWorkItem.cs:20`); the aggregate always builds `new Obligation(command.Obligation)` with
the reference defaulted to null. `grep -rn "LiteralExpectationResolver\|IExpectationResolver" src` finds
them nowhere outside their own files and one `<see cref>` — the resolver is registered in no container.
`Obligation.Reference` is therefore permanently null in every persisted payload. Story 1.4's own review
recorded the narrow version of this as `[INFO] … command-pipeline capture is deferred. No action.` The
sharper point it missed: `IExecutorRouter` is explicitly declared abstraction-only-for-v1 and guarded by
two fitness tests asserting zero implementations, while `IExpectationResolver` is presented as
*delivered* ("a no-LLM implementation is provided for v1") when nothing can reach it. The two seams have
opposite documentation and identical reachability. — *disposition: fix now (align the two seams'
descriptions in the boundary decision record, or wire the reference through `CreateWorkItem`).*

**F5 (CONFIRMED) — The conflict rejection hands the refused caller the correlation id they were refused.**
`WorkItemConversationLinkRejected` carries `ExistingConversationCorrelationId`, documented as "The
authoritative correlation already stored" (`Events/Rejections/WorkItemConversationLinkRejected.cs:12,18`).
Story 1.3's own acceptance criteria say "possession of the correlation ID does not disclose or authorize
Conversation content" and "safe diagnostic output excludes the submitted content and hidden envelope
details". Since v1's authority gate is bare tenant membership and `AuthorityLevel` is carried-not-enforced,
any tenant member can learn an existing conversation id by proposing an arbitrary one. Whether that
matters depends on Conversations' own authorization — but the decision is not recorded anywhere.
— *disposition: fix now (record the decision in the boundary decision record, or drop the field).*

**F6 (CONFIRMED, reframed) — The repo has a mixed line-ending tree, an `.editorconfig` that 88% of files
violate, and no `.gitattributes`.** `.editorconfig:8` mandates `end_of_line = crlf`. Measured: **34 of
276** tracked `.cs` files under `src/` and `../../tests/` contain CR; the other 242 are LF. There is no
`.gitattributes` at the repository root. `EnforceCodeStyleInBuild` is currently unset, which is the only
reason `IDE0055` + `TreatWarningsAsErrors=true` is not failing the build today.
*(The lens reported the tree as "entirely LF"; it is not — it is mixed, which is worse.)*
— *disposition: fix now (add `.gitattributes`, pick one ending).*

**F7 (NOT CONFIRMED — the lens was describing Epic 1's shipped state, which has since been fixed).**
The lens reported that `.editorconfig`'s "warning (not error) for scaffolding phase" comment makes the
analyzer policy void under `TreatWarningsAsErrors=true`. That was true of what Epic 1 shipped, but it is
no longer true of the tree. The current `.editorconfig` reads "Warnings are errors repository-wide; keep
analyzer severities explicit so editor and build policies cannot drift" and sets
`dotnet_diagnostic.CA1062/CA1822/CA2007.severity = error` outright; the misleading comment is gone and no
`WarningsNotAsErrors` escape hatch exists anywhere. **DW-2 is genuinely and completely closed** by the
2026-08-27 `dw-analyzer-severity-policy-alignment` sweep. The 10 `#pragma warning disable CA1822` blocks
in `WorkItemState.cs` are the deliberate per-site resolution of an error-severity rule, not residue.
— *disposition: accept as-is; no action.*

**F8 — Corroborates a known architecture gap, outside Epic 1's scope.** The lens argues that a spawned
child has no stream of its own, so `LinkConversation` against a child always returns
`WorkItemTransitionRejected(Unknown, …)` while the roll-up read model shows that child as `Created`
with a conversation link. The child-creation act is a known open item in the AD-21/AD-22 register
(registry-first child creation, Reserved → Creating → Attached), not something Epic 1 owned. Recorded
here as corroborating evidence; routed to the architecture owner, not to Epic 1. — *disposition: defer.*

**F9 — `ConversationCorrelationId` normalization: a closed decision that Range B's own change reopened.**
The VO validates only `ThrowIfNullOrWhiteSpace` — no trim, no length cap, no character class — while its
sibling reference VOs (`TenantId`, `WorkItemId`, `PartyId`) all normalize through `AggregateIdentity`
and `ExpectationReference` trims. This was filed as DW-6 and **closed by human decision on 2026-09-01**:
"ConversationCorrelationId is intentionally an opaque nullable dialogue reference and is not used in any
composite key or topic; future key or topic adoption must define validation then." Story 1.5, five days
later, made it an **exact-equality conflict key** (`WorkItemAggregate.cs:390`,
`existing == command.ConversationCorrelationId`) — which is the trigger condition DW-6 named for
revisiting. A retry that gains a leading space becomes a permanent conflict rejection rather than an
idempotent no-op. — *disposition: fix now (DW-6's stated revisit condition has been met).*

**F10 — Remaining adversarial findings, recorded without individual verification.** The lens also raised:
`Priority.Unknown = 0` sorting ahead of `Critical` with only a partial contract test (its consumer
`WhatsNextOrdering.PriorityRank` compensates by remapping); durable contract records not guarding their
own non-nullable members, which is why four downstream layers hand-rolled null checks; `LinkConversation`
being the only command with an envelope/payload identity check, and one that throws rather than rejects;
roll-up and aggregate encoding first-write-wins two different ways (`ApplyCreated` assigns
unconditionally vs the aggregate's `??=`); `WorkItemState.IsCompletedByRemaining` being unused public
API that reports a zero-estimate item complete at creation; no property-based coverage for Story 1.5's
convergence claim although the FsCheck harness exists; one additive contract requiring nine hard-coded
catalog-count edits across six test files; the VAL-H11 rollout-order rule being the only compatibility
rule with no executable guard; `NuGetAudit=false` in three places alongside several preview/RC pins
(see A7); Story 1.2 planting a story-local scope fence in the permanent fitness suite that was destined
to fail and was resolved by deletion; and fitness tests hard-coding submodule paths that the
`references/` move invalidated. — *disposition: defer (carry to the deferred-work ledger for triage).*

### G. Diff-scope review — Verification Gap lens

**G1 (CONFIRMED — live, and the most consequential finding in this retrospective) — Epic 1's
"Hexalith libraries come from checked-out source, never NuGet" guarantee is currently violated, and the
fitness test that exists to prevent it cannot see the violation.**

All three kernel projects resolve `Hexalith.Commons.UniqueIds/2.30.0` with `"type": "package"` in their
restored `obj/project.assets.json` — measured, not inferred:

```
Hexalith.Works.Contracts    → PACKAGE: Hexalith.Commons.UniqueIds/2.30.0
Hexalith.Works.Server       → PACKAGE: Hexalith.Commons.UniqueIds/2.30.0
Hexalith.Works.Projections  → PACKAGE: Hexalith.Commons.UniqueIds/2.30.0
```

`references/Hexalith.Commons/` is checked out, and `git status` shows it as a modified submodule — so the
build is compiling against a NuGet package while a source tree sits beside it. It enters transitively:
`references/Hexalith.EventStore/src/Hexalith.EventStore.Contracts/…csproj` declares
`<PackageReference Include="Hexalith.Commons.UniqueIds" Condition="'$(HexalithCommonsFromSource)' != 'true'" />`
and Works never sets `HexalithCommonsFromSource`. At Epic 1's pinned EventStore commit (`48d5126e`) that
reference was an unconditional `ProjectReference`, so this is exactly the drift the guard was written to
catch. `DependencyDirectionTests.P0_HexalithDependenciesUseProjectReferencesNotPackageReferences` greps
only `Hexalith.Works*.csproj` and the local `Directory.Packages.props`; it never follows `<Import>` or
inspects a referenced sibling's own package references, so it is green. Its own failure message promises
"Hexalith libraries must be consumed from checked-out sibling source with ProjectReference, never NuGet
PackageReference." The rewritten version at `0b38153` evaluates MSBuild properly but still only over
`Hexalith.Works*.csproj`, so the transitive path is still unobserved today.
— *disposition: fix now. This is the highest-priority item in this retrospective.*

**G2 (CONFIRMED with correction) — Story 1.5 checked off review remediations that did not exist in its
own commit; four of them landed in Story 4.8's commit a day later.**
`tickets/story-link-a-conversation-after-creation-plan.md` marks five review findings `[x]`. At `0b38153` — Story
1.5's own and only commit — at least four were absent: the null-correlation guard in
`WhatsNextPayloadDescriptor`, and three `ProcessAsync` test cases (envelope-`Domain`-only mismatch,
envelope-`TenantId`-only mismatch, and omitted `ConversationCorrelationId`).

*Correction to the lens:* all four **do exist at HEAD**. `WhatsNextPayloadDescriptor.cs:138-140` carries
`payload.ConversationCorrelationId is null ? default : (payload.TenantId, payload.WorkItemId)`, and
`LinkConversationRuntimeAdapterTests.cs` now has seven `[Fact]`s including
`ProcessAsync_fails_closed_when_envelope_domain_differs` (`:85`),
`…_when_envelope_tenant_differs` (`:99`) and `…_when_conversation_correlation_is_omitted` (`:113`).
They arrived in `785e32a` (2026-09-07, "feat: Enhance Story 4.8 with review findings and update related
specifications").

So the remediations are real and present — but they were marked complete before they existed, and were
delivered under a different story's provenance. This is the same class of defect Epic 4's retro called
"the single most important finding of the epic" (Story 4.6's false completion claim), and the same
provenance-smearing as A4. The check-off discipline did not hold across the 1.5 / 4.8 boundary.
— *disposition: fix now (process).*

**G3 (CONFIRMED) — Four architecture-fitness guards assert less than their failure messages claim.**
- `P0_SlnxRegistersWorksProjectsAsBuildableProjects` asserts `csprojRegisteredAsFile.ShouldBeEmpty()` —
  a `.csproj` simply **absent** from `Hexalith.Works.slnx` passes. Its message says "Every Works
  `.csproj` must be registered as `<Project>` … so `dotnet build` actually compiles it". No drift exists
  today (13 on disk / 13 registered), so it is a latent hole. Fix: set-equality against the glob.
- `P0_RootBuildConfigurationKeepsWarningsAsErrorsAndCentralPackages` reads only `Directory.Build.props`.
  A per-project `<TreatWarningsAsErrors>false</TreatWarningsAsErrors>` or a broad `NoWarn` is invisible —
  and `Hexalith.Works.Contracts.csproj` already carries `<NoWarn>$(NoWarn);1591</NoWarn>`, which the
  test cannot see. (That `1591` suppression is also the second half of A8: even if
  `GenerateDocumentationFile` were switched on, Contracts would stay exempt.)
- `IsConditionallyExcluded` (Range A) returned `true` for *any* `Condition` attribute regardless of
  whether it evaluates true, so a `Condition="'$(Configuration)' == 'Release'"` reference to a forbidden
  sibling would be realized in every Release build while all four dependency-direction assertions stayed
  green. Rewritten with real MSBuild evaluation by `0b38153` — Epic 1 ended sound, stories 1.1–1.4 did not.
- The kernel banned-symbol scan still omits `TimeProvider`: `TimeProvider.System.GetUtcNow()` in the
  kernel passes every purity assertion, as would `Guid.CreateVersion7()`.
— *disposition: fix now (slnx set-equality, per-project warnings assertion, `TimeProvider` in the banned list).*

**G4 (CONFIRMED) — Story 1.3's "no sibling data copied" guard is a case-sensitive substring denylist a
prefix defeats.** `WorkItemCreateContractFlowTests` asserts
`json.ShouldNotContain("displayName" | "partyName" | "emailAddress" | "tenantProfile" | …)` ordinally.
Web-camelCase serialization turns a new `ExecutorBinding.PartyDisplayName` into `"partyDisplayName"`,
which does not contain lowercase `"displayName"` — so the exact regression AC #2 exists to prevent ships
green. The same file passes `Case.Insensitive` explicitly elsewhere, and `BoundaryPortTests` demonstrates
the stronger reflection idiom; it just was not applied here. Relatedly, the single NFR-11 structural
guard filters on `property.PropertyType == typeof(Expectation)`, so
`IReadOnlyList<Expectation>`, `Expectation[]`, or a wrapper record would persist interpreted natural
language into the event stream undetected. — *disposition: fix now.*

**G5 — Assertions that can never fail.** `json.ShouldNotContain("Guid")` and
`json.ShouldNotContain("UniqueIdHelper")` match C# identifiers that cannot appear in a serialized
payload. `ShouldNotContain("conversationMessages" | "comments" | "commentStore")` is offered as the
guard for Story 1.3 AC #3 ("no comment store is created inside Works") — a comment store would be a
*type* in `src/`, never a JSON property. Two of `BoundaryDecisionRecordTests`' four "deferred seam
markers" are the bare words `"cost"` and `"security"` matched case-insensitively against prose, and they
are Story 1.4 AC #5's sole enforcement. `ScaffoldIntegrationTests.IntegrationTestProject_ShouldBeConfigured`
still asserts only its own assembly name. — *disposition: defer.*

**G6 (win) — What the lens checked and found genuinely well covered.** `LinkConversation` precedence
walks all five matrix rows across 29 cases including replay-order, null-payload-replay and
sequence-consumption; roll-up / what's-next convergence asserts the refuse-and-diagnose path, not just
the happy path; the 37→40 catalog change is reflection-counted in two projects and cross-checked
bidirectionally against golden filenames with non-vacuity guards; `ProjectionPayloadCoverageTests` is a
genuine total-function check; additive read-model compatibility is proven by deserializing a
hand-written legacy document. The Range-A house pattern of a `ShouldNotBeEmpty()` vacuous-pass guard
before an absence assertion is correct and worth keeping.

### H. Diff-scope review — Edge-Case Hunter lens

The edge-case lens returned 18 findings. Most converge with the other two lenses and are recorded above;
what follows is what it added or sharpened, plus the corrections its Range-A reading requires.

**H1 — Cross-lens convergence (three independent lenses, same defect).** Recorded once, with all three
provenances: the throwing `Apply(ConversationLinked)` (F3 / edge-case #1 / implied by G); the
envelope-identity check adopted for `LinkConversation` alone (F10 / edge-case #4 / G's #10) — **verified
by count: 15 `Handle` wrappers in `WorkItemEventStoreAggregate.cs`, exactly one of which references
`CommandEnvelope` or `EnsureEstablishedIdentityMatches`**; unnormalized `ConversationCorrelationId` now
used as an equality key (F9 / edge-case #6); the unreachable expectation seam (F4 / edge-case #15); and
Range A's duplicate-create and silent `Done` coercion (F1, F2 / edge-case #10, #11 / G's #1).

**H2 (CONFIRMED, new) — `ConversationLinked` has no `JsonRequired` on its correlation, so a missing
property binds to null rather than failing at deserialization.** This is the mechanism behind F3: STJ
fabricates the null, binding succeeds, and the failure surfaces later as an uncaught
`ArgumentNullException` out of `Apply` during replay. The lens also flags that
`docs/eventstore-api-surface-constraints.md`'s VAL-H11 table claims "Replay/binding fails rather than
fabricating required values" — which is not what happens. — *disposition: fix now (add `JsonRequired`,
or correct the doc).*

**H3 (CONFIRMED, new) — `EnsureEstablishedIdentityMatches` early-returns on a state whose `Status` is
`Unknown` but which still carries a correlation**, so a foreign-tenant command can reach the conflict
rejection — which discloses the stored correlation (F5). The two findings compose into a real, if
narrow, cross-tenant disclosure path. — *disposition: fix now.*

**H4 (CONFIRMED, new) — `WorkItemProjectionEventDecoder` skips a null-correlation `ConversationLinked`
*before* the stream-identity check runs** (`:59-64`), so a cross-stream contaminated payload is logged
as "skipped" rather than "refused". Ordering bug, not a policy bug. — *disposition: fix now.*

**H5 (CONFIRMED) — `WorkItemSchedule` validates nothing, and `Priority.Unknown = 0` sorts ahead of
`Critical`.** `WorkItemSchedule.cs:3` is a bare positional record — no `Enum.IsDefined`, no sentinel
rejection — while its sibling `ExecutorBinding` rejects both its sentinels. `WhatsNextOrdering.PriorityRank`
compensates by remapping `Unknown` to rank 4, so there is no live ordering bug; the trap is that the
compensation silently depends on `Critical` staying at ordinal 1 and the contracts-layer test asserts
only `Critical < High`. — *disposition: defer (pin the full ordinal contract with a comment naming the
dependant).*

**H6 (CONFIRMED, new) — `ServiceDefaults` maps `/health`, `/alive` and `/ready` in every environment**
(`Extensions.cs:64-92`), exposing health topology and dependency status unauthenticated in production.
This is inside the project the ecosystem baseline says a domain module must not ship at all (A6), so the
fix is most likely removal rather than hardening. — *disposition: defer to Story 4.9.*

**H7 — Corrections. Two edge-case findings describe Range A's code and were closed inside Epic 1
itself.** The lens reported that `ExecutorBinding` accepts `AuthorityLevel.Unknown` while rejecting
`Channel.Unknown`. At HEAD it rejects **both**, with parallel messages and a type-level doc comment
saying so (`ExecutorBinding.cs:8-9, 14-27`) — closed by Story 1.3's review decision PD1a/PD1b. Likewise
`WorkItemEffort`'s zero-estimate / `IsCompletedByRemaining` interaction is real but the property is dead
public API (adversarial #16), not a live path. — *no action beyond deleting the dead property.*

## Behavior verification

Epic 1 is a pure domain kernel, so its runtime surface is: create a tenant-scoped Work Item, replay it
from its event, and link a Conversation. All of it was exercised against the **current** tree on
2026-09-13, not against the Epic 1 commits — the point being whether Epic 1's contract still works after
three more epics landed on top of it.

Verification path per the repo's documented sandbox rule (no `dotnet test` — Microsoft.Testing.Platform
named-pipe permissions fail here; the xUnit v3 executables are run directly):

| Gate | Command | Result |
|---|---|---|
| Release build | `DOTNET_CLI_HOME=/tmp dotnet build Hexalith.Works.slnx -c Release -m:1` | **Build succeeded — 0 Warning(s), 0 Error(s)** |
| UnitTests | `./tests/Hexalith.Works.UnitTests/bin/Release/net10.0/Hexalith.Works.UnitTests` | **568/568** |
| ArchitectureTests | `./tests/Hexalith.Works.ArchitectureTests/bin/Release/net10.0/Hexalith.Works.ArchitectureTests` | **236/237 — 1 failed** |
| PropertyTests | `./tests/Hexalith.Works.PropertyTests/bin/Release/net10.0/Hexalith.Works.PropertyTests` | **3/3** (2 × 100 FsCheck cases) |
| IntegrationTests (deterministic) | `../../tests/…/Hexalith.Works.IntegrationTests -class- "*SmokeTests"` | **328/328** |

**Epic 1's own flows, isolated:**

- Unit — `WorkItemCreateTests`, `WorkItemLinkConversationTests`, `WorkItemConversationProjectionTests`,
  `WorkItemContractValueObjectTests`, `ExpectationResolverTests`, `WorkItemEffortTests`: **117/117 green**.
- Integration — `WorkItemCreateContractFlowTests`, `LinkConversationRuntimeAdapterTests`,
  `GetWorkItemQueryHandlerTests`, `SchemaEvolutionGoldenCorpusTests`,
  `LinkConversationCommandGoldenTests`: **50/50 green**.

Create → replay → link, and the golden-payload compatibility corpus that Story 1.4's durable-contract
rule rests on, all still hold.

**E1 — One Epic-1-authored fitness test is red on `main` right now.**
`BuildConfigurationTests.P0_GlobalJsonPinsSdkTestRunnerAndAspireSdk` fails:

```
globalJson["sdk"]?["version"]  should be "10.0.400" but was "10.0.401"
  at tests/Hexalith.Works.ArchitectureTests/FitnessTests/BuildConfigurationTests.cs(13,0)
```

`global.json` was bumped to `10.0.401` by the current HEAD commit `0572f79` (2026-09-13, "fix: add UX
validation artifacts for Works project"); `BuildConfigurationTests.cs:17` still asserts the literal
`"10.0.400"` and was last touched 2026-09-08 (`42c4318`). `_bmad-output/initiative-works/tests/test-summary.md`
records ArchitectureTests at **237/237** as of 2026-09-08, so the regression is one commit and one day old.

The test is doing exactly the job Story 1.1 built it for — catching an SDK pin changed without its guard
— so this is a live finding about today's tree, not a defect in Epic 1's design. It does mean the
repository's architecture-fitness gate is currently failing. — *disposition: fix now.*

**Not exercised:** the Tier-3 live lanes (`*SmokeTests`) were excluded. They require Redis :6379 and Dapr
placement/scheduler endpoints that this sandbox does not provide, and they belong to Epic 4 work, not
Epic 1. Epic 1 contributed no live-infrastructure behavior.


## Previous-retro follow-through

**There is no previous epic.** Epic 1 is the first epic, so no earlier retrospective's action items
exist to follow through on. Nothing was skipped here — the category is empty by definition.

**But the follow-through channel itself is broken, and that is worth recording.**
`_bmad-output/initiative-works/archive-v6/sprint-status.yaml` is readable and parses cleanly, yet it
carries **no `action_items` key at all** (`sed -n '/^action_items:/,$p'` returns nothing). This is not
"no outstanding items" — it is "the file has never held any."

Two retrospectives have already run on this project out of order — Epic 3's and Epic 4's, both on
2026-06-17, before Epic 1's. Between them they committed to seven action items plus a carried D1–D6
debt list, and Epic 4's retro explicitly scored Epic 3's: two `Done`, one `Partial`, and **two
`Not addressed` / `Not done (grew)`** (`../epic-assign-discover-and-operate-work-reliably/epic-assign-discover-and-operate-work-reliably-retrospective.md:103-108`). Every one of those items
and scores lives only in the prose of the two retro documents. None was ever written into
`../../archive-v6/sprint-status.yaml`.

Consequences, all currently true:

- `bmad-sprint-planning`'s status view counts zero open action items for this project, although Epic 3's
  A5 ("Decide D2 cross-tenant-ancestor rejection and D1 single-source the depth default") and A6 ("Clean
  up the D6 submodule pointer drift") were both scored not-done three months ago.
- `sprint_status.py update --set-action-status` has nothing addressable — there is no `id` and no
  `epic` + `action` pair to select — so this retrospective proposes no status transitions.
- Nothing in the tracking file distinguishes an epic whose retro ran from one whose retro was skipped,
  beyond the `optional` / `done` retro key. `epic-1-retrospective` and `epic-2-retrospective` are still
  `optional` (`sprint-status.yaml:54,61`) — which is exactly how D1's silent skip stayed invisible for
  three months.

This retrospective's own action items **will** be appended to `action_items`, creating the key for the
first time (see Phase 5). That fixes the channel going forward but does not backfill Epic 3's and
Epic 4's items — proposed as an action item below.


## Action items

All items are **proposed, not applied**. This retrospective wrote no code and edited no project spec.
Ordered by priority.

| # | Action | Owner | Source |
|---|---|---|---|
| 1 | **Restore the kernel's source-not-package guarantee.** `Hexalith.Commons.UniqueIds/2.30.0` resolves as a NuGet package in all three kernel projects while `references/Hexalith.Commons/` is checked out. Set `HexalithCommonsFromSource` (or the equivalent seam) so it resolves from source, **and** rewrite `P0_HexalithDependenciesUseProjectReferencesNotPackageReferences` to assert over the restored `project.assets.json` closure so no `Hexalith.*` entry has `"type": "package"`. | Charlie (Senior Dev) | G1 |
| 2 | **Turn the architecture-fitness gate green.** `BuildConfigurationTests.P0_GlobalJsonPinsSdkTestRunnerAndAspireSdk` expects SDK `10.0.400`; `global.json` says `10.0.401` since HEAD commit `0572f79`. Update the assertion (or the pin) and re-run. | Amelia (Dev) | E1 |
| 3 | **Decide one malformed-payload policy and make it uniform.** `Apply(ConversationLinked)` throws where `Apply(ReEstimated)` tolerates and the projection decoder parks — three layers, three policies. Add `JsonRequired` to `ConversationLinked.ConversationCorrelationId` so binding fails first, or make `Apply` consume-and-retain. Then add a fitness test asserting no `Apply` overload throws for any catalog payload with a null value-object member, and correct the VAL-H11 "replay/binding fails" row if it stays inaccurate. | Winston (Architect) | F3, H2 |
| 4 | **Extend the envelope/payload identity check to all 15 command wrappers.** Verified: `WorkItemEventStoreAggregate.cs` has 15 `Handle` wrappers and exactly one references `CommandEnvelope`. Hoist `EnsureEstablishedIdentityMatches` into the shared dispatch path, decide once whether a routing mismatch is a rejection event or an infrastructure fault, unwrap `TargetInvocationException`, and fix the `Status == Unknown` early-return that lets a foreign-tenant command reach the disclosing rejection. | Charlie (Senior Dev) | F10, H1, H3 |
| 5 | **Re-open DW-6.** It was closed 2026-09-01 on the stated condition "future key or topic adoption must define validation then." Story 1.5 made `ConversationCorrelationId` an exact-equality conflict key five days later. Normalize (trim at minimum), cap the length, and add a test that a padded retry links idempotently. | Winston (Architect) | F9 |
| 6 | **Reconcile `epics.md` with reality, and story the 4,000-character Obligation bound.** The committed `epics.md` is an unfilled template; the uncommitted rewrite describes a four-story Epic 1 that was never built and requires an Obligation bound that exists nowhere in the code. Decide whether `../../archive-v6/epic-1-context.md` is the as-built record of Epic 1, and either story the bound or record it as deferred. | John (PM) | A1, A2 |
| 7 | **Fix the three artifact-provenance defects.** Re-attribute Story 1.5's four `../../deferred-work.md` entries to Story 4.8 (their own text says so); delete or supersede `bmad-build-auto-result-1-5-*.md`, which still reads `status: blocked` for a story that shipped; and correct `spec-1-5`'s `[x]` remediations to record that they landed in `785e32a` under Story 4.8. | Amelia (Dev) | A3, A4, G2 |
| 8 | **Repair the action-item channel.** `../../archive-v6/sprint-status.yaml` has no `action_items` key, so Epic 3's and Epic 4's committed items — two of which Epic 4 scored not-done — are invisible to tooling. Backfill them with `--add-action` and `--set-action-status`. Then transition `epic-1`, `epic-2` and `epic-3` from `in-progress` to `done`, which the file's own rule requires. | Administrator | Previous-retro follow-through, A5 |
| 9 | **Close three guards that assert less than they promise.** Make the `.slnx` check set-equality against the filesystem glob; extend the warnings-as-errors assertion to every `Hexalith.Works*.csproj` (Contracts already carries an invisible `<NoWarn>…;1591</NoWarn>`); add `TimeProvider` to the kernel banned-symbol list. | Dana (QA) | G3 |
| 10 | **Replace the sibling-data denylist with a structural check.** `ShouldNotContain("displayName")` is ordinal, so `"partyDisplayName"` defeats it; the NFR-11 guard matches only `typeof(Expectation)` exactly, so a collection or wrapper slips through. Use the reflection idiom `BoundaryPortTests` already demonstrates. | Dana (QA) | G4 |
| 11 | **Fix the build-configuration debts Epic 1 created and never revisited.** Re-enable or explicitly scope `NuGetAudit` (off in three places, alongside several preview/RC pins) with a recorded reason; set `GenerateDocumentationFile` so the XML-doc rule has a gate at all; add a `.gitattributes` and settle the line-ending policy (`.editorconfig` says CRLF; 34 of 276 `.cs` files have CR, 242 do not). | Winston (Architect) | A7, A8, F6 |
| 12 | **Align the two boundary seams' documentation.** `IExecutorRouter` is declared abstraction-only-for-v1 and fitness-guarded; `IExpectationResolver` is described as delivered but is reachable from no command and registered in no container. Say so in `docs/boundary-decision-record.md`, or wire an `ExpectationReference` through `CreateWorkItem`. Also record why the conflict rejection returns the existing correlation to a refused caller, or drop the field. | Paige (Tech Writer) + Winston | F4, F5 |
| 13 | **Escalate a skipped retrospective instead of logging it.** The orchestrator logged "Epic 1 retrospective skipped: retro session stayed idle" and moved on; nothing downstream treated it as actionable, and it stayed invisible for three months. Make a skipped retro a pending decision, and carry the remaining unverified lens findings into `../../deferred-work.md` for triage. | Administrator | D1, F10, G5 |

### Note on the Phase 5 write

`sprint_status.py update` preserved every comment block and all existing entries, but rewrote the file
with **LF** line endings where it had been **CRLF**. The semantic change is +114 / −2 (13 action items,
the retro key, `last_updated`); `git diff` reports +192 / −80 only because every line's ending changed.
`git diff --ignore-cr-at-eol` confirms it. This is a live instance of finding F6 — no `.gitattributes`,
an `.editorconfig` that mandates CRLF, and tooling that writes LF — and it is why action item 11 matters.
Restoring CRLF on this file is a one-line fix if the noisy diff is unwelcome.

### Process lessons

1. **A handler taking a nullable state needs a test per branch of that parameter.** Epic 1's
   `Handle(CreateWorkItem, state)` read `state` in one place; all 18 Range-A call sites passed `null`.
   Three review layers missed a defect that would have reset live Work Items.
2. **A story's check-off must be verifiable in that story's own commit.** Story 1.5 `[x]`'d remediations
   that arrived in Story 4.8's commit; Story 1.5 also logged Story 4.8's deferred work as its own. The
   same class of defect as Epic 4's Story 4.6 false-completion CRITICAL — this is now three occurrences.
3. **A fitness test that reads project-file text is a claim, not a guarantee.** Epic 1 shipped four such
   guards. The one that mattered most (G1) is green today over a live violation. Assert over the
   realized, restored build graph.
4. **Test-count drift starts at the first story.** Story 1.4's review corrected 52→60 and 24→25. Epic 3
   made it Action Item 1, Epic 4 scored it "partial". It began here.


## Acceptance verdict

**accepted-with-open-items** — criteria **declared**.

**Story completeness.** `detect-epic --epic 1` returned `pending_stories: []`; all five story keys are
`done`. Nothing forces a machine **rejected**.

**Criteria.** Declared, not profiled: each of the five stories carries explicit Given/When/Then
acceptance criteria, and the epic goal is stated in `../../archive-v6/epic-1-context.md`. Story 1.4's review records a
per-AC verdict ("AC #1 — IMPLEMENTED" … "AC #5 — IMPLEMENTED") with green verification evidence; Story
1.2's was "Approved after auto-fix" with six findings fixed; Story 1.3's was "All 5 ACs functionally
met; 0 Blocker, 0 High."

**Evidence the criteria hold today**, three epics later:

- Release build green — 0 warnings, 0 errors.
- Epic 1's own flows: 117/117 unit, 50/50 integration. Create → replay → link works, and the
  golden-payload corpus that Story 1.4's durable-contract rule rests on still passes.
- The contract catalog is exactly 15 commands / 15 success events / 10 rejections — the number Story
  1.5's frozen spec named as the end state. No discriminator was renamed; no `V2` type exists.
- Epic 1's ports are untouched since 2026-06-16; `IExecutorRouter` still has zero implementations, now
  guarded by two independent fitness tests. `docs/boundary-decision-record.md` grew 100 → 343 lines and
  is still maintained.
- The kernel boundary held through the hardest test: the Dapr/ASP.NET runtime went into a *fourth*
  project (`src/Hexalith.Works/`, added the day after Epic 1 closed) rather than into the kernel.
- Every deferred finding Epic 1's own reviews raised (DW-1 … DW-6) is closed.

**Why not plain "accepted"** — named open items, all tracked above:

- **G1** — the kernel currently resolves a `Hexalith.*` dependency from NuGet rather than checked-out
  source, violating a Story 1.1 acceptance criterion, with the guard that forbids it green.
- **E1** — an Epic-1-authored fitness test is red on `main` (SDK pin `10.0.400` vs `10.0.401`).
- **F3 / H2** — three layers encode three different malformed-payload policies; the aggregate's throws.
- **A6** — the AppHost/ServiceDefaults ecosystem-boundary deviation is recorded and owned by Story 4.9,
  but Story 4.9 is still `backlog` three months on.
- **A2** — the current epic spec requires an Obligation bound the code does not implement.

**Why not "rejected"** — none of the above is a failure of what Epic 1 set out to do. Epic 1's job was a
buildable, pure, tenant-scoped, replayable Work Item kernel with stable contracts, explicit ports and a
recorded ownership boundary. That was delivered, verified at the time, and still verifiably works. G1
and E1 are drift that landed *on* Epic 1's foundations, months later — G1 from a sibling submodule's
conditional package reference, E1 from a commit made today. The finding is that Epic 1's guards were
text-shaped and could not see either one; the foundation itself held.

**No human decision was recorded for this verdict** — it is the machine verdict on the evidence above,
open to override.

## Open questions

1. **Is the uncommitted `epics.md` rewrite the new spec of record for Epic 1, or a proposal?** It is
   +1,857/−280 in the working tree, describes a four-story Epic 1 that was never built, and carries at
   least one acceptance criterion the code does not meet. Until a human answers, "what Epic 1 was" has
   two contradictory answers and the acceptance judgement above rests on the as-built one
   (`../../archive-v6/epic-1-context.md`).
2. **Is `Hexalith.Commons.UniqueIds` resolving from NuGet deliberate?** If the submodule is checked out
   only for reference and the package is the intended source, then G1 is a doc-and-test fix rather than
   a build fix, and the Story 1.1 criterion should be reworded. If it is not deliberate, the kernel is
   currently building against a different version than the repository believes.
3. **Should `WorkItemConversationLinkRejected` disclose the existing correlation id?** Defensible — the
   caller must know a conflict exists — but Story 1.3's AC says diagnostics exclude hidden details, and
   v1's authority gate is bare tenant membership. A one-line decision in the boundary decision record
   closes it either way.
4. **Should Epic 2's retrospective also be run?** It was skipped by the same 2026-06-16 orchestrator
   stall that skipped Epic 1's, and `epic-2-retrospective` is still `optional`. Epic 2's five stories are
   all `done`.



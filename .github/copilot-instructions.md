# AI Assistant Instructions

This is a location-independent baseline. Its normalized text is intentionally
shared by Codex, Claude, and GitHub Copilot entry points in the superproject
and its root-declared submodules. It contains shared safeguards only; repository
documentation and configuration remain authoritative for repository-specific
rules.

## Required Hexalith LLM Baseline

Before working in a Hexalith repository, locate, read, and follow
`hexalith-llm-instructions.md`.

- If the current repository contains that file at its root, read that copy.
- Otherwise, use `git rev-parse --show-superproject-working-tree` to locate an
  enclosing superproject. When it returns no path, use the current repository
  root as the workspace. Then read
  `<workspace>/references/Hexalith.AI.Tools/hexalith-llm-instructions.md`.
- Before using that workspace copy, confirm its root `.gitmodules` declares
  `references/Hexalith.AI.Tools` as a root submodule.
- Do not initialize or update a nested submodule to locate this file. If no
  permitted location exists, stop and report the missing baseline as a blocker.

## Working in a Repository

- Work from the repository that owns the change.
- Before changing code, configuration, data, or documentation, inspect the
  relevant tracked repository guidance and configuration, including build files,
  `.editorconfig`, `.gitattributes`, tests, and architecture documentation.
- Preserve user changes. Do not revert, overwrite, clean, stage, commit, push,
  branch, or update dependencies unless the task explicitly requires it.
- Validate changes with the narrowest relevant checks and report any blocker
  with the exact command and result.

## Agent Skills

- A repository-local agent skill is a `SKILL.md` manifest and its supporting
  files.
- Never discover, load, or execute an agent skill located in a repository's
  `references/` directory. This restriction does not prevent reading ordinary
  source files or documentation in that directory when the task requires it.
- If a requested skill is available only from `references/`, explain that it is
  unavailable and use an allowed alternative.

## Git and Submodules

- Before Git work, inspect the current repository's branch, working tree,
  remotes, and recent history.
- Use Conventional Commits whenever a commit is requested. Never bypass commit
  validation.
- In an umbrella workspace, initialize or update only dependencies declared by
  the top-level workspace `.gitmodules` file.
- Never initialize or update a submodule's nested submodules unless the user
  explicitly requests that nested work. Never use recursive or remote submodule
  updates by default.
- If nested submodules were initialized accidentally, deinitialize them before
  continuing.

## Shared Entry Points

- Keep `AGENTS.md`, `CLAUDE.md`, and `.github/copilot-instructions.md`
  synchronized as normalized text when intentionally updating this shared
  baseline.
- Keep repository-specific instructions in repository documentation or
  configuration, not in these universal entry points.
<!-- hexalith-cicd:begin -->
CI/CD is owned by Hexalith.CiCd.

Hexalith.CiCd owns `.github/workflows/**`, `.github/hexalith-ci.json`,
`.github/dependabot.yml`, the `references/Hexalith.Builds` gitlink and its
`.gitmodules` section, the delivered CI/CD instruction blocks in `AGENTS.md`,
`CLAUDE.md` and `.github/copilot-instructions.md`, and the required
`permissions.deny` entries in `.claude/settings.json`. Do not edit those owned
files or portions from a module. Propose policy changes in Hexalith.CiCd.
Preserve instructions, settings and submodule sections outside those portions.

At the repository root, the guard forbids release configuration
(`.releaserc*`, `release.config.*`) and commitlint configuration
(`commitlint.config.*`, `.commitlintrc*`). In the root `package.json` it forbids the
top-level `release` and `commitlint` keys and dependency entries for
`semantic-release`, `@semantic-release/*` and `@commitlint/*` under
`dependencies`, `devDependencies`, `optionalDependencies` and
`peerDependencies`. It also forbids commitlint lines in `.husky/commit-msg`
and files matching `**/Directory.Build.rsp` or `**/bmad-testarch-ci/**`
throughout the repository.

When CI fails, fix the product code, tests or dependencies. If the pipeline is
defective, report the failure and run link to Hexalith.CiCd without working
around it. Before every push, run `python3 references/Hexalith.Builds/check.py`
from the module root and require success. Do not disable or suppress dependency
audits, skip or filter out test projects, weaken checks, or add CI skip markers
(including `[skip ci]` variants) or `skip-checks` commit trailers. Do not write
tests that assert workflow YAML text.

Keep product gates: compilation, tests, security and dependency scans, commit
format and package publishing. Module-specific product checks belong in custom
actions enabled through Hexalith.CiCd. Checks of CI itself, agent tooling, story
evidence or workflow YAML do not belong in module CI. Releases follow the
centrally scheduled nightly process.

Start each product branch from current `main`: fetch `origin main` immediately
before creating the branch from `origin/main`. Do not reuse an older base that
predates delivered CI/CD changes. Use the restricted module credential. Report
permission refusals without switching credentials or broadening access.
GitHub permits PR Update branch with the restricted module credential even
when it imports changed workflows. Do not use it to import owned CI/CD changes.
Fetch current `main`, create a new product branch, and reapply only product
changes instead.

Launch Claude Code from the module root. The project-local `Edit` deny rules
protect the whole-owned workflow/config files and Builds subtree while keeping
reads available. File rules cannot target JSON keys or instruction marker
ranges: these instructions and the shared guard protect the owned portions of
settings, instruction files and `.gitmodules`. Never install these denies in
machine-wide settings or work around them through another tool.
<!-- hexalith-cicd:end -->

<!-- bmad:context -->
<!-- Verified 2026-12-04 against beb7bd45. Managed by bmad-project-context; edits inside this block are replaced on refresh. Keep anything you want preserved outside the markers. -->

## Hexalith.Works

Work-item coordination domain module for the Hexalith ecosystem, owning coordination facts (obligation, uniform executor binding, effort/schedule, parent-child trees, lifecycle) and referencing sibling modules by ID. Built on .NET 11 (`net11.0`, SDK `11.0.100`), C#, `Hexalith.EventStore` over DAPR, and xUnit v3 under `Microsoft.Testing.Platform`, with hosting owned by `Hexalith.Platform`. Engineering guides live in `docs/`; planning artifacts (PRD, architecture spine, epics, UX) live in `_bmad-output/planning-artifacts/`; sprint tracking, retros, and deferred work live in `_bmad-output/implementation-artifacts/`.

## Policy

- Stay infrastructure-agnostic with DAPR via `Hexalith.EventStore.DomainService`; never add direct database, broker, HTTP/client, or `Dapr.*` dependencies — hosting and DAPR components belong in `Hexalith.Platform`.
- Keep implementations simple and pragmatic; prefer minimal domain code in the existing 5 projects over new projects, abstractions, or runtime plumbing.
- Reuse sibling Hexalith modules (`EventStore`, `Memories`, `FrontComposer`, `Parties`, `Conversations`, `Tenants`, `McpCli`) by ID or package; never re-implement features already provided by them or ship a Works-owned AppHost, ServiceDefaults, UI, or MCP/CLI surface.
- Publish only the 5 packages listed in `tools/release-packages.json` (`Contracts`, `Server`, `Projections`, `Reactor`, `Testing`); never mark `src/Hexalith.Works`, samples, or test runners packable.
- Never rewrite frozen golden corpora under `tests/Hexalith.Works.IntegrationTests/SchemaEvolution/` or rename/version durable discriminators (`V2`); evolve contracts additively with nullable read-model fields.
- Never emit obligations, act notes, await values, or raw durable/DLQ payloads into logs, metrics, traces, or RFC 9457 `ProblemDetails`; log bounded metadata only via compile-time `LoggerMessage`.

## Where things are

- Pure kernel libraries: `src/Hexalith.Works.Contracts/` (durable catalog, models, ports), `src/Hexalith.Works.Server/` (aggregate & lifecycle), `src/Hexalith.Works.Projections/` (roll-up & what's-next), `src/Hexalith.Works.Reactor/` (cascade/resume translators); thin runnable host: `src/Hexalith.Works/`.
- Adding cross-module references or updating `references/Hexalith.EventStore`? Read `docs/boundary-decision-record.md` and `docs/eventstore-api-surface-constraints.md` first.
- Editing `WorkItemLifecycle` or `WorkItemAggregate`? Update `docs/lifecycle-transition-matrix.md` in the same change — `LifecycleTransitionMatrixDocTests` verifies every table cell 1:1.
- Touching projections, roll-ups, or `/query` handlers? Read `docs/work-roll-up-projection.md`, `docs/whats-next-projection.md`, and `docs/sdk-projection-query-adoption.md`.
- Touching reminders, processes, tree cascades, or host composition? Read `docs/sdk-reminder-process-adoption.md`, `docs/work-tree-shape-guard.md`, and `docs/platform-hosting-cutover.md`.
- Touching subscriber dead letters or `ReEstimate` overrun/rebuild migrations? Read `docs/operations/subscriber-dead-letter-operator.md` or `docs/operations/re-estimate-overrun-migration.md`.
- Checking DAPR or .NET/Aspire/Fluent UI APIs? Use the official DAPR documentation website (`https://docs.dapr.io/`) and Microsoft Learn (`https://learn.microsoft.com/`) rather than guessing APIs.

## Running and verifying

- Require .NET SDK `11.0.100` (`global.json`), Python `>= 3.12` (`ruff.toml`), and Linux with `openssl` on `PATH` for TLS certificate-refusal integration tests (`xunit.runner.json` sets `failSkips: true`, turning non-Linux skips into failures).
- Always export `HexalithBuildsRoot="$PWD/references/Hexalith.Builds"` and pass `-p:Configuration=Release` or `-p:Configuration=Debug` explicitly — bare `dotnet build` triggers `HXW0002`, and Debug (sibling source) vs Release (NuGet package) restores overwrite `obj/project.assets.json` in place.
- Build Release: `dotnet restore Hexalith.Works.slnx -p:Configuration=Release && dotnet build Hexalith.Works.slnx --configuration Release --no-restore -warnaserror -m:1`.
- Run xUnit v3 suites per project with `--project` (positional paths and solution-level `dotnet test` break `Microsoft.Testing.Platform`): `dotnet test --project tests/Hexalith.Works.UnitTests --configuration Release --no-build` (repeat for `ArchitectureTests`, `PropertyTests`, `IntegrationTests`).
- Verify local Debug/source mode without clobbering Release assets: `python3 scripts/verify-source-debug.py --artifacts-path /tmp/works-source-debug` (unset `HEXALITH_SOURCE_MAPPING_HASH` and `HexalithSourceMappingMode` first).
- Rehearse the 5-package release and verify scripts: `python3 scripts/pack-release-packages.py ./nupkgs 0.0.0-ci-test`, `python3 scripts/validate-nuget-packages.py ./nupkgs`, `python3 scripts/validate-consumer-package-references.py ./nupkgs`, `python3 -m unittest discover -s scripts/tests`, and `bash scripts/lint-scripts.sh`.
- Run the local equivalent of CI `custom-platform-parity`: `bash scripts/verify-platform-parity-ci.sh --artifacts-path "$(mktemp -d)/works-platform-proof"` (requires a clean `references/Hexalith.Platform` checkout).

## Conventions that differ from defaults

- Use EventStore envelope `SequenceNumber` (never payload `Sequence`) for projection watermarks, deduplication, and replay ordering; treat `StreamReadRequest.FromSequence` as an exclusive lower bound and advance to `LastSequenceReturned`, never `LastSequenceReturned + 1`.
- Register every new non-rejection `IEventPayload` in both `WorkItemRollUpPayloadDescriptor.Catalog` and `WhatsNextPayloadDescriptor.Catalog`, and enroll any new note- or obligation-bearing command in the pinned policy tests in `tests/Hexalith.Works.ArchitectureTests/`.
- Update `references/Hexalith.EventStore` or `references/Hexalith.PolymorphicSerializations` in lockstep across `tools/source-debug-dependencies.json`, `Directory.Build.props` / `Directory.Packages.props`, and both `EventStore-current-source` markers in `docs/eventstore-api-surface-constraints.md` and `docs/boundary-decision-record.md`.
- Serialize durable events and commands with options-free concrete `System.Text.Json` (PascalCase, no `$type`); preserve `insert_final_newline = false` on `tests/Hexalith.Works.IntegrationTests/SchemaEvolution/EventPersisterGolden/*.json`.
- Keep `Works:Query:GatewayWorkloadId` and `Authentication:QueryAuthority:GatewayWorkloadId` identical in exact case, keep `Works:Projection:UseSdkDelivery` and `Works:Recovery:UseSdkRuntime` enabled (`true`), and never use reserved tenant IDs `tenants` or `unidentified`.

## Known pitfalls

- Never bulk-update submodules or touch `references/Hexalith.Builds` — git history shows 14+ automated CiCd restorations after accidental Builds/gitlink drift; stage selectively and never run recursive submodule updates.
- Do not assume snapshot-only activation preserves `WorkItemState.AwaitConditions` (getter-only property skipped by SDK `DomainProcessorStateRehydrator` — `DW-96`); check getter-only collections whenever editing `WorkItemState`.
- Do not override `HexalithEventStoreVersion` in Release without `-p:WorksAllowLocalEventStoreCandidate=true` (fails `HXW0003`), and re-restore cleanly afterward or Release `--no-restore` rejects leftover `.artifacts/sdk-candidate-packages` assets.
- Do not replay `deadletter.work.events` (Dapr subscriber DLQ) through `commanddeadletter.work.events` (EventStore command DLQ), and do not assume live SignalR push invalidations (`IProjectionChangeNotifier` is inactive in the canonical host).
- Ignore untracked `src/Hexalith.Works.AppHost/` and `src/Hexalith.Works.ServiceDefaults/` `bin/obj` leftovers — they are retired directories, not active projects; if sandboxed `dotnet test` hits `Microsoft.Testing.Platform` named-pipe failures, run the built xUnit v3 binary directly under `bin/<Config>/net11.0/`.

<!-- /bmad:context -->

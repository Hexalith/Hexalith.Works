---
ticket: 4
status: done
type: bugfix
title: Close Story 5.4 durable catalog review findings
created: '2026-12-03'
route: oneshot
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

## Migrated requirement trace

This maps the original acceptance record to the v7 tree. It does not change delivery status or add acceptance evidence.

- R3 in this epic → R7 (FR-7) in the initiative.

## Original epic acceptance criteria

**Given** the built Works Contracts assembly
**When** the completeness test reflects over its durable contract surface
**Then** it derives the complete set of concrete decorated commands, success events, and `IRejectionEvent` types
**And** a hand-authored count may be supplemental but cannot define the universe being checked.

**Given** any derived durable type
**When** its compatibility evidence is inspected
**Then** it has exactly one stable discriminator and one non-vacuous catalog sample
**And** it has every writer and reader golden representation required by the serialization policy.

**Given** the derived contract set and the catalog and golden evidence sets
**When** completeness is compared
**Then** a contract without evidence fails
**And** evidence without a corresponding concrete contract also fails.

**Given** a decorated durable type is introduced without updating its catalog sample or required golden corpus
**When** the focused mutation or fixture test runs
**Then** the completeness gate demonstrably fails for the missing entry
**And** the test cannot pass vacuously because of an empty reflected or evidence set.

**Given** existing frozen discriminators and golden payloads
**When** the assembly-derived gate is adopted
**Then** their discriminator values and payload bytes remain unchanged
**And** historical reader compatibility continues to pass before any new producer is enabled.

## Prior builds

### 5-4-derive-durable-catalog-completeness-from-contracts.md

Archived original — `_bmad-output/initiative-works/archive-v6/5-4-derive-durable-catalog-completeness-from-contracts.md`

### Story 5.4: Derive Durable Catalog Completeness from Contracts

Status: done

As a Hexalith quality maintainer,
I want durable-catalog completeness derived from the Contracts assembly,
So that new or orphaned durable types cannot evade compatibility evidence through hand-maintained counts.

#### Dependencies and scope

Can start independently of Story 5.1. Supplies the evidence gate for Story 5.3 contract changes and any new Story 5.5 rejection producer. Covers FR-7, NFR-12 and AD-29.

#### Acceptance criteria

**Given** the built Works Contracts assembly
**When** the completeness test reflects over its durable contract surface
**Then** it derives the complete set of concrete decorated commands, success events, and `IRejectionEvent` types
**And** a hand-authored count may be supplemental but cannot define the universe being checked.

**Given** any derived durable type
**When** its compatibility evidence is inspected
**Then** it has exactly one stable discriminator and one non-vacuous catalog sample
**And** it has every writer and reader golden representation required by the serialization policy.

**Given** the derived contract set and the catalog and golden evidence sets
**When** completeness is compared
**Then** a contract without evidence fails
**And** evidence without a corresponding concrete contract also fails.

**Given** a decorated durable type is introduced without updating its catalog sample or required golden corpus
**When** the focused mutation or fixture test runs
**Then** the completeness gate demonstrably fails for the missing entry
**And** the test cannot pass vacuously because of an empty reflected or evidence set.

**Given** existing frozen discriminators and golden payloads
**When** the assembly-derived gate is adopted
**Then** their discriminator values and payload bytes remain unchanged
**And** historical reader compatibility continues to pass before any new producer is enabled.

#### Implementation tasks

- [x] Reflect over the built Works Contracts assembly. Inventory concrete decorated commands, success events and rejections. Classify each type once, including rejections that implement the event payload interface. Fail if an expected category is empty.
- [x] Compare that inventory in both directions with serialized samples and registered discriminators. Detect missing and extra entries and duplicate discriminators or samples. Verify each policy-required representation for each contract category.
- [x] Exercise a missing sample and a missing or orphaned fixture. A test with the same hand-maintained list on both sides cannot detect an omitted contract. Keep fixtures checked into source and test copied-output membership where the corpus requires it.

##### Review Findings

- [x] [Review][Patch] Restore unintended `references/Hexalith.Builds` submodule rewind (`46ccf74..a22f775`) to `origin/main` [references/Hexalith.Builds:1]
- [x] [Review][Patch] Replace remaining hardcoded catalog totals (`10`, `14`, `15`) and direct `WorkItemV1Catalog.All` loops with `WorkItemDurableCatalog` in integration tests [tests/Hexalith.Works.IntegrationTests/EnvelopeCanonicalSequencingTests.cs:451]
- [x] [Review][Patch] Replace fragile single-line regex in host-edge polymorphic guard with compiled-assembly reflection across all non-contract assemblies (`Works`, `Reactor`, `Projections`, `Server`) [tests/Hexalith.Works.ArchitectureTests/FitnessTests/RuntimeAdapterGovernanceTests.cs:633]
- [x] [Review][Patch] Align note-policy and obligation-policy command governance tests with assembly-wide decorated command discovery [tests/Hexalith.Works.ArchitectureTests/FitnessTests/RuntimeAdapterGovernanceTests.cs:871]
- [x] [Review][Patch] Include direct `Polymorphic` subclasses in non-event command discovery so undecorated subtypes cannot evade completeness or shape checks [tests/Hexalith.Works.IntegrationTests/WorkItemDurableCatalog.cs:38]
- [x] [Review][Patch] Add non-empty guards to `GoldenCorpusFiles.AssertMatches` and `CommandGoldenCorpusTests.ExactFixturesMatchCommandWriterBytesAndSharedReaderAsync` [tests/Hexalith.Works.IntegrationTests/SchemaEvolution/GoldenCorpusFiles.cs:11]
- [x] [Review][Patch] Harden `WORKS_GOLDEN_SOURCE_ROOT` discovery (reject whitespace/invalid override instead of failing open, fix conflict message) and add automated test coverage [tests/Hexalith.Works.IntegrationTests/SchemaEvolution/GoldenCorpusFiles.cs:34]
- [x] [Review][Patch] Add missing negative-control tests for newly introduced events/rejections (including single classification), discriminator validation failures, empty reflected/expected inventories, and missing copied-output fixtures [tests/Hexalith.Works.IntegrationTests/WorkItemSerializationRegistrationTests.cs:57]

###### Follow-up Review (`c5dbb53`, 2026-12-03)

- [x] [Review][Patch] Add decorated/polymorphic event and rejection fixtures (or disjointness coverage) so `NewContractWithoutASampleFailsCompleteness` actually exercises `!typeof(IEventPayload).IsAssignableFrom(type)` in `DurableContractDiscovery.IsCommand` [tests/Hexalith.Works.IntegrationTests/WorkItemSerializationRegistrationTests.cs:75]
- [x] [Review][Patch] Add positive and negative guard tests verifying every branch of `DurableContractDiscovery.IsDurableDeclaration` [tests/Shared/DurableContractDiscovery.cs:23]
- [x] [Review][Patch] Add a negative-control test exercising `EventShapeGovernanceTests.CommandShapeViolations` against an undecorated `Polymorphic` command fixture [tests/Hexalith.Works.ArchitectureTests/FitnessTests/EventShapeGovernanceTests.cs:69]
- [x] [Review][Patch] Enforce `DurableContractDiscovery.HasWireAttribute` in `EventShapeGovernanceTests.EventShapeViolations` (with negative-control coverage) so undecorated non-rejection events cannot pass the architecture wire-shape gate [tests/Hexalith.Works.ArchitectureTests/FitnessTests/EventShapeGovernanceTests.cs:44]
- [x] [Review][Patch] Kill the child `dotnet` process tree on cancellation/timeout and add a bounded wait in `GoldenCorpusFilesTests.RunnerRejectsInvalidSourceRootEnvironmentOverrideAsync` [tests/Hexalith.Works.IntegrationTests/SchemaEvolution/GoldenCorpusFilesTests.cs:199]
- [x] [Review][Patch] Broaden `DurableContractDiscovery.IsDurableDeclaration` to catch non-concrete `IEventPayload`/`Polymorphic` subtypes and manual `IPolymorphicSerializationMapper` implementations outside `Hexalith.Works.Contracts` [tests/Shared/DurableContractDiscovery.cs:23]
- [x] [Review][Patch] Move `Directory.Exists` into `GoldenCorpusFiles.FindCorpus` so `searchRoots` and `sourceRoot` validate corpus directories consistently [tests/Hexalith.Works.IntegrationTests/SchemaEvolution/GoldenCorpusFiles.cs:55]
- [x] [Review][Patch] Call `KernelDependencyPolicy.ReconcileSourceProjects(RepositoryRoot.Locate()).ShouldBeEmpty(...)` in `P0_RuntimeSubscriptionAndRecoveryRecordsDoNotExpandDurablePolymorphicCatalog` before trusting `KernelDependencyPolicy.SourceProjects` [tests/Hexalith.Works.ArchitectureTests/FitnessTests/RuntimeAdapterGovernanceTests.cs:646]
- [x] [Review][Patch] Promote the new `../../../deferred-work.md` entry out of `### DW-96` into its own `### DW-97` entry with standard tracking fields (`origin`, `location`, `severity`, `reason`, `status: open`) [_bmad-output/initiative-works/deferred-work.md:2640]
- [x] [Review][Defer] Consolidate pre-existing ad-hoc `Contracts` assembly reflection in `WorksSdkIteration4Tests`, `WorksSdkRecoveryCompositionTests`, `WorksPlatformHistoricalPipelineSmokeTests`, and `ProjectionPayloadCoverageTests` onto `DurableContractDiscovery` / `WorkItemDurableCatalog` [tests/Hexalith.Works.IntegrationTests/WorksSdkIteration4Tests.cs:166] — deferred: pre-existing outside commit `c5dbb53`

###### Follow-up Review (`37c5b45`, 2026-12-03)

- [x] [Review][Patch] Separate `IsCheckoutRoot` from corpus existence in `GoldenCorpusFiles.SourceDirectory` so any discovered Works checkout missing its corpus fails closed (preventing nested-checkout parent climb and reversing `GoldenCorpusFilesTests.cs:173-174`) and add a nested-checkout negative test [tests/Hexalith.Works.IntegrationTests/SchemaEvolution/GoldenCorpusFiles.cs:50]
- [x] [Review][Patch] Catch `Win32Exception` and `AggregateException` (and move `child.HasExited` inside `try`) in `GoldenCorpusFilesTests.RunnerRejectsInvalidSourceRootEnvironmentOverrideAsync` teardown so `Kill(entireProcessTree: true)` cannot mask test failures [tests/Hexalith.Works.IntegrationTests/SchemaEvolution/GoldenCorpusFilesTests.cs:218]
- [x] [Review][Patch] Add a bounded `child.WaitForExit(...)` after `child.Kill(entireProcessTree: true)` in `GoldenCorpusFilesTests.RunnerRejectsInvalidSourceRootEnvironmentOverrideAsync` teardown before `Dispose()` [tests/Hexalith.Works.IntegrationTests/SchemaEvolution/GoldenCorpusFilesTests.cs:222]
- [x] [Review][Patch] Promote the unnumbered Story 5.4 deferred entry in `../../../deferred-work.md` to `### DW-98` with standard ledger tracking fields (`origin`, `location`, `severity`, `reason`, `status: open`) [_bmad-output/initiative-works/deferred-work.md:2648]
- [x] [Review][Patch] Verify non-rejection event discovery membership in `EventShapeGovernanceTests.EventShapeCheckRejectsUndecoratedDomainEvent`, tighten both negative controls from `ShouldContain` to single-violation `ShouldBe`, and mention `[PolymorphicSerialization]` in the class summary and `ShouldBeEmpty` failure messages [tests/Hexalith.Works.ArchitectureTests/FitnessTests/EventShapeGovernanceTests.cs:55]
- [x] [Review][Patch] Add missing `<param name="WorkItemId">` XML docs to `UncatalogedPolymorphicEvent.cs` and `UncatalogedPolymorphicRejection.cs`, and remove the extra consecutive blank lines after `DurableDeclarationGuardIdentifiesWireAttributesPayloadsBasesAndMappers` [tests/Hexalith.Works.IntegrationTests/UncatalogedPolymorphicEvent.cs:6]

###### Rejected

- **rejected (decision)** — Out-of-scope Story 5.5 edit bundled in `../../../archive-v6/epic-5-context.md`: Kept as-is by user decision — the 1-line edit reconciles `../../../archive-v6/epic-5-context.md` with Story 5.5 code already merged on `origin/main` (`7bda280`/`8231bf3`).
- **low** — Unchecked single-classification / duplicate or null `expected` in `WorkItemDurableCatalog.AssertExactTypes`: `IRejectionEvent` extends `IEventPayload`, so `Commands`, `SuccessEvents`, and `Rejections` are disjoint by predicate construction and callers pass non-null reflected types; adding extra internal-helper guards adds complexity for an unlikely edge case.
- **false** — `spec-5-4` frontmatter `status: 'done'` vs story `review`: Fixing this edits the spec under review (rejected by review rules), and `spec-5-4` tracks the completed implementation pass while the story file and `../../../archive-v6/sprint-status.yaml` track `review`.
- **low** — Runtime resolver check in `EveryDurableContractHasOneStableDiscriminator` filters to `WorksContractsAssembly`: `Every_registered_event_and_command_resolves_through_the_polymorphic_base` in the same class already exercises `System.Text.Json`'s `JsonPolymorphismOptions` over all registered derived types across assemblies and fails loudly on duplicate discriminators.
- **false** — Missing PascalCase unknown-field tolerance, non-null field, or exact-fixture casing checks in `CommandGoldenCorpusTests`: `EventStorePayloadSerialization.Options` is already tested with recursive `InjectFutureField` per command type, non-null payload fields are asserted in `WorkItemSerializationRegistrationTests.cs:104-106`, and exact fixtures are asserted byte-for-byte equal to the PascalCase-checked writer bytes.
- **false** — Duplicate fixture names and non-JSON files in `GoldenCorpusFiles.AssertMatches`: Duplicate expected names already fail `FileNames(sourceDirectory).ShouldBe(expected)` because directory filenames are unique, and non-`*.json` files (`README.md`) intentionally live in every golden directory.
- **low** — `GoldenPayloadJson` root-shape guard and `InjectFutureField` null/existing-key checks: Nullable annotations prevent null `JsonNode`, typed deserialization already rejects non-object/empty roots, and adding root/recursive wrappers plus `futureField` collision checks adds complexity for an improbable case.
- **low** — Static initializer `ShouldNotBeEmpty` poisoning in `WorkItemDurableCatalog`: An empty category in the real `ContractsAssembly` still fails the suite loudly with `TypeInitializationException` wrapping `ShouldAssertException`; refactoring static cached properties adds complexity for a rare failure mode.
- **low** — `EventShapeGovernanceTests` omits `IRejectionEvent` shapes and duplicates reflection predicates: `EventShapeGovernanceTests` intentionally governs non-rejection events and commands only (`IRejectionEvent` lacks `AggregateId`/`Sequence`), `[PolymorphicSerialization]` on rejections is verified in `WorkItemSerializationRegistrationTests`, and deduplicating a 2-line predicate across separate test assemblies adds shared test-project plumbing.
- **low** — Raw `InvalidOperationException` on malformed `aggregateId`/`sequence` in `SchemaEvolutionGoldenCorpusTests` and missing filtered-sequence non-empty guard in `LinkConversationRuntimeAdapterTests`: Malformed JSON types already fail loudly in `SchemaEvolutionGoldenCorpusTests`, and xUnit v3 fails theories with empty `TheoryData` automatically.
- **low** (`c5dbb53`) — `corpusName` path-traversal sanitization in `GoldenCorpusFiles.SourceDirectory` (`GoldenCorpusFiles.cs:35-48`): internal test helper is only invoked with three hardcoded corpus literals (`"Golden"`, `"EventPersisterGolden"`, `"CommandGolden"`); adding validation adds guard complexity for unreachable input.
- **false** (`c5dbb53`) — Unhandled exception on null/whitespace `searchRoots` entries in `GoldenCorpusFiles.SourceDirectory` (`GoldenCorpusFiles.cs:51-53`): `new DirectoryInfo(start)` already fails loudly on invalid input and no caller passes null or whitespace.
- **low** (`c5dbb53`) — Blank `DOTNET_HOST_PATH` environment variable in `GoldenCorpusFilesTests.cs:189`: the .NET host sets `DOTNET_HOST_PATH` to the executable path or leaves it unset; unlikely in everyday use and adds an extra guard branch.
- **false** (`c5dbb53`) — Abstract/open-generic durable types in Contracts bypassed by `DurableContractDiscovery.ConcreteTypes` (`DurableContractDiscovery.cs:11-15`): AC #1 explicitly scopes discovery to concrete durable types, and any non-concrete type emitting a polymorphic mapper already fails `EveryDurableContractHasOneStableDiscriminator` as `Orphaned`.
- **low** (`c5dbb53`) — Missing empty/uncataloged `contracts` guard in `WorkItemDurableCatalog.SamplesFor<T>` (`WorkItemDurableCatalog.cs:61-67`): every caller passes a non-empty `WorkItemDurableCatalog` category (`SuccessEvents`, `Rejections`, `Events`), uncataloged types already throw `KeyNotFoundException`, and adding a guard adds extra allocation/branching for an undemonstrated state.
- **low** (`c5dbb53`) — Duplicate `expected` types collapsed by `Except` in `WorkItemDurableCatalog.IndexSamples`/`AssertExactTypes` (`WorkItemDurableCatalog.cs:77-83`): discovered categories are pairwise disjoint by predicate construction and callers pass disjoint assemblies; adding internal-helper guards adds complexity for an edge case already rejected in the prior review.
- **low** (`c5dbb53`) — Wildcard switch arm in `WorkItemSerializationRegistrationTests.DiscriminatorCheckRejectsInvalidWireIdentity` (`WorkItemSerializationRegistrationTests.cs:150-155`): the `[Theory]` passes only `null`, `7`, and `"RenamedV2"` via `[InlineData]`; replacing `_ =>` adds an unreachable guard arm.
- **low** (`c5dbb53`) — Identical `sourceDirectory` and `outputDirectory` check in `GoldenCorpusFiles.AssertMatches` (`GoldenCorpusFiles.cs:13-27`): all callers compare repository source against `AppContext.BaseDirectory` under `bin/`; adding a path-equality guard adds complexity for an undemonstrated condition.
- **low** (`c5dbb53`) — Missing positive subprocess test for valid `WORKS_GOLDEN_SOURCE_ROOT` (`GoldenCorpusFilesTests.cs:186-208`): `RunnerRejectsInvalidSourceRootEnvironmentOverrideAsync` proves `Environment.GetEnvironmentVariable(SourceRootVariable)` is read and wired (otherwise `BaseDirectory` would resolve the checkout and pass), and `SourceDiscoverySupportsExternalOutputAndRequiresACheckout` already proves valid `sourceRoot` resolution.
- **low** (`c5dbb53`) — Missing negative-control tests for `AssertFrozenDiscriminators` and uncataloged reflected events/rejections in `GoldenCorpusFilesTests` (`WorkItemSerializationRegistrationTests.cs:211-221`, `GoldenCorpusFilesTests.cs:15-51`): `AssertFrozenDiscriminators` is a direct 5-line `ShouldBe` against the embedded 40-row manifest, and `MissingFixtureFailsEvenWhenItsCounterpartExists` already proves missing fixtures fail across all three corpora on both source and output sides.
- **false** (`c5dbb53`) — Hardcoded deletion target (`LinkConversation`/`WorkItemCreated`) in `GoldenCorpusFilesTests.cs:32` and `checkedReaderFixtures.ShouldBe(2)`/`checkedWriterFixtures.ShouldBe(2)` in `SchemaEvolutionGoldenCorpusTests.cs:109-110`: `GoldenCorpusFilesTests.cs:30-31` derives `expected` from `WorkItemDurableCatalog` and merely selects one existing v1 fixture to delete in a temp dir; `checkedReaderFixtures.ShouldBe(2)` is an intentional supplemental non-vacuous assertion paired with the reflected `WorkItemDurableCatalog.Events` loop (permitted by AC #1).
- **low** (`37c5b45`) — `DurableDeclarationGuardIdentifiesWireAttributesPayloadsBasesAndMappers` omits interfaces, open generics, abstract mappers, and null-argument cases, and `IsCommand`/`HasWireAttribute` omit `ArgumentNullException.ThrowIfNull` (`RuntimeAdapterGovernanceTests.cs:662-674`, `DurableContractDiscovery.cs:19-34`): every predicate branch in `IsDurableDeclaration` is already exercised, standard BCL `IsAssignableFrom`/`IsSubclassOf` already handles those shapes with no defect, and all callers of `IsCommand`/`HasWireAttribute` pass non-null reflected `Type` values; adding extra fixture files and null guards adds complexity for an unreachable case.
- **low** (`37c5b45`, `blind-hunter`) — Story 5.4 `## Compatibility and verification` not updated for the `37c5b45` follow-up patches despite flipping `Status` to `done` (`5-4-derive-durable-catalog-completeness-from-contracts.md:3,98`): rejected per review rules because fixing it edits the spec file under review.
- **low** (`37c5b45`, `acceptance-auditor`) — Story 5.4 verification record not updated alongside `Status: done` transition (`5-4-derive-durable-catalog-completeness-from-contracts.md:3,98`, `../../../archive-v6/sprint-status.yaml:108`): rejected per review rules because fixing it edits the spec file under review.

#### Compatibility and verification

Compatibility membership is derived from the compiled Contracts assembly. Events require the tolerant Web-reader corpus and exact EventPersister writer bytes. Commands follow the command corpus policy, including exact command bytes where specified. Use the repository's representative command samples for all decorated commands. Preserve historical bytes and discriminators. This story builds the verification gate and introduces no product command or event.

The [initial implementation](../../../archive-v6/spec-5-4-derive-durable-catalog-completeness-from-contracts.md) established the assembly-derived gate. The [review follow-up](story-derive-durable-catalog-completeness-from-contracts-plan.md) closed all eight checklist findings and passed the Debug solution build, all 2,999 default tests, and 47 schema-evolution tests rerun from outside the checkout. The default runner did not execute 24 explicit integration tests. Production contracts, frozen discriminator values, golden payload bytes, and the Builds gitlink are unchanged.

#### Source and test entry points

- [WorksContractsAssembly.cs](../../../../../src/Hexalith.Works.Contracts/WorksContractsAssembly.cs)
- [WorkItemV1Catalog.cs](../../../../../tests/Hexalith.Works.IntegrationTests/WorkItemV1Catalog.cs)
- [WorkItemSerializationRegistrationTests.cs](../../../../../tests/Hexalith.Works.IntegrationTests/WorkItemSerializationRegistrationTests.cs)
- [SchemaEvolutionGoldenCorpusTests.cs](../../../../../tests/Hexalith.Works.IntegrationTests/SchemaEvolution/SchemaEvolutionGoldenCorpusTests.cs)
- [EventPersisterGoldenCorpusTests.cs](../../../../../tests/Hexalith.Works.IntegrationTests/SchemaEvolution/EventPersisterGoldenCorpusTests.cs)
- [README.md](../../../../../tests/Hexalith.Works.IntegrationTests/SchemaEvolution/CommandGolden/README.md)

[Product requirements](../../../prd-works-2026-06-14/prd-works-2026-06-14.md) · [Architecture decisions](../../../architecture-works/architecture-works.md) · [Epic 5 acceptance criteria](../../../archive-v6/epics.md#story-54-derive-durable-catalog-completeness-from-contracts) · [September handoff and retrospective gates](../../../sprint-change-proposal-2026-09-14/sprint-change-proposal-2026-09-14.md)

### spec-5-4-derive-durable-catalog-completeness-from-contracts.md

Archived original — `_bmad-output/initiative-works/archive-v6/spec-5-4-derive-durable-catalog-completeness-from-contracts.md`

```yaml
title: Derive Durable Catalog Completeness from Contracts
type: chore
created: '2026-12-03'
status: done
route: oneshot
review_loop_iteration: 0
context: []
```

<frozen-after-approval reason="human-owned intent — do not modify unless human renegotiates">

#### Intent

**Problem:** A hand-maintained sample catalog and count can omit a new durable contract without requiring compatibility evidence. Stale or orphaned fixtures and registrations can also hide drift.

**Approach:** Derive nonempty command, success-event, and rejection inventories from the built Works Contracts assembly, classifying rejections once. Require one representative catalog sample and one unique v1 discriminator per contract. Compare independently with registrations and source/copied fixtures in both directions. Require historical Web-reader and exact EventPersister goldens for events and rejections. Exercise the concrete writer and shared tolerant reader for every command sample and enforce the exact command corpus where policy requires it (currently LinkConversation). Prove the same gates refuse missing and orphaned evidence. Preserve existing discriminator values, golden bytes, and replay coverage. Change no production contracts or producers.

</frozen-after-approval>

#### Implementation Notes

- The compatibility universe is reflected from the Works Contracts assembly. EventStore interfaces identify success and rejection events, and the original polymorphic decoration identifies non-event command contracts. The gate compares this set with samples, Works-only DI mappers, the runtime resolver, and the required corpus membership.
- All commands exercise representative concrete writer and shared reader forms. Only LinkConversation currently requires an exact command-payload fixture. The independent embedded v1 wire-identity baseline freezes existing contract names and discriminators. No production code, existing golden payload, or dependency checkout changed.
- Full Debug integration exposed a separate recovery-diagnostics fixture with a noncanonical process-catalog cursor. Replaced that synthetic value with `ProcessSource.CatalogKey` so the pinned EventStore validator can read it. Existing privacy and diagnostic assertions are unchanged.
- All 247 focused Debug checks passed with no skips, including the missing-type evidence, stale-copy, command dispatch, and recovery-diagnostics controls. An external-output run passed all 41 schema-evolution checks with `WORKS_GOLDEN_SOURCE_ROOT` pointing to the checkout.
- Debug solution build passed with no errors and 18 existing Aspire obsolescence warnings. Default Debug project runs passed with 860 unit, 477 architecture, 3 property, and 1,642 integration tests. The runner did not execute 24 explicit integration tests. Git confirmed that production source and existing JSON fixtures are unchanged. No staged changes, commit, push, or Builds checkout update.

#### Review Triage Log

- Medium, patched. Matching names no longer hide stale copied bytes. The corpus compares each source file with its copied bytes and tests the stale-copy case.
- Medium, patched. A historical success fixture must carry a nonempty aggregate ID and positive ordinal. Existing assertions for historical field values remain intact.
- Medium, patched. An embedded baseline independently pins the existing fully qualified contract names and registered discriminator values.
- Medium, patched. Decorated non-event contracts are discovered across the entire assembly, not by namespace.
- Medium, patched. A separate assembly supplies a newly decorated fixture type to the same discovery and coverage logic. It fails for the named missing sample.
- Medium, patched. Integration and architecture checks no longer require manually maintained catalog totals. The separate runtime and scaffold restrictions remain focused on their actual boundaries.
- Medium, patched. External test binaries can use `WORKS_GOLDEN_SOURCE_ROOT` to locate source when the runner changes its working directory. Conflicting checkouts still fail closed.
- Medium, patched. Command tests check casing and unknown fields recursively through nested objects and array items.

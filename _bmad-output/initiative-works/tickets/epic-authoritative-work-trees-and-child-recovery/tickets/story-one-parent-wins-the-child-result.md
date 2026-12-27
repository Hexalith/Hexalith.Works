---
title: "One Parent Wins the Child — December 27 remediation"
ticket: "6.1"
status: blocked
blocked_reason: "Synchronized owner inputs, live requalification and independent review remain open."
interactive: true
review: high
baseline_revision: "6a9e57ee7f0504ea452c3f534b97b115d1548caf"
---

# Story 6.1 remediation and qualification record

**Keep the [story](story-one-parent-wins-the-child.md) in progress.** This result records a blocked qualification. The [approved plan](story-one-parent-wins-the-child-plan.md) remains controlling. Do not start 6.2. Keep competing writers, Registry UI, standalone access, production admission and cutover closed. No commit, push, dependency pin, workflow or CI/CD ownership change.

I checked F1 through F14 against clean Works main `31fd898ebbd4c3fd3daf4a8a6188be812336ccc8` before editing. The user authorized uncommitted changes on main, F1 option 1 and F4 option 1. The source manifest selects EventStore `062e2d883c616e4ac04f3b6b30ece28e7c869020`. Release selects 7.6.0 from `7642e92e54ded6f5337a0ab8f86929b34c1ce515`. Works selects Builds 6.24.3 at `f2b7186a7c9e95a74236320d12aa7ef2db4b38e5`. A local overlay has no deployable revision. At closeout the local origin/main tracking ref was one commit ahead at `36b48010`. It changes only CI/CD-owned files and the Builds gitlink. I left these inputs untouched. Recheck the selected Builds pin before synchronizing the candidate.

## Findings and remaining work

All findings were confirmed within the scope below. The letters in the final column identify the [next prompts](#executable-handoffs).

| Finding | Acceptance | Disposition and evidence | Remaining gate |
| --- | --- | --- | --- |
| F1 | E06-REQ-04 | Added original and conflicting caller digests, the internal RecordChildConflict leg and a replayable ChildRequestConflicted parent fact. Fresh transport retries preserve admission, Unit, owner and wait. Historical refusals lacking OriginalDigest have no new effect. | P, E, W must authorize and prove the seventh leg. |
| F2 | E06-REQ-01, INV-3 | A new source idles only on scoped 404 missing-stream. Probe configured tenants even without projections. Keep previously processed sources discoverable. Exclude offboarded tenants and reminders. Bound all probes to at most half the remaining SDK operation and return healthy members with incomplete discovery on failure. | W must repeat the idle and missed-callback cases on the real host. |
| F3 | E06-REQ-01, INV-3 | Empty parent returns WorkItemTransitionRejected from Unknown. Established identity checks remain. Two runner reconstructions preserve checkpoint 2 with rejection followed by success. | E, W must verify atomic target rejection and drain. |
| F4 | E06-REQ-04, INV-3 | Price actual serialized command payloads plus UTF-8 type, full-width positions, reservation ID and fence against 262144 bytes. Refuse oversize input before ChildRequested. Deny a key too large for its conflict before storing it. A fresh identical Attached pair needs no payload budget. | W must exercise the writer limits on the deployed profile. F9 remains separate. |
| F5 | E06-REQ-04 | Delivery and retained delegation fold creation, effort and admission in envelope order. Both refuse a stale digest and a self-consistent wrong inherited Unit. | P must independently verify the issuing boundary. |
| F6 | E06-REQ-14 | Platform `34471c12c03c5d264e46a73815b746ef45ef0ef3` pins Works `4a0fc563d1ce44c0dc5fe459d820563c27f1060e`. Product comparison includes admission, tests, manifest and ten non-Platform gitlinks. Published tool preparation also refuses the Platform Builds tuple. | C, P, W require a reviewed deployment, corrected Platform and matching coordinator. |
| F7 | E06-REQ-02, INV-3 | The signed diagnostic ran on a different pair. No Works-only test certifies actor receipts. | P and E must provide the owner-host and signed same-candidate proofs. |
| F8 | E06-REQ-03, INV-2 | **Deferred** as DW-103. Creation can still expose a fenced edge in Roll-Up and rebuild before attachment. | Epic 6 shared reader in 6.2 and consumer migration in 6.3. Pause between creation and attachment, then prove one visible edge after exact attach. |
| F9 | INV-3 | **Deferred** as DW-104. Full Registry replay still spends a cumulative 4 MiB by default, maximum 16 MiB. Quota does not bound requests or refusals. | Epic 6 bounded rehydration, saturation, backpressure and G8 before cutover. Prove progress after repeated refusals at small budget. |
| F10 | E06-REQ-04, E06-REQ-12 | SDK persistence cases pause after admission, re-estimate, retry with fresh transport and compare explicit, inherited and absent Units and every caller field. Live harness retains exact retries, adds fresh IDs, full inherited input and repeated conflict. | W must run the additional effort profiles and original race on synchronized hosts. |
| F11 | E06-REQ-14 | Documented the [external hosted prerequisites](../../../../../docs/work-tree-shape-guard.md#hosted-parity-prerequisite). The checked-in invocation does not provision them. | H must demonstrate fresh hosted startup, cleanup and standalone denial. |
| F12 | E06-REQ-02 | Require HTTP 403 with authorization_denied. Reject generic Rejected and unrelated failures. Require explicit missing-stream before and after the never-created control. | P, W must demonstrate the precise gateway response and zero target writes. |
| F13 | E06-REQ-01, E06-REQ-02, E06-REQ-03 | Added two-authorization replay, six independent tuple dimensions, altered and absent occurrences, shape, quota, isolation, hints and bookkeeping negatives on the local persisted path. | E, W must verify actual dispatch denial and unchanged receipts under separate quota profiles. |
| F14 | Both plan criteria | Corrected the Registry location of the losing refusal, works.registry-bookkeeping purpose, Step 5b provenance and historical local counts in the epic, plan and guide. | W must record a new run without combining historical results. |

**Sizing decision.** A Registry turn cannot look up a held parent's future Unit. For omitted Units, intake reserves 256 JSON-encoded string bytes for inheritance. This conservative allowance can refuse a near-limit request even if a shorter inherited Unit would fit. The parent measures its real Unit before ChildAdmitted, accepts larger Units if the full effects fit and otherwise records a terminal rejection before reservation. No accepted field is trimmed or rewritten.

## Verification & AC Proof

Paths below refer to Works source file names. Tests in WorkTreePersistenceTests use EventStore EventPersister and EventStreamReader on isolated in-memory actor state, rebuilt folds and a substituted workload gateway. Shape cases supply admission evidence directly to the reducer. Protected HTTP exercises the real Works receiver. The SDK runner uses a substituted submitter. None of these tests establish a signed actor result.

| ID | Implementation (file:line) | Executed Test / Command | Observed Result |
| --- | --- | --- | --- |
| E06-REQ-01 arbitration | WorkTreeAggregate.cs:44 | OneAdmissionWinsAndOnlyItsMatchingAttachmentInstallsAWait | Both orders pass locally. Same-candidate race NOT VERIFIED. |
| E06-REQ-01 shape | WorkTreeState.cs:61 | ShapeUsesTheEntireTenantFold, RegistryReplaysIncreasingFencesAndRefusesShapeAndQuota | Self, cycle, subtree, depth, second parent, missing and full quota and tenant isolation pass locally. |
| E06-REQ-02 child origin | WorksRegistryAdmission.cs:28, WorksAppHostSmokeHarness.cs:1376 | RegistryAdmissionRequiresExactCommittedSourceAtTheParent, DenialProofRequiresAuthenticatedRefusal, MissingControlRequiresScopedMissingStream | Protected receiver, root control and strict reason checks pass. Live gateway NOT VERIFIED. |
| E06-REQ-02 fence | RegistryChildCreationEvidenceAdapter.cs:17 | OnlyCurrentCreatingEvidenceMatchesTheSixFieldCommand, ChangedTupleCannotCreateOrAttach | Adapter rejects mismatches. Reserved-only, released, superseded, stale receipt miss and successful signed restart replay require E and P. |
| E06-REQ-03 topology evidence | WorkTreeAggregate.cs:86, WorksProcessTranslator.cs:82 | AttachmentRequiresCommittedOccurrenceAndIdenticalCreationBytes, ChangedTupleCannotCreateOrAttach | Missing positive position, changed message, changed bytes and mismatched proofs produce no attachment. Exact bytes translate. |
| E06-REQ-04 request identity | WorkItemAggregate.cs:45, WorkItemState.cs:44 | OriginalFieldsSurviveReestimateFreshTransportAndConflict, ChangedInputProducesOneParentOccurrence | One conflict per changed input, no second ownership act or wait. |
| E06-REQ-04 retry Unit | WorkItemState.cs:66, WorksSourceStreamReader.cs:135 | WrongInheritedUnitCannotReachDeliveryOrRetainedDelegation, OriginalFieldsSurviveReestimateFreshTransportAndConflict | Wrong Unit or digest fails before delegation. Three original effort choices survive later estimates. |
| E06-REQ-04 verbatim bytes | RegistryEffectEvidence.cs:101 | ExactCommandBudgetIncludesEscapingPaddingTypeAndProof, PaddedBoundaryDrainsThroughBookkeepingAndFreshPair | Above-limit refusal followed by near-limit success including padding, escaping, reference and longer fresh key. |
| E06-REQ-12 winning wait | WorkItemAggregate.cs:75 | OneAdmissionWinsAndOnlyItsMatchingAttachmentInstallsAWait, OriginalFieldsSurviveReestimateFreshTransportAndConflict | Exactly one matched wait when requested. No losing or duplicate wait. |
| E06-REQ-14 compatible producer | verify-registry-g5.py:93, Probe.cs:299 | Exact xUnit XML inventory for policy, golden and harness refusal | 15 + 23 + 4 passed, zero skips. Full N↔N+1 rehearsal NOT VERIFIED. Writer clearance withheld. |
| INV-1 | WorkTreeAggregate.cs:44 | RegistryReplaysIncreasingFencesAndRefusesShapeAndQuota | Only Registry reservations grant authorization. Two distinct IDs and increasing fences across replay. |
| INV-2 | WorkTreeAggregate.cs:86, WorkTreeRaceEvidence.cs:124 | ChangedTupleCannotCreateOrAttach, OriginalFieldsSurviveReestimateFreshTransportAndConflict | Exact attachment precedes winning bookkeeping locally. Consumer visibility remains open under F8. |
| INV-3 | WorksProcessSourceCatalog.cs:35, WorksProcessDelegationProvider.cs:22 | FirstRegistryDrainsPastMissingParentWithOrWithoutCallback, DiscoveryExcludesOffboardedRegistryAndBoundsSlowProbe | Eleven idle sweeps, first callback present or absent, later request and restart pass. Signed durability NOT VERIFIED. |
| Plan 70 · one winner and one refusal | WorksSdkRecoveryPipelineSmokeTests.cs:255 | TwoParentsRaceThroughRegistryAndPersistOneChildAndAttachedEdge | December 26 historical pass only. New live run blocked before dispatch. |
| Plan 71 · restart and replay | WorkTreeRaceEvidence.cs:54, verify-platform-parity-ci.py:282 | Local replay, checkpoint tests and parity verifier controls | Old six observations retained, plus a separate required conflict observation. New live restart and rollback NOT VERIFIED. |

## Local verification on December 27

All disposable jobs used `run-with-temp`. Build jobs exported `HexalithBuildsRoot="$PWD/references/Hexalith.Builds"` and cleared `HEXALITH_SOURCE_MAPPING_HASH` and `HexalithSourceMappingMode`. The Debug and Release file inventories matched at SHA-256 `43f45df418966a00f552a581f76b07874a3114c7c590dfb1731c7ec80655eae1`. Subsequent edits were documentation and CRLF attributes only. All 52 changed source, test and script files still match the tested bytes. Their sorted checksum manifest has SHA-256 `f21e12b9173215ec41dc7a1dddad1e51b7280c3c333bf35f263f0b5f8cd215d7`.

| Command inside the wrapper | Exit and result |
| --- | --- |
| `python3 scripts/verify-source-debug.py --artifacts-path "$TMPDIR/debug"` | 0. Final Debug passed. Two gateway fixtures now select the source dispatcher or packaged MediatR without changing versions. A previous run correctly rejected a changing workspace. |
| `dotnet restore Hexalith.Works.slnx -p:Configuration=Release` | 0 |
| `dotnet build Hexalith.Works.slnx --configuration Release --no-restore -warnaserror -m:1` | 0. 19 warnings, zero errors. |
| `dotnet test --project tests/Hexalith.Works.UnitTests --configuration Release --no-build` | 0. 925 passed. |
| `dotnet test --project tests/Hexalith.Works.ArchitectureTests --configuration Release --no-build` | 0. 512 passed. |
| `dotnet test --project tests/Hexalith.Works.PropertyTests --configuration Release --no-build` | 0. 3 passed. |
| `dotnet test --project tests/Hexalith.Works.IntegrationTests --configuration Release --no-build` | 2. 1,800 passed, 1 failed, 25 explicit skips out of 1,826. The failure is identified below. |
| `python3 -m unittest discover -s scripts/tests` | 0. Both runs reported 164 tests with one skip and no failures. |
| `bash scripts/lint-scripts.sh` | 0. Shell syntax and Python bytecode fallback. ShellCheck and Ruff unavailable. |
| `python3 scripts/pack-release-packages.py "$TMPDIR/nupkgs" 0.0.0-ci-test`, then `python3 scripts/validate-nuget-packages.py "$TMPDIR/nupkgs"` and `python3 scripts/validate-consumer-package-references.py "$TMPDIR/nupkgs"` | Each exited 0. Five packages and five isolated consumers passed. Nothing published. |
| `python3 references/Hexalith.Builds/check.py` | 1. Local clone origin was a filesystem path. Rechecked at the real Works root. The guard requires all inputs committed. |
| `python3 -B scripts/verify-registry-g5.py --offline --candidate "$(git rev-parse HEAD)" --output "$TMPDIR/g5"` | 1, frozen.inventory. Committed HEAD lacks the four untracked additive fixtures required by the revised verifier. No frozen file rewritten. |
| `bash scripts/verify-platform-parity-ci.sh --artifacts-path "$TMPDIR/proof"` | 1. Registry requires a clean physical Works coordinator. The separate product comparison also differs. No live run started. |
| `git diff --check` | 0. The two gateway fixtures retain authored CRLF using the existing path-specific attribute convention. |

The integration blocker is `WorksSdkProofPreparationTests.PublishedSdkPreparesTheRealDeclaredProofAndGuardsItsStartAsync`. Platform rejects its recorded Builds revision in `eng/builds_publication.py` before proof preparation. Preserve that rejection. Hand off C first.

## Review

High-depth BMAD review used four fresh session-model reviewers for control flow, cross-file behavior, test gaps and standards, followed by one fresh gap sweep. This fallback covered the approved baseline and the untracked overlay. It provides developer review only. Independent review remains mandatory after live requalification.

- Confirmed and fixed the stale 46-message assertion, first callback loss without a work member, unsupported conflict keys, pricing before a fresh Attached no-op and the extra required parity phase. The fresh sweep reproduced two timeout failures for offboarded and slow tenants. Both pass after bounding the entire probe slice and checking offboarding.
- Confirmed upstream grant, caller inventory and Builds tuple gaps. The SDK signals an absent epoch by exception text. Works recognizes only the exact pinned message on a complete index and treats other errors as incomplete. Request a typed absence result from EventStore before moving this interface. This is a compatibility risk.
- Confirmed the F8 and F9 deferrals in [DW-103 and DW-104](../../../deferred-work.md#dw-103-use-only-attached-edges-in-live-and-rebuilt-roll-up). DW-96 remains separate snapshot maintenance. Qualify fast completion before asynchronous parent bookkeeping in 6.3. Current inconsistent relationship evidence can quarantine delivery there. No recovery or cutover work started.
- Rechecked the December 27 rejected concerns. Report timestamps alone cannot establish reader order. Both historical callback files exist. Legacy kernel methods do not establish public bypass because the receiver restricts ordinary dispatch. No new rejection of an in-scope review finding.

## Preserved December 26 evidence

The original files remain under `$HOME/.local/state/works-story-6-1-20261226`. The deployed Works revision was `7a1b9dad54889c8208394e40b7dfdd58be1a2e81`, Platform was `bfaf4e0a8f69fc85d008935a1a99c7fc2b895eb2`, and the coordinator was `34505ce436f7f94df2c7ba92ff0d5cee6d3118c8`. The named race passed once. Registry, child, winner and loser heads were 6, 1, 6 and 4 with fence 1. The Registry held the losing refusal. The winner alone installed a wait. The ledger records 44 proofs across R1–R11 and complete rollback.

| Rechecked file under `step6/parity-final/gate/` | SHA-256 |
| --- | --- |
| ledger.json | `918dc555a103105974fd310bb4c36283f30a721665ee593f00cfb151de184e02` |
| platform-recovery.xml | `40033cbf613863baddf2d23453aa377480b351c4ef98f3f02c01b1dbb0a1f890` |
| persisted-states.jsonl | `76a106e8d0adc1c57d2ea0ec16ab8776475497d5ecae6f3e9d42f655346595c2` |

G5 passed 41 offline cases with clearance withheld. EventStore G1 passed 3/3 on 7.6.0. The Step 5b signed diagnostic used Works `87b6ee42` and Platform `5db08813`. Both acceptance flags were false. Its XML had 270 passes and 22 failures. Two separate 268-test Release files covered 21 preview rows but omitted the failing actor-host setup and the signed owner-live method. The former passing Debug artifact names `fd9b7c0c`. Keep these provenance boundaries.

## Executable handoffs

Use each prompt in the named repository. Retain sanitized output only. The next executable step is C. Platform can investigate the Builds mismatch immediately. Pinning the Works overlay requires a separately authorized immutable candidate. No prompt here grants commit, push, publication, workflow changes or writer access.

### C · Platform and Hexalith.CiCd provenance

> In Platform, reproduce the published-tool preparation failure from Works Story 6.1. At Platform `34471c12`, the recorded Builds gitlink is `f5af7809e9d9a1e0428c9661afc5d5089fa453a4`. Release tag `v6.24.5` resolves to `0818c1c0401f41507392b5a58382f57395c9d5c3`. Have Hexalith.CiCd deliver a matching recorded gitlink and have Platform align its published lock and release marker through the owner process. Check `eng/bound_builds.py`, `eng/builds_publication.py` and `eng/prepare_builds_artifacts.py --require-recorded`. Return the exact Platform revision, Builds SHA, tag, artifact hashes and passing preparation log. Keep provenance checks intact. Use run-with-temp. Do not edit CI/CD files from Platform.

### P · Platform host and signed proofs

> In Platform, qualify Story 6.1 using the separately reviewed immutable Works remediation revision. Pin it as the sole deployed Works input. In `Hexalith.Platform.Works.Runtime/WorksTrustedEffectPolicy.cs` and `WorksDelegationChannel.cs` authorize only workload `works`, kind `works.registry.v1`, primary ordinal 0, purpose `works.registry-conflict`, source `work-tree/registry`, exact same-tenant original parent target `work/RecordChildConflict`. Preserve the other six legs. Verify committed source message, position, request ID, both digests, exact bytes and target. In `Hexalith.Platform.EventStoreHost/WorksDelegationSource.cs` validate the committed prefix for original Unit and conflict evidence before issuance. A single deserialized occurrence cannot establish these relationships. Cover wrong Unit with recomputed digest, wrong purpose, token, workload, tenant, target, ordinal and source. Synchronize owner declarations and internal grants. In `Hexalith.Platform.WorksRegistryHost/RegistryCaller.cs` insert RecordChildConflict after AdmitChild as an excluded control, update 23 to 24 inputs, first parented index 21 to 22, denial count 18 to 19 and dependent observations. Update `Platform.Identity/WorksRegistryServer.Controls.cs` and corresponding tests. Deny ordinary conflict, parented Create and Spawn. Keep UI closed.
>
> Supply verified HexalithBuildsPublishedToolRoot in disposable runs. Pass `WorksRegistryActorHostTests.ActorHostValidatesRunScopedOwnerIntentsBeforeServing` and `WorksRegistryOwnerLiveTests.OwnerAdmissionAndFencedCreationPersistAcrossActorRestart` from Hexalith.Platform.Works.Tests. Run the real remote actor host with exactly one revision-matched RegistryChildCreationEvidenceAdapter, no startup substitution. Exercise signed stale first delivery on a receipt miss after attachment separately from exact successful receipt replay after restart. Compare receipt and child hashes, singleton creation, no extra facts, all authority negatives and retryable 503 for absent, duplicate and unreadable adapters. Return distinct XML, signed diagnostic, authority and callback evidence, loaded assembly hashes, deployment binding and revisions. No writer enablement or cutover.

### E · EventStore protocol and G1

> In EventStore, bind the release to its exact producer and the selected Works and Platform revisions. Review the seventh Registry leg with both owners. Extend or verify G1 in `tests/Hexalith.EventStore.Server.LiveSidecar.Tests/Events/TrustedEffectPersistenceTests.cs`. Pin all seven tuples, ordinal, semantic and payload vectors. Demonstrate rejection of a missing parent commits its receipt atomically and allows the next request to drain. Prove success, no-op, rejection, denial, collision without receipt mutation, restart, exact receipt hits and retention floor. At AggregateActor and TrustedEffectRouter, receipt misses must read current Creating immediately before dispatch. Independently vary tenant, parent, child, ReservationId, FencingToken and digest. Include Reserved-only, released, superseded and post-attachment misses. Require zero unauthorized target dispatch and unchanged facts. Reconcile results with Platform's real Works adapter and return version, producer SHA, XML, logs and hashes. Report whether a typed absent-epoch result is available for the source catalog. Use run-with-temp. No EventStore implementation defect is assumed.

### H · Hosted integration owner

> Provision the documented isolated Linux Development inputs on a fresh runner for the canonical parity command. Use the Platform synthetic issuer, opt-in and one unique tenant matching `sdk415-tree-[a-z0-9-]{0,51}[a-z0-9]`. Enforce private path, file ownership, link and size checks. Remove credentials and environment on every exit. Demonstrate canonical gate entry, denied standalone access and cleanup without publishing credentials. Refer workflow edits to Hexalith.CiCd. Return sanitized logs and run identity.

### W · Works synchronized live requalification

> Resume Story 6.1 after C, P, E and hosted prerequisites. Use a clean coordinator selecting the corrected Platform revision that pins deployed Works. Require zero product differences via `registry_revision` in scripts/verify-platform-parity-ci.py, including all non-Platform gitlinks. Repeat local checks and the isolated G5 recipe in docs/work-tree-shape-guard.md on these inputs before any synthetic writes. Require exact dual-binary exchange, 15 preserved intents in 21, seven occurrence identities, 42 rows, zero skips and old-reader exclusion. Stop on any refusal.
>
> With Platform's isolated Development inputs, run `bash scripts/verify-platform-parity-ci.sh --artifacts-path "$TMPDIR/proof"` inside run-with-temp. Save the exit code and retain sanitized gate evidence outside scratch before the wrapper exits. Require exactly one passing TwoParentsRaceThroughRegistryAndPersistOneChildAndAttachedEdge, both starts with both callback routes, both parent admissions before release, all six original observations and child-conflict-replayed once afterward. Compare four independent stream folds, checkpoints and prefixes. The two changed-input submissions add only one parent conflict and one Registry refusal. Repeat the missing callback, absent parent, size and effort boundary cases and six-field negative matrix on the synchronized deployment. Keep quota one for the original race. Use separate owner-approved synthetic profiles for explicit and inherited efforts, later re-estimation and two increasing fences. Bind ledger, recovery XML, persisted states, actor evidence and rollback by SHA-256. Require R1–R11 and complete rollback in the same run. Do not combine attempts. Keep 6.1 in progress and writers closed.

### R · Independent review and closure decision

> Run bmad-code-review 6.1 independently against the approved plan, December 27 report, final Works diff and same-candidate owner and live evidence. Recheck each acceptance row and deferred gate. Submit a separate Story 6.1 closure recommendation for human decision. Do not mark done, start 6.2, enable competing writers or open cutover.

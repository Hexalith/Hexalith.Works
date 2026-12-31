---
title: "One Parent Wins the Child — December 27 qualification at cb256c99"
ticket: "6.1"
status: blocked
blocked_reason: "EventStore pins disagree. Joint signed deployment evidence, cancellation cleanup and additional live profiles remain open."
interactive: true
review: high
baseline_revision: "6a9e57ee7f0504ea452c3f534b97b115d1548caf"
---

# Story 6.1 qualification at cb256c99

**Blocked at owner qualification.** Keep the [story](story-one-parent-wins-the-child.md) in progress under the [approved plan](story-one-parent-wins-the-child-plan.md). Progress stays at 37 of 40. Hold 6.2, competing writers, Registry UI, standalone access, production admission and cutover. Independent high-depth review is not ready.

The [Works run 52143044025](https://github.com/Hexalith/Hexalith.Works/actions/runs/52143044025) proves the persisted race, restart, conflict and rollback on one disposable deployment. The first remaining refusal is Platform's check of the EventStore producer. No new hosted writes were attempted. The next step is a joint EventStore selection by Works and Platform.

| Gate | Decision on December 27 | Outstanding owner action |
| --- | --- | --- |
| C | **Pass.** Recorded Builds, release, tool preparation and delivered CiCd configuration agree. | Preserve the verified binding on reselection. |
| P | **Partial.** Policy, caller, signed diagnostics and real hosted routing passed. Platform refuses the deployment inputs. | Platform must bind the reviewed Works owner and prove A1–C3 on the actual remote actor with the selected binaries. |
| E | **Partial.** G1 and seven cross-owner vectors passed. Three different source revisions remain selected. | EventStore, Works and Platform must agree on one published producer and record joint review of all seven legs. |
| H | **Partial.** Fresh hosted startup, rollback and standalone denial passed. Abrupt termination left the private marker until outer cleanup locally. | Hosted integration owner and Hexalith.CiCd must prove cleanup on success, failure and cancellation. |
| W | **Partial.** Local verification, offline G5 and the original quota-one hosted race passed. | Works needs reader exclusion, ordering evidence and the remaining synchronized profiles after the owner refusals clear. |

## Selected inputs and provenance

| Role | Immutable revision | How it was checked |
| --- | --- | --- |
| Works main and CI coordinator | `cb256c99c4d2cadc7c3fe92eca02196061f8ebb5` | GitHub main, clean checkout before this record, push attempt 1 and artifact agree. |
| Platform | `c067b42d23528fdcfbe878dd1321b8be92f25c66` | Coordinator gitlink and gate agree. |
| Sole deployed Works | `ca557c769ac2baecba2ce55b188c215bf810b88a` | Platform gitlink, tree `abf51848bb1aead9946afe3d909cc9f19b22d257`. `registry_revision` in `scripts/verify-platform-parity-ci.py:95` passed. Only Platform and `.github/workflows/ci.yml` differ from the coordinator. Zero product or non-Platform gitlink differences. |
| EventStore Release | `2ecaf16cdea445be8310d0a1666528f8ddfd50a5` | Public 8.0.0 producer, Platform lock, parity and G5. The producer inventory covers 3,087 runtime files. |
| Platform EventStore source | `4b57d94809536f9158393936cd1400ddcf9e5d53` | Platform gitlink includes the expanded G1 tests. |
| Works EventStore source | `9a7bdde3d0a35aca1f08101754628cdf54eaeacf` | Both Works gitlinks and Debug source manifest, 8.1.0. |

GitHub main also showed Platform `0765fc3d40b62c146fce2268a9d6a51e8a44877b` and EventStore `bc45a64fec0dfa7cf2330331adc5b58e789517df`. That Platform selects Works `cb256c99`, Builds `29b3dcba9` and EventStore `b9ab1f7f9`. It was outside this run. No pins were moved. The separate [Platform run 52142794519](https://github.com/Hexalith/Hexalith.Platform/actions/runs/52142794519) at `c067b42d` failed `PlatformFixturePackageQualificationTests.CommittedGatewaySourcesAndVerifiedSeedSettingsAreRetained`. Platform owns that fixture result. It does not change the Works parity verdict.

The [earlier December 27 result and original handoffs](https://github.com/Hexalith/Hexalith.Works/blob/cb256c99c4d2cadc7c3fe92eca02196061f8ebb5/_bmad-output/initiative-works/tickets/epic-authoritative-work-trees-and-child-recovery/tickets/story-one-parent-wins-the-child-result.md) describe the overlay on `31fd898e`. Of its 52 checksums, 44 still match. Changes concern G5, hosted parity, tests and integration fixtures. The earlier guard, proof preparation and frozen inventory refusals no longer reproduce. Both owner packet manifests verified with `sha256sum --quiet -c SHA256SUMS` (Platform 37 entries, EventStore 25). The earlier Platform diagnostic used Works `7aa1c2aa` and a Platform overlay. The later EventStore report evaluated coordinator `ca557c76`, Platform `0bd85084` and deployed Works `b3459ef2`. Neither packet nor the December 26 race or Step 5b supplies missing observations for this deployment.

## C · Builds and delivery

From pinned Platform, `python3 -B eng/prepare_builds_artifacts.py --require-recorded --output "$TMPDIR/b"` exited 0 with recorded binding, release marker, signature and lock checks intact. Both owners select Builds `4abb324547789db4f304f0a56fda67b3f90f1866`, tag `v6.25.0`. CiCd `e35be0d4a455a0e338b759aa7295623d631954ce` renders the delivered Works configuration byte for byte. Preparation test `PublishedSdkPreparesTheRealDeclaredProofAndGuardsItsStartAsync` passed 1/1.

| Object | SHA-256 |
| --- | --- |
| Published archive | `6b29d43af4e28d884ab7819643e6111143b1418556eeff113310e6fb34c562d5` |
| Tooling | `9a9c38eb5cb47db415a9976651d38ad64d5f5ef52ae36a662e400ea3bf164a32` |
| CLI | `a6999faaa613551ed109df7e2123fbfd3ca4f1e20611ce42d3598ed55bb9f962` |
| Rendered and delivered Works CI configuration | `c7d7df4ae2f76189f16c16849b1cc37edc08159706f5f042d1ed11fb54cd01be` |

## P · Platform policy, caller and actor

**Deployment refusal.** On clean physical owner snapshots the calls in `eng/verify_works_registry.py:663,681` produced the following results. The difference between Debug and Release is allowed by the normal Works build. The Registry owner verifier requires exact agreement.

- `pinned_sources(root, "8.0.0", "2ecaf16cdea445be8310d0a1666528f8ddfd50a5")` raised `ValueError: The requested EventStore revision differs from the Platform gitlink.`
- `works_delivery(root, owner, cicd, sources)` returned exactly one gap, `Works EventStore gitlink differs from Platform`. The previous CiCd gaps cleared.
- Even after source closure, the official path at line 939 records `deployment-unqualified` pending joint admission and actor-host evidence. Retain the refusal.

**Fresh component evidence.** With the verified published tool and qualified Dapr, `bash eng/check-works-registry-owner.sh "$P/references/Hexalith.Works" "$TMPDIR/proof" --live-diagnostic` exited 0. The separate owner XML passed 20/20 including `ActorHostValidatesRunScopedOwnerIntentsBeforeServing` and `OwnerAdmissionAndFencedCreationPersistAcrossActorRestart`. Run `b6223a9fc3ab4f2e40e7c16288562fd5b34370817a60b6f6` reported both `candidateAcceptance` and `registryDeploymentQualified` false.

| Check | Observed result |
| --- | --- |
| Issuance | `WorksTrustedEffectPolicy`, `WorksDelegationChannel` and `WorksDelegationSource` preserve six legs and restrict `works.registry-conflict` to workload `works`, kind `works.registry.v1`, primary ordinal 0, `work-tree/registry` to the same tenant's original parent `work/RecordChildConflict`. Committed prefix binds position, message, request, both digests, target and bytes. Recomputed wrong Unit and missing historical Estimated failed. |
| Startup | 21 declarations, matching grants, one matching `RegistryChildCreationEvidenceAdapter`, empty startup injection. Incomplete catalog, changed grant, missing or changed conflict and corrupt root refused. |
| A1/A2 | Signed admission advanced parent 4→5 once. Eleven denials cover workload (401), token, purpose, tenant, domain, command, other parent, ordinal, source, occurrence and bytes (403). Separate Realm, Delegation and Refusal classes passed 12/12 including Keycloak. |
| C1/C2 | Withhold signed Creating position 3 until Attached 4 on a separate store. First delivery returned Denied, replay false, zero creations, child head 0. Missing, duplicate and unreadable adapter cases returned retryable 503 with no receipt or child. |
| C3 | Successful creation replay after attachment and restart retained one dispatch, one child, identical receipt and child hashes. Separate conflict source 5 replayed with one conflict, parent head 6. |
| Caller | `WorksRegistryBindingTests` and `WorksRegistryDenialTests` passed 11/11. Joined Debug `WorksRegistryServerTests` passed 163/163. `works_host_access.validate_rows` verified both 55-row starts (5 × 202, 12 × 200, 24 × 403 and 14 × 401 each). 24 inputs, first parented index 22, 19 denied. RecordChildConflict after AdmitChild, Spawn and both parented Create controls had zero dispatch, append or head change. |
| Transport | `WorksRegistryLiveQualificationTests` GH88-01–05 passed 5/5 for delivery, fenced replay, refusals, isolation, depth and quota. These are fixture results. The two real callback starts are independently recorded below. |

The first catalog setup lacked version metadata. The first joined run lacked its selection output path and reported one failure. The clean repeat supplied `-p:HexalithWorksVersion=2.2.1 -p:HexalithEventStoreVersion=8.0.0` for catalog metadata, `WorksRegistryOwnerBin` from the Release owner and `WORKS_REGISTRY_SELECTION` inside scratch. These source tests confer no package or UI clearance.

The local signed harness uses separate synthetic authority and dispatch. Its Works.Server hash `b0764539e0f5ff5500407950d40f1c24fe2f3c3680167189c4a0713e215ac4dc` differs from the hosted hash below. EventStore.Server matches. No signed A1–C3 transcript binds this diagnostic to that remote actor. Platform must supply that binding and the reviewed owner selection in a single qualified deployment.

| Separate Platform evidence | SHA-256 |
| --- | --- |
| Preparation | `e1fcc6cbf58f990efdb03f32b015b97f1ffd2b7017672b133cbb353df2b53426` |
| Startup | `b47cd9b487ade8c31d3fd5763341bfae1049189f63eb34648335a72835510970` |
| Signed diagnostic | `88f6a2852fa33100e1e12e759b3832f7c0829272535d6e7cbc70b1ade8a6d730` |
| Owner tests | `c5215048a14cb1e52d2b6db052be564a732c3ddeb8483fa91715274295962a85` |
| Authority | `f61643be31e3b7b0b731b84e5a2c1ec72e2d27c81aea479375d97986027f69ef` |
| Transport | `df9eff1dd8a28bfcd230695f38a90c8a131ba057bda3db65e0f8eec695705950` |
| Binding and denial | `772dad360068a59a4fd3b3a027516acb5b9285a6166a49dc8c9e055c97481967` |
| Joined identity | `7e78237f3cd965e530ab28ba64bf5ba74f3fa1f78d233a8a124ffb2d24478dd2` |
| Stale denial receipt | `9bb82e9f44c760a90b890823742b93a8c86bc66ab9542872d475a021f5d8d7e2` |
| Successful receipt before and after restart | `7e8ec2b80f051aa6ac1ed603636972b7407f57f4e1c53146d18cf23000f40e0a` |
| Child before and after restart | `ac11fca197bd82af6ef833f1b0a1057358fe5c9b29e437f5a4d1f65c1065891d` |

## E · Protocol and G1

The five EventStore test files in the prior report match the blobs at `4b57d948`. The earlier 125 passing protocol cases include atomic commit snapshots. The [EventStore run 52135241348](https://github.com/Hexalith/Hexalith.EventStore/actions/runs/52135241348) also records all four live-sidecar methods. Fresh Release runs built `tests/Hexalith.EventStore.Server.LiveSidecar.Tests/Hexalith.EventStore.Server.LiveSidecar.Tests.csproj` and ran its DLL with `-class Hexalith.EventStore.Server.LiveSidecar.Tests.Events.TrustedEffectPersistenceTests -result-xml "$TMPDIR/g1.xml"`.

| Runtime and test inputs | Passed | XML SHA-256 |
| --- | ---: | --- |
| 8.0.0 producer unchanged | 3/3 | `622c858dd87fa3a921a718e39c42146893cb697ecc4135f4bd0d0b6f4ac957d3` |
| Platform source pin unchanged | 4/4 | `71b32e646c0cbdcfe97f93ecf84fb365600dfda96522763effdf076e814682ee` |
| 8.0.0 runtime with only four live test files from the Platform source pin in scratch | 4/4 | `5bb65e013d0f4dad880593e612974c255aea110b3d01a74d75cce7cbcc3b7cfd` |

- The seven primary-ordinal tuples, semantic and payload vectors matched across the EventStore vector, Platform policy/channel/source and current Works guard. The owner adapter probe with `CHANGED_UNIT=0` and `1` retained the conflict occurrence key and changed both digests. Wrong purpose and ordinal refused.
- `RegistryWireContractsAndMissingParentRecovery` checked atomic rejection, receipt and metadata, restart replay and next-request progress. G1 covers success, no-op, rejection, denial, exact hits, retention floor and tuple, semantic or byte collisions quarantined without receipt mutation.
- On a receipt miss the router reaches the actor's current Creating check immediately before invocation (`AggregateActor.cs:269,1604`, `TrustedRegistryCreationPolicy.cs:36`). Independent tenant, parent, child, reservation ID, fence and digest changes and Reserved-only, released, superseded and post-attachment misses produced no unauthorized dispatch or target facts. Unavailable evidence returned 503. Platform's real Works adapter agrees in the separate diagnostic.
- No typed absent-epoch result was found on the producer or Works source pin. `SharedProjectionEpochCoordinator.cs:3615` throws an `InvalidOperationException`. `WorksProcessSourceCatalog.cs:49` recognizes only the exact pinned message on a complete index. Other failures remain incomplete. Track as a compatibility risk.
- The six-leg historical review does not cover the conflict leg. Record joint owner approval for admission, identity, receipts, attachment and wait on the final seven-leg protocol. Reconcile both gitlinks with the published producer, Works source manifest, package selection and source markers, then bind Platform to the reviewed Works product and a clean coordinator to Platform. No EventStore runtime defect was established.

## H · Hosted isolation

- The fresh Ubuntu 26.04 `custom-platform-parity` job entered the canonical gate with synthetic tenant `sdk415-tree-6c004454da6447e7b0c0532b375e4cd5`. The earlier guide's external-provisioning description predates `run_canonical_gate` in `scripts/verify-platform-parity-ci.py:229`. Only the exact Works CI profile and job without caller overrides generate an opt-in, unique tenant and inert marker in a child-only environment. Platform obtains the real Development token from Keycloak.
- The private directory is 0700 and the marker 0600. The path, owner, regular-file, link count, mode and 1–32768 byte limits are enforced. Works `RegistryCallerTests` and four Platform controls passed. With isolated inputs, `bash eng/verify-works-host.sh --registry-access --artifacts-path "$TMPDIR/standalone"` exited 1 as required, `Registry requires approved server custody and exact gateway enforcement`. No standalone evidence was issued.
- Success and exception controls cleaned up locally. With the actual coordinator and a waiting stand-in child, SIGINT exited −2 with no marker. SIGTERM exited −15 with the inert marker still present until the outer test directory was removed inside `run-with-temp`. No bearer was used in this control. The successful hosted artifact cannot prove deletion on every exit. Require hosted post-exit checks for the private path, credentials and all three variables on success, failed startup and cancellation. Route workflow changes through Hexalith.CiCd.

## W · Local verification and compatibility

All fresh disposable checks used `run-with-temp`. Works jobs exported `HexalithBuildsRoot="$PWD/references/Hexalith.Builds"` and cleared `HEXALITH_SOURCE_MAPPING_HASH` and `HexalithSourceMappingMode`. Local .NET rolled forward to 11.0.101. G5 selected 11.0.100. Each final command below exited 0.

| Command inside the wrapper | Result |
| --- | --- |
| `python3 references/Hexalith.Builds/check.py` | Clean coordinator guard passed before this record changed. |
| `python3 scripts/verify-source-debug.py --artifacts-path "$TMPDIR/debug"` | 142 commands passed after including the omitted FrontComposer input in the scratch copy. |
| `dotnet restore Hexalith.Works.slnx -p:Configuration=Release` and `dotnet build Hexalith.Works.slnx --configuration Release --no-restore -warnaserror -m:1` | Build passed with 19 warnings and zero errors. |
| `dotnet test --project tests/Hexalith.Works.<suite>Tests --configuration Release --no-build` for Unit, Architecture, Property, Integration separately | 925, 512, 3 and 1,802 passed. Integration had 25 explicit skips of 1,827. No failures. Matches the ordinary CI suites. The live race ran in the separate parity job. |
| `python3 -m unittest discover -s scripts/tests` and `bash scripts/lint-scripts.sh` | 166 tests, one skip, no failures. Shell syntax and Python bytecode fallback only. ShellCheck and Ruff unavailable. |
| `python3 scripts/pack-release-packages.py "$TMPDIR/nupkgs" 0.0.0-ci-test`, `python3 scripts/validate-nuget-packages.py "$TMPDIR/nupkgs"`, `python3 scripts/validate-consumer-package-references.py "$TMPDIR/nupkgs"` | All five packages and five isolated consumers passed. Nothing published. |

**Offline G5 passed.** With a new private external `EVIDENCE` directory, `run-with-temp unshare -Urnpf --mount-proc --kill-child=KILL bash -eu scripts/registry-g5/rehearse.sh` exited 0. Report SHA-256 `db3a9f77aa270d84fb006f2eac78cf229e89617521a66df0fb99f88d75f297c8`. Historical `7e7d622e` with 7.0.1 and successor `cb256c99` with 8.0.0 exchanged all four records in both directions. Verified 15 preserved intents in 21, seven identities, protected ingress, six missing-field refusals and 15 policy + 23 golden + 4 harness cases with zero skips.

Old readers drop Authorization and lack six commands and seven events. The report says incompatible, exclusion required, qualifying false and writer clearance withheld. This rehearsal followed CI. It cannot prove reader exclusion or G5-before-write ordering for that run. Require actual exclusion, retained successor readers on rollback and G5 on final inputs before any further synthetic writes.

## W · One hosted attempt

Downloaded [artifact 17992545241](https://github.com/Hexalith/Hexalith.Works/actions/runs/52143044025/artifacts/17992545241) from attempt 1 and matched its ZIP digest. The canonical `bash scripts/verify-platform-parity-ci.sh --artifacts-path "$TMPDIR/proof"` gate succeeded in CI. Rechecked the artifact using Works `require_complete_gate` and Platform `bind_persisted_outcomes`. All 11 XML inventories passed (748 tests, zero skips), including exactly one `TwoParentsRaceThroughRegistryAndPersistOneChildAndAttachedEdge`. The ledger binds four proofs per row for R1–R11, all 44 proofs, four cross-checks, an eight-record prefix, 45 persisted states and complete rollback.

Both writer starts (42729, 47015) registered `work.events` → `/work/events` and `work-tree.events` → `/work-tree/events`. Actor processes 42696 and 47052 loaded the same owner binaries with no startup override. Depth 32 and quota 1 held across restart. Record 1 is the selected-runtime binary capture preflight. Records 2–8 contain the seven observations exactly once in order. Heads below are Registry / child / winner / loser.

| Observation | Evidence |
| --- | --- |
| registry-before-restart | Registry 2, both parents admitted at 4. Both process leases held across shutdown and renewed before release. |
| registry-race-after-restart | 6 / 1 / 6 / 4, fence 1. One reservation, one Registry refusal, one authorization, one creation, one attachment. Only the winner spawned and suspended with a child wait. The unestimated child inherited the original Unit. |
| registry-exact-retries | Exact retries and fresh transport IDs with unchanged request identity left the four heads and committed prefixes unchanged. |
| registry-fresh-pair | A new request for the identical attached pair left all four heads unchanged. |
| registry-consumed-authorization-denied | Consumed authorization could not create another child or change the four streams. |
| registry-ordinary-denials | Ordinary parented Create and Spawn denied. The harness requires 403 `authorization_denied` and scoped missing-stream before and after the never-created control. |
| child-conflict-replayed | Two fresh submissions changing suspension added one Registry refusal and one parent conflict, yielding 7 / 1 / 7 / 4. Fence stayed 1. No extra creation, ownership or wait. |

The smoke test and `WorkTreeRaceEvidence.cs:54,86,101,255` check the four independent folds, checkpoints, byte prefixes and owner. The artifact supplies the outcomes and hashes. No attempt was joined to another to fill a missing phase.

| Hosted evidence | SHA-256 |
| --- | --- |
| Artifact ZIP | `0c9908812185600d7dc936a392b73669d294957f0bfc74210168dd037b2df4ef` |
| Deployment binding | `79dcaa46d701835199399939188bcca83256d5a1520c3268b71d1b6d9c13bc3a` |
| ledger.json | `1cab6db6a70fe1fc251ca570bc50425ed08a7e9d63f72fd9c7e0153cc64b03b2` |
| platform-recovery.xml | `2ae0299d4835c62f53b8585b779484d95f366e990c9a88b7ff8173ca67add868` |
| persisted-states.jsonl and rollback state binding | `b1000fc1e93ab8964a2bebf762372b4d88b0ddd03000b7c00cbe8683a8f996e8` |
| Persisted-state prefix through record 8 | `10ba7d6db9ea98eec5b0ff54f6d287b3128e72dcc27caf0e45a2cdc12c7a8638` |
| registry-starts.jsonl | `525937294637c947b7fa32145512586fd86ff6d73b3d6d2bd2766af2d23b7cfe` |
| Loaded Works.Server | `7ed781a037fa21c8b94773a8534802eee55f740c4128a984f2434ea87746f77f` |
| Loaded EventStore.Server | `de5e5c0cf0dca0d8551eeef69ceb3d46c2c3e21b40ac206d7e08feed43084b05` |
| Rollback object, canonical JSON | `1e0a348fdc0ff4a129a0b65cdcb80580bb780a5325801557a81e15398322806d` |

**Remaining live coverage.** Stop at the owner refusals above. The existing quota-one proof has no synchronized idle and lost-callback run, absent-parent rejection then queue drain, serialized size boundaries, or independent six-field dispatch and attachment negatives with unchanged receipts and facts. Require owner-approved isolated profiles for explicit, inherited and absent effort with later re-estimation and for two distinct authorizations with increasing fences. Preserve quota one for the original race. Repeat the full gate on the newly selected inputs with signed actor evidence and rollback from that deployment.

## Findings and remaining work

The original F1 and F4 option 1 decisions stand. The final column reconciles the December 27 dispositions with this run.

| Finding | Acceptance | Disposition and evidence | Remaining gate |
| --- | --- | --- | --- |
| F1 | E06-REQ-04 | Added original and conflicting caller digests, the internal RecordChildConflict leg and a replayable ChildRequestConflicted parent fact. Fresh transport retries preserve admission, Unit, owner and wait. Historical refusals lacking OriginalDigest have no new effect. | W proved one hosted conflict. P and E still need joint seven-leg deployment approval. |
| F2 | E06-REQ-01, INV-3 | A new source idles only on scoped 404 missing-stream. Probe configured tenants even without projections. Keep previously processed sources discoverable. Exclude offboarded tenants and reminders. Bound all probes to at most half the remaining SDK operation and return healthy members with incomplete discovery on failure. | W needs real idle and lost-callback coverage. |
| F3 | E06-REQ-01, INV-3 | Empty parent returns WorkItemTransitionRejected from Unknown. Established identity checks remain. Two runner reconstructions preserve checkpoint 2 with rejection followed by success. | E proved atomic rejection and progress. W needs the same case on the deployed host. |
| F4 | E06-REQ-04, INV-3 | Price actual serialized command payloads plus UTF-8 type, full-width positions, reservation ID and fence against 262144 bytes. Refuse oversize input before ChildRequested. Deny a key too large for its conflict before storing it. A fresh identical Attached pair needs no payload budget. | W needs deployed size boundaries. F9 remains separate. |
| F5 | E06-REQ-04 | Delivery and retained delegation fold creation, effort and admission in envelope order. Both refuse a stale digest and a self-consistent wrong inherited Unit. | P validated issuance locally. W needs the remaining effort profiles. |
| F6 | E06-REQ-14 | The earlier mismatched Works product and Builds lock have been replaced. The clean coordinator matches the deployed owner. | C and the product comparison pass. P and E still refuse source closure. |
| F7 | E06-REQ-02, INV-3 | Current signed diagnostic uses the selected revisions but separately built assemblies. | P needs same-deployment signed evidence. E G1 passed separately. |
| F8 | E06-REQ-03, INV-2 | **Deferred** as DW-103. Creation can still expose a fenced edge in Roll-Up and rebuild before attachment. | Epic 6 shared reader in 6.2 and consumer migration in 6.3. Pause between creation and attachment, then prove one visible edge after exact attach. |
| F9 | INV-3 | **Deferred** as DW-104. Full Registry replay still spends a cumulative 4 MiB by default, maximum 16 MiB. Quota does not bound requests or refusals. | Epic 6 bounded rehydration, saturation, backpressure and G8 before cutover. Prove progress after repeated refusals at small budget. |
| F10 | E06-REQ-04, E06-REQ-12 | SDK persistence cases pause after admission, re-estimate, retry with fresh transport and compare explicit, inherited and absent Units and every caller field. Live harness retains exact retries, adds fresh IDs, full inherited input and repeated conflict. | W proved the original race and conflict. Other effort profiles remain open. |
| F11 | E06-REQ-14 | The [hosted prerequisites](../../../../../docs/work-tree-shape-guard.md#hosted-parity-prerequisite) now have a CI-specific caller in the coordinator. | H proved hosted entry and standalone denial. All-exit cleanup remains open. |
| F12 | E06-REQ-02 | Require HTTP 403 with authorization_denied. Reject generic Rejected and unrelated failures. Require explicit missing-stream before and after the never-created control. | W proved the precise denials. P verified the caller controls. |
| F13 | E06-REQ-01, E06-REQ-02, E06-REQ-03 | Added two-authorization replay, six independent tuple dimensions, altered and absent occurrences, shape, quota, isolation, hints and bookkeeping negatives on the local persisted path. | E proved dispatch denial. W needs deployed negatives and separate quota profiles. |
| F14 | Both plan criteria | Corrected the Registry location of the losing refusal, works.registry-bookkeeping purpose, Step 5b provenance and historical local counts in the epic, plan and guide. | W verified a single hosted attempt. Keep the final requalification separate. |

**Sizing decision.** A Registry turn cannot look up a held parent's future Unit. For omitted Units, intake reserves 256 JSON-encoded string bytes for inheritance. This conservative allowance can refuse a near-limit request even if a shorter inherited Unit would fit. The parent measures its real Unit before ChildAdmitted, accepts larger Units if the full effects fit and otherwise records a terminal rejection before reservation. No accepted field is trimmed or rewritten.

## Verification & AC Proof

Paths below refer to Works source file names. Tests in WorkTreePersistenceTests use EventStore EventPersister and EventStreamReader on isolated in-memory actor state, rebuilt folds and a substituted workload gateway. Shape cases supply admission evidence directly to the reducer. Protected HTTP exercises the real Works receiver. The SDK runner uses a substituted submitter. Hosted observations below refer only to attempt 1. Signed results refer only to the separate owner diagnostics.

| ID | Implementation (file:line) | Executed Test / Command | Observed Result |
| --- | --- | --- | --- |
| E06-REQ-01 arbitration | WorkTreeAggregate.cs:44 | OneAdmissionWinsAndOnlyItsMatchingAttachmentInstallsAWait | Both orders pass locally. The hosted race passed once. |
| E06-REQ-01 shape | WorkTreeState.cs:61 | ShapeUsesTheEntireTenantFold, RegistryReplaysIncreasingFencesAndRefusesShapeAndQuota | Self, cycle, subtree, depth, second parent, missing and full quota and tenant isolation pass locally. |
| E06-REQ-02 child origin | WorksRegistryAdmission.cs:28, WorksAppHostSmokeHarness.cs:1376 | RegistryAdmissionRequiresExactCommittedSourceAtTheParent, DenialProofRequiresAuthenticatedRefusal, MissingControlRequiresScopedMissingStream | Protected receiver, root control and strict reason checks pass. Hosted gateway denied ordinary requests without new facts. |
| E06-REQ-02 fence | RegistryChildCreationEvidenceAdapter.cs:17 | OnlyCurrentCreatingEvidenceMatchesTheSixFieldCommand, ChangedTupleCannotCreateOrAttach | Adapter rejects mismatches. G1 covers stale states. P separately proved signed stale denial and restart replay. Full deployment matrix open. |
| E06-REQ-03 topology evidence | WorkTreeAggregate.cs:86, WorksProcessTranslator.cs:82 | AttachmentRequiresCommittedOccurrenceAndIdenticalCreationBytes, ChangedTupleCannotCreateOrAttach | Missing positive position, changed message, changed bytes and mismatched proofs produce no attachment. Exact bytes translate. |
| E06-REQ-04 request identity | WorkItemAggregate.cs:45, WorkItemState.cs:44 | OriginalFieldsSurviveReestimateFreshTransportAndConflict, ChangedInputProducesOneParentOccurrence | One conflict per changed input, no second ownership act or wait. |
| E06-REQ-04 retry Unit | WorkItemState.cs:66, WorksSourceStreamReader.cs:135 | WrongInheritedUnitCannotReachDeliveryOrRetainedDelegation, OriginalFieldsSurviveReestimateFreshTransportAndConflict | Wrong Unit or digest fails before delegation. Three original effort choices survive later estimates. |
| E06-REQ-04 verbatim bytes | RegistryEffectEvidence.cs:101 | ExactCommandBudgetIncludesEscapingPaddingTypeAndProof, PaddedBoundaryDrainsThroughBookkeepingAndFreshPair | Above-limit refusal followed by near-limit success including padding, escaping, reference and longer fresh key. |
| E06-REQ-12 winning wait | WorkItemAggregate.cs:75 | OneAdmissionWinsAndOnlyItsMatchingAttachmentInstallsAWait, OriginalFieldsSurviveReestimateFreshTransportAndConflict | Exactly one matched wait when requested. No losing or duplicate wait. |
| E06-REQ-14 compatible producer | verify-registry-g5.py:93, Probe.cs:299 | Exact xUnit XML inventory for policy, golden and harness refusal | 15 + 23 + 4 passed, zero skips. Full offline N↔N+1 exchange passed. Writer clearance withheld. |
| INV-1 | WorkTreeAggregate.cs:44 | RegistryReplaysIncreasingFencesAndRefusesShapeAndQuota | Only Registry reservations grant authorization. Two distinct IDs and increasing fences across replay. |
| INV-2 | WorkTreeAggregate.cs:86, WorkTreeRaceEvidence.cs:124 | ChangedTupleCannotCreateOrAttach, OriginalFieldsSurviveReestimateFreshTransportAndConflict | Exact attachment precedes winning bookkeeping locally. Consumer visibility remains open under F8. |
| INV-3 | WorksProcessSourceCatalog.cs:35, WorksProcessDelegationProvider.cs:22 | FirstRegistryDrainsPastMissingParentWithOrWithoutCallback, DiscoveryExcludesOffboardedRegistryAndBoundsSlowProbe | Eleven idle sweeps, first callback present or absent, later request and restart pass. Signed G1 passed separately. Hosted queue drain remains open. |
| Plan 70 · one winner and one refusal | WorksSdkRecoveryPipelineSmokeTests.cs:255 | TwoParentsRaceThroughRegistryAndPersistOneChildAndAttachedEdge | Hosted pass. One reservation, one child, one attachment, one winning wait and one Registry refusal. |
| Plan 71 · restart and replay | WorkTreeRaceEvidence.cs:54, verify-platform-parity-ci.py:300 | TwoParentsRaceThroughRegistryAndPersistOneChildAndAttachedEdge and require_complete_gate | Hosted restart, four stable folds, retries, seven observations and complete rollback passed. |

## Review

The earlier high-depth developer review covered the overlay with four reviewers and a gap sweep. Its fixes and deferrals remain recorded in the linked December 27 result. DW-103 and DW-104 remain deferred to the agreed Epic 6 gates. DW-96 remains separate snapshot maintenance. Qualify fast completion before asynchronous parent bookkeeping in 6.3.

**Independent review withheld.** P, E, H and W still have open qualification requirements. No independent review handoff, status promotion or closure decision was issued.

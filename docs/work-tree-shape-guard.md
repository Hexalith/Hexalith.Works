# Work Tree Shape Guard

## Registry protocol and rollout

The Story 6.1 reader accepts additive child evidence on the existing CreateWorkItem,
WorkItemCreated, SpawnChild and ChildSpawned wire identities. A historical parent reference
cannot establish a Registry edge. WorkTreeState replays only the tenant's work-tree/registry
stream. It counts every reservation for ownership, cycle, subtree depth and quota decisions.
The default maximum depth is 32 and a missing positive quota refuses the reservation. Only
the Attached dictionary represents authoritative topology.

The SDK dispatches these transitions in order.

| Committed source | Next act | Required evidence |
| --- | --- | --- |
| ChildRequested | AdmitChild | Original request, exact parent and stable request key |
| ChildAdmitted | ReserveWorkTreeEdge | Caller fields, captured Unit, digest and parent envelope position |
| EdgeReserved | AuthorizeChildCreation | Reservation occurrence on the Registry |
| ChildCreateAuthorized | CreateWorkItem | Current Creating state plus all six creation fields, checked in EventStore |
| WorkItemCreated | AttachWorkTreeEdge | Exact committed child bytes with the current authorization |
| EdgeAttached | SpawnChild | Exact request admitted by the parent and the authenticated attachment |

Each process effect uses the EventStore Registry family and primary ordinal zero. The SDK
binds it to the source envelope position, target and committed message. The translator
re-reads that occurrence and verifies the message, type and payload. The parent records its
original Unit decision even without an estimate. Version one hashes the options-free UTF-8
JSON object containing Version, RequestId, Request and ResolvedUnit in that order using
SHA-256 and EventStore EffectIdentityCodec.RenderDigest. Exact retries reuse the captured
decision and a fresh identical Attached pair needs no parent admission. A changed input under
the original key records a refusal without copying obligation text into the refusal.

The live owner catalog declares RequestChild on work-tree. The six trusted legs use
the same typed intent adapters as the receiving gateway. Only RequestChild and
parentless CreateWorkItem accept ordinary input in this protocol. The Works provider
reconstructs every retained effect before requesting delegation. Its checks bind the
source message, envelope position, target, command type, exact bytes and deterministic
message and idempotency keys. Platform supplies tenant depth and quota through
`Works:WorkTree`. Only Development accepts this policy. Missing or invalid quota closes intake and delegation.

The SDK's authenticated origin check binds each command to the target, payload
digest and workload. Works checks the matching purpose and ordinal. Parent admission
requires `works.registry-admit` for `work/AdmitChild`. Before either parent operation,
the Works admission stage also reads the committed Registry occurrence. No Registry
handler calls its own actor. Discovery includes the Registry for enrolled tenants
with retained work members. Reminder discovery still returns only work items.

**Deployment remains closed.** Works uses EventStore 7.5.1 to subscribe to
`work.events` at `/work/events` and `work-tree.events` at `/work-tree/events`.
The SDK checks each CloudEvent against its subscription and scopes delivery
markers by subscription. Both callbacks use `WorksRecoveryWakeupHandler`.
Registry events wake the process without scheduling work item reminders.

Platform must pin the reviewed Works commit, provide all six purposes and install
the Works evidence adapter in the remote EventStore process. The Development host
requires a single writer, an exact clean Works gitlink and no proof runtime.
Keep competing writers disabled pending joint qualification and tenant migration.

### Platform race proof

`TwoParentsRaceThroughRegistryAndPersistOneChildAndAttachedEdge` runs in the explicit
`WorksSdkRecoveryPipelineSmokeTests` class. It selects Platform Registry admission
for a fresh synthetic tenant with a quota of one. Test startup may never supply the
EventStore adapter, command authority, token verification or retention for this proof.

Both parent process leases are acquired before submitting either request. The test
checks the two committed admissions and Registry intake, then stops the host.
After restart, it renews both original leases before releasing them together. A lost
lease fails the proof. Only the SDK may execute the retained effects. Each observation
replays the Registry, the child and both parents, and checks all four SDK checkpoints.
The retained evidence contains envelope positions and event names, owner, fence
and stream heads. Exact retries, a fresh identical pair, an ordinary caller presenting
the consumed authorization and other ordinary denials must reproduce that observation.
A signed first delivery after attachment with no receipt needs separate EventStore
qualification. A genuine retry with its existing receipt must replay that receipt. The proof needs the recovery XML and the phase
records from the same run. Test discovery alone gives no acceptance credit.

### G5 compatibility matrix for Story 6.1

Run [the offline G5 driver](../scripts/verify-registry-g5.py) from a clean, explicit
successor of Works `56ec483194a6efc7481c750fb8d1a88c7e24e5c7`, tree
`c62691883b626344174f9bec94fe8536ea1ff193`. The successor's Builds 6.23.2 catalog selects
EventStore 7.5.1. The historical Works input is `7e7d622e746625ea7df54068b8acf1de0dd7a47a`,
tree `c41b46eacf559ff591ef993316c224c1c6badb29`. Its recorded Builds gitlink
`3dd0b2970434a6a6735e341c42f008a3eb5db688` selects 7.1.0. For the historical
rehearsal only, G5 places Builds `bfa7787108f7abf82c518681b70740e893147e99`
in the historical copy's direct Builds path to reproduce 7.0.1. It checks the
loaded Works revisions and SDK versions in separate Release processes. Neither
host starts. No subject, command or event bytes belong in the retained report.

| Writer | Reader | Expected result |
| --- | --- | --- |
| N | N+1 | Historical CreateWorkItem, SpawnChild, WorkItemCreated and ChildSpawned retain their bytes. Missing Authorization defaults to null. No edge is inferred. |
| N+1 | N | The old reader preserves previous fields and ignores Authorization. It lacks the five new commands and six new events. Exclude these readers from Registry operations before producing new bytes. |
| N+1 | N+1 | Accept unknown metadata on known facts. Require complete evidence for fenced operations, including the suspend choice and an explicit, possibly null, resolved Unit. |
| Unknown state transition or enum | N+1 | Stop the fold or delivery. Never substitute a default status, priority or topology decision. |

The historical writer generates its four samples from its own `WorkItemV1Catalog`.
The probes exchange all fifteen shared command samples byte for byte, the two fenced
command intents and four historical shapes inside scratch. Both cross-reads must
succeed. Each probe checks the discovery client alongside the host and SDK assemblies,
joins each operation to its route by the full SDK identity, and checks route and payload
validators, declared adapters, exact writer bytes, Web samples and discriminators. The
successor also checks the five new declarations and operations against reviewed digests.
Review a change to those contracts independently before updating the digests.
All 15 prior intent declarations must survive in the 20-intent catalog.
`RequestChild` is public. `SpawnChild` joins four new internal commands. Fenced
`CreateWorkItem` shares a public type, so address checks alone cannot admit it.

Use .NET SDK 11.0.100 with the cached Release packages for both versions,
including Platform's locked Builds tool 6.23.2. Have the direct Builds, Platform
and Parties checkouts at their recorded revisions with the historical Git objects
available locally. From that clean Works checkout, set `EVIDENCE` to a fresh,
private external directory and run the following. G5 makes isolated copies,
extracts the exact bytes that matched the Platform lock's SHA-512 hash, isolates
restore from inherited feeds and audit sources, and sets the Builds, published tool
and golden source roots in scratch. Supply the cached NuGet.org vulnerability index,
base and update pages in the Linux NuGet HTTP cache (`NUGET_HTTP_CACHE_PATH` overrides
the default), plus the cached 11.0.100 advisory summary and a current refresh marker
in `.dotnet/sdk-vulnerability-cache`. The job uses private cache keys for the NuGet
pages, requires cache hits and refuses missing audit data. No listener is required.

```bash
export EVIDENCE="$(mktemp -d "$HOME/works-g5.XXXXXXXX")"
run-with-temp bash -eu <<'JOB'
# Select only SDK 11.0.100 under the disposable Linux .NET root.
installed="$(dirname "$(realpath "$(command -v dotnet)")")"
export DOTNET_ROOT="$TMPDIR/sdkroot"
mkdir -p "$DOTNET_ROOT/sdk"
cp "$installed/dotnet" "$DOTNET_ROOT/"
ln -s "$installed"/{host,shared,packs,sdk-manifests,templates} "$DOTNET_ROOT/"
ln -s "$installed/sdk/11.0.100" "$DOTNET_ROOT/sdk/"
export PATH="$DOTNET_ROOT:$PATH"
test "$(dotnet --version)" = 11.0.100
python3 -B -m unittest discover -s scripts/tests -p test_verify_registry_g5.py
status=0
python3 -B scripts/verify-registry-g5.py --offline --candidate "$(git rev-parse HEAD)" --output "$TMPDIR/g5" || status=$?
cp "$TMPDIR/g5/report.json" "$EVIDENCE/"
exit "$status"
JOB
```

`RegistryUiCallerCases` binds one ordinary subject to two isolated starts in
`sdk415-tree-q131-01`. Use `ForStart(1)` and `ForStart(2)` in memory. The five
public steps use its party ID with the existing Cli and Contribute binding. This
binding confers no caller authority. The steps leave each independent task InProgress and its separate parent
Created. Only the trusted replay attaches the requested child. G5 requires
15 policy, 22 golden and four harness-refusal rows with zero skips, including
six missing-field refusals, six occurrence identities and protected ingress.
Any discrepancy fails the rehearsal. The driver rechecks both build copies, their
selected direct inputs and the initiating checkout. A report of incompatible readers
requires exclusion before enabling Registry writes, and successor readers remain
during rollback. The offline check cannot establish which versions a fleet is running.

**Repeat G5 on the final released inputs before any new writer.** An offline pass
leaves writer clearance withheld. Package rehearsal (13.11), caller execution
(13.12), CI and live acceptance remain separate. Story 6.1 stays in progress,
6.2 and 13.2 stay on hold and Step 5b remains NO-GO.

#### Successor source delta

The engineering base is Works `56ec483194a6efc7481c750fb8d1a88c7e24e5c7`,
tree `c62691883b626344174f9bec94fe8536ea1ff193`. Relative to the detached
Epic 13 source `a1c880c9e57913fe6792e041f0d6c36a9072453e`, product and
golden sources match. CI configuration and the CI and release workflows
advance Builds 6.22.2 to 6.22.4. The EventStore constraints guide clarifies
the Release selection. ArchitectureTests, IntegrationTests and the generated
SDK proof project drop explicit runtime 11.0.0 pins. The ten changed
gitlinks are listed below. The direct Platform and Parties inputs stay at
`5c9e5cabe0d923a0bc2187c0567e0effe203d9d7` and `48760d1d822e7b7d8fc817e9addb87adb7eea314`.

| Owner | Detached | Base |
| --- | --- | --- |
| AI.Tools | 22a9db454b9b6e3a31a4ead2194ac1ce960de731 | 0b545601916d085ffc938d12f165572269533af5 |
| Builds | 13b0e048675ee8e3aa2a97eaa9e322d87bad680c | 27a6f6b1123fdc961388b149a0145ffa406a9f97 |
| Chatbot | ba4be34ceca3e2a054adc97a4a8a179bf87e1983 | aad8f0825198a7aebd83bdc7a08445e21288dfe4 |
| CiCd | fe6187f85361b703eba7962c66f0c0a3ba5974e0 | 22d62df6ce9fc4a7816c70e97b8132be537571fe |
| Conversations | 898b7960c9122a9035e1d60b8c8f9f852db61b31 | db19d906b238107cffbe35fce7584163421bc194 |
| FrontComposer | 60d6248f3e5e05becc0e279068920b8064d6f70f | 355ebc88ee24190901f5caa564d031f258c1abda |
| McpCli | b2962ecae7691a0275bda1a092b980ae600384bd | cccec2e227a7c9949d4f01a1995bf7c2f9048447 |
| Memories | f9cdd3fdd33796254aae4853b7e9429a16bb5829 | 6ddef1e46ad2e7b260f3f43603598fcb28859b2f |
| Projects | d29c3433de107791df58eb703c5d7062fd4410fe | 3bd8401a64899461c63a7e1e747659dfd372a919 |
| Tenants | ffdac54484c3dd864c574db3f9dc203392449a6a | 6b72b0932638d1890f0a8c1747b580bf3b6ddbed |

## Historical parent-stream guard

Story 3.1 defines the domain guard for attaching a Work Item to a parent. The guard is pure and
synchronous: callers supply the current parent fact, the proposed parent reference, the proposed
parent's ancestor chain, and the depth policy. The guard does not read EventStore, projections,
configuration stores, clocks, files, HTTP, databases, Dapr, or generated IDs.

## Rules

- A Work Item may be a root item with no parent.
- A Work Item may have at most one parent.
- Revalidating the same parent is accepted as idempotent.
- A parent link stores only `ParentWorkItemReference` (`TenantId` + `WorkItemId`); it does not embed
  child state, descendant lists, roll-up totals, Party data, Tenant profiles, Conversation data, or
  EventStore envelope metadata.
- Parent and child tenant ids must be equal using `TenantId` normalization. Cross-tenant links fail
  closed with a domain rejection.
- Self-parenting is rejected as a cycle.
- An attachment is rejected as a cycle when the proposed child appears in the proposed parent's
  supplied ancestor chain.
- The default maximum resulting tree depth is `32`.
- Depth is counted with a root item at depth `1`; a child attached to a parent at depth `31` reaches
  depth `32` and is accepted by the default policy, while a child attached to a parent at depth `32`
  reaches depth `33` and is rejected.
- The maximum depth is supplied to the guard as a value, so future tenant/type policy can override the
  default without wiring runtime configuration into the domain kernel.
- Breadth is not capped by this guard. Multiple different children may reference the same parent.

## Out of Scope

Story 3.1 does not implement `ChildSpawned`, roll-up, await conditions, cascade traversal,
projections, query-side authorization, reactor behavior, runtime reminders, or AppHost wiring. Later
stories must supply their own caller facts and reuse this guard before writing new tree edges.

## Spawned Child Work

`SpawnChild` reuses the same guard before the parent records a `ChildSpawned` event. The command
supplies the child id, proposed parent depth, proposed parent ancestor chain, max-depth policy, and
any known existing child parent fact; the aggregate does not read EventStore or projections to decide
whether the child edge is valid. When accepted, the parent records only the child work item id and the
facts needed for the command pipeline to create the child with
`ParentWorkItemReference(parentTenant, parentWorkItemId)`.

When `SuspendParentUntilChildCompletes` is true, the parent emits `ChildSpawned` followed by
`WorkItemSuspended` with a `ChildCompleted(childId)` await condition. Resuming follows the same
first-match policy as direct suspend/resume: a matching child-completion resume consumes that condition,
clears the full suspension condition set, and records the consumed condition in `WorkItemResumed` so a
duplicate resume can no-op after replay. The reactor translation is mechanical; it can turn a completed
child event plus explicit awaiting-parent input into a parent `ResumeWorkItem` intent, but the aggregate
decides whether that intent is current, accepted, rejected, or duplicate.

## Terminal Cascade Through Active Descendants

Story 3.6 realizes the pure-domain and pure-reactor portion of FR-10 cascade semantics: when a parent
Work Item is cancelled or expired, the still-active descendant subtree must not keep burning down. The
cascade is split across two pure layers, with the runtime layer deferred.

- **Tenant-safe descendant discovery is supplied to the translator, not performed by it.** A caller
  hands the pure `TerminalCascadeTranslator` a list of `CascadeDescendant` candidates (each carrying only
  `TenantId`, `WorkItemId`, and an `IsTerminal` marker). The translator never reads EventStore,
  projections, files, Dapr state, clocks, or in-memory globals, and never walks the tree itself.
- **The translator emits mechanical command intents only.** A parent `WorkItemCancelled` maps to
  descendant `CancelWorkItem` intents and a parent `WorkItemExpired` maps to descendant `ExpireWorkItem`
  intents. Input order may determine output order. The translator chooses the terminal command *kind*
  from the parent event but makes no domain outcome decision.
- **Tenant equality fails closed.** A candidate whose tenant differs from the parent terminal event's
  tenant produces no command, even when work item ids collide across tenants. Key-prefixing is not
  enough; the equality check is explicit in the pure selection step — the same cross-tenant fail-closed
  rule that governs parent attachment (see [Rules](#rules)).
- **Target aggregates decide outcomes.** Whether a descendant accepts, rejects, or no-ops the cascade
  command is owned by `WorkItemAggregate.Handle` through the lifecycle table — never by the translator.
  An active descendant transitions to the matching terminal status; an already-terminal descendant that
  receives the same-kind terminal command returns `DomainResult.NoOp` (no duplicate terminal event, no
  sequence burn); a cross-terminal command is a `WorkItemTransitionRejected`. These outcomes are the
  per-state Cancel/Expire decision (AR-13) and the idempotent no-op list in
  `docs/lifecycle-transition-matrix.md`, which remains the single source of truth — Story 3.6 adds no
  second cascade-specific transition table.
- **Idempotency lives on both sides.** The translator skips candidates explicitly marked terminal, but
  duplicate or redelivered intents stay safe regardless because the target terminal commands are
  idempotent. The roll-up projection reuses the descendant `WorkItemCancelled`/`WorkItemExpired` events
  to zero the now-terminal subtree, so the open subtree drops out of ancestors' rolled Remaining with no
  cascade-specific subtraction path.

Runtime cascade dispatch, checkpoint persistence, retry loops, durable continuation, AppHost restart
recovery, reminder reconciliation, and Aspire crash/recovery proof are **out of scope** for Story 3.6
and deferred to Story 4.6.

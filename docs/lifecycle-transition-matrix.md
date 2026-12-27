# Work Item Lifecycle Transition Matrix

A Registry-created child can carry a captured Unit before its first estimate. ReEstimate must match that Unit.
This validation leaves the status transition table unchanged. An omitted estimate creates no effort or artificial zero.
Parent admission records a unit choice without changing status. An absent parent rejects AdmitChild from Unknown.
RecordChildConflict records a distinct changed input once without changing status, admission, children or waits. Only matching Attached evidence can install a child wait.

The SDK entry point denies ordinary parented CreateWorkItem and SpawnChild before any
event append. The SpawnChild column below describes the historical kernel policy.
The current public entry is RequestChild on the tenant Registry. A committed request
authorizes AdmitChild on the exact live parent. A flagged request needs an InProgress
or Suspended parent. Matching Attached bookkeeping records ChildSpawned once in any
status, preserves terminal status and appends the wait only to InProgress or Suspended
parents that lack it. Existing wait order is preserved. See the [Registry protocol](work-tree-shape-guard.md).

> **Single source of truth.** This document enumerates every legal, illegal, and idempotent outcome
> of the work-item lifecycle state machine across all 15 v1 commands and all 10 `WorkItemStatus`
> values (including the pre-creation `Unknown` sentinel). It mirrors the pure executable policy in
> `src/Hexalith.Works.Server/Aggregates/WorkItemLifecycle.cs` **1:1** and is mechanically
> cell-compared against it by `LifecycleTransitionMatrixDocTests`. All 16 handlers in
> `WorkItemAggregate` (including `HandleDelegatedCascadeExpiry`) consult `WorkItemLifecycle` rather
> than defining status legality locally. If the code table and this document ever disagree, that is a
> defect — they are changed together.
>
> Owner stories: 2.1 (initial transition matrix) and 5.2 (executable singular lifecycle authority).

## Statuses (9 established + `Unknown` pre-creation sentinel)

Pre-creation sentinel: `Unknown` (null state or uncreated `WorkItemState`).
Non-terminal: `Created`, `Assigned`, `Queued`, `InProgress`, `Suspended`.
Terminal: `Completed`, `Cancelled`, `Rejected`, `Expired`.

`Unknown` is a pre-creation sentinel only. Every command handled against `Unknown` (or a null
state — "not created") is **rejected** except `CreateWorkItem`, which transitions `Unknown → Created`.

> **Reconciliation note (audit fix F-DOMAIN-1 / F-KERNEL-1).** Pre-creation (`Unknown`) is Create's
> **only** entry point: `CreateWorkItem` handled against **any** established status — non-terminal
> or terminal — is rejected with `WorkItemTransitionRejected(FromStatus, "CreateWorkItem")` and emits
> no `WorkItemCreated`, so a duplicate or late create can never reset an existing lifecycle (a retry
> cannot un-terminal a closed item). Additionally, a command-supplied `InitialEffort` whose `Done` is
> not zero on `CreateWorkItem`/`SpawnChild` is refused with the additive rejection
> `WorkItemInitialEffortRejected` instead of being coerced to zero (refuse-don't-coerce), which
> extended the catalog additively from 36 to 37 types. Story 1.5 then added `LinkConversation`,
> `ConversationLinked`, and `WorkItemConversationLinkRejected`; the implemented catalog is now **40**
> types (15 success events + 15 commands + 10 rejection events) without changing existing payloads.
>
> **Obligation admission (Story 5.5).** Both `CreateWorkItem` and `SpawnChild` enforce the shared
> `WorkItemObligationPolicy` (`MinTrimmedLength = 1`, `MaxTrimmedLength = 4,000` UTF-16 code units,
> measured via `obligation.AsSpan().Trim().Length`). Surrounding whitespace is ignored only for
> emptiness and length checks; accepted text is stored verbatim in `Obligation.Description` as the
> Raw Act. Blank or whitespace-only Obligations on eligible commands retain
> `WorkItemCannotBeCreatedWithoutObligation` (carrying `WorkItemId` on `CreateWorkItem` and
> `ChildWorkItemId` on `SpawnChild`). Over-limit Obligations (> 4,000 trimmed UTF-16 code units)
> reuse `WorkItemTransitionRejected(FromStatus, AttemptedAct)` (`Unknown` / `"CreateWorkItem"` on
> `CreateWorkItem`; parent `WorkItemId`, `FromStatus` / `"SpawnChild"` on `SpawnChild`), keeping the
> durable catalog at **40** with zero state mutation and zero Works payload ordinal consumption.
> Exact guard precedence is: `WorkItemLifecycle` → `Expiry` (on `CreateWorkItem`) → blank
> Obligation → over-limit Obligation → `InitialEffort` → `WorkTreeAttachmentGuard`.
> Rejected Obligations are never echoed in rejections, logs, diagnostics, or `ProblemDetails`.
> Historical `WorkItemCreated` and `ChildSpawned` events carrying Obligations whose trimmed length
> exceeds 4,000 UTF-16 code units remain deserializable and replayable verbatim without rewriting
> streams. Previous readers can deserialize newly written padded Obligations and trim the surrounding
> whitespace when reconstructing `Obligation.Description`. For a fleet downgrade, follow the
> [rollback procedure](sdk-reminder-process-adoption.md#verification-and-rollback). If an older reader
> may already have snapshotted affected streams, follow the
> [snapshot recovery procedure](sdk-reminder-process-adoption.md#obligation-snapshot-recovery-on-re-upgrade).
>
> ### Verbatim Obligation writer cutover
>
> Before mixed-writer cutover, fence legacy spawning and record an authoritative stream high-water
> mark after in-flight spawns settle. Inspect every committed legacy `ChildSpawned` up to that mark
> for which the shared policy reports an over-limit Obligation. For each, require a committed
> `WorkItemCreated` in the named child stream whose tenant, child ID and `ParentWorkItemReference`
> reciprocate the spawn's tenant, child ID and parent ID. Request acknowledgments, pending status
> and projections are not proof of child creation. Record only identities, positions and match
> outcomes, never the Obligation text. Stop cutover if a stream is unreadable or any pair is
> missing or inconsistent. Complete and verify outstanding creates using the legacy child-create
> path before upgrading it. An upgraded writer will refuse them even when the parent committed
> the spawn.
>
> Before enabling any verbatim writer, fence and drain legacy child-create consumers and every
> legacy activation or reader that can persist a snapshot from new events. Route new child creates
> only to upgraded writers, including retries, so a legacy writer cannot discard new spawn padding.
> Clear the [recovery budget preflight](sdk-reminder-process-adoption.md#verbatim-obligation-cutover-preflight)
> before reopening the write path. Leave any legacy path fenced if its routing or snapshot
> capability cannot be verified.

## Lifecycle commands → events

| Command | Trigger (act) | Success event | Rejection AttemptedAct | Notes |
|---|---|---|---|---|
| `CreateWorkItem` | CreateWorkItem | `WorkItemCreated` | `CreateWorkItem` | Pre-creation (`Unknown`) entry point only; rejects any established status. Over-limit Obligations return `WorkItemTransitionRejected` with `FromStatus = Unknown`. |
| `SpawnChild` | SpawnChild | `ChildSpawned` / `WorkItemSuspended` | `SpawnChild` | Live statuses preserve `Status`; `SuspendParentUntilChildCompletes=true` requires `InProgress` → `Suspended`. Over-limit Obligations return `WorkItemTransitionRejected` with the parent's current status. |
| `AssignWorkItem` | Assign | `WorkItemAssigned` | `Assign` | Binds/rebinds an executor. |
| `QueueWorkItem` | Queue | `WorkItemQueued` | `Queue` | Places into the shared pool. |
| `ClaimWorkItem` | Claim | `WorkItemClaimed` | `Claim` | The only `InProgress`-entry event in the v1 catalog. |
| `SuspendWorkItem` | Suspend | `WorkItemSuspended` | `Suspend` | Requires a nonempty ordered collection and records every member, including duplicates. |
| `ResumeWorkItem` | Resume | `WorkItemResumed` | `Resume` | Requires a current await-condition match while `Suspended`; records the consumed condition and returns to `InProgress`. |
| `CompleteWorkItem` | Complete | `WorkItemCompleted` | `Complete` | Explicit complete act. |
| `ReportProgress` | ReportProgress | `ProgressReported` / `WorkItemCompleted` | `ReportProgress` | Progress act accepted only from `InProgress` with estimated effort and matching Unit; completion is emitted when Remaining reaches zero. |
| `ReEstimate` | ReEstimate | `ReEstimated` | `ReEstimate` | Planning act accepted from every non-terminal status; records the new absolute estimate without changing `Status`. |
| `RescheduleWorkItem` | RescheduleWorkItem | `WorkItemRescheduled` | `RescheduleWorkItem` | Planning act accepted from every non-terminal status; replaces Priority/Due-Date schedule facts without changing `Status`. |
| `LinkConversation` | LinkConversation | `ConversationLinked` | `LinkConversation` | Reference act accepted from every non-terminal status when unlinked; preserves `Status`. |
| `CancelWorkItem` | Cancel | `WorkItemCancelled` | `Cancel` | Terminal cancel. |
| `RejectWorkItem` | Reject | `WorkItemRejected` | `Reject` | `Requeue=true` (default) rests at `Queued`; `Requeue=false` reaches terminal `Rejected`. |
| `ExpireWorkItem` | Expire | `WorkItemExpired` | `Expire` | Command-driven; handling reads no clock (advisory-until-fired). Witness rejections retain `ExpireWorkItem`. |

An illegal transition emits no success event and produces **no state change**; the handler returns a
`WorkItemTransitionRejected` rejection event (carrying `FromStatus` + `AttemptedAct`) to the caller.
This is distinct from the terminal `Rejected` **status**, which is reached only by
`RejectWorkItem(Requeue: false)`. Command-name `AttemptedAct` values (such as `AssignWorkItem` or
`ExpireWorkItem`) remain readable via `WorkItemLifecycle.TryResolveAttemptedAct` without rewriting
historical events. `ExpireWorkItem` is not only historical: both expiry handlers still emit it for
expiry-witness rejections. Before Story 5.2, `HandleDelegatedCascadeExpiry` also wrote it for status
rejections; those now carry the policy label `Expire`, and both values resolve to the same act.

## Creation, spawn, and conversation-link status legality

| From \ Act | CreateWorkItem | SpawnChild | LinkConversation |
|---|---|---|---|
| **Unknown**    | →Created | R | R |
| **Created**    | R | →Created *(no suspend)* / R *(suspend parent)* | →Created |
| **Assigned**   | R | →Assigned *(no suspend)* / R *(suspend parent)* | →Assigned |
| **Queued**     | R | →Queued *(no suspend)* / R *(suspend parent)* | →Queued |
| **InProgress** | R | →InProgress *(no suspend)* / →Suspended *(suspend parent)* | →InProgress |
| **Suspended**  | R | →Suspended *(no suspend)* / R *(suspend parent)* | →Suspended |
| **Completed**  | R | R | R |
| **Cancelled**  | R | R | R |
| **Rejected**   | R | R | R |
| **Expired**    | R | R | R |

## Conversation-link act (Story 1.5, implemented)

`LinkConversation` is a lifecycle-neutral reference act: it never changes `Status`. It adds the
optional `ConversationCorrelationId` that FR-21 permits after creation while preserving terminal
closure and the Conversations ownership boundary. Same-link retry and conflicting-link checks run
before status legality; unlinked status legality is governed by `WorkItemLifecycle`.

| Current state/link | Requested correlation | Outcome |
|---|---|---|
| `Unknown` / no state | Any | Domain rejection; no implicit Work Item or Conversation creation. |
| Any non-terminal status / no link | New correlation | Emit `ConversationLinked`; retain current status. |
| Any status, including terminal / same authoritative link | Same correlation | `DomainResult.NoOp`; emit no duplicate event. |
| Any status / authoritative link exists | Different correlation | Emit `WorkItemConversationLinkRejected`; retain original link and status. |
| Any terminal status / no link | New correlation | Emit `WorkItemTransitionRejected(currentStatus, "LinkConversation")`; retain closure. |

The event contains only the correlation reference and normal raw-act fields. It never contains
conversation messages, titles, participants, profiles, or a Conversations implementation type.

## Progress act

`ReportProgress` is a progress act, not a lifecycle reclassification command. It is accepted only when
the work item is already `InProgress`, has estimated effort, carries a positive `DoneDelta`, and uses
the established effort `Unit`. Accepted progress emits `ProgressReported` with the raw reported delta.
If replaying that delta makes own Remaining reach zero, the same accepted result also emits
`WorkItemCompleted` as the next success event.

| From | `ReportProgress` outcome |
|---|---|
| `Unknown` | R |
| `Created` | R |
| `Assigned` | R |
| `Queued` | R |
| `InProgress` | `→InProgress` while Remaining > 0; `→Completed` when Remaining = 0 |
| `Suspended` | R |
| `Completed` | R |
| `Cancelled` | R |
| `Rejected` | R |
| `Expired` | R |

Progress-specific validation failures (an act `Note` exceeding `WorkItemActNotePolicy.MaxLength`
of 1,000 UTF-16 characters verbatim without trimming, `DoneDelta <= 0`, missing estimated effort,
or mismatched `Unit`) return `WorkItemProgressRejected` and produce no state change or Works payload
ordinal consumption. Status failures are checked first via `WorkItemLifecycle` and return
`WorkItemTransitionRejected(FromStatus, "ReportProgress")`. When an act `Note` exceeds 1,000 UTF-16
characters, `WorkItemProgressRejected` carries the fixed `WorkItemActNotePolicy.TooLongReason` and
never echoes the submitted note. Historical `ProgressReported` events carrying longer notes remain
replayable verbatim.

## Re-estimate act

`ReEstimate` is a planning act, not a lifecycle reclassification command. It is accepted from every
non-terminal status (`Created`, `Assigned`, `Queued`, `InProgress`, `Suspended`) and emits
`ReEstimated` with the raw reported absolute `Estimated` value and `Unit`. It does **not** change
`Status`, and it never emits `WorkItemCompleted` even when replay clamps Remaining to zero. Completion
remains owned by `ReportProgress` and explicit `CompleteWorkItem`.

Re-estimating preserves cumulative Done. When Done exceeds the replacement estimate, Remaining is zero.
A later increase uses all previously recorded progress. A positive report saturates at the estimate
when work remains and preserves existing Done when the item is already over estimate.

The first accepted `ReEstimate` on an unestimated item establishes the first estimate and its Unit.
After that, the established Unit is immutable: a re-estimate in a different Unit is rejected and the
existing Unit/Estimated values remain unchanged.

| From | `ReEstimate` outcome |
|---|---|
| `Unknown` | R |
| `Created` | `→Created` |
| `Assigned` | `→Assigned` |
| `Queued` | `→Queued` |
| `InProgress` | `→InProgress` |
| `Suspended` | `→Suspended` |
| `Completed` | R |
| `Cancelled` | R |
| `Rejected` | R |
| `Expired` | R |

Re-estimate-specific invariant failures (an act `Note` exceeding `WorkItemActNotePolicy.MaxLength`
of 1,000 UTF-16 characters verbatim without trimming, `Estimated < 0`, or mismatched established
`Unit`) return `WorkItemReEstimateRejected` and produce no state change or Works payload ordinal
consumption. Status failures are checked first via `WorkItemLifecycle` and return
`WorkItemTransitionRejected(FromStatus, "ReEstimate")`. When an act `Note` exceeds 1,000 UTF-16
characters, `WorkItemReEstimateRejected` carries the fixed `WorkItemActNotePolicy.TooLongReason`
and never echoes the submitted note. Historical `ReEstimated` events carrying longer notes remain
replayable verbatim.

## Reschedule act

`RescheduleWorkItem` is a planning act, not a lifecycle reclassification command. It is accepted from
every non-terminal status (`Created`, `Assigned`, `Queued`, `InProgress`, `Suspended`) and emits
`WorkItemRescheduled` with the new end-state `WorkItemSchedule`. Replay replaces the whole schedule
fact and does **not** change `Status`.

Any `Priority?` and any `DateOnly?` are valid, including a schedule with both values null. The
both-null schedule is the explicit "sorts last" fact for the future what-next projection. v1 priority
remains the ordered enum shape only; there is no routing score, escalation band, confidence, cost,
spend, or numeric weight field.

| From | `RescheduleWorkItem` outcome |
|---|---|
| `Unknown` | R |
| `Created` | `→Created` |
| `Assigned` | `→Assigned` |
| `Queued` | `→Queued` |
| `InProgress` | `→InProgress` |
| `Suspended` | `→Suspended` |
| `Completed` | R |
| `Cancelled` | R |
| `Rejected` | R |
| `Expired` | R |

Reschedule has no schedule-content rejection: both nullable fields may be absent. Status failures are
checked first via `WorkItemLifecycle` and return
`WorkItemTransitionRejected(FromStatus, "RescheduleWorkItem")`; act notes exceeding
`WorkItemActNotePolicy.MaxLength` (1,000 UTF-16 characters verbatim without trimming) and invalid or
regressive expiry-witness replacements (dropping or rewinding an established expiry witness) are
also rejected with `WorkItemTransitionRejected(FromStatus, "RescheduleWorkItem")` without state
mutation, Works payload ordinal consumption, or echoing the submitted note. Historical
`WorkItemRescheduled` events carrying longer notes remain replayable verbatim.

## Suspend / Resume Await Conditions

`SuspendWorkItem` is accepted only from `InProgress` and only when the command carries at least one
valid, non-null await condition. The accepted `WorkItemSuspended` event records every member in
submitted order, including duplicates. A legacy singular condition reads as one member. Replay sets
`Status = Suspended` and preserves own effort and roll-up contribution.

Await conditions are kind-aware keys. The v1 cases are `ChildCompleted(childId)`,
`DateReached(instant)`, and `ExternalSignal(correlationId)`. Matching compares kind plus stable
correlation key exactly; an external signal whose key text equals a child id is still not a child
completion condition.

`ResumeWorkItem` while `Suspended` is accepted only when the supplied await condition matches one of
the current conditions. If several triggers match, the first matching Resume committed in the
serialized Work Item turn wins. Its `WorkItemResumed` records the consumed condition, clears the
entire ordered collection, and returns the item to `InProgress`.

If a resume condition does not match the current suspended set, the command returns
`WorkItemTransitionRejected`, emits no `WorkItemResumed`, consumes no state-changing payload ordinal,
and leaves the condition set intact. EventStore still persists the rejection at its canonical envelope
`SequenceNumber`. After a successful resume, repeating the consumed condition is the only resume
no-op; a different post-resume condition is rejected. Date and external resumes arrive as command data;
the aggregate never reads a clock or calls an adapter.

## Transition matrix

Legend: `→X` = **Accept** (transition to status X, emitting the paired event); `R` = **Reject** via
`WorkItemTransitionRejected`; `NoOp` = **`DomainResult.NoOp`** (acknowledged, no state change).

| From \ Act | Assign | Queue | Claim | Suspend | Resume | Complete | Cancel | Reject | Expire |
|---|---|---|---|---|---|---|---|---|---|
| **Unknown**    | R                  | R       | R           | R          | R           | R          | R          | R                                                | R        |
| **Created**    | →Assigned          | →Queued | R           | R          | R           | R          | →Cancelled | R                                                | →Expired |
| **Assigned**   | →Assigned (rebind) | →Queued | →InProgress | R          | R           | R          | →Cancelled | →Queued *(requeue)* / →Rejected *(non-requeue)*  | →Expired |
| **Queued**     | →Assigned          | R       | →InProgress | R          | R           | R          | →Cancelled | R                                                | →Expired |
| **InProgress** | R                  | R       | R           | →Suspended | R           | →Completed | →Cancelled | R                                                | →Expired |
| **Suspended**  | R                  | R       | R           | R          | →InProgress | →Completed | →Cancelled | R                                                | →Expired |
| **Completed**  | R                  | R       | R           | R          | R           | NoOp       | R          | R                                                | R        |
| **Cancelled**  | R                  | R       | R           | R          | R           | R          | NoOp       | R                                                | R        |
| **Rejected**   | R                  | R       | R           | R          | R           | R          | R          | NoOp *(non-requeue dup)* / R *(requeue)*         | R        |
| **Expired**    | R                  | R       | R           | R          | R           | R          | R          | R                                                | NoOp     |

Notes:

- **Terminal row rule (AC #4).** From any terminal status, *every* command is `R` **except** the
  exact-duplicate terminal command, which is `NoOp` (the diagonal `NoOp` cells). The explicit pairs are
  listed under [Idempotent no-op list](#idempotent-no-op-list).
- **In this 9-act transition matrix, `Assigned + Reject` is the only flag-dependent accept cell.** `Requeue=true` (default) → `→Queued`;
  `Requeue=false` → `→Rejected` (AC #5; FR-10). Both emit `WorkItemRejected`; the event's `Requeue`
  flag is what `WorkItemState.Apply(WorkItemRejected)` reads to choose the resting status. (Outside
  this 9-act table, `SpawnChild` varies on `SuspendParentUntilChildCompletes` and `ReportProgress`
  varies on whether `Remaining` reaches zero.)
- **`Rejected + Reject` is flag-dependent only between NoOp and R.** A non-requeue reject of an
  already-`Rejected` item is the idempotent duplicate (`NoOp`); a requeue reject of a terminal item
  cannot un-terminal it, so it is `R`.
- **`Claim` is the single `InProgress`-entry act** for both `Assigned→InProgress` and
  `Queued→InProgress`. There is no `WorkItemStarted` event. **Single-claim-wins (Story 4.3; FR-18/NFR-3)**
  is realized as the *composition* of two separately-owned layers, with **no cell change** here: (1) the
  pure lifecycle above — `Queued/Assigned → Claim = Accept(InProgress)`, every other status (including
  `InProgress` and `Suspended`) `R` — and (2) the EventStore substrate's **ETag-backed optimistic
  concurrency** on the atomic actor-state save (`AggregateActor → EventPersister → SaveStateAsync`). When two executors claim
  the same item from the same ETag-backed persisted state, both compute the next state-changing payload
  ordinal from `WorkItemState.Sequence`; that ordinal is not the EventStore expected version and can
  differ from the next envelope position after a rejection. `EventPersister` independently assigns the
  next metadata-derived envelope `SequenceNumber`. The store admits exactly one atomic save (the winner
  → `InProgress`), and the loser's commit conflicts, so on retry it re-handles against the now-`InProgress`
  state and lands on the existing `InProgress + Claim = R` cell →
  `WorkItemTransitionRejected(InProgress, "Claim")`. The loser's observable rejection is therefore the
  **existing** `WorkItemTransitionRejected` (DC1) — **no** `ClaimRejected`/`ConcurrencyRejected` type is
  added by claim. The catalog was 37 at Story 4.3 completion and is **40** after Story 1.5. Configured retry exhaustion returns the infrastructure
  `ConcurrencyConflict`, not a domain rejection, with no loser append, publication, or dead-letter effect.
  Executable conflict coverage is
  `WorkItemClaimPersistenceConflictTests.RetryingClaimAfterPersistenceConflictCommitsWinnerAndPublishesLoserRejection`
  and
  `WorkItemClaimPersistenceConflictTests.ExhaustingClaimPersistenceConflictRetryReturnsConcurrencyConflictWithoutLoserEffects`.
  Those deterministic tests characterize the real EventStore `AggregateActor`/`EventPersister` pipeline
  in-process with a conflict injector; they do not use Aspire, a Dapr sidecar, a network, or a live state-store
  provider, so live provider-ETag behavior remains unproven.
- **Active work is not directly reassigned or requeued (D4 — finalizes Story 2.1's deferred edge cell).**
  The `InProgress` and `Suspended` rows keep `Assign = R` and `Queue = R`: hand-off in v1 happens while the
  item is `Assigned` (a rebind — `Assigned → Assign`, latest binding wins) or via
  `Assigned → Queue → (re)Claim` by the new executor. To change hands, active work is completed/cancelled
  or requeued first; there is deliberately **no** `InProgress → Assigned` transition. Story 2.1 deferred
  only *reassign of `InProgress` (Assign)* to Story 4.2 (`InProgress → Queue = R` was already decided);
  Story 4.2 finalizes it as `R`. The matrix is the single source of truth — later stories must not add a
  local active-hand-off path (SM-C2). (Owner: Story 4.2; FR-17.)
- **Requeue is `QueueWorkItem`/`WorkItemQueued`, and the queued item keeps its last binding in state.**
  Returning assigned work to the shared pool is `Assigned → Queue` (FR-18); every queue entry — from
  `Created` or `Assigned` — emits the one `WorkItemQueued` event, which carries **no** binding. Queueing is
  not an executor-binding act, so `Apply(WorkItemQueued)` leaves `WorkItemState.ExecutorBinding` at its last
  value (the last raw act); "who currently owns a `Queued` item" is presentation owned by the Story 4.4
  what's-next projection, not an aggregate-state mutation (D2/D6). This is distinct from Story 2.5's
  `RejectWorkItem(Requeue: true) → WorkItemRejected` decline-and-rest-at-`Queued` path.

## Per-state Cancel / Expire decision (AR-13)

Cancel and Expire have an explicit, enumerated decision in **every** state. The reactor cascade
(Story 3.6) and Story 2.5 depend on this table; already-terminal items being unaffected is the basis
for an idempotent cascade.

| Status | `CancelWorkItem` | `ExpireWorkItem` |
|---|---|---|
| `Unknown`    | R          | R        |
| `Created`    | →Cancelled | →Expired |
| `Assigned`   | →Cancelled | →Expired |
| `Queued`     | →Cancelled | →Expired |
| `InProgress` | →Cancelled | →Expired |
| `Suspended`  | →Cancelled | →Expired |
| `Completed`  | R          | R        |
| `Cancelled`  | **NoOp** (idempotent self-cancel) | R |
| `Rejected`   | R          | R        |
| `Expired`    | R          | **NoOp** (idempotent self-expire) |

Reading: every **non-terminal** status accepts both cancel and expire (→ the matching terminal
status). Every **terminal** status is *unaffected* — cancel/expire is `R`, except the status's own
idempotent duplicate, which is `NoOp`. Cancelling an already-`Expired` item (or vice-versa) is `R`,
not a re-terminalization.

`Handle(ExpireWorkItem)` checks the expiry witness before this status decision. A witness that does
not match the established expiry (or is invalid for the item), or a missing witness when the item has
an established expiry, rejects with `AttemptedAct` `ExpireWorkItem` in any status, including
`Expired`. A reminder retry that carries the matching witness reaches the status decision above, so it
is still the `Expired` NoOp. `HandleDelegatedCascadeExpiry` rejects any supplied witness the same way
before the status decision.

## Idempotent no-op list

In `WorkItemLifecycle.Decide`, these are the **only** `(terminal status, command)` pairs that return
`DomainResult.NoOp`; every other lifecycle transition from a terminal status is `R`. Outside the
transition table, repeating `LinkConversation` with the already-linked `ConversationCorrelationId`
returns `DomainResult.NoOp` in every established status (including terminal), and repeating a
consumed `ResumeWorkItem` condition returns `DomainResult.NoOp` while `InProgress`.

| Terminal status | Duplicate command | Outcome |
|---|---|---|
| `Completed` | `CompleteWorkItem` | NoOp |
| `Cancelled` | `CancelWorkItem` | NoOp |
| `Expired`   | `ExpireWorkItem` | NoOp |
| `Rejected`  | `RejectWorkItem(Requeue: false)` | NoOp |

`RejectWorkItem(Requeue: true)` against a `Rejected` item is **not** in this list — it is `R`.

## Purity

The transition table is a pure function of `(status, act, requeue, suspendParent, completesWork)`
(plus `DecideResume` for await-condition matching). Handling reads no clock, RNG, I/O, Dapr, or
EventStore envelope APIs (NFR-5; enforced by `P0_WorkItemKernelRemainsPure`). `Expire` is the
adapter-fired signal, not a clock read (AR-15/C3); TTL/date sourcing is Story 4.6.

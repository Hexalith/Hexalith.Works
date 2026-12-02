# Epic 5 Context: Stabilize the Work Item Contract and Planning Record

<!-- Compiled from planning artifacts. Edit freely. Regenerate with compile-epic-context if planning docs change. -->

## Goal

Close approved correctness, durability, and compatibility gaps in the delivered Work Item kernel without rewriting historical events or breaking consumers. This epic makes progress arithmetic and payload ordinal allocation overflow-safe, unifies lifecycle legality under one executable authority, preserves cumulative effort across downward re-estimation while enforcing uniform act-note bounds, derives durable-catalog completeness from the Contracts assembly, and bounds newly admitted Obligations while keeping historical streams replayable.

## Stories

- Story 5.1: Make Progress and Event Ordinals Overflow-Safe
- Story 5.2: Make the Lifecycle Authority Executable and Singular
- Story 5.4: Derive Durable Catalog Completeness from Contracts
- Story 5.3: Preserve Re-Estimate Overrun and Enforce Bounded Act Notes
- Story 5.5: Enforce the Obligation Bound Without Rewriting History

## Requirements & Constraints

- **Overflow-safe progress and ordinals:** `ReportProgress` requires a strictly positive delta in the established Unit while `InProgress`. `ProgressReported` records the submitted delta verbatim; the fold advances `Done` up to `Estimated` without overflowing addition and preserves pre-existing overrun (`Done > Estimated`). Reaching zero `Remaining` emits `ProgressReported` then `WorkItemCompleted` in one act, including on an existing overrun. Before constructing any success event, preflight Works payload sequence headroom `s <= long.MaxValue - n` for all `n` emitted payloads (`s = 0` before creation), covering one-event and two-event paths (progress plus completion, spawn plus suspension). Exhaustion throws `System.OverflowException` with no domain result, mutation, append, or publication; rejections and no-ops consume zero Works ordinals.
- **Singular executable lifecycle authority:** One shared executable policy governs Status legality, target `Status`, and stable durable `AttemptedAct` rejection labels with no handler-local tables or fallthrough defaults. Handlers consume or verify the policy's target `Status`, and the Markdown lifecycle matrix is generated from or mechanically cell-compared against the policy. `ReEstimate` and `Reschedule` accept all five non-terminal statuses (preserving `Status`) and reject every terminal or `Unknown` status. Historical `AttemptedAct` labels stay readable via additive compatibility mapping rather than rewriting history.
- **Ordered Await-Conditions:** Suspension requires a nonempty ordered collection of valid, non-null typed conditions canonicalized by kind and key, preserving order and exact duplicates on replay; legacy singular events read as one-member collections. The first matching `Resume` committed on the item records the consumed condition and clears the collection.
- **Overrun-preserving re-estimation and act notes:** `ReEstimate` replaces only the non-negative `Estimated` target, preserves cumulative `Done`, `Unit`, and `Status`, derives `Remaining = max(Estimated - Done, 0)`, keeps `Done > Estimated` visible without clamping, and never completes or reopens work; only `CorrectProgress` replaces cumulative `Done`. Aggregate replay, projections, queries, and rebuild must agree at quiescence; restart on an active zero-`Remaining` item emits no lifecycle event. All note-bearing commands share one policy: `null` or 0–1,000 characters preserve verbatim; longer notes reject without mutation or success events.
- **Contract-derived catalog completeness:** Completeness checks reflect over the built Contracts assembly for all concrete decorated commands, success events, and `IRejectionEvent` types rather than hand-maintained counts. Bidirectional non-vacuous checks fail on missing unique discriminators, samples, or required writer/reader goldens, and on orphaned evidence. Frozen discriminators and golden bytes stay unchanged.
- **Bounded Obligation admission:** New `CreateWorkItem` and `SpawnChild` commands require an Obligation with a trimmed length of 1–4,000 UTF-16 code units and retain the submitted text verbatim. Surrounding whitespace is ignored only when validating length and non-blank content. Empty, whitespace-only, or over-limit Obligations return a domain rejection without a success event or a Works payload ordinal (EventStore may persist its own rejection envelope). Historical `WorkItemCreated` and `ChildSpawned` payloads with oversized Obligations remain deserializable and replayable.
- **Confidentiality and testing:** Obligations, act notes, await/correlation values, and durable payloads must never appear in logs, metrics, traces, or RFC 9457 ProblemDetails. Every story requires boundary, negative-path, replay/compatibility, and architecture-fitness tests passing under warnings-as-errors.

## Technical Decisions

- **Pure kernel and EventStore boundaries:** Aggregate `Handle` stays pure and single-aggregate (no clock, no host config, no mixing success and rejection payloads). EventStore owns envelope metadata, persistence, and rejection-envelope sequencing; Works payload `Sequence` is strictly a state-change ordinal.
- **Effort contract and replay migration:** `WorkItemEffort(Unit, Estimated, Done)` is the sole effort contract with `Remaining` derived, never persisted. Write-side and read-side overrun-preserving interpretations deploy together with pre-change replay fixtures proving aggregate, Roll-Up, and "what's next" parity at matching stream positions. Snapshots that discarded `Done` rebuild from raw source events; disposable projections rebuild into a fresh epoch and affected caches invalidate before reopening traffic.
- **Fail-closed additive evolution:** Writers emit options-free PascalCase concrete JSON with no polymorphic marker at rest; readers use a shared case-insensitive tolerant serializer and never coerce unknown enums. No replacement `V2` types or renamed discriminators are allowed. New or changed durable contracts land reader, validator, discriminator, sample, and golden corpus before enabling their producer; rollback retains readers while new bytes exist.
- **Inward dependencies and shared validation:** Dependencies point inward to `Contracts` (`Server`, `Projections`, `Reactor`, `Testing` → `Contracts`; `Projections` never references `Server`). Command validators, aggregate handlers, catalog samples, goldens, and tests share one policy for note and Obligation limits.

## UX & Interaction Patterns

- **Headless contract for future surfaces:** Works v1 ships no UI, but preserves semantics future surfaces depend on: `Done > Estimated` overrun stays explicit rather than clamped or announced as completed, non-terminal zero `Remaining` stays distinct from `Completed`, and work history renders verbatim Raw Acts.
- **Input bounds and server-derived actions:** Future forms show the 4,000-character Obligation and 1,000-character act-note limits beside inputs, retain user input on failure, and derive legal actions (including outgoing-Executor Handoff from `InProgress` or `Suspended`) from server capability backed by the singular lifecycle authority.

## Cross-Story Dependencies

- **Epic 5 sequencing:** Stories 5.1 and 5.4 are independent and may run in parallel. Story 5.2 precedes final Story 5.3 integration. Story 5.4 precedes changed durable evidence in Story 5.3 and any new rejection producer in Story 5.5.
- **Baseline and operational gates:** Epic 5 is additive remediation over the delivered Epics 1–3 baseline while Epic 4 platform-boundary migration continues separately; core-file overlap preserves historical provenance. Architecture-fitness tests gate story completion, retrospective-gate resolution governs unattended execution, envelope-to-payload identity checks gate new correction or Handoff producers, and the re-estimation change requires coordinated aggregate/projection migration proof before rollout.

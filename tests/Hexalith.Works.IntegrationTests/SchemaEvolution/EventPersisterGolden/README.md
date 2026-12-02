# Works v1 exact EventPersister corpus

The `*.v1.json` files in this directory are raw event payload bytes returned by the pinned
`EventPersister` when it persists one `WorkItemV1Catalog` event in an isolated `DomainResult` with
payload protection disabled. They use compact options-free PascalCase JSON, contain no UTF-8 BOM or
trailing newline, and never contain a polymorphic `$type` discriminator.

The original corpus was produced at EventStore pin `c61739206fd89619b7d29dfb0812225a234066bb`
(`v3.98.0-10-gc6173920`). This records historical provenance; the executable byte comparison checks
the currently selected persister. The original `EventPersister.cs` was unchanged from the earlier
`b43e963403efa848eda9621b5e3e7e446c7faa2d`.

`EventPersisterGoldenCorpusTests` binds filenames bidirectionally to the success and rejection events
reflected from the Works Contracts assembly, then compares each file byte-for-byte with the real
persister output. The separate `../Golden/` directory preserves camelCase Web-reader compatibility
history and is not a writer-byte corpus.

Membership and byte parity checks inspect source and copied output, so stale build output cannot
conceal a removed or changed source fixture. For external test output, use
`WORKS_GOLDEN_SOURCE_ROOT` to point to the checkout.
Conflicting checkouts above the output and working directories are refused.

On 2026-10-22, the Created sample was enriched with a non-null expectation reference, initial effort,
and conversation correlation, and the cross-tenant rejection sample was corrected to name a
`tenant-beta` parent for its `tenant-alpha` work item. Only those two exact fixtures were regenerated
from the C# catalog. These sample corrections change no production contract. Explicit value assertions
retain the nested-shape and foreign-parent evidence, and stream fixture payloads are also compared
against this corpus.
The original minimal Created writer snapshot is retained verbatim in
`HistoricalMinimalCreatedWriterPayloadRemainsReadable` to preserve its reader-compatibility evidence.

To add a new event to the exact corpus, add its sample to `WorkItemV1Catalog` and freeze the bytes the
writer actually produces — `JsonSerializer.SerializeToUtf8Bytes(sample, sample.GetType())`, with no
options — as `<EventTypeName>.v1.json`, with **no** trailing newline and no BOM. Never hand-edit a
frozen file: a legitimate contract change is re-frozen from the writer, and the byte comparison in
`EveryExactFixtureEqualsTheRealEventPersisterPayloadBytes` is the check that the re-freeze is honest.
The repository `.editorconfig` sets `insert_final_newline = false` for this directory so editors do not
silently break the no-trailing-newline invariant.

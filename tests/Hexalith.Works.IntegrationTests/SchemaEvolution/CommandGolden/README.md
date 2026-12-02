# Works v1 command golden payloads

This directory freezes exact options-free PascalCase command bytes for additive command-contract
changes that require an explicit compatibility gate. Files contain no UTF-8 BOM, trailing newline,
or polymorphic discriminator. `LinkConversation` is currently the only command with this exact
fixture requirement. `CommandGoldenCorpusTests` checks source and copied membership against that
explicit policy, compares each fixture byte-for-byte with the concrete `System.Text.Json` writer,
and reads it through EventStore's shared tolerant reader. Copied bytes must match checked-in bytes.

Every decorated command in the built Works Contracts assembly also needs a representative
`WorkItemV1Catalog` sample. The command gate writes each sample as concrete PascalCase and Web
camelCase JSON and verifies that the shared reader accepts both.

Run the corpus tests with a Works checkout available. When the test binary is outside the checkout,
set `WORKS_GOLDEN_SOURCE_ROOT` to the checkout root so test runners that reset the working directory
can still find the source fixtures.

`../DiscriminatorGolden/Works.v1.txt` freezes v1 wire identities for all durable contracts, including
commands without exact payload fixtures. Add a row for a newly introduced type in ordinal sort
order. Preserve existing rows.

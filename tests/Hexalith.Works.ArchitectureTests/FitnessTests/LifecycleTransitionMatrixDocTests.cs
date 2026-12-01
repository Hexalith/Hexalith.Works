using System.Reflection;

using Hexalith.Works.Contracts.State;
using Hexalith.Works.Contracts.ValueObjects;
using Hexalith.Works.Server.Aggregates;
using Shouldly;

namespace Hexalith.Works.ArchitectureTests.FitnessTests;

public sealed class LifecycleTransitionMatrixDocTests
{
    private static readonly string[] RequiredCommands =
    [
        "CreateWorkItem",
        "SpawnChild",
        "AssignWorkItem",
        "QueueWorkItem",
        "ClaimWorkItem",
        "SuspendWorkItem",
        "ResumeWorkItem",
        "CompleteWorkItem",
        "ReportProgress",
        "ReEstimate",
        "RescheduleWorkItem",
        "LinkConversation",
        "CancelWorkItem",
        "RejectWorkItem",
        "ExpireWorkItem",
    ];

    [Fact]
    public void TransitionMatrixDoc_existsAndEnumeratesEveryStatusAndLifecycleCommand()
    {
        string path = RepositoryRoot.PathFromRoot("docs", "lifecycle-transition-matrix.md");
        File.Exists(path).ShouldBeTrue($"The lifecycle transition matrix must exist at '{path}'.");

        string content = File.ReadAllText(path);

        // Vacuous-pass guard: assert content was actually discovered before asserting completeness.
        content.ShouldNotBeNullOrWhiteSpace("The lifecycle transition matrix must not be empty.");

        foreach (WorkItemStatus status in Enum.GetValues<WorkItemStatus>())
        {
            content.ShouldContain(
                status.ToString(),
                Case.Sensitive,
                $"The transition matrix must enumerate the '{status}' status across all 10 statuses.");
        }

        foreach (string command in RequiredCommands)
        {
            content.ShouldContain(
                command,
                Case.Sensitive,
                $"The transition matrix must enumerate the '{command}' command.");
        }

        content.ShouldContain("NoOp", Case.Sensitive, "The matrix must document the idempotent no-op outcome.");
        content.ShouldContain("WorkItemTransitionRejected", Case.Sensitive, "The matrix must document the rejection outcome.");
        content.ShouldContain("Rejection AttemptedAct", Case.Sensitive, "The matrix must document durable AttemptedAct labels.");
    }

    [Fact]
    public void TransitionMatrixDoc_matchesWorkItemLifecyclePolicyCellForCell()
    {
        string content = LoadMatrixMarkdown();

        IReadOnlyList<string> violations = LifecycleTransitionMatrixParser.ValidateAgainstPolicy(content);

        violations.ShouldBeEmpty(
            $"docs/lifecycle-transition-matrix.md drifted from WorkItemLifecycle:{Environment.NewLine}{string.Join(Environment.NewLine, violations)}");
    }

    [Fact]
    public void WorkItemAggregate_publicHandleCommandsMapOneToOneToLifecycleAct()
    {
        MethodInfo[] handleMethods =
        [
            .. typeof(WorkItemAggregate)
                .GetMethods(BindingFlags.Public | BindingFlags.Static)
                .Where(static method => string.Equals(method.Name, nameof(WorkItemAggregate.Handle), StringComparison.Ordinal))
                .Where(static method =>
                {
                    ParameterInfo[] parameters = method.GetParameters();
                    return parameters.Length == 2 && parameters[1].ParameterType == typeof(WorkItemState);
                }),
        ];

        handleMethods.ShouldNotBeEmpty();

        HashSet<LifecycleAct> mappedActs = [];
        foreach (MethodInfo method in handleMethods)
        {
            string commandName = method.GetParameters()[0].ParameterType.Name;
            WorkItemLifecycle.TryResolveAttemptedAct(commandName, out LifecycleAct act)
                .ShouldBeTrue($"WorkItemAggregate.Handle({commandName}, WorkItemState?) must map to a LifecycleAct.");
            mappedActs.Add(act).ShouldBeTrue($"Duplicate LifecycleAct mapping '{act}' for command '{commandName}'.");
        }

        mappedActs.ShouldBe(Enum.GetValues<LifecycleAct>(), ignoreOrder: true);
    }

    [Fact]
    public void MatrixComparator_failsWhenTargetStatusCellIsMutated()
    {
        string mutated = ReplaceExactlyOnce(
            LoadMatrixMarkdown(),
            "| **Created**    | →Assigned          | →Queued | R           | R          | R           | R          | →Cancelled | R                                                | →Expired |",
            "| **Created**    | →InProgress        | →Queued | R           | R          | R           | R          | →Cancelled | R                                                | →Expired |");

        IReadOnlyList<string> violations = LifecycleTransitionMatrixParser.ValidateAgainstPolicy(mutated);

        string diagnostic = violations.ShouldHaveSingleItem();
        diagnostic.ShouldContain("Transition matrix", Case.Sensitive);
        diagnostic.ShouldContain("row=Created", Case.Sensitive);
        diagnostic.ShouldContain("col=Assign", Case.Sensitive);
    }

    [Theory]
    [InlineData(
        "| **Completed**  | R                  | R       | R           | R          | R           | NoOp       | R          | R                                                | R        |",
        "| **Completed**  | R                  | R       | R           | R          | R           | R          | R          | R                                                | R        |",
        "row=Completed",
        "col=Complete")]
    [InlineData(
        "| **Completed**  | R                  | R       | R           | R          | R           | NoOp       | R          | R                                                | R        |",
        "| **Completed**  | R                  | R       | R           | R          | R           | NoOp       | NoOp       | R                                                | R        |",
        "row=Completed",
        "col=Cancel")]
    public void MatrixComparator_failsWhenNoOpAndRejectCellsAreSwapped(
        string originalRow,
        string mutatedRow,
        string expectedRowToken,
        string expectedColToken)
    {
        ArgumentNullException.ThrowIfNull(originalRow);
        ArgumentNullException.ThrowIfNull(mutatedRow);
        ArgumentNullException.ThrowIfNull(expectedRowToken);
        ArgumentNullException.ThrowIfNull(expectedColToken);

        string mutated = ReplaceExactlyOnce(LoadMatrixMarkdown(), originalRow, mutatedRow);

        IReadOnlyList<string> violations = LifecycleTransitionMatrixParser.ValidateAgainstPolicy(mutated);

        string diagnostic = violations.ShouldHaveSingleItem();
        diagnostic.ShouldContain("Transition matrix", Case.Sensitive);
        diagnostic.ShouldContain(expectedRowToken, Case.Sensitive);
        diagnostic.ShouldContain(expectedColToken, Case.Sensitive);
    }

    [Fact]
    public void MatrixComparator_failsWhenRejectionAttemptedActCellIsMutated()
    {
        string mutated = ReplaceExactlyOnce(
            LoadMatrixMarkdown(),
            "| `ExpireWorkItem` | Expire | `WorkItemExpired` | `Expire` |",
            "| `ExpireWorkItem` | Expire | `WorkItemExpired` | `ExpireWorkItem` |");

        IReadOnlyList<string> violations = LifecycleTransitionMatrixParser.ValidateAgainstPolicy(mutated);

        string diagnostic = violations.ShouldHaveSingleItem();
        diagnostic.ShouldContain("Lifecycle commands → events", Case.Sensitive);
        diagnostic.ShouldContain("act=Expire", Case.Sensitive);
        diagnostic.ShouldContain("Rejection AttemptedAct", Case.Sensitive);
    }

    [Fact]
    public void MatrixComparator_failsWhenSuccessEventCellIsMutated()
    {
        string mutated = ReplaceExactlyOnce(
            LoadMatrixMarkdown(),
            "| `ReportProgress` | ReportProgress | `ProgressReported` / `WorkItemCompleted` | `ReportProgress` |",
            "| `ReportProgress` | ReportProgress | `ProgressReported` | `ReportProgress` |");

        IReadOnlyList<string> violations = LifecycleTransitionMatrixParser.ValidateAgainstPolicy(mutated);

        string diagnostic = violations.ShouldHaveSingleItem();
        diagnostic.ShouldContain("Lifecycle commands → events", Case.Sensitive);
        diagnostic.ShouldContain("act=ReportProgress", Case.Sensitive);
        diagnostic.ShouldContain("Success event", Case.Sensitive);
    }

    [Theory]
    [InlineData(
        "| `AssignWorkItem` | Assign | `WorkItemAssigned` | `Assign` |",
        "| `Assign` | Assign | `WorkItemAssigned` | `Assign` |",
        "Lifecycle commands → events",
        "col=Command")]
    [InlineData(
        "| `Completed` | `CompleteWorkItem` | NoOp |",
        "| `Completed` | `Complete` | NoOp |",
        "Idempotent no-op list",
        "col=Duplicate command")]
    [InlineData(
        "| `Completed` | `CompleteWorkItem` | NoOp |",
        "| `Completed` | `CompleteWorkItem(Requeue: false)` | NoOp |",
        "Idempotent no-op list",
        "only valid on RejectWorkItem")]
    public void MatrixComparator_failsOnShortCommandNameOrDisallowedRequeueQualifier(
        string originalRow,
        string mutatedRow,
        string expectedSection,
        string expectedDiagnosticToken)
    {
        ArgumentNullException.ThrowIfNull(originalRow);
        ArgumentNullException.ThrowIfNull(mutatedRow);
        ArgumentNullException.ThrowIfNull(expectedSection);
        ArgumentNullException.ThrowIfNull(expectedDiagnosticToken);

        string mutated = ReplaceExactlyOnce(LoadMatrixMarkdown(), originalRow, mutatedRow);

        IReadOnlyList<string> violations = LifecycleTransitionMatrixParser.ValidateAgainstPolicy(mutated);

        violations.ShouldNotBeEmpty();
        violations.ShouldContain(v =>
            v.Contains(expectedSection, StringComparison.Ordinal)
            && v.Contains(expectedDiagnosticToken, StringComparison.Ordinal));
    }

    [Fact]
    public void MatrixComparator_failsWhenUnknownRowIsMissing()
    {
        string mutated = ReplaceExactlyOnce(
            LoadMatrixMarkdown(),
            "| **Unknown**    | R                  | R       | R           | R          | R           | R          | R          | R                                                | R        |\n",
            string.Empty);

        IReadOnlyList<string> violations = LifecycleTransitionMatrixParser.ValidateAgainstPolicy(mutated);

        string diagnostic = violations.ShouldHaveSingleItem();
        diagnostic.ShouldContain("Transition matrix", Case.Sensitive);
        diagnostic.ShouldContain("Unknown", Case.Sensitive);
    }

    [Fact]
    public void MatrixComparator_failsWhenExtraRowIsAdded()
    {
        string targetRow = "| **Expired**    | R                  | R       | R           | R          | R           | R          | R          | R                                                | NoOp     |";
        string extraRow = "| **Reopened**   | R                  | R       | R           | R          | R           | R          | R          | R                                                | R        |";
        string mutated = ReplaceExactlyOnce(LoadMatrixMarkdown(), targetRow, $"{targetRow}\n{extraRow}");

        IReadOnlyList<string> violations = LifecycleTransitionMatrixParser.ValidateAgainstPolicy(mutated);

        string diagnostic = violations.ShouldHaveSingleItem();
        diagnostic.ShouldContain("Transition matrix", Case.Sensitive);
        diagnostic.ShouldContain("Reopened", Case.Sensitive);
    }

    [Fact]
    public void MatrixComparator_failsWhenColumnIsMissingOrAdded()
    {
        string missingColumn = ReplaceExactlyOnce(
            LoadMatrixMarkdown(),
            "| From \\ Act | Assign | Queue | Claim | Suspend | Resume | Complete | Cancel | Reject | Expire |",
            "| From \\ Act | Assign | Queue | Claim | Suspend | Resume | Complete | Cancel | Reject |");

        IReadOnlyList<string> missingViolations = LifecycleTransitionMatrixParser.ValidateAgainstPolicy(missingColumn);
        missingViolations.ShouldNotBeEmpty();
        missingViolations.ShouldContain(v => v.Contains("Transition matrix", StringComparison.Ordinal));

        string extraColumn = ReplaceExactlyOnce(
            LoadMatrixMarkdown(),
            "| From \\ Act | Assign | Queue | Claim | Suspend | Resume | Complete | Cancel | Reject | Expire |",
            "| From \\ Act | Assign | Queue | Claim | Suspend | Resume | Complete | Cancel | Reject | Expire | Handoff |");

        IReadOnlyList<string> extraViolations = LifecycleTransitionMatrixParser.ValidateAgainstPolicy(extraColumn);
        extraViolations.ShouldNotBeEmpty();
        extraViolations.ShouldContain(v => v.Contains("Transition matrix", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(
        "| `InProgress` | `→InProgress` while Remaining > 0; `→Completed` when Remaining = 0 |",
        "| `InProgress` | `→InProgress` while Remaining > 0; `→InProgress` when Remaining = 0 |",
        "Progress act",
        "row=InProgress")]
    [InlineData(
        "| `Suspended` | `→Suspended` |\n| `Completed` | R |\n| `Cancelled` | R |\n| `Rejected` | R |\n| `Expired` | R |\n\nRe-estimate-specific",
        "| `Suspended` | R |\n| `Completed` | R |\n| `Cancelled` | R |\n| `Rejected` | R |\n| `Expired` | R |\n\nRe-estimate-specific",
        "Re-estimate act",
        "row=Suspended")]
    [InlineData(
        "| `Suspended` | `→Suspended` |\n| `Completed` | R |\n| `Cancelled` | R |\n| `Rejected` | R |\n| `Expired` | R |\n\nReschedule has",
        "| `Suspended` | R |\n| `Completed` | R |\n| `Cancelled` | R |\n| `Rejected` | R |\n| `Expired` | R |\n\nReschedule has",
        "Reschedule act",
        "row=Suspended")]
    [InlineData(
        "| **InProgress** | R | →InProgress *(no suspend)* / →Suspended *(suspend parent)* | →InProgress |",
        "| **InProgress** | R | →InProgress *(no suspend)* / R *(suspend parent)* | →InProgress |",
        "Creation, spawn, and conversation-link status legality",
        "row=InProgress")]
    [InlineData(
        "| `Completed` | `CompleteWorkItem` | NoOp |",
        "| `Completed` | `CompleteWorkItem` | R |",
        "Idempotent no-op list",
        "row=Completed")]
    [InlineData(
        "| `Cancelled`  | **NoOp** (idempotent self-cancel) | R |",
        "| `Cancelled`  | **NoOp** (idempotent self-cancel) | NoOp |",
        "Per-state Cancel / Expire decision (AR-13)",
        "col=ExpireWorkItem")]
    [InlineData(
        "| **Assigned**   | →Assigned (rebind) | →Queued | →InProgress | R          | R           | R          | →Cancelled | →Queued *(requeue)* / →Rejected *(non-requeue)*  | →Expired |",
        "| **Assigned**   | →Assigned (rebind) | →Queued | →InProgress | R          | R           | R          | →Cancelled | →Queued *(requeue)* / →Cancelled *(non-requeue)* | →Expired |",
        "Transition matrix",
        "col=Reject(requeue:false)")]
    [InlineData(
        "| Any terminal status / no link | New correlation | Emit `WorkItemTransitionRejected(currentStatus, \"LinkConversation\")`; retain closure. |",
        "| Any terminal status / no link | New correlation | Emit `ConversationLinked`; retain closure. |",
        "Conversation-link act (Story 1.5, implemented)",
        "col=Outcome")]
    public void MatrixComparator_failsWhenAuxiliaryTableCellIsMutated(
        string originalSnippet,
        string mutatedSnippet,
        string expectedSection,
        string expectedDiagnosticToken)
    {
        ArgumentNullException.ThrowIfNull(originalSnippet);
        ArgumentNullException.ThrowIfNull(mutatedSnippet);
        ArgumentNullException.ThrowIfNull(expectedSection);
        ArgumentNullException.ThrowIfNull(expectedDiagnosticToken);

        string mutated = ReplaceExactlyOnce(LoadMatrixMarkdown(), originalSnippet, mutatedSnippet);

        IReadOnlyList<string> violations = LifecycleTransitionMatrixParser.ValidateAgainstPolicy(mutated);

        string diagnostic = violations.ShouldHaveSingleItem();
        diagnostic.ShouldContain(expectedSection, Case.Sensitive);
        diagnostic.ShouldContain(expectedDiagnosticToken, Case.Sensitive);
    }

    [Theory]
    [InlineData(
        "| **Assigned**   | →Assigned (rebind) | →Queued | →InProgress | R          | R           | R          | →Cancelled | →Queued *(requeue)* / →Rejected *(non-requeue)*  | →Expired |",
        "| **Assigned**   | →Assigned (rebind) (extra) | →Queued | →InProgress | R          | R           | R          | →Cancelled | →Queued *(requeue)* / →Rejected *(non-requeue)*  | →Expired |",
        "unparseable cell")]
    [InlineData(
        "| **Created**    | →Assigned          | →Queued | R           | R          | R           | R          | →Cancelled | R                                                | →Expired |",
        "| **Created**    | →1                 | →Queued | R           | R          | R           | R          | →Cancelled | R                                                | →Expired |",
        "unparseable cell")]
    [InlineData(
        "| **Created**    | →Assigned          | →Queued | R           | R          | R           | R          | →Cancelled | R                                                | →Expired |",
        "| **1**          | →Assigned          | →Queued | R           | R          | R           | R          | →Cancelled | R                                                | →Expired |",
        "unknown status row")]
    public void MatrixComparator_failsOnMultipleParentheticalsAndNumericStatusTokens(
        string originalRow,
        string mutatedRow,
        string expectedDiagnosticToken)
    {
        ArgumentNullException.ThrowIfNull(originalRow);
        ArgumentNullException.ThrowIfNull(mutatedRow);
        ArgumentNullException.ThrowIfNull(expectedDiagnosticToken);

        string mutated = ReplaceExactlyOnce(LoadMatrixMarkdown(), originalRow, mutatedRow);

        IReadOnlyList<string> violations = LifecycleTransitionMatrixParser.ValidateAgainstPolicy(mutated);

        violations.ShouldNotBeEmpty();
        violations.ShouldContain(v => v.Contains(expectedDiagnosticToken, StringComparison.Ordinal));
    }

    [Fact]
    public void MatrixComparator_failsOnMissingOrDuplicateCommandAndNoOpRows()
    {
        string commandRow = "| `QueueWorkItem` | Queue | `WorkItemQueued` | `Queue` | Places into the shared pool. |";
        string missingCommand = ReplaceExactlyOnce(LoadMatrixMarkdown(), commandRow + "\n", string.Empty);
        LifecycleTransitionMatrixParser.ValidateAgainstPolicy(missingCommand)
            .ShouldContain(v => v.Contains("missing row for LifecycleAct 'Queue'", StringComparison.Ordinal));

        string duplicateCommand = ReplaceExactlyOnce(LoadMatrixMarkdown(), commandRow, $"{commandRow}\n{commandRow}");
        LifecycleTransitionMatrixParser.ValidateAgainstPolicy(duplicateCommand)
            .ShouldContain(v => v.Contains("duplicate Trigger (act) row 'Queue'", StringComparison.Ordinal));

        string noOpRow = "| `Expired`   | `ExpireWorkItem` | NoOp |";
        string missingNoOp = ReplaceExactlyOnce(LoadMatrixMarkdown(), noOpRow + "\n", string.Empty);
        LifecycleTransitionMatrixParser.ValidateAgainstPolicy(missingNoOp)
            .ShouldContain(v => v.Contains("missing required NoOp entry (Expired, Expire", StringComparison.Ordinal));

        string duplicateNoOp = ReplaceExactlyOnce(LoadMatrixMarkdown(), noOpRow, $"{noOpRow}\n{noOpRow}");
        LifecycleTransitionMatrixParser.ValidateAgainstPolicy(duplicateNoOp)
            .ShouldContain(v => v.Contains("duplicate entry for (Expired, Expire", StringComparison.Ordinal));
    }

    [Fact]
    public void MatrixComparator_failsOnMalformedSeparatorRowColumnCountMismatchAndUnexpectedSectionTable()
    {
        string malformedSeparator = ReplaceExactlyOnce(
            LoadMatrixMarkdown(),
            "| Terminal status | Duplicate command | Outcome |\n|---|---|---|",
            "| Terminal status | Duplicate command | Outcome |\n|---|---|");
        LifecycleTransitionMatrixParser.ValidateAgainstPolicy(malformedSeparator)
            .ShouldContain(v => v.Contains("malformed markdown table separator", StringComparison.Ordinal));

        string columnCountMismatch = ReplaceExactlyOnce(
            LoadMatrixMarkdown(),
            "| `Expired`   | `ExpireWorkItem` | NoOp |",
            "| `Expired`   | `ExpireWorkItem` | NoOp | Extra |");
        LifecycleTransitionMatrixParser.ValidateAgainstPolicy(columnCountMismatch)
            .ShouldContain(v => v.Contains("has 4 columns, expected 3", StringComparison.Ordinal));

        string unexpectedTable = LoadMatrixMarkdown() + "\n| Extra | Table |\n|---|---|\n| a | b |\n";
        LifecycleTransitionMatrixParser.ValidateAgainstPolicy(unexpectedTable)
            .ShouldContain(v => v.Contains("Unexpected table in section 'Purity'", StringComparison.Ordinal));
    }

    [Fact]
    public void MatrixComparator_ignoresPipeLinesInsideFencedCodeBlocks()
    {
        string withCodeFence = LoadMatrixMarkdown() + "\n```markdown\n| Not | A | Table |\n|---|---|---|\n| x | y | z |\n```\n";

        LifecycleTransitionMatrixParser.ValidateAgainstPolicy(withCodeFence).ShouldBeEmpty();
    }

    [Fact]
    public void WorkItemLifecycle_coversAllFifteenCatalogActsWithExactRejectionLabels()
    {
        Enum.GetValues<LifecycleAct>().Length.ShouldBe(15);

        foreach (LifecycleAct act in Enum.GetValues<LifecycleAct>())
        {
            string label = WorkItemLifecycle.RejectionLabel(act);
            label.ShouldNotBeNullOrWhiteSpace();
            WorkItemLifecycle.TryResolveAttemptedAct(label, out LifecycleAct resolved).ShouldBeTrue();
            resolved.ShouldBe(act);
        }
    }

    private static string LoadMatrixMarkdown()
    {
        string path = RepositoryRoot.PathFromRoot("docs", "lifecycle-transition-matrix.md");
        return File.ReadAllText(path).Replace("\r\n", "\n", StringComparison.Ordinal);
    }

    private static string ReplaceExactlyOnce(string content, string target, string replacement)
    {
        int firstIndex = content.IndexOf(target, StringComparison.Ordinal);
        firstIndex.ShouldBeGreaterThanOrEqualTo(0, $"Mutation test target snippet not found: '{target}'.");

        int secondIndex = content.IndexOf(target, firstIndex + target.Length, StringComparison.Ordinal);
        secondIndex.ShouldBe(-1, $"Mutation test target snippet matched more than once: '{target}'.");

        return string.Concat(content.AsSpan(0, firstIndex), replacement, content.AsSpan(firstIndex + target.Length));
    }
}

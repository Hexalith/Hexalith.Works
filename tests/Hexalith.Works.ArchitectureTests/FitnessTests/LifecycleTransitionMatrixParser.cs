using System.Text.RegularExpressions;

using Hexalith.Works.Contracts.Commands;
using Hexalith.Works.Contracts.Events;
using Hexalith.Works.Contracts.ValueObjects;
using Hexalith.Works.Server.Aggregates;

namespace Hexalith.Works.ArchitectureTests.FitnessTests;

/// <summary>
/// Mechanically parses <c>docs/lifecycle-transition-matrix.md</c> and compares every lifecycle
/// table cell-for-cell against <see cref="WorkItemLifecycle"/>. Fails closed on any missing or
/// extra section, row, column, success event, command name, target status, <c>NoOp</c>/<c>R</c>
/// mismatch, or <c>Rejection AttemptedAct</c> drift.
/// </summary>
internal static partial class LifecycleTransitionMatrixParser
{
    private const string CommandsSection = "Lifecycle commands → events";
    private const string CreationSpawnLinkSection = "Creation, spawn, and conversation-link status legality";
    private const string ConversationLinkSection = "Conversation-link act (Story 1.5, implemented)";
    private const string ProgressSection = "Progress act";
    private const string ReEstimateSection = "Re-estimate act";
    private const string RescheduleSection = "Reschedule act";
    private const string TransitionMatrixSection = "Transition matrix";
    private const string CancelExpireSection = "Per-state Cancel / Expire decision (AR-13)";
    private const string IdempotentNoOpSection = "Idempotent no-op list";

    private static readonly HashSet<string> ExpectedTableSections = new(StringComparer.Ordinal)
    {
        CommandsSection,
        CreationSpawnLinkSection,
        ConversationLinkSection,
        ProgressSection,
        ReEstimateSection,
        RescheduleSection,
        TransitionMatrixSection,
        CancelExpireSection,
        IdempotentNoOpSection,
    };

    private static readonly Dictionary<LifecycleAct, string> ExpectedCommandNameByAct = new()
    {
        [LifecycleAct.CreateWorkItem] = nameof(CreateWorkItem),
        [LifecycleAct.SpawnChild] = nameof(SpawnChild),
        [LifecycleAct.Assign] = nameof(AssignWorkItem),
        [LifecycleAct.Queue] = nameof(QueueWorkItem),
        [LifecycleAct.Claim] = nameof(ClaimWorkItem),
        [LifecycleAct.Suspend] = nameof(SuspendWorkItem),
        [LifecycleAct.Resume] = nameof(ResumeWorkItem),
        [LifecycleAct.Complete] = nameof(CompleteWorkItem),
        [LifecycleAct.ReportProgress] = nameof(ReportProgress),
        [LifecycleAct.ReEstimate] = nameof(ReEstimate),
        [LifecycleAct.RescheduleWorkItem] = nameof(RescheduleWorkItem),
        [LifecycleAct.LinkConversation] = nameof(LinkConversation),
        [LifecycleAct.Cancel] = nameof(CancelWorkItem),
        [LifecycleAct.Reject] = nameof(RejectWorkItem),
        [LifecycleAct.Expire] = nameof(ExpireWorkItem),
    };

    private static readonly Dictionary<string, LifecycleAct> ActByExactCommandName =
        ExpectedCommandNameByAct.ToDictionary(static pair => pair.Value, static pair => pair.Key, StringComparer.Ordinal);

    private static readonly Dictionary<LifecycleAct, string[]> ExpectedSuccessEventsByAct = new()
    {
        [LifecycleAct.CreateWorkItem] = [nameof(WorkItemCreated)],
        [LifecycleAct.SpawnChild] = [nameof(ChildSpawned), nameof(WorkItemSuspended)],
        [LifecycleAct.Assign] = [nameof(WorkItemAssigned)],
        [LifecycleAct.Queue] = [nameof(WorkItemQueued)],
        [LifecycleAct.Claim] = [nameof(WorkItemClaimed)],
        [LifecycleAct.Suspend] = [nameof(WorkItemSuspended)],
        [LifecycleAct.Resume] = [nameof(WorkItemResumed)],
        [LifecycleAct.Complete] = [nameof(WorkItemCompleted)],
        [LifecycleAct.ReportProgress] = [nameof(ProgressReported), nameof(WorkItemCompleted)],
        [LifecycleAct.ReEstimate] = [nameof(ReEstimated)],
        [LifecycleAct.RescheduleWorkItem] = [nameof(WorkItemRescheduled)],
        [LifecycleAct.LinkConversation] = [nameof(ConversationLinked)],
        [LifecycleAct.Cancel] = [nameof(WorkItemCancelled)],
        [LifecycleAct.Reject] = [nameof(WorkItemRejected)],
        [LifecycleAct.Expire] = [nameof(WorkItemExpired)],
    };

    private static readonly string[] ExpectedCommandHeaders =
    [
        "Command",
        "Trigger (act)",
        "Success event",
        "Rejection AttemptedAct",
        "Notes",
    ];

    private static readonly string[] ExpectedConversationLinkHeaders =
    [
        "Current state/link",
        "Requested correlation",
        "Outcome",
    ];

    private static readonly string[] ExpectedTransitionHeaders =
    [
        "From \\ Act",
        "Assign",
        "Queue",
        "Claim",
        "Suspend",
        "Resume",
        "Complete",
        "Cancel",
        "Reject",
        "Expire",
    ];

    private static readonly LifecycleAct[] TransitionHeaderActs =
    [
        LifecycleAct.Assign,
        LifecycleAct.Queue,
        LifecycleAct.Claim,
        LifecycleAct.Suspend,
        LifecycleAct.Resume,
        LifecycleAct.Complete,
        LifecycleAct.Cancel,
        LifecycleAct.Reject,
        LifecycleAct.Expire,
    ];

    private static readonly string[] ExpectedCreationSpawnLinkHeaders =
    [
        "From \\ Act",
        "CreateWorkItem",
        "SpawnChild",
        "LinkConversation",
    ];

    private static readonly string[] ExpectedProgressHeaders =
    [
        "From",
        "`ReportProgress` outcome",
    ];

    private static readonly string[] ExpectedReEstimateHeaders =
    [
        "From",
        "`ReEstimate` outcome",
    ];

    private static readonly string[] ExpectedRescheduleHeaders =
    [
        "From",
        "`RescheduleWorkItem` outcome",
    ];

    private static readonly string[] ExpectedCancelExpireHeaders =
    [
        "Status",
        "`CancelWorkItem`",
        "`ExpireWorkItem`",
    ];

    private static readonly string[] ExpectedIdempotentNoOpHeaders =
    [
        "Terminal status",
        "Duplicate command",
        "Outcome",
    ];

    /// <summary>
    /// Validates every lifecycle table in <paramref name="markdown"/> against
    /// <see cref="WorkItemLifecycle"/>, returning a diagnostic for each discrepancy.
    /// </summary>
    /// <param name="markdown">The full Markdown content of <c>docs/lifecycle-transition-matrix.md</c>.</param>
    public static IReadOnlyList<string> ValidateAgainstPolicy(string markdown)
    {
        ArgumentNullException.ThrowIfNull(markdown);

        List<string> violations = [];
        Dictionary<string, List<(string[] Headers, List<string[]> Rows)>> tablesBySection = ParseTablesBySection(markdown, violations);

        foreach (string section in tablesBySection.Keys)
        {
            if (!ExpectedTableSections.Contains(section))
            {
                violations.Add($"Unexpected table in section '{section}'.");
            }
        }

        ValidateCommandsTable(tablesBySection, violations);
        ValidateCreationSpawnLinkTable(tablesBySection, violations);
        ValidateConversationLinkTable(tablesBySection, violations);
        ValidateProgressTable(tablesBySection, violations);
        ValidateSingleActStatusTable(tablesBySection, ReEstimateSection, ExpectedReEstimateHeaders, LifecycleAct.ReEstimate, violations);
        ValidateSingleActStatusTable(tablesBySection, RescheduleSection, ExpectedRescheduleHeaders, LifecycleAct.RescheduleWorkItem, violations);
        ValidateTransitionMatrixTable(tablesBySection, violations);
        ValidateCancelExpireTable(tablesBySection, violations);
        ValidateIdempotentNoOpTable(tablesBySection, violations);

        return violations;
    }

    private static Dictionary<string, List<(string[] Headers, List<string[]> Rows)>> ParseTablesBySection(
        string markdown,
        List<string> violations)
    {
        Dictionary<string, List<(string[] Headers, List<string[]> Rows)>> result = new(StringComparer.Ordinal);
        string[] lines = markdown.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        string? currentSection = null;
        bool inFencedCodeBlock = false;
        int index = 0;

        while (index < lines.Length)
        {
            string line = lines[index].Trim();
            if (line.StartsWith("```", StringComparison.Ordinal) || line.StartsWith("~~~", StringComparison.Ordinal))
            {
                inFencedCodeBlock = !inFencedCodeBlock;
                index++;
                continue;
            }

            if (inFencedCodeBlock)
            {
                index++;
                continue;
            }

            if (line.StartsWith("## ", StringComparison.Ordinal))
            {
                currentSection = line[3..].Trim();
                index++;
                continue;
            }

            if (currentSection is not null && line.StartsWith('|'))
            {
                string[] headers = SplitRow(line);
                if (index + 1 >= lines.Length || !IsSeparatorRow(lines[index + 1].Trim(), headers.Length))
                {
                    violations.Add($"Section '{currentSection}': malformed markdown table separator after header '{line}'.");
                    index++;
                    continue;
                }

                index += 2;
                List<string[]> rows = [];
                while (index < lines.Length && lines[index].Trim().StartsWith('|'))
                {
                    string rowLine = lines[index].Trim();
                    string[] cells = SplitRow(rowLine);
                    if (cells.Length != headers.Length)
                    {
                        violations.Add(
                            $"Section '{currentSection}': table row '{rowLine}' has {cells.Length} columns, expected {headers.Length}.");
                    }
                    else
                    {
                        rows.Add(cells);
                    }

                    index++;
                }

                if (!result.TryGetValue(currentSection, out List<(string[] Headers, List<string[]> Rows)>? sectionTables))
                {
                    sectionTables = [];
                    result[currentSection] = sectionTables;
                }

                sectionTables.Add((headers, rows));
                continue;
            }

            index++;
        }

        return result;
    }

    private static bool TryGetSingleTable(
        Dictionary<string, List<(string[] Headers, List<string[]> Rows)>> tablesBySection,
        string section,
        string[] expectedHeaders,
        List<string> violations,
        out List<string[]> rows)
    {
        rows = [];
        if (!tablesBySection.TryGetValue(section, out List<(string[] Headers, List<string[]> Rows)>? tables) || tables.Count == 0)
        {
            violations.Add($"Section '{section}': required markdown table is missing.");
            return false;
        }

        if (tables.Count > 1)
        {
            violations.Add($"Section '{section}': expected exactly 1 table, found {tables.Count}.");
            return false;
        }

        (string[] headers, List<string[]> parsedRows) = tables[0];
        if (!headers.SequenceEqual(expectedHeaders, StringComparer.Ordinal))
        {
            violations.Add(
                $"Section '{section}': header columns mismatch. Expected [{string.Join(", ", expectedHeaders)}], found [{string.Join(", ", headers)}].");
            return false;
        }

        rows = parsedRows;
        return true;
    }

    private static void ValidateCommandsTable(
        Dictionary<string, List<(string[] Headers, List<string[]> Rows)>> tablesBySection,
        List<string> violations)
    {
        if (!TryGetSingleTable(tablesBySection, CommandsSection, ExpectedCommandHeaders, violations, out List<string[]> rows))
        {
            return;
        }

        HashSet<LifecycleAct> seenActs = [];
        foreach (string[] row in rows)
        {
            string commandCell = UnwrapMarkdown(row[0]);
            string actCell = UnwrapMarkdown(row[1]);
            string successEventCell = row[2].Trim();
            string attemptedActCell = UnwrapMarkdown(row[3]);

            if (!TryParseCanonicalEnum(actCell, out LifecycleAct act))
            {
                violations.Add($"Section '{CommandsSection}': unknown Trigger (act) '{row[1]}' for command '{row[0]}'.");
                continue;
            }

            if (!seenActs.Add(act))
            {
                violations.Add($"Section '{CommandsSection}': duplicate Trigger (act) row '{act}'.");
                continue;
            }

            string expectedCommand = ExpectedCommandNameByAct[act];
            if (!string.Equals(commandCell, expectedCommand, StringComparison.Ordinal))
            {
                violations.Add(
                    $"Section '{CommandsSection}' [act={act}, col=Command]: expected exact command '{expectedCommand}', found '{row[0]}'.");
            }

            string[] actualEvents = [.. successEventCell.Split('/', StringSplitOptions.TrimEntries).Select(UnwrapMarkdown)];
            string[] expectedEvents = ExpectedSuccessEventsByAct[act];
            if (!actualEvents.SequenceEqual(expectedEvents, StringComparer.Ordinal))
            {
                violations.Add(
                    $"Section '{CommandsSection}' [act={act}, col=Success event]: expected '{string.Join(" / ", expectedEvents)}', found '{row[2]}'.");
            }

            string expectedLabel = WorkItemLifecycle.RejectionLabel(act);
            if (!string.Equals(attemptedActCell, expectedLabel, StringComparison.Ordinal))
            {
                violations.Add(
                    $"Section '{CommandsSection}' [act={act}, col=Rejection AttemptedAct]: expected '{expectedLabel}', found '{row[3]}'.");
            }
        }

        foreach (LifecycleAct act in Enum.GetValues<LifecycleAct>())
        {
            if (!seenActs.Contains(act))
            {
                violations.Add($"Section '{CommandsSection}': missing row for LifecycleAct '{act}'.");
            }
        }
    }

    private static void ValidateCreationSpawnLinkTable(
        Dictionary<string, List<(string[] Headers, List<string[]> Rows)>> tablesBySection,
        List<string> violations)
    {
        if (!TryGetSingleTable(tablesBySection, CreationSpawnLinkSection, ExpectedCreationSpawnLinkHeaders, violations, out List<string[]> rows))
        {
            return;
        }

        Dictionary<WorkItemStatus, string[]> rowsByStatus = IndexStatusRows(CreationSpawnLinkSection, rows, violations);
        foreach ((WorkItemStatus status, string[] row) in rowsByStatus)
        {
            CompareSimpleCell(CreationSpawnLinkSection, status, "CreateWorkItem", row[1], WorkItemLifecycle.Decide(status, LifecycleAct.CreateWorkItem), violations);
            CompareSpawnChildCell(CreationSpawnLinkSection, status, row[2], violations);
            CompareSimpleCell(CreationSpawnLinkSection, status, "LinkConversation", row[3], WorkItemLifecycle.Decide(status, LifecycleAct.LinkConversation), violations);
        }
    }

    private static void ValidateConversationLinkTable(
        Dictionary<string, List<(string[] Headers, List<string[]> Rows)>> tablesBySection,
        List<string> violations)
    {
        if (!TryGetSingleTable(tablesBySection, ConversationLinkSection, ExpectedConversationLinkHeaders, violations, out List<string[]> rows))
        {
            return;
        }

        string expectedLabel = WorkItemLifecycle.RejectionLabel(LifecycleAct.LinkConversation);
        (string StateKey, string RequestKey, string RequiredOutcomeToken)[] expectedRows =
        [
            ("`Unknown` / no state", "Any", "Domain rejection"),
            ("Any non-terminal status / no link", "New correlation", "`ConversationLinked`"),
            ("Any status, including terminal / same authoritative link", "Same correlation", "`DomainResult.NoOp`"),
            ("Any status / authoritative link exists", "Different correlation", "`WorkItemConversationLinkRejected`"),
            ("Any terminal status / no link", "New correlation", $"`WorkItemTransitionRejected(currentStatus, \"{expectedLabel}\")`"),
        ];

        if (rows.Count != expectedRows.Length)
        {
            violations.Add($"Section '{ConversationLinkSection}': expected {expectedRows.Length} rows, found {rows.Count}.");
            return;
        }

        // Cross-check the policy decisions that back rows 0, 1, and 4.
        if (WorkItemLifecycle.Decide(WorkItemStatus.Unknown, LifecycleAct.LinkConversation).Decision != LifecycleDecision.Reject)
        {
            violations.Add($"Section '{ConversationLinkSection}': policy does not reject LinkConversation from Unknown.");
        }

        WorkItemStatus[] nonTerminals =
        [
            WorkItemStatus.Created,
            WorkItemStatus.Assigned,
            WorkItemStatus.Queued,
            WorkItemStatus.InProgress,
            WorkItemStatus.Suspended,
        ];
        foreach (WorkItemStatus status in nonTerminals)
        {
            LifecycleOutcome outcome = WorkItemLifecycle.Decide(status, LifecycleAct.LinkConversation);
            if (outcome.Decision != LifecycleDecision.Accept || outcome.Target != status)
            {
                violations.Add($"Section '{ConversationLinkSection}': policy does not accept/preserve status '{status}' for LinkConversation.");
            }
        }

        WorkItemStatus[] terminals =
        [
            WorkItemStatus.Completed,
            WorkItemStatus.Cancelled,
            WorkItemStatus.Rejected,
            WorkItemStatus.Expired,
        ];
        foreach (WorkItemStatus status in terminals)
        {
            if (WorkItemLifecycle.Decide(status, LifecycleAct.LinkConversation).Decision != LifecycleDecision.Reject)
            {
                violations.Add($"Section '{ConversationLinkSection}': policy does not reject LinkConversation from terminal '{status}'.");
            }
        }

        for (int i = 0; i < expectedRows.Length; i++)
        {
            (string stateKey, string requestKey, string requiredOutcomeToken) = expectedRows[i];
            string[] row = rows[i];
            if (!string.Equals(row[0], stateKey, StringComparison.Ordinal))
            {
                violations.Add($"Section '{ConversationLinkSection}' [row={i}, col=Current state/link]: expected '{stateKey}', found '{row[0]}'.");
            }

            if (!string.Equals(row[1], requestKey, StringComparison.Ordinal))
            {
                violations.Add($"Section '{ConversationLinkSection}' [row={i}, col=Requested correlation]: expected '{requestKey}', found '{row[1]}'.");
            }

            if (!row[2].Contains(requiredOutcomeToken, StringComparison.Ordinal))
            {
                violations.Add($"Section '{ConversationLinkSection}' [row={i}, col=Outcome]: expected token '{requiredOutcomeToken}', found '{row[2]}'.");
            }
        }
    }

    private static void ValidateProgressTable(
        Dictionary<string, List<(string[] Headers, List<string[]> Rows)>> tablesBySection,
        List<string> violations)
    {
        if (!TryGetSingleTable(tablesBySection, ProgressSection, ExpectedProgressHeaders, violations, out List<string[]> rows))
        {
            return;
        }

        Dictionary<WorkItemStatus, string[]> rowsByStatus = IndexStatusRows(ProgressSection, rows, violations);
        foreach ((WorkItemStatus status, string[] row) in rowsByStatus)
        {
            string rawCell = row[1];
            LifecycleOutcome nonCompletingExpected = WorkItemLifecycle.Decide(status, LifecycleAct.ReportProgress, completesWork: false);
            LifecycleOutcome completingExpected = WorkItemLifecycle.Decide(status, LifecycleAct.ReportProgress, completesWork: true);

            if (rawCell.Contains(';', StringComparison.Ordinal))
            {
                string[] parts = rawCell.Split(';', StringSplitOptions.TrimEntries);
                if (parts.Length != 2)
                {
                    violations.Add($"Section '{ProgressSection}' [row={status}, col=ReportProgress]: expected 2 branches separated by ';', found '{rawCell}'.");
                    continue;
                }

                (bool hasNonCompleting, LifecycleDecision nonCompDec, WorkItemStatus nonCompTarget) = (false, default, default);
                (bool hasCompleting, LifecycleDecision compDec, WorkItemStatus compTarget) = (false, default, default);

                foreach (string part in parts)
                {
                    if (part.Contains("Remaining > 0", StringComparison.Ordinal))
                    {
                        if (TryParseLeadingOutcome(part, out LifecycleDecision d, out WorkItemStatus t))
                        {
                            (hasNonCompleting, nonCompDec, nonCompTarget) = (true, d, t);
                        }
                    }
                    else if (part.Contains("Remaining = 0", StringComparison.Ordinal))
                    {
                        if (TryParseLeadingOutcome(part, out LifecycleDecision d, out WorkItemStatus t))
                        {
                            (hasCompleting, compDec, compTarget) = (true, d, t);
                        }
                    }
                    else
                    {
                        violations.Add($"Section '{ProgressSection}' [row={status}, col=ReportProgress]: unrecognized branch '{part}'.");
                    }
                }

                if (!hasNonCompleting || !hasCompleting)
                {
                    violations.Add($"Section '{ProgressSection}' [row={status}, col=ReportProgress]: could not parse both Remaining branches in '{rawCell}'.");
                    continue;
                }

                AssertOutcomeMatch(ProgressSection, status, "ReportProgress(Remaining>0)", rawCell, nonCompDec, nonCompTarget, nonCompletingExpected, violations);
                AssertOutcomeMatch(ProgressSection, status, "ReportProgress(Remaining=0)", rawCell, compDec, compTarget, completingExpected, violations);
            }
            else
            {
                if (!TryParseSimpleCell(rawCell, out LifecycleDecision decision, out WorkItemStatus target))
                {
                    violations.Add($"Section '{ProgressSection}' [row={status}, col=ReportProgress]: unparseable cell '{rawCell}'.");
                    continue;
                }

                AssertOutcomeMatch(ProgressSection, status, "ReportProgress(Remaining>0)", rawCell, decision, target, nonCompletingExpected, violations);
                AssertOutcomeMatch(ProgressSection, status, "ReportProgress(Remaining=0)", rawCell, decision, target, completingExpected, violations);
            }
        }
    }

    private static void ValidateSingleActStatusTable(
        Dictionary<string, List<(string[] Headers, List<string[]> Rows)>> tablesBySection,
        string section,
        string[] expectedHeaders,
        LifecycleAct act,
        List<string> violations)
    {
        if (!TryGetSingleTable(tablesBySection, section, expectedHeaders, violations, out List<string[]> rows))
        {
            return;
        }

        Dictionary<WorkItemStatus, string[]> rowsByStatus = IndexStatusRows(section, rows, violations);
        foreach ((WorkItemStatus status, string[] row) in rowsByStatus)
        {
            CompareSimpleCell(section, status, act.ToString(), row[1], WorkItemLifecycle.Decide(status, act), violations);
        }
    }

    private static void ValidateTransitionMatrixTable(
        Dictionary<string, List<(string[] Headers, List<string[]> Rows)>> tablesBySection,
        List<string> violations)
    {
        if (!TryGetSingleTable(tablesBySection, TransitionMatrixSection, ExpectedTransitionHeaders, violations, out List<string[]> rows))
        {
            return;
        }

        Dictionary<WorkItemStatus, string[]> rowsByStatus = IndexStatusRows(TransitionMatrixSection, rows, violations);
        foreach ((WorkItemStatus status, string[] row) in rowsByStatus)
        {
            for (int i = 0; i < TransitionHeaderActs.Length; i++)
            {
                LifecycleAct act = TransitionHeaderActs[i];
                string rawCell = row[i + 1];
                if (act == LifecycleAct.Reject)
                {
                    CompareRejectCell(TransitionMatrixSection, status, rawCell, violations);
                }
                else
                {
                    CompareSimpleCell(TransitionMatrixSection, status, act.ToString(), rawCell, WorkItemLifecycle.Decide(status, act), violations);
                }
            }
        }
    }

    private static void ValidateCancelExpireTable(
        Dictionary<string, List<(string[] Headers, List<string[]> Rows)>> tablesBySection,
        List<string> violations)
    {
        if (!TryGetSingleTable(tablesBySection, CancelExpireSection, ExpectedCancelExpireHeaders, violations, out List<string[]> rows))
        {
            return;
        }

        Dictionary<WorkItemStatus, string[]> rowsByStatus = IndexStatusRows(CancelExpireSection, rows, violations);
        foreach ((WorkItemStatus status, string[] row) in rowsByStatus)
        {
            CompareSimpleCell(CancelExpireSection, status, "CancelWorkItem", row[1], WorkItemLifecycle.Decide(status, LifecycleAct.Cancel), violations);
            CompareSimpleCell(CancelExpireSection, status, "ExpireWorkItem", row[2], WorkItemLifecycle.Decide(status, LifecycleAct.Expire), violations);
        }
    }

    private static void ValidateIdempotentNoOpTable(
        Dictionary<string, List<(string[] Headers, List<string[]> Rows)>> tablesBySection,
        List<string> violations)
    {
        if (!TryGetSingleTable(tablesBySection, IdempotentNoOpSection, ExpectedIdempotentNoOpHeaders, violations, out List<string[]> rows))
        {
            return;
        }

        HashSet<(WorkItemStatus Status, LifecycleAct Act, bool Requeue)> expectedNoOps = [];
        bool[] flags = [false, true];
        foreach (WorkItemStatus status in Enum.GetValues<WorkItemStatus>())
        {
            foreach (LifecycleAct act in Enum.GetValues<LifecycleAct>())
            {
                foreach (bool requeue in flags)
                {
                    foreach (bool suspendParent in flags)
                    {
                        foreach (bool completesWork in flags)
                        {
                            if (WorkItemLifecycle.Decide(status, act, requeue, suspendParent, completesWork).Decision == LifecycleDecision.NoOp)
                            {
                                expectedNoOps.Add((status, act, act == LifecycleAct.Reject ? requeue : true));
                            }
                        }
                    }
                }
            }
        }

        HashSet<(WorkItemStatus Status, LifecycleAct Act, bool Requeue)> documentedNoOps = [];
        foreach (string[] row in rows)
        {
            string statusText = UnwrapMarkdown(row[0]);
            string commandText = UnwrapMarkdown(row[1]);
            string outcomeText = UnwrapMarkdown(row[2]);

            if (!TryParseCanonicalEnum(statusText, out WorkItemStatus status))
            {
                violations.Add($"Section '{IdempotentNoOpSection}': unknown status '{row[0]}'.");
                continue;
            }

            if (!string.Equals(outcomeText, "NoOp", StringComparison.Ordinal))
            {
                violations.Add($"Section '{IdempotentNoOpSection}' [row={status}, col=Outcome]: expected 'NoOp', found '{row[2]}'.");
            }

            bool hasArgs = false;
            bool requeue = true;
            string commandName = commandText;
            int parenIndex = commandText.IndexOf('(', StringComparison.Ordinal);
            if (parenIndex >= 0)
            {
                hasArgs = true;
                commandName = commandText[..parenIndex].Trim();
                string args = commandText[parenIndex..].Trim();
                if (string.Equals(args, "(Requeue: false)", StringComparison.Ordinal))
                {
                    requeue = false;
                }
                else if (string.Equals(args, "(Requeue: true)", StringComparison.Ordinal))
                {
                    requeue = true;
                }
                else
                {
                    violations.Add($"Section '{IdempotentNoOpSection}' [row={status}, col=Duplicate command]: unrecognized flag '{args}'.");
                    continue;
                }
            }

            if (!ActByExactCommandName.TryGetValue(commandName, out LifecycleAct act))
            {
                violations.Add($"Section '{IdempotentNoOpSection}' [row={status}, col=Duplicate command]: unknown or non-canonical command '{row[1]}'.");
                continue;
            }

            if (hasArgs && act != LifecycleAct.Reject)
            {
                violations.Add($"Section '{IdempotentNoOpSection}' [row={status}, col=Duplicate command]: '(Requeue: ...)' qualifier is only valid on RejectWorkItem, found '{row[1]}'.");
                continue;
            }

            (WorkItemStatus, LifecycleAct, bool) key = (status, act, requeue);
            if (!documentedNoOps.Add(key))
            {
                violations.Add($"Section '{IdempotentNoOpSection}': duplicate entry for ({status}, {act}, requeue={requeue}).");
                continue;
            }

            if (!expectedNoOps.Contains(key))
            {
                violations.Add($"Section '{IdempotentNoOpSection}' [row={status}, col=Duplicate command]: unexpected extra NoOp entry '{row[1]}'.");
            }
        }

        foreach ((WorkItemStatus status, LifecycleAct act, bool requeue) in expectedNoOps)
        {
            if (!documentedNoOps.Contains((status, act, requeue)))
            {
                violations.Add($"Section '{IdempotentNoOpSection}': missing required NoOp entry ({status}, {act}, requeue={requeue}).");
            }
        }
    }

    private static Dictionary<WorkItemStatus, string[]> IndexStatusRows(
        string section,
        List<string[]> rows,
        List<string> violations)
    {
        Dictionary<WorkItemStatus, string[]> map = [];
        foreach (string[] row in rows)
        {
            string statusToken = UnwrapMarkdown(row[0]);
            if (!TryParseCanonicalEnum(statusToken, out WorkItemStatus status))
            {
                violations.Add($"Section '{section}': unknown status row '{row[0]}'.");
                continue;
            }

            if (!map.TryAdd(status, row))
            {
                violations.Add($"Section '{section}': duplicate status row '{status}'.");
            }
        }

        foreach (WorkItemStatus status in Enum.GetValues<WorkItemStatus>())
        {
            if (!map.ContainsKey(status))
            {
                violations.Add($"Section '{section}': missing status row '{status}'.");
            }
        }

        return map;
    }

    private static void CompareRejectCell(
        string section,
        WorkItemStatus status,
        string rawCell,
        List<string> violations)
    {
        LifecycleOutcome requeueExpected = WorkItemLifecycle.Decide(status, LifecycleAct.Reject, requeue: true);
        LifecycleOutcome nonRequeueExpected = WorkItemLifecycle.Decide(status, LifecycleAct.Reject, requeue: false);

        if (rawCell.Contains('/', StringComparison.Ordinal))
        {
            string[] branches = rawCell.Split('/', StringSplitOptions.TrimEntries);
            if (branches.Length != 2)
            {
                violations.Add($"Section '{section}' [row={status}, col=Reject]: expected 2 branches separated by '/', found '{rawCell}'.");
                return;
            }

            (bool hasRequeue, LifecycleDecision reqDec, WorkItemStatus reqTarget) = (false, default, default);
            (bool hasNonRequeue, LifecycleDecision nonReqDec, WorkItemStatus nonReqTarget) = (false, default, default);

            foreach (string branch in branches)
            {
                if (branch.Contains("non-requeue", StringComparison.OrdinalIgnoreCase))
                {
                    if (TryParseLeadingOutcome(branch, out LifecycleDecision d, out WorkItemStatus t))
                    {
                        (hasNonRequeue, nonReqDec, nonReqTarget) = (true, d, t);
                    }
                }
                else if (branch.Contains("requeue", StringComparison.OrdinalIgnoreCase))
                {
                    if (TryParseLeadingOutcome(branch, out LifecycleDecision d, out WorkItemStatus t))
                    {
                        (hasRequeue, reqDec, reqTarget) = (true, d, t);
                    }
                }
                else
                {
                    violations.Add($"Section '{section}' [row={status}, col=Reject]: unrecognized branch qualifier '{branch}'.");
                }
            }

            if (!hasRequeue || !hasNonRequeue)
            {
                violations.Add($"Section '{section}' [row={status}, col=Reject]: could not parse both requeue and non-requeue branches in '{rawCell}'.");
                return;
            }

            AssertOutcomeMatch(section, status, "Reject(requeue:true)", rawCell, reqDec, reqTarget, requeueExpected, violations);
            AssertOutcomeMatch(section, status, "Reject(requeue:false)", rawCell, nonReqDec, nonReqTarget, nonRequeueExpected, violations);
            return;
        }

        if (!TryParseSimpleCell(rawCell, out LifecycleDecision decision, out WorkItemStatus target))
        {
            violations.Add($"Section '{section}' [row={status}, col=Reject]: unparseable cell '{rawCell}'.");
            return;
        }

        AssertOutcomeMatch(section, status, "Reject(requeue:true)", rawCell, decision, target, requeueExpected, violations);
        AssertOutcomeMatch(section, status, "Reject(requeue:false)", rawCell, decision, target, nonRequeueExpected, violations);
    }

    private static void CompareSpawnChildCell(
        string section,
        WorkItemStatus status,
        string rawCell,
        List<string> violations)
    {
        LifecycleOutcome noSuspendExpected = WorkItemLifecycle.Decide(status, LifecycleAct.SpawnChild, suspendParent: false);
        LifecycleOutcome suspendExpected = WorkItemLifecycle.Decide(status, LifecycleAct.SpawnChild, suspendParent: true);

        if (rawCell.Contains('/', StringComparison.Ordinal))
        {
            string[] branches = rawCell.Split('/', StringSplitOptions.TrimEntries);
            if (branches.Length != 2)
            {
                violations.Add($"Section '{section}' [row={status}, col=SpawnChild]: expected 2 branches separated by '/', found '{rawCell}'.");
                return;
            }

            (bool hasNoSuspend, LifecycleDecision noSuspDec, WorkItemStatus noSuspTarget) = (false, default, default);
            (bool hasSuspend, LifecycleDecision suspDec, WorkItemStatus suspTarget) = (false, default, default);

            foreach (string branch in branches)
            {
                if (branch.Contains("no suspend", StringComparison.OrdinalIgnoreCase))
                {
                    if (TryParseLeadingOutcome(branch, out LifecycleDecision d, out WorkItemStatus t))
                    {
                        (hasNoSuspend, noSuspDec, noSuspTarget) = (true, d, t);
                    }
                }
                else if (branch.Contains("suspend parent", StringComparison.OrdinalIgnoreCase))
                {
                    if (TryParseLeadingOutcome(branch, out LifecycleDecision d, out WorkItemStatus t))
                    {
                        (hasSuspend, suspDec, suspTarget) = (true, d, t);
                    }
                }
                else
                {
                    violations.Add($"Section '{section}' [row={status}, col=SpawnChild]: unrecognized branch qualifier '{branch}'.");
                }
            }

            if (!hasNoSuspend || !hasSuspend)
            {
                violations.Add($"Section '{section}' [row={status}, col=SpawnChild]: could not parse both suspend branches in '{rawCell}'.");
                return;
            }

            AssertOutcomeMatch(section, status, "SpawnChild(suspendParent:false)", rawCell, noSuspDec, noSuspTarget, noSuspendExpected, violations);
            AssertOutcomeMatch(section, status, "SpawnChild(suspendParent:true)", rawCell, suspDec, suspTarget, suspendExpected, violations);
            return;
        }

        if (!TryParseSimpleCell(rawCell, out LifecycleDecision decision, out WorkItemStatus target))
        {
            violations.Add($"Section '{section}' [row={status}, col=SpawnChild]: unparseable cell '{rawCell}'.");
            return;
        }

        AssertOutcomeMatch(section, status, "SpawnChild(suspendParent:false)", rawCell, decision, target, noSuspendExpected, violations);
        AssertOutcomeMatch(section, status, "SpawnChild(suspendParent:true)", rawCell, decision, target, suspendExpected, violations);
    }

    private static void CompareSimpleCell(
        string section,
        WorkItemStatus status,
        string column,
        string rawCell,
        LifecycleOutcome expected,
        List<string> violations)
    {
        if (!TryParseSimpleCell(rawCell, out LifecycleDecision decision, out WorkItemStatus target))
        {
            violations.Add($"Section '{section}' [row={status}, col={column}]: unparseable cell '{rawCell}'.");
            return;
        }

        AssertOutcomeMatch(section, status, column, rawCell, decision, target, expected, violations);
    }

    private static void AssertOutcomeMatch(
        string section,
        WorkItemStatus status,
        string column,
        string rawCell,
        LifecycleDecision actualDecision,
        WorkItemStatus actualTarget,
        LifecycleOutcome expected,
        List<string> violations)
    {
        if (actualDecision != expected.Decision || (expected.Decision == LifecycleDecision.Accept && actualTarget != expected.Target))
        {
            string expectedText = expected.Decision == LifecycleDecision.Accept
                ? $"→{expected.Target}"
                : expected.Decision == LifecycleDecision.NoOp ? "NoOp" : "R";
            violations.Add(
                $"Section '{section}' [row={status}, col={column}]: expected '{expectedText}', found '{rawCell}'.");
        }
    }

    private static bool TryParseSimpleCell(string rawCell, out LifecycleDecision decision, out WorkItemStatus target)
    {
        // Allow at most one trailing parenthetical note after the primary outcome token,
        // e.g. "→Assigned (rebind)" or "**NoOp** (idempotent self-cancel)".
        string cleaned = UnwrapMarkdown(rawCell);
        int parenIndex = cleaned.IndexOf('(', StringComparison.Ordinal);
        if (parenIndex >= 0)
        {
            if (cleaned.IndexOf(')', parenIndex) != cleaned.Length - 1
                || cleaned.IndexOf('(', parenIndex + 1) >= 0)
            {
                decision = default;
                target = default;
                return false;
            }

            cleaned = UnwrapMarkdown(cleaned[..parenIndex].Trim());
        }

        return TryParseExactOutcomeToken(cleaned, out decision, out target);
    }

    private static bool TryParseLeadingOutcome(string branch, out LifecycleDecision decision, out WorkItemStatus target)
    {
        string trimmed = branch.Trim();
        int spaceIndex = trimmed.IndexOf(' ', StringComparison.Ordinal);
        string leading = spaceIndex > 0 ? trimmed[..spaceIndex] : trimmed;
        return TryParseExactOutcomeToken(UnwrapMarkdown(leading), out decision, out target);
    }

    private static bool TryParseExactOutcomeToken(string token, out LifecycleDecision decision, out WorkItemStatus target)
    {
        if (string.Equals(token, "R", StringComparison.Ordinal))
        {
            decision = LifecycleDecision.Reject;
            target = WorkItemStatus.Unknown;
            return true;
        }

        if (string.Equals(token, "NoOp", StringComparison.Ordinal))
        {
            decision = LifecycleDecision.NoOp;
            target = WorkItemStatus.Unknown;
            return true;
        }

        if (token.StartsWith('→'))
        {
            string statusName = token[1..];
            if (TryParseCanonicalEnum(statusName, out WorkItemStatus parsed) && parsed != WorkItemStatus.Unknown)
            {
                decision = LifecycleDecision.Accept;
                target = parsed;
                return true;
            }
        }

        decision = default;
        target = default;
        return false;
    }

    private static bool TryParseCanonicalEnum<TEnum>(string token, out TEnum value)
        where TEnum : struct, Enum
        => Enum.TryParse(token, ignoreCase: false, out value)
            && Enum.IsDefined(value)
            && string.Equals(Enum.GetName(value), token, StringComparison.Ordinal);

    private static string[] SplitRow(string line)
    {
        string trimmed = line.Trim();
        if (trimmed.StartsWith('|'))
        {
            trimmed = trimmed[1..];
        }

        if (trimmed.EndsWith('|'))
        {
            trimmed = trimmed[..^1];
        }

        string[] cells = trimmed.Split('|');
        for (int i = 0; i < cells.Length; i++)
        {
            cells[i] = cells[i].Trim();
        }

        return cells;
    }

    private static bool IsSeparatorRow(string line, int expectedColumns)
    {
        if (!line.StartsWith('|'))
        {
            return false;
        }

        string[] cells = SplitRow(line);
        return cells.Length == expectedColumns
            && cells.All(static cell => SeparatorCellRegex().IsMatch(cell));
    }

    private static string UnwrapMarkdown(string cell)
    {
        string value = cell.Trim();
        while (value.Length >= 2)
        {
            if (value.StartsWith("**", StringComparison.Ordinal) && value.EndsWith("**", StringComparison.Ordinal) && value.Length >= 4)
            {
                value = value[2..^2].Trim();
            }
            else if (value.StartsWith('`') && value.EndsWith('`'))
            {
                value = value[1..^1].Trim();
            }
            else if (value.StartsWith('*') && value.EndsWith('*'))
            {
                value = value[1..^1].Trim();
            }
            else
            {
                break;
            }
        }

        return value;
    }

    [GeneratedRegex("^:?-+:?$")]
    private static partial Regex SeparatorCellRegex();
}

using DevFlow.Jobs;

namespace DevFlow.Merging;

/// <summary>
/// When a card is offered for merging, and whose turn a waiting card is, decided from what Dev flow
/// stored alone, so "Waiting for you", its counts, the board, the project's summary and the merge
/// route agree and nothing asks the code host for it, as <see cref="Features.FeatureMergeOffers"/>
/// is for a feature. A card waiting for the owner is Dev flow's while its merge check is due, its
/// recheck is to be handed out or runs, a run of it is under way, or its conflict is an agent's; it
/// is offered for merging only while it is the owner's, with its pull request, the merge check last
/// found everything that must pass held on its head, <c>cards.mergeable_commit</c>, see
/// <see cref="MergeCheck.Mergeable"/>, and its project is not stopped. There is no way past it in
/// Dev flow: the owner can merge on GitHub. See "The merge check" in devflow/README.md.
/// </summary>
public static class CardMergeOffers
{
    /// <summary>What the merge route answers a card that is not offered, its detail the card's
    /// reason.</summary>
    public const string NotYet = "This card cannot be merged yet";

    /// <summary>Whether a card's branch is at a clean bring in of Dev flow's that no recheck has
    /// passed, so a recheck is to be handed out, runs or waits for a trial, as SQL over
    /// <c>cards</c>; one that failed its check is no longer waiting.</summary>
    private const string RecheckWaitsSql = $"""
        (EXISTS (SELECT 1 FROM merges_made m
                 WHERE m.project_id = cards.project_id AND m.number IS NULL AND m.parent_commit IS NOT NULL AND m.commit = {JobStore.BranchHeadOf})
         AND {JobStore.BranchHeadOf} IS DISTINCT FROM {JobStore.HeadOf}
         AND NOT EXISTS (SELECT 1 FROM runs x
                         WHERE x.project_id = cards.project_id AND x.card_number = cards.number AND x.kind = 'recheck'
                           AND x.result = 'check_failed' AND x.head_commit = {JobStore.BranchHeadOf}))
        """;

    /// <summary>
    /// Whether a card waiting for the owner is Dev flow's turn rather than his, as SQL over
    /// <c>cards</c>: its merge check is due, its conflict is an agent's, a run of it is under way,
    /// or its recheck is to be handed out. Such a card is in none of the lists and counts that say
    /// something needs him, and is in progress on the board and in its project's summary; its state
    /// stays <c>waiting_for_owner</c>, so his comment still sends it back.
    /// </summary>
    public const string DevFlowsTurnSql = $"""
        (cards.state = 'waiting_for_owner'
         AND (cards.merge_check_due OR cards.resolving_at IS NOT NULL
              OR EXISTS (SELECT 1 FROM runs u WHERE u.project_id = cards.project_id AND u.card_number = cards.number AND u.finished_at IS NULL)
              OR {RecheckWaitsSql}))
        """;

    /// <summary>Whether everything that must pass held on the card's head as the merge check last
    /// read it, while it is the owner's turn, as SQL over <c>cards</c>: what the waiting card's tile
    /// "CI" says Passed for, and what Merge is offered for unless the project is stopped.</summary>
    public const string PassedSql = $"""
        (cards.state = 'waiting_for_owner' AND cards.pull_request_number IS NOT NULL
         AND cards.mergeable_commit IS NOT NULL AND NOT {DevFlowsTurnSql})
        """;

    /// <summary>Whether Merge is offered for the card, as SQL over <c>cards</c>: it passed, by
    /// <see cref="PassedSql"/>, and its project is not stopped.</summary>
    public const string OfferedSql = $"""
        ({PassedSql} AND NOT EXISTS (SELECT 1 FROM project_stops s WHERE s.project_id = cards.project_id))
        """;

    /// <summary>
    /// Makes the project's waiting cards with a pull request due for the merge check again, as SQL
    /// with <c>@projectId</c>, unless Dev flow has them already, by <see cref="DevFlowsTurnSql"/>:
    /// run when the owner resumes a stopped project, so each is checked on what holds now.
    /// </summary>
    public const string CheckAgainSql = $"""
        UPDATE cards SET merge_check_due = true
        WHERE cards.project_id = @projectId AND cards.state = 'waiting_for_owner' AND cards.pull_request_number IS NOT NULL
          AND cards.picked_body_sha256 IS NOT NULL AND NOT {DevFlowsTurnSql}
        """;
}
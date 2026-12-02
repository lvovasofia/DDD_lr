using System.Collections.Generic;

namespace Warehouse;

public sealed class IssueJournalQuery
{
    private readonly IssueJournalProjector projector;

    public IssueJournalQuery(IssueJournalProjector projector)
    {
        this.projector = projector;
    }

    public IReadOnlyList<IssueJournalImage> Execute(
        string? status = null)
    {
        return projector.Query(status);
    }
}
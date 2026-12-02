using Application.App.ReadModels;

namespace Application.App.Queries;

public sealed class IssueQueueQuery
{
    private readonly IssueQueueProjector _projector;

    public IssueQueueQuery(IssueQueueProjector projector)
    {
        _projector = projector;
    }

    public IReadOnlyList<IssueQueueImage> Execute(string? status = null) =>
        _projector.Rows
            .Where(row => status is null || row.Status == status)
            .OrderBy(row => row.PeriodStart)
            .ToArray();
}
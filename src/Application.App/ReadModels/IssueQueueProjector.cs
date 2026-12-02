using Application.Domain.Model.Entities;

namespace Application.App.ReadModels;

public sealed record IssueQueueImage(
    Guid RequestId,
    long Revision,
    string Status,
    Guid? ExecutorId,
    DateTimeOffset PeriodStart,
    int ItemsCount,
    DateTimeOffset? ApprovedAt,
    DateTimeOffset? IssuedAt);

public sealed class IssueQueueProjector
{
    private Dictionary<Guid, IssueQueueImage> _rows = new();

    public IReadOnlyCollection<IssueQueueImage> Rows => _rows.Values;

    public static IssueQueueImage Image(IssueRequestState state, long revision) => new(
        state.Id.Value,
        revision,
        state.Status.ToString(),
        state.Executor?.Value,
        state.Period.Start,
        state.Items.Count,
        state.Approval?.ApprovedAt,
        state.Handover?.IssuedAt);

    public void Apply(IssueQueueImage image)
    {
        if (image.Revision < 0)
            throw new ArgumentOutOfRangeException(nameof(image));

        if (_rows.TryGetValue(image.RequestId, out var old))
        {
            if (image.Revision < old.Revision)
                return;

            if (image.Revision == old.Revision)
            {
                if (image != old)
                    throw new InvalidDataException("revision_conflict");

                return;
            }
        }

        _rows[image.RequestId] = image;
    }

    public void Rebuild(IEnumerable<IssueQueueImage> currentImages)
    {
        var next = new IssueQueueProjector();

        foreach (var image in currentImages)
            next.Apply(image);

        _rows = next._rows;
    }
}
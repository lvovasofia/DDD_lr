using Application.App.Queries;

namespace Application.App.ReadModels;

public sealed class IssuedToolsProjector
{
    private Dictionary<Guid, IssuedToolsImage> _rows = new();

    public void Apply(IssuedToolsImage image)
    {
        if (_rows.TryGetValue(image.RequestId, out var current))
        {
            if (image.Revision < current.Revision)
                return;

            if (image.Revision == current.Revision)
            {
                if (image != current)
                    throw new InvalidDataException("revision_conflict");

                return;
            }
        }

        _rows[image.RequestId] = image;
    }

    public IReadOnlyList<IssuedToolsImage> Query(IssuedToolsFilter filter) =>
        _rows.Values
            .Where(filter.Matches)
            .OrderBy(row => row.PeriodEnd)
            .ThenBy(row => row.RequestId)
            .ToList();

    public void Rebuild(IEnumerable<IssuedToolsImage> images)
    {
        var fresh = new IssuedToolsProjector();
        foreach (var image in images)
            fresh.Apply(image);

        _rows = fresh._rows;
    }
}
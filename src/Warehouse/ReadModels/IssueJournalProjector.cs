using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Warehouse;

public sealed class IssueJournalProjector
{
    private Dictionary<Guid, IssueJournalImage> rows = new();

    public static IssueJournalImage Image(
        IssueOrder order, long revision) => new(
            order.RequestId,
            revision,
            order.Status,
            order.StorekeeperId,
            order.Confirmed?.IssuedAtUtc);

    public void Apply(IssueJournalImage image)
    {
        if (image.Revision < 0)
            throw new ArgumentOutOfRangeException(nameof(image));

        if (rows.TryGetValue(image.RequestId, out var old))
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

        rows[image.RequestId] = image;
    }

    public IReadOnlyList<IssueJournalImage> Query(
        string? status = null)
        => rows.Values
            .Where(row => status is null || row.Status == status)
            .OrderBy(row => row.RequestId)
            .ToArray();

    public void Rebuild(IEnumerable<IssueJournalImage> images)
    {
        var next = new IssueJournalProjector();

        foreach (var image in images)
            next.Apply(image);

        rows = next.rows;
    }
}
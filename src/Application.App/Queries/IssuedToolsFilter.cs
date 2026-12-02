using Application.App.ReadModels;
using Application.Domain.Model.ValueObjects;

namespace Application.App.Queries;

public sealed record IssuedToolsFilter(
    RequestStatus? Status = null,
    DateTimeOffset? OverdueAsOf = null)
{
    public bool Matches(IssuedToolsImage row)
    {
        if (Status is { } status && row.Status != status)
            return false;

        if (OverdueAsOf is { } date)
            return row.ClosedAt is null
                   && row.NotReturnedCount > 0
                   && row.PeriodEnd < date;

        return true;
    }
}
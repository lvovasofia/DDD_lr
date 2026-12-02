using Application.Domain.Model.Entities;
using Application.Domain.Model.ValueObjects;

namespace Application.App.ReadModels;

public sealed record IssuedToolsImage(
    Guid RequestId,
    long Revision,
    RequestStatus Status,
    Guid? ExecutorId,
    DateTimeOffset PeriodEnd,
    int NotReturnedCount,
    DateTimeOffset? ClosedAt)
{
    public static IssuedToolsImage From(IssueRequest request, long revision) => new(
        request.Id.Value,
        revision,
        request.Status,
        request.Executor?.Value,
        request.Period.End,
        request.Items.Count - request.Returns.Count,
        request.ClosedAt);
}
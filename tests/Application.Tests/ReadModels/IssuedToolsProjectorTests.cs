using Application.App.Queries;
using Application.App.ReadModels;
using Application.Domain.Model.Entities;
using Application.Domain.Model.ValueObjects;
using Xunit;

namespace Application.Tests.ReadModels;

public class IssuedToolsProjectorTests
{
    private static readonly DateTimeOffset Now =
        new(2026, 11, 10, 8, 0, 0, TimeSpan.Zero);

    private static readonly StorekeeperId Storekeeper = new(Guid.NewGuid());

    private static readonly ToolId FirstTool = new(Guid.NewGuid());
    private static readonly ToolId SecondTool = new(Guid.NewGuid());

    private static IssueRequest Approved()
    {
        var r = IssueRequest.CreateDraft(
            new UsagePeriod(Now.AddHours(1), Now.AddDays(2)),
            new ExecutorId(Guid.NewGuid()));
        r.AddItem(FirstTool);
        r.AddItem(SecondTool);
        r.Submit();
        var executor = r.Executor!;
        var tools = r.Items;
        var confirmations = new IssueConfirmations(
            tools.Select(t => new AvailabilityConfirmation(t, true)),
            tools.Select(t => new ConditionConfirmation(t, true)),
            tools.Select(t => new PermitConfirmation(executor, t, PermitStatus.Granted, Now.AddDays(30))),
            tools.Select(t => new CalibrationConfirmation(t, false)));
        r.ApproveForIssue(Storekeeper, confirmations, Now);
        return r;
    }

    [Fact]
    public void CommandIsVisibleOnlyAfterApply_LagBetweenCommandAndProjection()
    {
        var request = Approved();
        var projector = new IssuedToolsProjector();
        projector.Apply(IssuedToolsImage.From(request, 1));

        request.ConfirmIssued(Storekeeper, Now.AddHours(1));

        var before = projector.Query(new IssuedToolsFilter(RequestStatus.ApprovedForIssue));
        Assert.Single(before);
        Assert.Empty(projector.Query(new IssuedToolsFilter(RequestStatus.Issued)));

        projector.Apply(IssuedToolsImage.From(request, 2));

        Assert.Empty(projector.Query(new IssuedToolsFilter(RequestStatus.ApprovedForIssue)));
        Assert.Equal(RequestStatus.Issued, projector.Query(new IssuedToolsFilter(RequestStatus.Issued)).Single().Status);
    }

    [Fact]
    public void ReturnsAndClosing_FollowTheAggregateToClosed()
    {
        var request = Approved();
        var projector = new IssuedToolsProjector();
        var revision = 1L;
        projector.Apply(IssuedToolsImage.From(request, revision));

        request.ConfirmIssued(Storekeeper, Now.AddHours(1));
        projector.Apply(IssuedToolsImage.From(request, ++revision));

        request.RegisterReturn(FirstTool, Now.AddDays(1));
        projector.Apply(IssuedToolsImage.From(request, ++revision));

        var partial = projector.Query(new IssuedToolsFilter(RequestStatus.PartiallyReturned)).Single();
        Assert.Equal(1, partial.NotReturnedCount);

        request.RegisterReturn(SecondTool, Now.AddDays(1));
        request.RecordInspection(new ReturnInspection(FirstTool, true));
        request.RecordInspection(new ReturnInspection(SecondTool, true));
        request.Close(Storekeeper, Now.AddDays(1));
        projector.Apply(IssuedToolsImage.From(request, ++revision));

        var closed = projector.Query(new IssuedToolsFilter(RequestStatus.Closed)).Single();
        Assert.Equal(0, closed.NotReturnedCount);
        Assert.NotNull(closed.ClosedAt);
    }

    [Fact]
    public void RepeatedSameImage_ChangesNothing()
    {
        var request = Approved();
        var projector = new IssuedToolsProjector();
        var image = IssuedToolsImage.From(request, 1);

        projector.Apply(image);
        projector.Apply(image);

        Assert.Equal(image, projector.Query(new IssuedToolsFilter()).Single());
    }

    [Fact]
    public void OlderRevision_IsSkipped()
    {
        var request = Approved();
        var projector = new IssuedToolsProjector();
        var older = IssuedToolsImage.From(request, 1);
        request.ConfirmIssued(Storekeeper, Now.AddHours(1));
        var newer = IssuedToolsImage.From(request, 2);

        projector.Apply(newer);
        projector.Apply(older);

        Assert.Equal(RequestStatus.Issued, projector.Query(new IssuedToolsFilter()).Single().Status);
    }

    [Fact]
    public void SameRevisionWithDifferentContent_IsConflict()
    {
        var request = Approved();
        var projector = new IssuedToolsProjector();
        projector.Apply(IssuedToolsImage.From(request, 1));

        request.ConfirmIssued(Storekeeper, Now.AddHours(1));
        var conflicting = IssuedToolsImage.From(request, 1);

        var ex = Assert.Throws<InvalidDataException>(() => projector.Apply(conflicting));
        Assert.Equal("revision_conflict", ex.Message);
    }

    [Fact]
    public void OverdueQuery_UsesDateFromCaller_AndSkipsClosed()
    {
        var request = Approved();
        var projector = new IssuedToolsProjector();
        request.ConfirmIssued(Storekeeper, Now.AddHours(1));
        projector.Apply(IssuedToolsImage.From(request, 1));

        var afterPeriod = Now.AddDays(3);
        Assert.Single(projector.Query(new IssuedToolsFilter(OverdueAsOf: afterPeriod)));
        Assert.Empty(projector.Query(new IssuedToolsFilter(OverdueAsOf: Now.AddDays(1))));
    }

    [Fact]
    public void Rebuild_FromCurrentSnapshots_ReplacesProjection()
    {
        var request = Approved();
        var projector = new IssuedToolsProjector();
        projector.Apply(IssuedToolsImage.From(request, 1));

        request.ConfirmIssued(Storekeeper, Now.AddHours(1));
        var current = IssuedToolsImage.From(request, 2);

        projector.Rebuild(new[] { current });

        var rows = projector.Query(new IssuedToolsFilter());
        Assert.Single(rows);
        Assert.Equal(current, rows[0]);
        Assert.Empty(projector.Query(new IssuedToolsFilter(RequestStatus.ApprovedForIssue)));
    }
}
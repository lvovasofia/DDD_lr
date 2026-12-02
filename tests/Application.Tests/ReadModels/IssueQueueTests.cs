using Application.App.Queries;
using Application.App.ReadModels;
using Application.Domain.Model.Entities;
using Application.Domain.Model.ValueObjects;
using Xunit;

namespace Application.Tests.ReadModels;

public sealed class IssueQueueTests
{
    private static readonly DateTimeOffset Now =
        new(2026, 12, 5, 8, 0, 0, TimeSpan.Zero);

    private static readonly StorekeeperId Storekeeper = new(Guid.NewGuid());

    private static IssueRequest Submitted()
    {
        var r = IssueRequest.CreateDraft(
            new UsagePeriod(Now.AddHours(1), Now.AddDays(2)),
            new ExecutorId(Guid.NewGuid()));
        r.AddItem(new ToolId(Guid.NewGuid()));
        r.Submit();
        return r;
    }

    private static IssueRequest Approved()
    {
        var r = Submitted();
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
    public void ApprovedRequest_AppearsInQueue_AsWaitingForIssue()
    {
        // Arrange
        var request = Approved();
        var projector = new IssueQueueProjector();
        var query = new IssueQueueQuery(projector);

        // Act
        projector.Apply(IssueQueueProjector.Image(request.ToState(), 1));

        // Assert
        var rows = query.Execute("ApprovedForIssue");
        Assert.Single(rows);
        var row = rows[0];
        Assert.Equal(request.Id.Value, row.RequestId);
        Assert.Equal(1, row.ItemsCount);
        Assert.Equal(Now, row.ApprovedAt);
        Assert.Null(row.IssuedAt);
    }

    [Fact]
    public void IssuedRequest_QueueLagsUntilImageApplied()
    {
        // Arrange
        var request = Approved();
        var projector = new IssueQueueProjector();
        var query = new IssueQueueQuery(projector);
        projector.Apply(IssueQueueProjector.Image(request.ToState(), 1));
        request.ConfirmIssued(Storekeeper, Now.AddHours(1));
        var issued = IssueQueueProjector.Image(request.ToState(), 2);

        // Act
        var beforeApply = query.Execute().Single().Status;
        projector.Apply(issued);
        var afterApply = query.Execute().Single();

        // Assert
        Assert.Equal("ApprovedForIssue", beforeApply);
        Assert.Equal("Issued", afterApply.Status);
        Assert.Equal(Now.AddHours(1), afterApply.IssuedAt);
        Assert.Equal(RequestStatus.Issued, request.Status);
    }

    [Fact]
    public void SameImageTwice_KeepsOneRow()
    {
        // Arrange
        var request = Approved();
        var projector = new IssueQueueProjector();
        var query = new IssueQueueQuery(projector);
        var image = IssueQueueProjector.Image(request.ToState(), 1);

        // Act
        projector.Apply(image);
        projector.Apply(image);

        // Assert
        var rows = query.Execute();
        Assert.Single(rows);
        Assert.Equal(image, rows[0]);
    }

    [Fact]
    public void OlderRevision_IsSkipped()
    {
        // Arrange
        var request = Approved();
        var projector = new IssueQueueProjector();
        var query = new IssueQueueQuery(projector);
        var approved = IssueQueueProjector.Image(request.ToState(), 1);
        request.ConfirmIssued(Storekeeper, Now.AddHours(1));
        var issued = IssueQueueProjector.Image(request.ToState(), 2);
        projector.Apply(issued);

        // Act
        projector.Apply(approved);

        // Assert
        var rows = query.Execute();
        Assert.Single(rows);
        Assert.Equal(issued, rows[0]);
    }

    [Fact]
    public void SameRevisionWithOtherContent_IsConflict()
    {
        // Arrange
        var request = Approved();
        var projector = new IssueQueueProjector();
        var query = new IssueQueueQuery(projector);
        var image = IssueQueueProjector.Image(request.ToState(), 1);
        projector.Apply(image);
        var changed = image with { Status = "Issued" };

        // Act
        Action act = () => projector.Apply(changed);

        // Assert
        var error = Assert.Throws<InvalidDataException>(act);
        Assert.Equal("revision_conflict", error.Message);
        var rows = query.Execute();
        Assert.Single(rows);
        Assert.Equal(image, rows[0]);
    }

    [Fact]
    public void Rebuild_ReplacesQueueFromCurrentImages()
    {
        // Arrange
        var first = Approved();
        var second = Approved();
        var projector = new IssueQueueProjector();
        var query = new IssueQueueQuery(projector);
        projector.Apply(IssueQueueProjector.Image(first.ToState(), 1));
        second.ConfirmIssued(Storekeeper, Now.AddHours(1));
        var current = new[]
        {
            IssueQueueProjector.Image(first.ToState(), 1),
            IssueQueueProjector.Image(second.ToState(), 2)
        };

        // Act
        projector.Rebuild(current);

        // Assert
        var issuedRows = query.Execute("Issued");
        Assert.Equal(2, query.Execute().Count);
        Assert.Single(issuedRows);
        Assert.Equal(current[1], issuedRows[0]);
        Assert.Equal(RequestStatus.ApprovedForIssue, first.Status);
        Assert.Equal(RequestStatus.Issued, second.Status);
    }
}
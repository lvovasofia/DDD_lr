using System;
using System.IO;
using System.Linq;
using Warehouse;
using Xunit;

namespace Application.Tests.Warehouse.ReadModels;

public sealed class IssueJournalProjectionTests
{
    private static readonly DateTimeOffset Now =
        new(2025, 1, 1, 12, 0, 0, TimeSpan.Zero);

    private readonly IssueOrder order =
        new(Guid.NewGuid(), Guid.NewGuid());

    private readonly IssueJournalProjector projector = new();

    [Fact]
    public void ConfirmedIssue_UpdatesJournal()
    {
        var query = new IssueJournalQuery(projector);

        projector.Apply(IssueJournalProjector.Image(order, 1));

        order.ConfirmIssue(Now);
        var issued = IssueJournalProjector.Image(order, 2);

        projector.Apply(issued);

        Assert.Equal(Now, issued.IssuedAt);
        Assert.Equal(issued, query.Execute("Issued").Single());
        Assert.Empty(query.Execute("ReadyForIssue"));
    }

    [Fact]
    public void Journal_LagsUntilImageApplied()
    {
        var query = new IssueJournalQuery(projector);

        var ready = IssueJournalProjector.Image(order, 1);
        projector.Apply(ready);

        order.ConfirmIssue(Now);
        var issued = IssueJournalProjector.Image(order, 2);

        Assert.Equal(ready, query.Execute().Single());

        Assert.Throws<InvalidOperationException>(
            () => order.ConfirmIssue(Now));

        projector.Apply(issued);

        Assert.Equal(issued, query.Execute("Issued").Single());
    }

    [Fact]
    public void SameImageTwice_KeepsOneRow()
    {
        var image = IssueJournalProjector.Image(order, 1);

        projector.Apply(image);
        projector.Apply(image);

        Assert.Equal(image, projector.Query().Single());
    }

    [Fact]
    public void OlderRevision_IsSkipped()
    {
        var ready = IssueJournalProjector.Image(order, 1);

        order.ConfirmIssue(Now);
        var issued = IssueJournalProjector.Image(order, 2);

        projector.Apply(issued);
        projector.Apply(ready);

        Assert.Equal(issued, projector.Query().Single());
    }

    [Fact]
    public void SameRevisionWithOtherContent_IsConflict()
    {
        var image = IssueJournalProjector.Image(order, 1);
        projector.Apply(image);

        var conflict = Assert.Throws<InvalidDataException>(() =>
            projector.Apply(image with { Status = "Issued" }));

        Assert.Equal("revision_conflict", conflict.Message);
        Assert.Equal(image, projector.Query().Single());
    }

    [Fact]
    public void Rebuild_RestoresJournalFromCurrentImages()
    {
        projector.Apply(IssueJournalProjector.Image(order, 1));

        var other = new IssueOrder(
            Guid.NewGuid(), Guid.NewGuid());

        projector.Apply(IssueJournalProjector.Image(other, 1));

        order.ConfirmIssue(Now);
        var issued = IssueJournalProjector.Image(order, 2);

        projector.Rebuild(new[] { issued });

        Assert.Equal(issued, projector.Query().Single());
    }
}
using System;
using System.IO;
using System.Linq;
using Warehouse;
using Xunit;

namespace Application.Tests.Warehouse.ReadModels;

public sealed class IssueJournalProjectionTests
{
    [Fact]
    public void Projection_FollowsIssueConfirmation()
    {
        var now = new DateTimeOffset(
            2025, 1, 1, 12, 0, 0, TimeSpan.Zero);

        var order = new IssueOrder(Guid.NewGuid(), Guid.NewGuid());
        var projector = new IssueJournalProjector();
        var query = new IssueJournalQuery(projector);

        // Початковий стан
        var ready = IssueJournalProjector.Image(order, 1);
        projector.Apply(ready);

        Assert.Equal(ready, query.Execute("ReadyForIssue").Single());

        // Предметна команда та відставання читання
        order.ConfirmIssue(now);
        var issued = IssueJournalProjector.Image(order, 2);

        Assert.Equal("Issued", order.Status);
        Assert.Equal(ready, query.Execute().Single());

        // Наступна команда перевіряє агрегат
        Assert.Throws<InvalidOperationException>(
            () => order.ConfirmIssue(now));

        // Оновлення проєкції
        projector.Apply(issued);

        Assert.Equal(issued, query.Execute("Issued").Single());
        Assert.Empty(query.Execute("ReadyForIssue"));

        // Точний повтор
        projector.Apply(issued);
        Assert.Equal(issued, query.Execute().Single());

        // Старіша ревізія
        projector.Apply(ready);
        Assert.Equal(issued, query.Execute().Single());

        // Конфлікт ревізій
        var conflict = Assert.Throws<InvalidDataException>(() =>
            projector.Apply(issued with { Status = "ReadyForIssue" }));

        Assert.Equal("revision_conflict", conflict.Message);

        // Перебудова з поточного стану агрегату
        projector.Rebuild(Array.Empty<IssueJournalImage>());
        projector.Rebuild(new[]
        {
            IssueJournalProjector.Image(order, 2)
        });

        Assert.Equal(issued, query.Execute().Single());
    }
}
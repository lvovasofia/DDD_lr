using System;
using System.IO;
using Application.Infrastructure.Messaging;
using Application.Integration.Contracts;
using Xunit;

namespace Application.Tests.Integration;

public sealed class OutboxTests
{
    private static readonly DateTimeOffset FixedNow =
        new DateTimeOffset(2025, 1, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void ConfirmIssue_SavesStatusAndOutboxTogether()
    {
        var sender = new IssueSender(Guid.NewGuid(), Guid.NewGuid());

        sender.ConfirmIssue(FixedNow);

        Assert.Equal("Issued", sender.State.Status);
        Assert.NotNull(sender.State.Outbox);
        Assert.False(sender.State.Outbox!.Sent);
    }

    [Fact]
    public void FailureBeforeCommit_LeavesSenderUnchanged()
    {
        var sender = new IssueSender(Guid.NewGuid(), Guid.NewGuid());
        var before = sender.State;

        Assert.Throws<IOException>(() =>
            sender.ConfirmIssue(FixedNow, true));

        Assert.Equal(before, sender.State);
    }

    [Fact]
    public void LostAcknowledgement_KeepsOutboxUnsent_RetrySendsSameMessage()
    {
        var sender = new IssueSender(Guid.NewGuid(), Guid.NewGuid());
        var now = FixedNow;

        sender.ConfirmIssue(now);

        var original = sender.State.Outbox!;
        string? received = null;

        Assert.Throws<IOException>(() =>
            sender.Deliver((json, time) =>
            {
                received = json;
                return Receipt.Applied;
            }, now, true));

        Assert.Equal(original, sender.State.Outbox);

        sender.Deliver((json, time) =>
        {
            Assert.Equal(received, json);
            return Receipt.Duplicate;
        }, now);

        Assert.Equal(original with { Sent = true }, sender.State.Outbox);
    }

    [Fact]
    public void DeliveredMessage_IsNotSentAgain()
    {
        var sender = new IssueSender(Guid.NewGuid(), Guid.NewGuid());
        var now = FixedNow;
        sender.ConfirmIssue(now);

        int count = 0;

        Receipt Handle(string json, DateTimeOffset time)
        {
            count++;
            return Receipt.Applied;
        }

        sender.Deliver(Handle, now);
        sender.Deliver(Handle, now);

        Assert.Equal(1, count);
    }
}
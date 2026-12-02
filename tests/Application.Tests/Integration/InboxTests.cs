using System.Text.Json;
using Application.Domain.Model.Entities;
using Application.Domain.Model.ValueObjects;
using Application.Infrastructure.Messaging;
using Application.Integration.Contracts;
using Xunit;

namespace Application.Tests.Integration;

public sealed class InboxTests
{
    private static readonly DateTimeOffset Now =
        new(2026, 11, 10, 8, 0, 0, TimeSpan.Zero);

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

    private static IssueConfirmedV1 MessageFor(IssueRequest request) => new()
    {
        MessageId = Guid.NewGuid(),
        Version = 1,
        RequestId = request.Id.Value,
        StorekeeperId = Storekeeper.Value,
        Revision = 1,
        IssuedAtUtc = Now.AddHours(1),
        StateCode = "ISSUED"
    };

    private static readonly DateTimeOffset HandledAt = Now.AddHours(2);

    [Fact]
    public void NewMessage_AppliesRequestAndInboxTogether()
    {
        // Arrange
        var request = Approved();
        var receiver = new IssueReceiver(request);
        var message = MessageFor(request);

        // Act
        var receipt = receiver.Handle(JsonSerializer.Serialize(message), HandledAt);

        // Assert
        Assert.Equal(Receipt.Applied, receipt);
        Assert.Equal(RequestStatus.Issued, receiver.State.Request.Status);
        Assert.True(receiver.State.Inbox.ContainsKey(message.MessageId));
        Assert.Equal(1, receiver.State.AppliedCount);
    }

    [Fact]
    public void SameMessageTwice_AppliesOnce()
    {
        // Arrange
        var request = Approved();
        var receiver = new IssueReceiver(request);
        var json = JsonSerializer.Serialize(MessageFor(request));

        // Act
        var first = receiver.Handle(json, HandledAt);
        var second = receiver.Handle(json, HandledAt);

        // Assert
        Assert.Equal(Receipt.Applied, first);
        Assert.Equal(Receipt.Duplicate, second);
        Assert.Equal(1, receiver.State.AppliedCount);
        Assert.Single(receiver.State.Inbox);
    }

    [Fact]
    public void FailureBeforeCommit_LeavesRequestAndInboxUnchanged()
    {
        // Arrange
        var request = Approved();
        var receiver = new IssueReceiver(request);
        var json = JsonSerializer.Serialize(MessageFor(request));

        // Act
        Action act = () => receiver.Handle(json, HandledAt, failBeforeCommit: true);

        // Assert
        Assert.Throws<IOException>(act);
        Assert.Equal(RequestStatus.ApprovedForIssue, receiver.State.Request.Status);
        Assert.Null(receiver.State.Request.Handover);
        Assert.Empty(receiver.State.Inbox);
        Assert.Equal(0, receiver.State.AppliedCount);
    }

    [Fact]
    public void ChangedPayload_DoesNotChangeReceiverState()
    {
        // Arrange
        var request = Approved();
        var receiver = new IssueReceiver(request);
        var message = MessageFor(request);
        receiver.Handle(JsonSerializer.Serialize(message), HandledAt);
        var before = receiver.State;
        var changed = message with { StorekeeperId = Guid.NewGuid() };

        // Act
        Action act = () => receiver.Handle(JsonSerializer.Serialize(changed), HandledAt);

        // Assert
        Assert.Throws<InvalidDataException>(act);
        var after = receiver.State;
        Assert.Equal(before.Request, after.Request);
        Assert.Equal(before.AppliedCount, after.AppliedCount);
        Assert.Equal(before.Inbox[message.MessageId], after.Inbox[message.MessageId]);
        Assert.Equal(before.Revisions.Count, after.Revisions.Count);
    }

    [Fact]
    public void NotApprovedRequest_IsRefused_InboxStaysEmpty()
    {
        // Arrange
        var request = Submitted();
        var receiver = new IssueReceiver(request);
        var json = JsonSerializer.Serialize(MessageFor(request));

        // Act
        Action act = () => receiver.Handle(json, HandledAt);

        // Assert
        Assert.Throws<InvalidOperationException>(act);
        Assert.Equal(RequestStatus.Submitted, receiver.State.Request.Status);
        Assert.Empty(receiver.State.Inbox);
        Assert.Equal(0, receiver.State.AppliedCount);
    }
}
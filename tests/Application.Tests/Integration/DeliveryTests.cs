using Application.Domain.Model.Entities;
using Application.Domain.Model.ValueObjects;
using Application.Infrastructure.Messaging;
using Xunit;

namespace Application.Tests.Integration;

public sealed class DeliveryTests
{
    private static readonly DateTimeOffset Now =
        new(2026, 11, 10, 8, 0, 0, TimeSpan.Zero);

    private static readonly DateTimeOffset IssuedAt = Now.AddHours(1);

    private static readonly StorekeeperId Storekeeper = new(Guid.NewGuid());

    private static IssueRequest Approved()
    {
        var r = IssueRequest.CreateDraft(
            new UsagePeriod(Now.AddHours(1), Now.AddDays(2)),
            new ExecutorId(Guid.NewGuid()));
        r.AddItem(new ToolId(Guid.NewGuid()));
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
    public void IssueConfirmed_Delivered_AppliesOnceAndMarksSent()
    {
        var request = Approved();
        var receiver = new IssueReceiver(request);
        var sender = new IssueSender(request.Id.Value, Storekeeper.Value);

        sender.ConfirmIssue(IssuedAt);
        sender.Deliver((json, now) => receiver.Handle(json, now), IssuedAt);

        Assert.True(sender.State.Outbox!.Sent);
        Assert.Equal(1, receiver.State.AppliedCount);
        Assert.True(receiver.State.Inbox.ContainsKey(sender.State.Outbox.MessageId));
        Assert.Equal(RequestStatus.Issued, receiver.State.Request.Status);
    }

    [Fact]
    public void IssueConfirmed_DeliveredTwice_AppliesOnce()
    {
        var request = Approved();
        var receiver = new IssueReceiver(request);
        var sender = new IssueSender(request.Id.Value, Storekeeper.Value);

        sender.ConfirmIssue(IssuedAt);

        Assert.Throws<IOException>(() =>
            sender.Deliver((json, now) => receiver.Handle(json, now), IssuedAt, loseAcknowledgement: true));

        Assert.Equal(1, receiver.State.AppliedCount);
        Assert.False(sender.State.Outbox!.Sent);

        sender.Deliver((json, now) => receiver.Handle(json, now), IssuedAt);

        Assert.Equal(1, receiver.State.AppliedCount);
        Assert.Single(receiver.State.Inbox);
        Assert.True(sender.State.Outbox!.Sent);
        Assert.Equal(RequestStatus.Issued, receiver.State.Request.Status);
    }
}
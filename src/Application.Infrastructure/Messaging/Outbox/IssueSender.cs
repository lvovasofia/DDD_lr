
using System;
using System.IO;
using Application.Integration.Contracts;
using Application.Integration.Validation;
using Warehouse;

namespace Application.Infrastructure.Messaging;

public sealed record OutboxItem(
    Guid MessageId,
    string Json,
    bool Sent);

public sealed record SenderState(
    Guid RequestId,
    string Status,
    OutboxItem? Outbox);

public sealed class IssueSender
{
    private readonly Guid _storekeeperId;

    public SenderState State { get; private set; }

    public IssueSender(Guid requestId, Guid storekeeperId)
    {
        _storekeeperId = storekeeperId;

        State = new SenderState(
            requestId,
            "ReadyForIssue",
            null);
    }

    public void ConfirmIssue(
        DateTimeOffset now,
        bool failBeforeCommit = false)
    {
        if (State.Status != "ReadyForIssue" ||
            State.Outbox is not null)
        {
            throw new InvalidOperationException("invalid_issue");
        }

        var order = new IssueOrder(
            State.RequestId,
            _storekeeperId);

        order.ConfirmIssue(now);

        var message = IssueConfirmedContract.Parse(
            order.PendingJson(), now);

        var next = new SenderState(
            State.RequestId,
            order.Status,
            new OutboxItem(
                message.MessageId,
                IssueConfirmedContract.Canonical(message),
                false));

        if (failBeforeCommit)
        {
            throw new IOException("simulated_failure");
        }

        State = next;
    }

    public void Deliver(
        Func<string, DateTimeOffset, Receipt> handle,
        DateTimeOffset now,
        bool loseAcknowledgement = false)
    {
        var item = State.Outbox
            ?? throw new InvalidOperationException("no_message");

        if (item.Sent)
            return;

        var receipt = handle(item.Json, now);

        if (receipt != Receipt.Applied &&
            receipt != Receipt.Duplicate)
        {
            throw new InvalidOperationException("invalid_receipt");
        }

        if (loseAcknowledgement)
        {
            throw new IOException("acknowledgement_lost");
        }

        State = State with
        {
            Outbox = item with { Sent = true }
        };
    }
}

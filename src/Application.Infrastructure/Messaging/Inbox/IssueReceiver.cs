using Application.Domain.Model.Entities;
using Application.Integration.Contracts;
using Application.Integration.Translation;
using Application.Integration.Validation;

namespace Application.Infrastructure.Messaging;

public sealed record ReceiverState(
    IssueRequestState Request,
    Dictionary<Guid, string> Inbox,
    Dictionary<(Guid RequestId, long Revision), string> Revisions,
    int AppliedCount);

public sealed class IssueReceiver
{
    private ReceiverState _state;

    public IssueReceiver(IssueRequest initial)
    {
        _state = new ReceiverState(initial.ToState(), new(), new(), 0);
    }

    public ReceiverState State => _state with
    {
        Inbox = new Dictionary<Guid, string>(_state.Inbox),
        Revisions = new Dictionary<(Guid RequestId, long Revision), string>(_state.Revisions)
    };

    public Receipt Handle(string json, DateTimeOffset now, bool failBeforeCommit = false)
    {
        var message = IssueConfirmedContract.Parse(json, now);
        var canonical = IssueConfirmedContract.Canonical(message);

        if (_state.Inbox.TryGetValue(message.MessageId, out var previous))
        {
            if (previous == canonical)
                return Receipt.Duplicate;

            throw new InvalidDataException("message_conflict");
        }

        var key = (message.RequestId, message.Revision);
        if (_state.Revisions.ContainsKey(key))
            throw new InvalidDataException("revision_conflict");

        long last = 0;
        foreach (var k in _state.Revisions.Keys)
        {
            if (k.RequestId == message.RequestId && k.Revision > last)
                last = k.Revision;
        }

        if (message.Revision != last + 1)
            throw new InvalidDataException("revision_gap_or_stale");

        if (_state.Request.Id.Value != message.RequestId)
            throw new InvalidDataException("wrong_request");

        var request = IssueRequest.Restore(_state.Request);
        var fact = IssueConfirmedTranslator.ToLocal(message);
        request.ConfirmIssued(fact.Storekeeper, fact.IssuedAt);

        var inbox = new Dictionary<Guid, string>(_state.Inbox)
        {
            [message.MessageId] = canonical
        };
        var revisions = new Dictionary<(Guid RequestId, long Revision), string>(_state.Revisions)
        {
            [key] = canonical
        };
        var next = new ReceiverState(request.ToState(), inbox, revisions, _state.AppliedCount + 1);

        if (failBeforeCommit)
            throw new IOException("simulated_failure");

        _state = next;
        return Receipt.Applied;
    }
}
using System;

namespace Warehouse;

public sealed record IssueJournalImage(
    Guid RequestId,
    long Revision,
    string Status,
    Guid StorekeeperId,
    DateTimeOffset? IssuedAt);
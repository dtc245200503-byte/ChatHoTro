using Contracts;

namespace HistoryWorker.Data;

public sealed class ConversationHistory
{
    public Guid ConversationId { get; set; }
    public string? OrderCode { get; set; }
    public string? Subject { get; set; }
    public ConversationStatus Status { get; set; }
    public int MessageCount { get; set; }
    public string? LastMessage { get; set; }
    public DateTimeOffset? LastMessageAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public DateTimeOffset? ClosedAt { get; set; }
}

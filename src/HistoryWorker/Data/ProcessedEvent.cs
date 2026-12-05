namespace HistoryWorker.Data;

public sealed class ProcessedEvent
{
    public Guid EventId { get; set; }
    public required string EventType { get; set; }
    public DateTimeOffset ProcessedAt { get; set; }
}

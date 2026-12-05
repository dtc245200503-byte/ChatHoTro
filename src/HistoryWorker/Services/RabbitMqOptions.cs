namespace HistoryWorker.Services;

public sealed class RabbitMqOptions
{
    public const string SectionName = "RabbitMQ";

    public string HostName { get; set; } = "localhost";
    public int Port { get; set; } = 5672;
    public string UserName { get; set; } = "guest";
    public string Password { get; set; } = "guest";
    public string ExchangeName { get; set; } = "chathotro.events";
    public string QueueName { get; set; } = "chathotro.history";
    public string MessageSentRoutingKey { get; set; } = "message.sent";
    public string ConversationClosedRoutingKey { get; set; } = "conversation.closed";
}

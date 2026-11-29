using Contracts;

namespace ChatApi.Services;

public interface IRabbitMqPublisher
{
    Task<bool> PublishAsync(MessageSentEvent messageEvent, CancellationToken cancellationToken);

    Task<bool> PublishAsync(ConversationClosedEvent closedEvent, CancellationToken cancellationToken);
}

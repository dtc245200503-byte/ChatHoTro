using System.Data;
using System.Text.Json;
using Contracts;
using HistoryWorker.Data;
using Microsoft.EntityFrameworkCore;

namespace HistoryWorker.Services;

public sealed class HistoryEventProcessor(IDbContextFactory<HistoryDbContext> dbContextFactory)
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public async Task<bool> ProcessAsync(
        string routingKey,
        ReadOnlyMemory<byte> body,
        RabbitMqOptions options,
        CancellationToken cancellationToken)
    {
        if (routingKey == options.MessageSentRoutingKey)
        {
            var messageEvent = JsonSerializer.Deserialize<MessageSentEvent>(body.Span, JsonOptions);
            if (messageEvent is null)
            {
                throw new InvalidDataException("MessageSentEvent payload is empty.");
            }

            Validate(messageEvent);
            return await StoreMessageAsync(messageEvent, routingKey, cancellationToken);
        }

        if (routingKey == options.ConversationClosedRoutingKey)
        {
            var closedEvent = JsonSerializer.Deserialize<ConversationClosedEvent>(body.Span, JsonOptions);
            if (closedEvent is null)
            {
                throw new InvalidDataException("ConversationClosedEvent payload is empty.");
            }

            Validate(closedEvent);
            return await StoreClosedAsync(closedEvent, routingKey, cancellationToken);
        }

        throw new InvalidDataException($"Unsupported RabbitMQ routing key '{routingKey}'.");
    }

    private async Task<bool> StoreMessageAsync(
        MessageSentEvent messageEvent,
        string eventType,
        CancellationToken cancellationToken)
    {
        await using var strategyContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        var strategy = strategyContext.Database.CreateExecutionStrategy();

        return await strategy.ExecuteAsync(async () =>
        {
            await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
            await using var transaction = await dbContext.Database.BeginTransactionAsync(
                IsolationLevel.Serializable,
                cancellationToken);

            if (await dbContext.ProcessedEvents.AnyAsync(
                    processedEvent => processedEvent.EventId == messageEvent.EventId,
                    cancellationToken))
            {
                await transaction.CommitAsync(cancellationToken);
                return false;
            }

            var history = await dbContext.ConversationHistories
                .SingleOrDefaultAsync(
                    item => item.ConversationId == messageEvent.ConversationId,
                    cancellationToken);
            if (history is null)
            {
                history = new ConversationHistory
                {
                    ConversationId = messageEvent.ConversationId,
                    Status = messageEvent.SenderRole == ParticipantRole.Agent
                        ? ConversationStatus.Active
                        : ConversationStatus.Waiting,
                    MessageCount = 0,
                    CreatedAt = messageEvent.SentAt,
                    UpdatedAt = messageEvent.SentAt
                };
                dbContext.ConversationHistories.Add(history);
            }

            history.MessageCount++;
            if (history.Status == ConversationStatus.Waiting
                && messageEvent.SenderRole == ParticipantRole.Agent)
            {
                history.Status = ConversationStatus.Active;
            }

            if (messageEvent.SentAt < history.CreatedAt)
            {
                history.CreatedAt = messageEvent.SentAt;
            }

            if (history.LastMessageAt is null || messageEvent.SentAt >= history.LastMessageAt.Value)
            {
                history.LastMessage = messageEvent.Content;
                history.LastMessageAt = messageEvent.SentAt;
            }

            if (messageEvent.SentAt > history.UpdatedAt)
            {
                history.UpdatedAt = messageEvent.SentAt;
            }

            dbContext.ProcessedEvents.Add(new ProcessedEvent
            {
                EventId = messageEvent.EventId,
                EventType = eventType,
                ProcessedAt = DateTimeOffset.UtcNow
            });

            await dbContext.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return true;
        });
    }

    private async Task<bool> StoreClosedAsync(
        ConversationClosedEvent closedEvent,
        string eventType,
        CancellationToken cancellationToken)
    {
        await using var strategyContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        var strategy = strategyContext.Database.CreateExecutionStrategy();

        return await strategy.ExecuteAsync(async () =>
        {
            await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
            await using var transaction = await dbContext.Database.BeginTransactionAsync(
                IsolationLevel.Serializable,
                cancellationToken);

            if (await dbContext.ProcessedEvents.AnyAsync(
                    processedEvent => processedEvent.EventId == closedEvent.EventId,
                    cancellationToken))
            {
                await transaction.CommitAsync(cancellationToken);
                return false;
            }

            var history = await dbContext.ConversationHistories
                .SingleOrDefaultAsync(
                    item => item.ConversationId == closedEvent.ConversationId,
                    cancellationToken);
            if (history is null)
            {
                history = new ConversationHistory
                {
                    ConversationId = closedEvent.ConversationId,
                    Status = ConversationStatus.Closed,
                    MessageCount = 0,
                    CreatedAt = closedEvent.ClosedAt,
                    UpdatedAt = closedEvent.ClosedAt,
                    ClosedAt = closedEvent.ClosedAt
                };
                dbContext.ConversationHistories.Add(history);
            }
            else
            {
                history.Status = ConversationStatus.Closed;
                history.ClosedAt ??= closedEvent.ClosedAt;
                if (closedEvent.ClosedAt > history.UpdatedAt)
                {
                    history.UpdatedAt = closedEvent.ClosedAt;
                }
            }

            dbContext.ProcessedEvents.Add(new ProcessedEvent
            {
                EventId = closedEvent.EventId,
                EventType = eventType,
                ProcessedAt = DateTimeOffset.UtcNow
            });

            await dbContext.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return true;
        });
    }

    private static void Validate(MessageSentEvent messageEvent)
    {
        if (messageEvent.EventId == Guid.Empty
            || messageEvent.MessageId == Guid.Empty
            || messageEvent.ConversationId == Guid.Empty
            || messageEvent.SenderId == Guid.Empty
            || string.IsNullOrWhiteSpace(messageEvent.SenderName)
            || messageEvent.SenderName.Length > 200
            || string.IsNullOrWhiteSpace(messageEvent.Content)
            || messageEvent.Content.Length > 4000
            || !Enum.IsDefined(messageEvent.SenderRole)
            || messageEvent.SentAt == default)
        {
            throw new InvalidDataException("MessageSentEvent payload contains invalid or missing fields.");
        }
    }

    private static void Validate(ConversationClosedEvent closedEvent)
    {
        if (closedEvent.EventId == Guid.Empty
            || closedEvent.ConversationId == Guid.Empty
            || closedEvent.Status != ConversationStatus.Closed
            || closedEvent.ClosedAt == default)
        {
            throw new InvalidDataException("ConversationClosedEvent payload contains invalid or missing fields.");
        }
    }
}

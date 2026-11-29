using ChatApi.Data;
using ChatApi.Data.Entities;
using ChatApi.Services;
using Contracts;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace ChatApi.Hubs;

public sealed class ChatHub(
    IServiceScopeFactory scopeFactory,
    IConversationService conversationService,
    IRabbitMqPublisher rabbitMqPublisher,
    ILogger<ChatHub> logger) : Hub
{
    private const int MaxMessageLength = 4000;

    public static string GetGroupName(Guid conversationId) => $"conversation-{conversationId}";

    public async Task<ParticipantDto> JoinConversation(
        Guid conversationId,
        string participantName,
        ParticipantRole role)
    {
        participantName = participantName?.Trim() ?? string.Empty;
        if (conversationId == Guid.Empty)
        {
            throw new HubException("A valid conversation ID is required.");
        }

        if (string.IsNullOrWhiteSpace(participantName) || participantName.Length > 200)
        {
            throw new HubException("Participant name is required and must be at most 200 characters.");
        }

        if (!Enum.IsDefined(role))
        {
            throw new HubException("Participant role must be Customer or Agent.");
        }

        var externalId = Context.UserIdentifier ?? Context.ConnectionId;
        ParticipantDto participantDto;
        ConversationDto conversationDto;
        var participantAdded = false;
        var conversationActivated = false;

        await using (var scope = scopeFactory.CreateAsyncScope())
        {
            var dbContext = scope.ServiceProvider.GetRequiredService<ChatDbContext>();
            var conversation = await dbContext.Conversations
                .Include(item => item.Participants)
                .SingleOrDefaultAsync(item => item.Id == conversationId, Context.ConnectionAborted);

            if (conversation is null)
            {
                throw new HubException("Conversation was not found.");
            }

            if (conversation.Status == ConversationStatus.Closed)
            {
                throw new HubException("Cannot join a closed conversation.");
            }

            var participant = conversation.Participants
                .SingleOrDefault(item => item.ExternalId == externalId && item.Role == role);

            if (participant is null)
            {
                participant = new ParticipantEntity
                {
                    Id = Guid.NewGuid(),
                    ConversationId = conversationId,
                    ExternalId = externalId,
                    Name = participantName,
                    Role = role,
                    JoinedAt = DateTimeOffset.UtcNow
                };
                conversation.Participants.Add(participant);
                participantAdded = true;
            }
            else if (!string.Equals(participant.Name, participantName, StringComparison.Ordinal))
            {
                participant.Name = participantName;
            }

            if (role == ParticipantRole.Agent && conversation.Status == ConversationStatus.Waiting)
            {
                conversation.Status = ConversationStatus.Active;
                conversationActivated = true;
            }

            await dbContext.SaveChangesAsync(Context.ConnectionAborted);
            participantDto = ToDto(participant);
            conversationDto = ToDto(conversation);
        }

        var groupName = GetGroupName(conversationId);
        await Groups.AddToGroupAsync(Context.ConnectionId, groupName, Context.ConnectionAborted);
        Context.Items[GetParticipantContextKey(conversationId)] = participantDto.Id;

        if (participantAdded)
        {
            await Clients.Group(groupName).SendAsync(
                "ParticipantJoined",
                participantDto,
                Context.ConnectionAborted);
        }

        if (conversationActivated)
        {
            await Clients.Group(groupName).SendAsync(
                "ConversationUpdated",
                conversationDto,
                Context.ConnectionAborted);
        }

        logger.LogInformation(
            "Participant {ParticipantId} ({Role}) joined conversation {ConversationId}; activated: {Activated}",
            participantDto.Id,
            role,
            conversationId,
            conversationActivated);
        return participantDto;
    }

    public async Task SendMessage(
        Guid conversationId,
        string senderName,
        ParticipantRole senderRole,
        string content)
    {
        senderName = senderName?.Trim() ?? string.Empty;
        content = content?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(senderName) || senderName.Length > 200)
        {
            throw new HubException("Sender name is required and must be at most 200 characters.");
        }

        if (string.IsNullOrWhiteSpace(content) || content.Length > MaxMessageLength)
        {
            throw new HubException($"Message content is required and must be at most {MaxMessageLength} characters.");
        }

        if (!Enum.IsDefined(senderRole))
        {
            throw new HubException("Sender role must be Customer or Agent.");
        }

        if (!Context.Items.TryGetValue(GetParticipantContextKey(conversationId), out var participantValue)
            || participantValue is not Guid participantId)
        {
            throw new HubException("Join the conversation before sending messages.");
        }

        MessageDto messageDto;
        await using (var scope = scopeFactory.CreateAsyncScope())
        {
            var dbContext = scope.ServiceProvider.GetRequiredService<ChatDbContext>();
            var conversation = await dbContext.Conversations
                .SingleOrDefaultAsync(item => item.Id == conversationId, Context.ConnectionAborted);
            if (conversation is null)
            {
                throw new HubException("Conversation was not found.");
            }

            if (conversation.Status == ConversationStatus.Closed)
            {
                throw new HubException("Cannot send a message to a closed conversation.");
            }

            var participant = await dbContext.Participants
                .SingleOrDefaultAsync(
                    item => item.Id == participantId && item.ConversationId == conversationId,
                    Context.ConnectionAborted);
            if (participant is null || participant.Role != senderRole)
            {
                throw new HubException("The joined participant does not match the provided sender role.");
            }

            if (!string.Equals(participant.Name, senderName, StringComparison.Ordinal))
            {
                throw new HubException("The sender name does not match the joined participant.");
            }

            var message = new MessageEntity
            {
                Id = Guid.NewGuid(),
                ConversationId = conversationId,
                ParticipantId = participant.Id,
                Content = content,
                SentAt = DateTimeOffset.UtcNow,
                Participant = participant
            };
            dbContext.Messages.Add(message);
            await dbContext.SaveChangesAsync(Context.ConnectionAborted);

            messageDto = new MessageDto(
                message.Id,
                conversationId,
                participant.Id,
                participant.Name,
                participant.Role,
                message.Content,
                message.SentAt);
        }

        await Clients.Group(GetGroupName(conversationId)).SendAsync(
            "ReceiveMessage",
            messageDto,
            Context.ConnectionAborted);
        logger.LogInformation(
            "Persisted and broadcast message {MessageId} in conversation {ConversationId} from {SenderRole} {SenderName}",
            messageDto.Id,
            conversationId,
            senderRole,
            senderName);

        var messageEvent = new MessageSentEvent(
            Guid.NewGuid(),
            messageDto.Id,
            messageDto.ConversationId,
            messageDto.ParticipantId,
            messageDto.ParticipantName,
            messageDto.ParticipantRole,
            messageDto.Content,
            messageDto.SentAt);
        await rabbitMqPublisher.PublishAsync(messageEvent, Context.ConnectionAborted);
    }

    public async Task CloseConversation(Guid conversationId)
    {
        var actorId = Context.Items.TryGetValue(GetParticipantContextKey(conversationId), out var participantValue)
            && participantValue is Guid participantId
                ? participantId
                : (Guid?)null;
        if (actorId is null)
        {
            throw new HubException("Join the conversation before closing it.");
        }

        var result = await conversationService.CloseAsync(conversationId, Context.ConnectionAborted);
        if (result is null)
        {
            throw new HubException("Conversation was not found.");
        }

        if (!result.NewlyClosed)
        {
            return;
        }

        await Clients.Group(GetGroupName(conversationId)).SendAsync(
            "ConversationClosed",
            result.Conversation,
            Context.ConnectionAborted);

        var closedEvent = new ConversationClosedEvent(
            Guid.NewGuid(),
            conversationId,
            ConversationStatus.Closed,
            ClosedByParticipantId: actorId,
            ClosedByParticipantName: result.Conversation.Participants
                .SingleOrDefault(participant => participant.Id == actorId.Value)?.Name,
            ClosedAt: result.Conversation.ClosedAt!.Value);
        await rabbitMqPublisher.PublishAsync(closedEvent, Context.ConnectionAborted);

        logger.LogInformation("Conversation {ConversationId} was closed through SignalR", conversationId);
    }

    private static string GetParticipantContextKey(Guid conversationId) =>
        $"participant:{conversationId}";

    private static ParticipantDto ToDto(ParticipantEntity participant) =>
        new(
            participant.Id,
            participant.ConversationId,
            participant.ExternalId,
            participant.Name,
            participant.Role,
            participant.JoinedAt);

    private static ConversationDto ToDto(ConversationEntity conversation) =>
        new(
            conversation.Id,
            conversation.Status,
            conversation.CreatedAt,
            conversation.ClosedAt,
            conversation.Participants
                .OrderBy(item => item.JoinedAt)
                .Select(ToDto)
                .ToArray(),
            conversation.OrderCode,
            conversation.Subject);
}

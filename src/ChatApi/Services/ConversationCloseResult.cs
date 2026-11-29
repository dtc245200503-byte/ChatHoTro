using Contracts;

namespace ChatApi.Services;

public sealed record ConversationCloseResult(ConversationDto Conversation, bool NewlyClosed);

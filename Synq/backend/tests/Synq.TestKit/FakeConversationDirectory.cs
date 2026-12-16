using System.Collections.Concurrent;
using Synq.Common.Http;

namespace Synq.TestKit;

/// <summary>Messaging pokalbių katalogas testuose: ką atsakyti, kas ko klausė, ar Messaging „nepasiekiamas“.</summary>
public sealed class FakeConversationDirectory : IConversationDirectory
{
    public ConcurrentDictionary<Guid, ConversationInfo> Conversations { get; } = new();
    public ConcurrentBag<(Guid Conversation, Guid AskedBy)> Calls { get; } = [];
    public bool Unavailable { get; set; }

    public Task<ConversationInfo?> GetAsync(Guid conversationId, Guid askingUserId, CancellationToken ct)
    {
        Calls.Add((conversationId, askingUserId));
        if (Unavailable)
            throw new HttpRequestException("messaging down");
        return Task.FromResult(Conversations.GetValueOrDefault(conversationId));
    }
}

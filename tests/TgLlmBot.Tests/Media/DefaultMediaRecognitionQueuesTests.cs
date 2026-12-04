using Microsoft.Extensions.Logging.Abstractions;
using TgLlmBot.DataAccess.Models;
using TgLlmBot.Services.Media;

namespace TgLlmBot.Tests.Media;

public class DefaultMediaRecognitionQueuesTests
{
    [Fact]
    public void TryEnqueue_ReturnsFalseWhenQueueIsFull()
    {
        var queues = CreateQueues(capacity: 2);

        Assert.True(queues.TryEnqueue(1, Job(1)));
        Assert.True(queues.TryEnqueue(1, Job(2)));
        // Переполненная очередь честно отказывает, а не делает вид, что задание принято
        Assert.False(queues.TryEnqueue(1, Job(3)));

        Assert.True(queues.Readers[1].TryRead(out var first));
        Assert.Equal(1, first.MessageId);
        // Место освободилось - задание снова принимается
        Assert.True(queues.TryEnqueue(1, Job(4)));
        Assert.True(queues.Readers[1].TryRead(out var second));
        Assert.True(queues.Readers[1].TryRead(out var third));
        Assert.Equal(2, second.MessageId);
        Assert.Equal(4, third.MessageId);
        Assert.False(queues.Readers[1].TryRead(out _));
    }

    [Fact]
    public void TryEnqueue_ReturnsFalseForUnknownChatAndAfterComplete()
    {
        var queues = CreateQueues(capacity: 2);

        Assert.False(queues.TryEnqueue(2, Job(1)));

        queues.Complete();
        Assert.False(queues.TryEnqueue(1, Job(1)));
    }

    private static DefaultMediaRecognitionQueues CreateQueues(int capacity)
    {
        return new(
            new DefaultMediaRecognitionQueuesOptions(new HashSet<long> { 1 }, capacity),
            NullLogger<DefaultMediaRecognitionQueues>.Instance);
    }

    private static MediaRecognitionJob Job(int messageId)
    {
        return new(new DbChatMessage
        {
            Id = Guid.NewGuid(),
            ChatId = 1,
            MessageId = messageId
        });
    }
}

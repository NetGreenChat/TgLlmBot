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

    [Fact]
    public void TryEnqueue_DoesNotQueueCopyOfJobThatIsStillWaiting()
    {
        var queues = CreateQueues(capacity: 10);
        var message = Message(1);

        Assert.True(queues.TryEnqueue(1, new(message)));
        // Подчистка нашла то же сообщение, пока задание ждёт: копия не ставится, но сообщение
        // в очереди - ответ true
        Assert.True(queues.TryEnqueue(1, new(message)));

        Assert.True(queues.Readers[1].TryRead(out var job));
        Assert.False(queues.Readers[1].TryRead(out _));
        // Задание взято в работу, но ещё не разобрано - копия по-прежнему не нужна
        Assert.True(queues.TryEnqueue(1, new(message)));
        Assert.False(queues.Readers[1].TryRead(out _));

        // Разобрано - и сообщение снова можно ставить
        job.MarkHandled();
        Assert.True(queues.TryEnqueue(1, new(message)));
        Assert.True(queues.Readers[1].TryRead(out _));
    }

    [Fact]
    public void TryEnqueue_DoesNotKeepMarkOfJobThatDidNotFit()
    {
        var queues = CreateQueues(capacity: 1);
        var first = Message(1);
        var second = Message(2);

        Assert.True(queues.TryEnqueue(1, new(first)));
        Assert.False(queues.TryEnqueue(1, new(second)));

        // Место освободилось: не вставшее раньше сообщение ставится, а не считается стоящим в очереди
        Assert.True(queues.Readers[1].TryRead(out _));
        Assert.True(queues.TryEnqueue(1, new(second)));
        Assert.True(queues.Readers[1].TryRead(out var job));
        Assert.Equal(second.Id, job.StoredMessageId);
    }

    [Fact]
    public void MarkHandled_ReleasesOnlyTheMarkSetForThatJob()
    {
        var queues = CreateQueues(capacity: 10);
        var message = Message(1);
        Assert.True(queues.TryEnqueue(1, new(message)));
        Assert.True(queues.Readers[1].TryRead(out var handled));
        handled.MarkHandled();

        // Новое задание по тому же сообщению: повторный MarkHandled старого его отметку не снимает
        Assert.True(queues.TryEnqueue(1, new(message)));
        handled.MarkHandled();
        Assert.True(queues.TryEnqueue(1, new(message)));
        Assert.True(queues.Readers[1].TryRead(out _));
        Assert.False(queues.Readers[1].TryRead(out _));
    }

    private static DefaultMediaRecognitionQueues CreateQueues(int capacity)
    {
        return new(
            new DefaultMediaRecognitionQueuesOptions(new HashSet<long> { 1 }, capacity),
            NullLogger<DefaultMediaRecognitionQueues>.Instance);
    }

    private static MediaRecognitionJob Job(int messageId)
    {
        return new(Message(messageId));
    }

    private static DbChatMessage Message(int messageId)
    {
        return new()
        {
            Id = Guid.NewGuid(),
            ChatId = 1,
            MessageId = messageId
        };
    }
}

using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Telegram.Bot;
using TgLlmBot.Services.Media;

namespace TgLlmBot.Tests.Media;

public class DefaultTelegramMediaDownloaderTests
{
    private const string Token = "123456:TEST-token_for-unit-tests";

    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0, 0x10, (byte) 'J', (byte) 'F', (byte) 'I', (byte) 'F', 0, 1, 1, 0xFF, 0xD9];

    [Fact]
    public async Task DownloadAsync_ReturnsFileOfDeclaredSize()
    {
        using var api = new FakeBotApi(GetFileOk(Jpeg.Length), _ => Content(Jpeg));

        var result = await api.CreateDownloader().DownloadAsync("file", TestContext.Current.CancellationToken);

        Assert.False(result.IsFailed);
        Assert.Equal(Jpeg, result.Value.Content);
        Assert.Equal(MediaFormat.Jpeg, result.Value.Format);
    }

    [Fact]
    public async Task DownloadAsync_ReturnsWhatArrivedWhenFileIsShorterThanDeclared()
    {
        using var api = new FakeBotApi(GetFileOk(Jpeg.Length + 100), _ => Content(Jpeg));

        var result = await api.CreateDownloader().DownloadAsync("file", TestContext.Current.CancellationToken);

        Assert.False(result.IsFailed);
        Assert.Equal(Jpeg, result.Value.Content);
    }

    [Fact]
    public async Task DownloadAsync_DoesNotDownloadFileLargerThanBotApiServes()
    {
        using var api = new FakeBotApi(GetFileOk(TelegramFileLimits.MaxDownloadBytes + 1), _ => Content(Jpeg));

        var result = await api.CreateDownloader().DownloadAsync("file", TestContext.Current.CancellationToken);

        Assert.True(result.IsFailed);
        Assert.False(result.IsTransientFailure);
        Assert.Equal(0, api.Downloads);
    }

    [Fact]
    public async Task DownloadAsync_RejectsFileLongerThanDeclared()
    {
        using var api = new FakeBotApi(GetFileOk(4), _ => Content(Jpeg));

        var result = await api.CreateDownloader().DownloadAsync("file", TestContext.Current.CancellationToken);

        Assert.True(result.IsFailed);
        Assert.False(result.IsTransientFailure);
    }

    [Theory]
    [InlineData(400, false)]
    [InlineData(429, true)]
    [InlineData(500, true)]
    [InlineData(502, true)]
    public async Task DownloadAsync_ClassifiesBotApiErrors(int errorCode, bool expectedTransient)
    {
        using var api = new FakeBotApi(
            _ => Json((HttpStatusCode) errorCode, $$$"""{"ok":false,"error_code":{{{errorCode.ToString(CultureInfo.InvariantCulture)}}},"description":"Bad Request: file is too big","parameters":{"retry_after":3600}}"""),
            _ => Content(Jpeg));

        var result = await api.CreateDownloader().DownloadAsync("file", TestContext.Current.CancellationToken);

        Assert.True(result.IsFailed);
        Assert.Equal(expectedTransient, result.IsTransientFailure);
    }

    [Fact]
    public async Task DownloadAsync_TreatsNetworkFailureAsTransient()
    {
        using var api = new FakeBotApi(static _ => throw new HttpRequestException("Connection refused"), _ => Content(Jpeg));

        var result = await api.CreateDownloader().DownloadAsync("file", TestContext.Current.CancellationToken);

        Assert.True(result.IsFailed);
        Assert.True(result.IsTransientFailure);
    }

    [Theory]
    [MemberData(nameof(BrokenTransfers))]
    public async Task DownloadAsync_TreatsConnectionBrokenMidBodyAsTransient(string kind)
    {
        // Заголовки 200 уже пришли, а тело оборвалось: Telegram.Bot заворачивает это в
        // RequestException с кодом 200 - но это сеть, а не отказ Telegram отдавать файл
        using var api = new FakeBotApi(GetFileOk(200_000), _ => Content(new BrokenStream(Jpeg, CreateTransferError(kind))));

        var result = await api.CreateDownloader().DownloadAsync("file", TestContext.Current.CancellationToken);

        Assert.True(result.IsFailed);
        Assert.True(result.IsTransientFailure);
    }

    [Fact]
    public async Task DownloadAsync_TreatsMalformedBotApiResponseAsPermanent()
    {
        // 200 с чем-то, что не разбирается как ответ Bot API, - не сеть: повтор даст то же самое
        using var api = new FakeBotApi(_ => Json(HttpStatusCode.OK, """{"ok":tru"""), _ => Content(Jpeg));

        var result = await api.CreateDownloader().DownloadAsync("file", TestContext.Current.CancellationToken);

        Assert.True(result.IsFailed);
        Assert.False(result.IsTransientFailure);
    }

    [Fact]
    public async Task DownloadAsync_GivesUpOnStalledBodyAfterTimeout()
    {
        // Заголовки пришли, а тело встало: таймаут HttpClient кончился на заголовках, и без
        // своего бюджета скачивание висело бы, пока соединение не порвётся само
        var time = new FakeTimeProvider();
        using var stalled = new StalledStream(Jpeg);
        using var api = new FakeBotApi(GetFileOk(200_000), _ => Content(stalled), time);

        var download = api.CreateDownloader().DownloadAsync("file", TestContext.Current.CancellationToken);
        await stalled.Stalled.WaitAsync(TestContext.Current.CancellationToken);
        time.Advance(DefaultTelegramMediaDownloader.DownloadTimeout - TimeSpan.FromSeconds(1));
        Assert.False(download.IsCompleted);
        time.Advance(TimeSpan.FromSeconds(1));
        var result = await download.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        Assert.True(result.IsFailed);
        Assert.True(result.IsTransientFailure);
    }

    [Fact]
    public async Task DownloadAsync_PropagatesCancellationOfStalledBody()
    {
        using var stalled = new StalledStream(Jpeg);
        using var api = new FakeBotApi(GetFileOk(200_000), _ => Content(stalled));
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

        var download = api.CreateDownloader().DownloadAsync("file", cancellation.Token);
        await stalled.Stalled.WaitAsync(TestContext.Current.CancellationToken);
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => download);
    }

    [Fact]
    public async Task DownloadAsync_RejectsUnknownFormat()
    {
        var garbage = Encoding.ASCII.GetBytes("definitely not a picture");
        using var api = new FakeBotApi(GetFileOk(garbage.Length), _ => Content(garbage));

        var result = await api.CreateDownloader().DownloadAsync("file", TestContext.Current.CancellationToken);

        Assert.True(result.IsFailed);
        Assert.False(result.IsTransientFailure);
    }

    private static Func<HttpRequestMessage, HttpResponseMessage> GetFileOk(long fileSize)
    {
        return _ => Json(HttpStatusCode.OK, $$$"""{"ok":true,"result":{"file_id":"file","file_unique_id":"unique","file_size":{{{fileSize.ToString(CultureInfo.InvariantCulture)}}},"file_path":"photos/file_1.jpg"}}""");
    }

    private static HttpResponseMessage Json(HttpStatusCode status, string json)
    {
        return new(status)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };
    }

    private static HttpResponseMessage Content(byte[] content)
    {
        return new(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(content)
        };
    }

    private static HttpResponseMessage Content(Stream content)
    {
        return new(HttpStatusCode.OK)
        {
            Content = new StreamContent(content)
        };
    }

    public static TheoryData<string> BrokenTransfers()
    {
        return ["connection reset", "response ended", "socket"];
    }

    private static IOException CreateTransferError(string kind)
    {
        return kind switch
        {
            "connection reset" => new IOException("Connection reset by peer"),
            "response ended" => new HttpIOException(HttpRequestError.ResponseEnded, "The response ended prematurely"),
            _ => new IOException("Unable to read data from the transport connection", new SocketException((int) SocketError.ConnectionReset))
        };
    }

    /// <summary>
    ///     Тело файла, которое отдаёт начало и обрывается.
    /// </summary>
    private sealed class BrokenStream(byte[] prefix, Exception error) : Stream
    {
        private int _position;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (_position >= prefix.Length)
            {
                throw error;
            }

            var read = Math.Min(count, prefix.Length - _position);
            Array.Copy(prefix, _position, buffer, offset, read);
            _position += read;
            return read;
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            throw new NotSupportedException();
        }

        public override void SetLength(long value)
        {
            throw new NotSupportedException();
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            throw new NotSupportedException();
        }
    }

    /// <summary>
    ///     Тело файла, которое отдаёт начало и встаёт, пока чтение не отменят.
    /// </summary>
    private sealed class StalledStream(byte[] prefix) : Stream
    {
        private readonly TaskCompletionSource _stalled = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _position;

        public Task Stalled => _stalled.Task;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            throw new NotSupportedException();
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_position < prefix.Length)
            {
                var read = Math.Min(buffer.Length, prefix.Length - _position);
                prefix.AsMemory(_position, read).CopyTo(buffer);
                _position += read;
                return read;
            }

            _stalled.TrySetResult();
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return 0;
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            return ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            throw new NotSupportedException();
        }

        public override void SetLength(long value)
        {
            throw new NotSupportedException();
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            throw new NotSupportedException();
        }
    }

    /// <summary>
    ///     Bot API в памяти: getFile отвечает, как скажет тест, а скачивание отдаёт содержимое файла.
    /// </summary>
    private sealed class FakeBotApi : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _download;
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _getFile;
        private readonly HttpClient _httpClient;
        private readonly TimeProvider _timeProvider;
        private int _downloads;

        public FakeBotApi(
            Func<HttpRequestMessage, HttpResponseMessage> getFile,
            Func<HttpRequestMessage, HttpResponseMessage> download,
            TimeProvider? timeProvider = null)
        {
            _getFile = getFile;
            _download = download;
            _timeProvider = timeProvider ?? TimeProvider.System;
            _httpClient = new(this, false);
        }

        public int Downloads => Volatile.Read(ref _downloads);

        public DefaultTelegramMediaDownloader CreateDownloader()
        {
            return new(new TelegramBotClient(Token, _httpClient), _timeProvider, NullLogger<DefaultTelegramMediaDownloader>.Instance);
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri?.AbsolutePath ?? string.Empty;
            if (path.EndsWith("/getFile", StringComparison.Ordinal))
            {
                return Task.FromResult(_getFile(request));
            }

            if (path.StartsWith("/file/bot", StringComparison.Ordinal))
            {
                Interlocked.Increment(ref _downloads);
                return Task.FromResult(_download(request));
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _httpClient.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}

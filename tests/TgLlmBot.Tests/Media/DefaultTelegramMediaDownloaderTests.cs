using System.Globalization;
using System.Net;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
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

    /// <summary>
    ///     Bot API в памяти: getFile отвечает, как скажет тест, а скачивание отдаёт содержимое файла.
    /// </summary>
    private sealed class FakeBotApi : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _download;
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _getFile;
        private readonly HttpClient _httpClient;
        private int _downloads;

        public FakeBotApi(Func<HttpRequestMessage, HttpResponseMessage> getFile, Func<HttpRequestMessage, HttpResponseMessage> download)
        {
            _getFile = getFile;
            _download = download;
            _httpClient = new(this, false);
        }

        public int Downloads => Volatile.Read(ref _downloads);

        public DefaultTelegramMediaDownloader CreateDownloader()
        {
            return new(new TelegramBotClient(Token, _httpClient), NullLogger<DefaultTelegramMediaDownloader>.Instance);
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

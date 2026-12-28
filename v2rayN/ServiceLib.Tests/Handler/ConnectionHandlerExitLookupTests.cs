namespace ServiceLib.Tests.Handler;

/// <summary>
/// Real-exit lookup through a DownloadService handler (in production the
/// handler is pinned to one line's own local proxy port): response parsing,
/// public-IP filtering, fallback URLs and concrete failure reasons.
/// </summary>
public class ConnectionHandlerExitLookupTests
{
    private const string GoodJson = """
        {"ip":"93.184.216.34","country":"United Kingdom","country_code":"GB","city":"London"}
        """;

    private const string FakeJson = """
        {"ip":"198.18.1.1","country":"United Kingdom","country_code":"GB","city":"London"}
        """;

    [Test]
    public async Task GetExitLookup_ShouldParsePublicExitThroughHandler()
    {
        await CertPemManager.Instance.Init(new Config { GuiItem = new GUIItem() });
        await using var server = new GeoIpServer(_ => (200, GoodJson));
        using var download = CreateDownloadService();

        var lookup = await GetExitLookupFromUrls(download, [server.Url]);

        await lookup.Exit.Should().NotBeNull();
        await lookup.Exit!.Ip.Should().BeEqualTo("93.184.216.34");
        await lookup.Exit.CountryCode.Should().BeEqualTo("GB");
        await lookup.Exit.City.Should().BeEqualTo("London");
        await lookup.FormatIpInfoLine().Should().Contain("93.184.216.34");
        await lookup.FormatIpInfoLine().Should().Contain("London");
    }

    [Test]
    public async Task GetExitLookup_FirstUrlFails_ShouldTryNextUrlThroughSameHandler()
    {
        await CertPemManager.Instance.Init(new Config { GuiItem = new GUIItem() });
        await using var server = new GeoIpServer(path =>
            path.Contains("/primary") ? (403, "forbidden") : (200, GoodJson));
        using var download = CreateDownloadService();

        var lookup = await GetExitLookupFromUrls(download,
            [server.Url + "/primary", server.Url + "/secondary"]);

        await lookup.Exit.Should().NotBeNull();
        await lookup.Exit!.CountryCode.Should().BeEqualTo("GB");
        await (server.Requests.Any(p => p.Contains("/secondary"))).Should().BeTrue();
    }

    [Test]
    public async Task GetExitLookup_HttpError_ShouldReportHttpStatusReason()
    {
        await CertPemManager.Instance.Init(new Config { GuiItem = new GUIItem() });
        await using var server = new GeoIpServer(_ => (403, "forbidden"));
        using var download = CreateDownloadService();

        var lookup = await GetExitLookupFromUrls(download, [server.Url]);

        await (lookup.Exit == null).Should().BeTrue();
        await lookup.FailureKind.Should().BeEqualTo(ExitLookupFailureKind.HttpStatus);
        await lookup.HttpStatusCode.Should().BeEqualTo((int?)403);
        await lookup.FormatIpInfoLine().Should().Contain("403");
    }

    [Test]
    public async Task GetExitLookup_FakeIp_ShouldFilterAndReportFilteredAddress()
    {
        await CertPemManager.Instance.Init(new Config { GuiItem = new GUIItem() });
        await using var server = new GeoIpServer(_ => (200, FakeJson));
        using var download = CreateDownloadService();

        var lookup = await GetExitLookupFromUrls(download, [server.Url]);

        await (lookup.Exit == null).Should().BeTrue();
        await lookup.FailureKind.Should().BeEqualTo(ExitLookupFailureKind.NonPublicIp);
        await lookup.FailureDisplayReason.Should().Contain("198.18.1.1");
        await lookup.FormatIpInfoLine().Should().Contain("198.18.1.1");
    }

    [Test]
    public async Task GetExitLookup_InvalidJson_ShouldReportParseFailure()
    {
        await CertPemManager.Instance.Init(new Config { GuiItem = new GUIItem() });
        await using var server = new GeoIpServer(_ => (200, "this is not json"));
        using var download = CreateDownloadService();

        var lookup = await GetExitLookupFromUrls(download, [server.Url]);

        await (lookup.Exit == null).Should().BeTrue();
        await lookup.FailureKind.Should().BeEqualTo(ExitLookupFailureKind.InvalidResponse);
        await lookup.FormatIpInfoLine().Should().Contain("invalid");
    }

    [Test]
    public async Task GetExitLookup_ExplicitEmptyUrl_ShouldBeDisabledWithoutNetwork()
    {
        using var download = CreateDownloadService();

        var lookup = await ConnectionHandler.GetExitLookup(download, "");

        await lookup.Success.Should().BeFalse();
        await lookup.FailureKind.Should().BeEqualTo(ExitLookupFailureKind.Disabled);
        await lookup.FormatIpInfoLine().Should().Contain("not configured");
    }

    private static DownloadService CreateDownloadService()
    {
        return new DownloadService
        {
            Handler = HttpClientHelper.CreateSocketsHttpHandler(false, new()),
            DisposeHandler = true,
        };
    }

    private static async Task<ExitLookupResult> GetExitLookupFromUrls(DownloadService download, IReadOnlyList<string> urls)
    {
        var method = typeof(ConnectionHandler).GetMethod("GetExitLookupFromUrls",
            BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)!;
        var task = (Task<ExitLookupResult>)method.Invoke(null, [download, urls, CancellationToken.None])!;
        return await task;
    }

    private sealed class GeoIpServer : IAsyncDisposable
    {
        private readonly Func<string, (int Status, string Body)> _responder;
        private readonly TcpListener _listener;
        private readonly CancellationTokenSource _cancellation = new();
        private readonly Task _serverTask;

        public GeoIpServer(Func<string, (int Status, string Body)> responder)
        {
            _responder = responder;
            _listener = StartListener();
            _serverTask = ServeAsync();
        }

        public string Url => $"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}/geoip";

        public ConcurrentQueue<string> Requests { get; } = new();

        private static TcpListener StartListener()
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            return listener;
        }

        private async Task ServeAsync()
        {
            var cancellationToken = _cancellation.Token;
            while (!cancellationToken.IsCancellationRequested)
            {
                TcpClient client;
                try
                {
                    client = await _listener.AcceptTcpClientAsync(cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    return;
                }

                await using var stream = client.GetStream();
                using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
                var requestLine = await reader.ReadLineAsync(cancellationToken);
                if (requestLine == null)
                {
                    client.Dispose();
                    continue;
                }
                while (await reader.ReadLineAsync(cancellationToken) is { Length: > 0 })
                {
                }

                var path = requestLine.Split(' ').ElementAtOrDefault(1) ?? "/";
                Requests.Enqueue(path);
                var (status, body) = _responder(path);
                var reason = status == 200 ? "OK" : status == 403 ? "Forbidden" : "Error";
                var response =
                    $"HTTP/1.1 {status} {reason}\r\nContent-Length: {Encoding.UTF8.GetByteCount(body)}\r\nConnection: close\r\n\r\n{body}";
                await stream.WriteAsync(Encoding.ASCII.GetBytes(response), cancellationToken);
                client.Dispose();
            }
        }

        public async ValueTask DisposeAsync()
        {
            await _cancellation.CancelAsync();
            _listener.Stop();
            try
            {
                await _serverTask;
            }
            catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException)
            {
            }
            _cancellation.Dispose();
        }
    }
}

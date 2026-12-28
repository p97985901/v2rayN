namespace ServiceLib.Handler;

public static class ConnectionHandler
{
    private static readonly string _tag = "ConnectionHandler";

    /// <summary>
    /// Runs ping and IP checks.
    /// </summary>
    public static async Task<AvailabilityCheckResult> RunAvailabilityCheck()
    {
        var measurement = await GetRealPingMeasurementInfo();
        var time = measurement.StoredDelay;
        string ip;
        ExitInfo? exit = null;
        if (measurement.MedianMs is > 0)
        {
            var ipInfo = await GetIPInfoResult();
            exit = ipInfo?.ToExitInfo();
            ip = exit?.FormatExitLine() ?? ExitInfoFormatter.ExitUnknownLabel;
        }
        else
        {
            ip = Global.None;
        }

        return new AvailabilityCheckResult(time, ip, exit);
    }

    /// <summary>
    /// Gets the raw geo-IP result using the default local proxy.
    /// </summary>
    private static async Task<IpInfoResult?> GetIPInfoResult()
    {
        using var downloadHandle = new DownloadService
        {
            Handler = HttpClientHelper.CreateSocketsHttpHandler(true, new()),
            DisposeHandler = true,
        };
        return await GetIPInfo(downloadHandle);
    }

    /// <summary>
    /// Measures the real delay using the configured test URL. One measurement
    /// is 3 full HTTP round-trips through the proxy; the median is the delay.
    /// </summary>
    private static async Task<RealDelayMeasurement> GetRealPingMeasurementInfo()
    {
        try
        {
            var measurement = await GetRealPingMeasurement(true);
            if (measurement.MedianMs is > 0)
            {
                return measurement;
            }
            await Task.Delay(500);
            return await GetRealPingMeasurement(true);
        }
        catch (Exception ex)
        {
            Logging.SaveLog(_tag, ex);
            return new RealDelayMeasurement(Array.Empty<int>(), 0, 1);
        }
    }

    /// <summary>
    /// Measures response time by sending HTTP requests through proxy.
    /// Returns the median of 3 real requests, -2 on timeout and -1 on failure.
    /// </summary>
    public static async Task<int> GetRealPingTime(bool useProxy, CancellationToken cancellationToken = default)
    {
        var measurement = await GetRealPingMeasurement(useProxy, cancellationToken);
        return measurement.StoredDelay;
    }

    public static async Task<RealDelayMeasurement> GetRealPingMeasurement(bool useProxy,
        CancellationToken cancellationToken = default)
    {
        try
        {
            using var client = HttpClientHelper.Instance.GetHttpClient(useProxy);
            return await GetRealPingMeasurement(client, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return new RealDelayMeasurement(Array.Empty<int>(), 0, 1);
        }
    }

    /// <summary>
    /// Times one HTTP GET through the supplied client with a per-attempt
    /// timeout. Any HTTP response counts: the round-trip (proxy tunnel
    /// establishment, protocol/TLS handshake and the request itself) has
    /// completed. Throws on timeout/failure for the caller to classify.
    /// </summary>
    public static async Task<int> TimeRealPingAttempt(HttpClient client, string url,
        CancellationToken cancellationToken = default)
    {
        using var timeoutCts = new CancellationTokenSource(Global.LocalFetch);
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);
        var timer = Stopwatch.StartNew();
        using var response = await client.GetAsync(url, linkedCts.Token).ConfigureAwait(false);
        timer.Stop();
        return Math.Max(1, (int)timer.Elapsed.TotalMilliseconds);
    }

    public static async Task<int> GetRealPingTime(HttpClient client, CancellationToken cancellationToken = default)
    {
        var measurement = await GetRealPingMeasurement(client, cancellationToken);
        return measurement.StoredDelay;
    }

    public static async Task<RealDelayMeasurement> GetRealPingMeasurement(HttpClient client,
        CancellationToken cancellationToken = default)
    {
        var url = ConfigTextHandler.Config.SpeedTestItem.SpeedPingTestUrl;
        if (url.IsNullOrEmpty())
        {
            url = Global.SpeedPingTestUrls.First();
        }

        try
        {
            return await RealDelayUtils.MeasureAsync(
                ct => TimeRealPingAttempt(client, url, ct),
                RealDelayUtils.DefaultAttempts,
                cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return new RealDelayMeasurement(Array.Empty<int>(), 0, 1);
        }
    }

    public static async Task<IpInfoResult?> GetIPInfo(DownloadService downloadHandle, CancellationToken cancellationToken = default)
    {
        try
        {
            var url = ConfigTextHandler.Config.SpeedTestItem.IPAPIUrl;
            if (url.IsNullOrEmpty())
            {
                return null;
            }

            var result = await downloadHandle.TryDownloadString(url, cancellationToken);
            if (result == null)
            {
                return null;
            }

            var ipInfo = JsonUtils.Deserialize<IPAPIInfo>(result);
            if (ipInfo == null)
            {
                return null;
            }

            return IpInfoResultFrom(ipInfo);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Maps every supported geo-IP response shape (ip.sb, ipapi.is,
    /// ip2location, …) onto one result. Country-code fields win over country
    /// names; the city is kept separately. Filtering of fake/private
    /// addresses happens in <see cref="IpInfoResult.ToExitInfo"/>.
    /// </summary>
    internal static IpInfoResult? IpInfoResultFrom(IPAPIInfo ipInfo)
    {
        var ip = FirstPublicOrFirst(ipInfo.ip, ipInfo.clientIp, ipInfo.ip_addr, ipInfo.query);
        var countryCode = FirstUsableCode(ipInfo.country_code, ipInfo.countryCode,
            CodeField(ipInfo.country),
            ipInfo.location?.country_code,
            CodeField(ipInfo.location?.country));
        var countryName = ipInfo.country_name
            ?? NameField(ipInfo.country)
            ?? NameField(ipInfo.location?.country);
        var country = countryCode ?? countryName ?? "unknown";
        var city = ipInfo.city ?? ipInfo.city_name ?? ipInfo.location?.city;

        return new IpInfoResult(country, ip, city, countryName);
    }

    private static string? FirstPublicOrFirst(params string?[] candidates)
    {
        string? first = null;
        foreach (var candidate in candidates)
        {
            if (candidate.IsNullOrEmpty())
            {
                continue;
            }
            first ??= candidate;
            if (PublicIpUtils.IsPublicIp(candidate))
            {
                return candidate;
            }
        }
        return first;
    }

    private static bool IsTwoLetterText(string? value)
    {
        return value != null && value.Trim().Count(c => c is >= 'A' and <= 'Z' or >= 'a' and <= 'z') == 2 && value.Trim().All(c => c is >= 'A' and <= 'Z' or >= 'a' and <= 'z');
    }

    private static string? CodeField(string? value)
    {
        return IsTwoLetterText(value) ? value : null;
    }

    private static string? NameField(string? value)
    {
        return value.IsNotEmpty() && !IsTwoLetterText(value) ? value : null;
    }

    private static string? FirstUsableCode(params string?[] candidates)
    {
        foreach (var candidate in candidates)
        {
            var code = CountryCatalog.NormalizeCode(candidate);
            if (code != null)
            {
                return code;
            }
        }
        return null;
    }
}

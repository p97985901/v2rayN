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
        ExitLookupResult? lookup = null;
        if (measurement.MedianMs is > 0)
        {
            lookup = await GetIPInfoLookupResult();
            exit = lookup.Exit;
            ip = lookup.FormatIpInfoLine();
        }
        else
        {
            ip = Global.None;
        }

        return new AvailabilityCheckResult(time, ip, exit, lookup);
    }

    /// <summary>
    /// Gets the real-exit lookup result using the default local proxy.
    /// </summary>
    private static async Task<ExitLookupResult> GetIPInfoLookupResult()
    {
        using var downloadHandle = new DownloadService
        {
            Handler = HttpClientHelper.CreateSocketsHttpHandler(true, new()),
            DisposeHandler = true,
        };
        return await GetExitLookup(downloadHandle);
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

    /// <summary>
    /// The geo-IP URL to actually use. A null configured value means
    /// "never configured" (fresh install / missing config property) and
    /// falls back to the default API; an explicit empty string is the
    /// selectable disabled option and stays empty.
    /// </summary>
    public static string? GetEffectiveIPApiUrl(string? configuredUrl)
    {
        return configuredUrl ?? Global.DefaultIPAPIUrl;
    }

    public static bool IsIPApiEnabled(string? configuredUrl)
    {
        return GetEffectiveIPApiUrl(configuredUrl).IsNotEmpty();
    }

    public static bool ShouldShowIpInfoColumn(string? configuredUrl, bool hideColumnIpInfo)
    {
        return !hideColumnIpInfo && IsIPApiEnabled(configuredUrl);
    }

    /// <summary>
    /// Ordered geo-IP candidates for one lookup: the configured URL first,
    /// then the built-in defaults, all fetched through the same handler
    /// (i.e. the current line's own proxy port). An explicitly disabled
    /// configuration (empty string) yields no candidates.
    /// </summary>
    internal static List<string> GetExitLookupUrls(string? configuredUrl)
    {
        var effective = GetEffectiveIPApiUrl(configuredUrl);
        if (effective.IsNullOrEmpty())
        {
            return [];
        }

        var urls = new List<string> { effective.Trim() };
        foreach (var fallback in Global.IPAPIUrls)
        {
            if (fallback.IsNotEmpty() && !urls.Contains(fallback, StringComparer.OrdinalIgnoreCase))
            {
                urls.Add(fallback);
            }
        }
        return urls;
    }

    public static async Task<IpInfoResult?> GetIPInfo(DownloadService downloadHandle, CancellationToken cancellationToken = default)
    {
        var configuredUrl = ConfigTextHandler.Config?.SpeedTestItem?.IPAPIUrl;
        return await GetIPInfo(downloadHandle, configuredUrl, cancellationToken);
    }

    public static async Task<IpInfoResult?> GetIPInfo(DownloadService downloadHandle, string? configuredUrl,
        CancellationToken cancellationToken = default)
    {
        var lookup = await GetExitLookup(downloadHandle, configuredUrl, cancellationToken);
        return lookup.RawInfo;
    }

    /// <summary>
    /// Real-exit lookup through the supplied download handle's handler —
    /// for per-line speed tests that is the line's own local proxy port, so
    /// neither the system proxy nor a TUN/global route can substitute a
    /// different exit. Tries the configured geo-IP URL, then the built-in
    /// fallbacks, until a public exit with a country is observed.
    /// </summary>
    public static async Task<ExitLookupResult> GetExitLookup(DownloadService downloadHandle,
        CancellationToken cancellationToken = default)
    {
        var configuredUrl = ConfigTextHandler.Config?.SpeedTestItem?.IPAPIUrl;
        return await GetExitLookup(downloadHandle, configuredUrl, cancellationToken);
    }

    public static async Task<ExitLookupResult> GetExitLookup(DownloadService downloadHandle, string? configuredUrl,
        CancellationToken cancellationToken = default)
    {
        var urls = GetExitLookupUrls(configuredUrl);
        if (urls.Count == 0)
        {
            return ExitLookupResult.Failure(
                ExitLookupFailureKind.Disabled, "IP API URL not configured", sourceUrl: configuredUrl);
        }
        try
        {
            return await GetExitLookupFromUrls(downloadHandle, urls, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Logging.SaveLog(_tag, ex);
            return ExitLookupResult.Failure(ExitLookupFailureKind.Unknown, ex.Message?.Trim(),
                sourceUrl: urls.FirstOrDefault());
        }
    }

    internal static async Task<ExitLookupResult> GetExitLookupFromUrls(DownloadService downloadHandle,
        IReadOnlyList<string> urls, CancellationToken cancellationToken = default)
    {
        ExitLookupResult? firstFailure = null;
        ExitLookupResult? partialExit = null;
        IpInfoResult? firstRawInfo = null;

        foreach (var url in urls)
        {
            var download = await downloadHandle.TryDownloadStringDetailedAsync(url, cancellationToken);
            var lookup = LookupFromDownloadResult(download, url);
            firstRawInfo ??= lookup.RawInfo;

            if (lookup.Exit?.CountryCode.IsNotEmpty() == true)
            {
                return lookup;
            }
            if (lookup.Exit != null)
            {
                // Public IP but no usable country yet: keep it as a partial
                // result and let later candidates try to supply the country.
                partialExit ??= lookup;
                continue;
            }
            firstFailure ??= lookup;
            cancellationToken.ThrowIfCancellationRequested();
        }

        if (partialExit != null)
        {
            return partialExit;
        }
        if (firstFailure != null)
        {
            return firstFailure.RawInfo == null && firstRawInfo != null
                ? firstFailure with { RawInfo = firstRawInfo }
                : firstFailure;
        }
        return ExitLookupResult.Failure(ExitLookupFailureKind.Unknown, "no geo-IP URL configured");
    }

    private static ExitLookupResult LookupFromDownloadResult(DownloadStringResult download, string url)
    {
        if (!download.Success)
        {
            var kind = download.FailureKind switch
            {
                DownloadFailureKind.Timeout => ExitLookupFailureKind.Timeout,
                DownloadFailureKind.HttpStatus => ExitLookupFailureKind.HttpStatus,
                DownloadFailureKind.EmptyResponse => ExitLookupFailureKind.EmptyResponse,
                DownloadFailureKind.InvalidUrl => ExitLookupFailureKind.InvalidResponse,
                _ => ExitLookupFailureKind.Network,
            };
            return ExitLookupResult.Failure(kind, download.FailureDisplayReason,
                sourceUrl: url, httpStatusCode: download.HttpStatusCode);
        }

        var ipInfo = JsonUtils.Deserialize<IPAPIInfo>(download.Content);
        if (ipInfo == null)
        {
            return ExitLookupResult.Failure(ExitLookupFailureKind.InvalidResponse,
                "invalid JSON response", sourceUrl: url);
        }

        var rawResult = IpInfoResultFrom(ipInfo);
        if (rawResult == null)
        {
            return ExitLookupResult.Failure(ExitLookupFailureKind.InvalidResponse,
                "invalid JSON response", sourceUrl: url);
        }
        var raw = rawResult.Value;
        var exit = raw.ToExitInfo();
        if (exit != null)
        {
            return ExitLookupResult.FromExit(exit, raw, url);
        }
        if (raw.Ip.IsNullOrEmpty())
        {
            return ExitLookupResult.Failure(ExitLookupFailureKind.MissingIp,
                "no IP in response", raw, url);
        }
        var reason = PublicIpUtils.IsFakeIp(raw.Ip)
            ? $"fake/non-public IP {raw.Ip} filtered"
            : $"non-public IP {raw.Ip} filtered";
        return ExitLookupResult.Failure(ExitLookupFailureKind.NonPublicIp, reason, raw, url);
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

using ServiceLib.UdpTest;

namespace ServiceLib.Services;

public class SpeedtestService(Config config, Func<SpeedTestResult, Task> updateFunc)
{
    private static readonly string _tag = "SpeedtestService";
    private readonly Config? _config = config;
    private readonly Func<SpeedTestResult, Task>? _updateFunc = updateFunc;
    private readonly Lock _runLock = new();
    private readonly List<CancellationTokenSource> _runCtsList = [];
    private readonly int _speedTestPageSize = config.SpeedTestItem.SpeedTestPageSize ?? Global.SpeedTestPageSize;
    private readonly TimeSpan _delayInterval = TimeSpan.FromSeconds(config.SpeedTestItem.SpeedTestDelayInterval ?? 1);

    public Task RunLoop(ESpeedActionType actionType, List<ProfileItem> selecteds, CancellationToken ct = default)
    {
        CancellationTokenSource runCts;

        lock (_runLock)
        {
            runCts = CancellationTokenSource.CreateLinkedTokenSource(ct);

            _runCtsList.Add(runCts);
        }

        return RunLoopAsync(actionType, selecteds, runCts);
    }

    public void ExitLoop()
    {
        var counter = 0;
        List<CancellationTokenSource> listToCancel;

        lock (_runLock)
        {
            listToCancel = _runCtsList.ToList();
            counter = listToCancel.Count;
        }

        foreach (var cts in listToCancel)
        {
            try
            {
                cts.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // Ignored
            }
        }

        if (counter > 0)
        {
            _ = UpdateFunc("", ResUI.SpeedtestingStop);
        }
    }

    private async Task RunLoopAsync(ESpeedActionType actionType, List<ProfileItem> selecteds, CancellationTokenSource runCts)
    {
        try
        {
            await RunAsync(actionType, selecteds, runCts.Token);
        }
        catch (OperationCanceledException) when (runCts.IsCancellationRequested)
        {
            // Ignored
        }
        finally
        {
            try
            {
                await ProfileExManager.Instance.SaveTo();
            }
            finally
            {
                await UpdateFunc("", ResUI.SpeedtestingCompleted);
            }

            lock (_runLock)
            {
                _runCtsList.Remove(runCts);
            }

            runCts.Dispose();
        }
    }

    private async Task RunAsync(ESpeedActionType actionType, List<ProfileItem> selecteds, CancellationToken ct = default)
    {
        var lstSelected = await GetClearItem(actionType, selecteds);
        var completedIds = new ConcurrentDictionary<string, byte>();
        // Real-ping results for this whole run, shared across batches and the
        // failed-part retests so the fastest line of the run can be marked.
        RealDelayCollector? realDelayCollector = null;

        try
        {
            switch (actionType)
            {
                case ESpeedActionType.Tcping:
                    await RunTcpingAsync(lstSelected, completedIds, ct);
                    break;

                case ESpeedActionType.Realping:
                    realDelayCollector = new RealDelayCollector();
                    await RunRealPingBatchAsync(lstSelected, completedIds, 0, ct, realDelayCollector);
                    break;

                case ESpeedActionType.UdpTest:
                    await RunUdpTestBatchAsync(lstSelected, completedIds, 0, ct);
                    break;

                case ESpeedActionType.Speedtest:
                    realDelayCollector = new RealDelayCollector();
                    await RunMixedTestAsync(lstSelected, completedIds, 1, true, ct, realDelayCollector);
                    break;

                case ESpeedActionType.Mixedtest:
                    realDelayCollector = new RealDelayCollector();
                    await RunMixedTestAsync(lstSelected, completedIds, _config.SpeedTestItem.MixedConcurrencyCount, true,
                        ct, realDelayCollector);
                    break;
            }

            if (realDelayCollector != null)
            {
                await EmitBestDelayAsync(realDelayCollector, ct);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            _ = UpdateFunc("", ResUI.SpeedtestingStop);
            await SetTestResultAsync(lstSelected.Where(it => !completedIds.ContainsKey(it.IndexId)).ToList(),
                actionType, ResUI.SpeedtestingSkip).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Logging.SaveLog(_tag, ex);
            _ = UpdateFunc("", ex.Message);
        }
    }

    private async Task<List<ServerTestItem>> GetClearItem(ESpeedActionType actionType, List<ProfileItem> selecteds)
    {
        var lstSelected = new List<ServerTestItem>(selecteds.Count);
        var ids = selecteds.Where(it => !it.IndexId.IsNullOrEmpty()
            && it.ConfigType != EConfigType.Custom
            && (it.ConfigType.IsComplexType() || it.Port > 0))
            .Select(it => it.IndexId)
            .ToList();
        var profileMap = await ConfigDbQuery.GetProfileItemsByIndexIdsAsMap(ids);
        for (var i = 0; i < selecteds.Count; i++)
        {
            var it = selecteds[i];
            if (it.ConfigType == EConfigType.Custom)
            {
                continue;
            }

            if (!it.ConfigType.IsComplexType() && it.Port <= 0)
            {
                continue;
            }

            var profile = profileMap.GetValueOrDefault(it.IndexId, it);
            lstSelected.Add(new ServerTestItem()
            {
                IndexId = it.IndexId,
                Address = it.Address,
                Port = it.Port,
                ConfigType = it.ConfigType,
                QueueNum = i,
                Profile = profile,
                CoreType = AppManager.Instance.GetCoreType(profile, it.ConfigType),
            });
        }

        //clear test result
        await SetTestResultAsync(lstSelected, actionType, ResUI.Speedtesting).ConfigureAwait(false);

        if (lstSelected.Count > 1 && (actionType == ESpeedActionType.Speedtest || actionType == ESpeedActionType.Mixedtest))
        {
            NoticeManager.Instance.Enqueue(ResUI.SpeedtestingPressEscToExit);
        }

        return lstSelected;
    }

    private async Task SetTestResultAsync(List<ServerTestItem> lstSelected, ESpeedActionType actionType, string message)
    {
        // A new (or cancelled) run must not keep the previous run's "best" mark.
        ProfileExManager.Instance.ClearBestDelay(lstSelected.Select(it => it.IndexId).ToList());

        foreach (var it in lstSelected)
        {
            switch (actionType)
            {
                case ESpeedActionType.Tcping:
                case ESpeedActionType.Realping:
                case ESpeedActionType.UdpTest:
                    await UpdateFunc(it.IndexId, message, "");
                    break;

                case ESpeedActionType.Speedtest:
                    // A skipped or failed test must not leave the last speed behind for sorting.
                    ProfileExManager.Instance.SetTestSpeed(it.IndexId, 0);
                    await UpdateFunc(it.IndexId, "", message);
                    break;

                case ESpeedActionType.Mixedtest:
                    ProfileExManager.Instance.SetTestSpeed(it.IndexId, 0);
                    await UpdateFunc(it.IndexId, message, message);
                    break;
            }
        }
    }

    private async Task RunTcpingAsync(List<ServerTestItem> selecteds,
        ConcurrentDictionary<string, byte> completedIds, CancellationToken ct = default)
    {
        var pageSize = Math.Min(selecteds.Count, _speedTestPageSize);
        var lstBatch = GetTestBatchItem(selecteds, pageSize);

        foreach (var lst in lstBatch)
        {
            ct.ThrowIfCancellationRequested();

            var parallelOptions = new ParallelOptions
            {
                MaxDegreeOfParallelism = lst.Count,
                CancellationToken = ct,
            };

            await Parallel.ForEachAsync(lst, parallelOptions, async (item, innerCt) =>
            {
                try
                {
                    var responseTime = await GetTcpingTime(item.Address, item.Port, innerCt);

                    ProfileExManager.Instance.SetTestDelay(item.IndexId, responseTime);
                    await UpdateFunc(item.IndexId, responseTime.ToString());
                    completedIds.TryAdd(item.IndexId, 0);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    Logging.SaveLog(_tag, ex);
                }
            });

            await Task.Delay(_delayInterval, ct);
        }
    }

    private async Task RunRealPingBatchAsync(List<ServerTestItem> lstSelected,
        ConcurrentDictionary<string, byte> completedIds, int pageSize = 0, CancellationToken ct = default,
        RealDelayCollector? collector = null)
    {
        if (pageSize <= 0)
        {
            pageSize = Math.Min(lstSelected.Count, _speedTestPageSize);
        }
        var lstTest = GetTestBatchItem(lstSelected, pageSize);

        List<ServerTestItem> lstFailed = [];
        foreach (var lst in lstTest)
        {
            var ret = await RunRealPingAsync(lst, completedIds, ct, collector);
            if (ret == false)
            {
                lstFailed.AddRange(lst);
            }
            await Task.Delay(_delayInterval, ct);
        }

        //Retest the failed part
        var pageSizeNext = pageSize / 2;
        if (lstFailed.Count > 0 && pageSizeNext > 0)
        {
            ct.ThrowIfCancellationRequested();

            await UpdateFunc("", string.Format(ResUI.SpeedtestingTestFailedPart, lstFailed.Count));

            if (pageSizeNext > _config.SpeedTestItem.MixedConcurrencyCount)
            {
                await RunRealPingBatchAsync(lstFailed, completedIds, pageSizeNext, ct, collector);
            }
            else
            {
                await RunMixedTestAsync(lstSelected, completedIds, _config.SpeedTestItem.MixedConcurrencyCount, false, ct, collector);
            }
        }
    }

    private async Task<bool> RunRealPingAsync(List<ServerTestItem> selecteds,
        ConcurrentDictionary<string, byte> completedIds, CancellationToken ct = default,
        RealDelayCollector? collector = null)
    {
        ProcessService processService = null;
        try
        {
            processService = await CoreManager.Instance.LoadCoreConfigSpeedtest(selecteds);
            if (processService is null)
            {
                return false;
            }
            await Task.Delay(1000, ct);

            var parallelOptions = new ParallelOptions
            {
                MaxDegreeOfParallelism = selecteds.Count,
                CancellationToken = ct,
            };

            await Parallel.ForEachAsync(selecteds, parallelOptions, async (it, innerCt) =>
            {
                if (!it.AllowTest)
                {
                    await UpdateFunc(it.IndexId, ResUI.SpeedtestingSkip);
                    completedIds.TryAdd(it.IndexId, 0);
                    return;
                }

                try
                {
                    await DoRealPing(it, completedIds, innerCt, collector);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    Logging.SaveLog(_tag, ex);
                }
            });
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Logging.SaveLog(_tag, ex);
        }
        finally
        {
            if (processService != null)
            {
                await processService?.StopAsync();
            }
        }
        return true;
    }

    private async Task RunUdpTestBatchAsync(List<ServerTestItem> lstSelected,
        ConcurrentDictionary<string, byte> completedIds, int pageSize = 0, CancellationToken ct = default)
    {
        if (pageSize <= 0)
        {
            pageSize = Math.Min(lstSelected.Count, _speedTestPageSize);
        }
        var lstTest = GetTestBatchItem(lstSelected, pageSize);

        List<ServerTestItem> lstFailed = [];
        foreach (var lst in lstTest)
        {
            var ret = await RunUdpTestAsync(lst, completedIds, ct);
            if (ret == false)
            {
                lstFailed.AddRange(lst);
            }
            await Task.Delay(_delayInterval, ct);
        }

        //Retest the failed part
        if (lstFailed.Count > 0)
        {
            ct.ThrowIfCancellationRequested();

            await UpdateFunc("", string.Format(ResUI.SpeedtestingTestFailedPart, lstFailed.Count));

            await RunUdpTestAsync(lstFailed, completedIds, ct);
        }
    }

    private async Task<bool> RunUdpTestAsync(List<ServerTestItem> selecteds,
        ConcurrentDictionary<string, byte> completedIds, CancellationToken ct = default)
    {
        ProcessService processService = null;
        try
        {
            processService = await CoreManager.Instance.LoadCoreConfigSpeedtest(selecteds);
            if (processService is null)
            {
                return false;
            }
            await Task.Delay(1000, ct);

            var parallelOptions = new ParallelOptions
            {
                MaxDegreeOfParallelism = selecteds.Count,
                CancellationToken = ct,
            };

            await Parallel.ForEachAsync(selecteds, parallelOptions, async (it, innerCt) =>
            {
                if (!it.AllowTest)
                {
                    await UpdateFunc(it.IndexId, ResUI.SpeedtestingSkip);
                    completedIds.TryAdd(it.IndexId, 0);
                    return;
                }

                try
                {
                    await DoUdpTest(it, completedIds, innerCt);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    Logging.SaveLog(_tag, ex);
                }
            });
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Logging.SaveLog(_tag, ex);
        }
        finally
        {
            if (processService != null)
            {
                await processService?.StopAsync();
            }
        }
        return true;
    }

    private async Task RunMixedTestAsync(List<ServerTestItem> selecteds,
        ConcurrentDictionary<string, byte> completedIds, int concurrencyCount, bool blSpeedTest,
        CancellationToken ct = default, RealDelayCollector? collector = null)
    {
        var parallelOptions = new ParallelOptions
        {
            MaxDegreeOfParallelism = concurrencyCount,
            CancellationToken = ct,
        };

        await Parallel.ForEachAsync(selecteds, parallelOptions, async (it, innerCt) =>
        {
            innerCt.ThrowIfCancellationRequested();

            ProcessService processService = null;
            try
            {
                processService = await CoreManager.Instance.LoadCoreConfigSpeedtest(it);
                if (processService is null)
                {
                    await UpdateFunc(it.IndexId, "", ResUI.FailedToRunCore);
                    return;
                }

                await Task.Delay(1000, innerCt);

                var delay = await DoRealPing(it, completedIds, innerCt, collector);
                if (blSpeedTest)
                {
                    if (delay > 0)
                    {
                        await DoSpeedTest(it, completedIds, innerCt);
                    }
                    else
                    {
                        await UpdateFunc(it.IndexId, "", ResUI.SpeedtestingSkip);
                    }
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                Logging.SaveLog(_tag, ex);
            }
            finally
            {
                if (processService != null)
                {
                    await processService.StopAsync();
                }
            }
        });
    }

    /// <summary>
    /// Real-delay test for one line: 3 full HTTP round-trips through this
    /// line's own proxy port (fresh handler per attempt, so tunnel
    /// establishment and the protocol/TLS handshake are timed on every
    /// attempt), median of the samples. On success the real public exit is
    /// fetched through the same line. Returns the stored delay: median ms,
    /// -2 on timeout, -1 on failure.
    /// </summary>
    private async Task<int> DoRealPing(ServerTestItem it,
        ConcurrentDictionary<string, byte> completedIds, CancellationToken ct = default,
        RealDelayCollector? collector = null)
    {
        var storedDelay = RealDelayUtils.FailedStoredDelay;
        ExitLookupResult? exitLookup = null;
        var hideIpInfo = _config?.UiItem?.HideColumnIpInfo ?? false;
        try
        {
            var url = _config?.SpeedTestItem?.SpeedPingTestUrl;
            if (url.IsNullOrEmpty())
            {
                url = Global.SpeedPingTestUrls.First();
            }

            var measurement = await RealDelayUtils.MeasureAsync(async attemptCt =>
            {
                using var handler = HttpClientHelper.CreateFreshProxySocketsHttpHandler(it.Port);
                using var client = new HttpClient(handler, false);
                return await ConnectionHandler.TimeRealPingAttempt(client, url, attemptCt);
            }, RealDelayUtils.DefaultAttempts, ct);
            storedDelay = measurement.StoredDelay;

            if (!hideIpInfo && measurement.MedianMs is > 0)
            {
                exitLookup = await FetchExitInfoAsync(it.Port, ct);
            }

            ProfileExManager.Instance.SetTestDelay(it.IndexId, storedDelay);
            if (!hideIpInfo)
            {
                ProfileExManager.Instance.SetTestExitLookup(it.IndexId, exitLookup);
            }
            collector?.Record(it.IndexId, storedDelay, hideIpInfo ? null : exitLookup);
            await UpdateRealDelayFunc(it.IndexId, storedDelay, hideIpInfo ? null : exitLookup);

            completedIds.TryAdd(it.IndexId, 0);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Logging.SaveLog(_tag, ex);
            storedDelay = RealDelayUtils.FailedStoredDelay;
            ProfileExManager.Instance.SetTestDelay(it.IndexId, storedDelay);
            if (!hideIpInfo)
            {
                ProfileExManager.Instance.SetTestExitInfo(it.IndexId, null);
            }
            collector?.Record(it.IndexId, storedDelay, null);
            await UpdateRealDelayFunc(it.IndexId, storedDelay, null);
            completedIds.TryAdd(it.IndexId, 0);
        }
        return storedDelay;
    }

    /// <summary>
    /// Fetches the real exit through this line's own local proxy port. The
    /// handler is pinned to 127.0.0.1:{port} of the test core for this line,
    /// so the geo-IP request cannot be rerouted through the system proxy or
    /// a TUN/global route and report some other exit. Failures are logged
    /// with their concrete reason and returned for display in the list.
    /// </summary>
    private async Task<ExitLookupResult> FetchExitInfoAsync(int port, CancellationToken ct)
    {
        var configuredUrl = _config?.SpeedTestItem?.IPAPIUrl;
        try
        {
            using var handler = HttpClientHelper.CreateProxySocketsHttpHandler(port, new());
            using var downloadHandle = new DownloadService
            {
                Handler = handler,
                DisposeHandler = false,
            };
            var lookup = await ConnectionHandler.GetExitLookup(downloadHandle, configuredUrl, ct);
            if (lookup.Exit == null)
            {
                Logging.SaveLog(
                    $"Real exit lookup failed via proxy port {port}: {lookup.FormatIpInfoLine()} " +
                    $"(kind={lookup.FailureKind}, url={lookup.SourceUrl ?? ConnectionHandler.GetEffectiveIPApiUrl(configuredUrl)})");
            }
            return lookup;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Logging.SaveLog(_tag, ex);
            return ExitLookupResult.Failure(ExitLookupFailureKind.Unknown, ex.Message?.Trim(),
                sourceUrl: ConnectionHandler.GetEffectiveIPApiUrl(configuredUrl));
        }
    }

    private async Task UpdateRealDelayFunc(string indexId, int storedDelay, ExitLookupResult? lookup, bool isBest = false)
    {
        var hideIpInfo = _config?.UiItem?.HideColumnIpInfo ?? false;
        var exit = lookup?.Exit;
        await _updateFunc?.Invoke(new SpeedTestResult
        {
            IndexId = indexId,
            Delay = ExitInfoFormatter.FormatDelayLine(storedDelay, exit?.CountryCode, isBest),
            DelayMs = storedDelay,
            IsRealDelay = true,
            IsBestDelay = isBest,
            ExitIp = exit?.Ip,
            ExitCountryCode = exit?.CountryCode,
            ExitCity = exit?.City,
            IpInfo = hideIpInfo
                ? ResUI.SpeedtestingSkip
                : lookup?.FormatIpInfoLine() ?? ExitInfoFormatter.FormatExitLine(exit),
        });
    }

    private async Task EmitBestDelayAsync(RealDelayCollector collector, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var bestId = collector.BestId;
        if (bestId.IsNullOrEmpty())
        {
            return;
        }

        ProfileExManager.Instance.SetBestDelay(bestId, collector.Delays.Keys);
        var lookup = collector.TryGetLookup(bestId, out var bestLookup) ? bestLookup : null;
        await UpdateRealDelayFunc(bestId, collector.Delays[bestId], lookup, isBest: true);
    }

    private async Task DoSpeedTest(ServerTestItem it,
        ConcurrentDictionary<string, byte> completedIds, CancellationToken ct = default)
    {
        await UpdateFunc(it.IndexId, "", ResUI.Speedtesting);

        var handler = HttpClientHelper.CreateProxySocketsHttpHandler(it.Port, new());
        var url = _config.SpeedTestItem.SpeedTestUrl;
        var timeout = _config.SpeedTestItem.SpeedTestTimeout;
        using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(timeout));
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct, timeoutCts.Token);
        var linkedCt = linkedCts.Token;
        using var downloadHandle = new DownloadService
        {
            Handler = handler,
            DisposeHandler = true,
        };
        await downloadHandle.DownloadDataAsync(url, async (success, msg) =>
        {
            decimal.TryParse(msg, out var dec);
            if (dec > 0)
            {
                ProfileExManager.Instance.SetTestSpeed(it.IndexId, dec);
            }
            await UpdateFunc(it.IndexId, "", msg);
        }, linkedCt);
        completedIds.TryAdd(it.IndexId, 0);
    }

    private async Task<int> DoUdpTest(ServerTestItem it,
        ConcurrentDictionary<string, byte> completedIds, CancellationToken ct = default)
    {
        var responseTime = -1;
        try
        {
            var udpService = UdpTestService.CreateFromTarget(_config?.SpeedTestItem.UdpTestTarget, out var udpTestUrl);
            responseTime = (int)(await udpService.SendUdpRequestAsync(udpTestUrl, it.Port, ct)).TotalMilliseconds;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            // Ignore
        }

        ProfileExManager.Instance.SetTestDelay(it.IndexId, responseTime);
        await UpdateFunc(it.IndexId, responseTime.ToString());
        completedIds.TryAdd(it.IndexId, 0);
        return responseTime;
    }

    private async Task<int> GetTcpingTime(string? url, int port, CancellationToken ct = default)
    {
        var responseTime = -1;

        if (url.IsNullOrEmpty() || port <= 0)
        {
            return responseTime;
        }

        if (!IPAddress.TryParse(url, out var ipAddress))
        {
            var ipHostInfo = await Dns.GetHostEntryAsync(url, ct);
            ipAddress = ipHostInfo.AddressList.First();
        }

        IPEndPoint endPoint = new(ipAddress, port);
        using Socket clientSocket = new(endPoint.AddressFamily, SocketType.Stream, ProtocolType.Tcp);

        var timer = Stopwatch.StartNew();
        try
        {
            using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct, timeoutCts.Token);
            await clientSocket.ConnectAsync(endPoint, linkedCts.Token).ConfigureAwait(false);
            responseTime = (int)timer.ElapsedMilliseconds;
        }
        catch
        {
            // Ignore
        }
        finally
        {
            timer.Stop();
        }
        return responseTime;
    }

    private List<List<ServerTestItem>> GetTestBatchItem(List<ServerTestItem> lstSelected, int pageSize)
    {
        List<List<ServerTestItem>> lstTest = [];
        if (lstSelected.Count == 0)
        {
            return lstTest;
        }

        pageSize = Math.Max(pageSize, 1);
        var lst1 = lstSelected.Where(t => t.CoreType == ECoreType.Xray).ToList();
        var lst2 = lstSelected.Where(t => t.CoreType == ECoreType.sing_box).ToList();

        for (var num = 0; num < (int)Math.Ceiling(lst1.Count * 1.0 / pageSize); num++)
        {
            lstTest.Add(lst1.Skip(num * pageSize).Take(pageSize).ToList());
        }
        for (var num = 0; num < (int)Math.Ceiling(lst2.Count * 1.0 / pageSize); num++)
        {
            lstTest.Add(lst2.Skip(num * pageSize).Take(pageSize).ToList());
        }

        return lstTest;
    }

    private async Task UpdateFunc(string indexId, string delay, string speed = "")
    {
        await _updateFunc?.Invoke(new() { IndexId = indexId, Delay = delay, Speed = speed });
        if (indexId.IsNotEmpty() && speed.IsNotEmpty())
        {
            ProfileExManager.Instance.SetTestMessage(indexId, speed);
        }
    }

    private async Task UpdateIpInfoFunc(string indexId, string ip)
    {
        await _updateFunc?.Invoke(new() { IndexId = indexId, IpInfo = ip });
    }
}

/// <summary>
/// Collects the real delays (and observed exits) of one whole speedtest run
/// across all batches/retests so the fastest line can be marked "best" at
/// the end of the run.
/// </summary>
internal sealed class RealDelayCollector
{
    private readonly ConcurrentDictionary<string, int> _delays = new();
    private readonly ConcurrentDictionary<string, ExitLookupResult?> _lookups = new();

    public IReadOnlyDictionary<string, int> Delays => _delays;

    public string? BestId => RealDelayUtils.FindBestDelayId(_delays);

    public void Record(string indexId, int storedDelay, ExitLookupResult? lookup)
    {
        if (indexId.IsNullOrEmpty())
        {
            return;
        }
        _delays[indexId] = storedDelay;
        _lookups[indexId] = lookup;
    }

    public bool TryGetLookup(string indexId, out ExitLookupResult? lookup)
    {
        return _lookups.TryGetValue(indexId, out lookup);
    }

    public bool TryGetExit(string indexId, out ExitInfo? exit)
    {
        var found = _lookups.TryGetValue(indexId, out var lookup);
        exit = lookup?.Exit;
        return found;
    }
}

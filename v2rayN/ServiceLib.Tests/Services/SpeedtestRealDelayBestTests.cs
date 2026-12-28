using ServiceLib.Tests.CoreConfig;

namespace ServiceLib.Tests.Services;

[NotInParallel]
public class SpeedtestRealDelayBestTests
{
    [Test]
    public async Task EmitBestDelay_ShouldMarkFastestRealDelayLineAsBest()
    {
        var prefix = Guid.NewGuid().ToString("N");
        var fastId = $"{prefix}-fast";
        var slowId = $"{prefix}-slow";
        var failedId = $"{prefix}-failed";
        var timeoutId = $"{prefix}-timeout";

        var exit = ExitInfo.TryCreate("93.184.216.34", "GB", "London");
        ProfileExManager.Instance.SetTestDelay(fastId, 80);
        ProfileExManager.Instance.SetTestExitInfo(fastId, exit);
        ProfileExManager.Instance.SetTestDelay(slowId, 300);
        ProfileExManager.Instance.SetTestDelay(failedId, -1);
        ProfileExManager.Instance.SetTestDelay(timeoutId, -2);

        var results = new List<SpeedTestResult>();
        var service = new SpeedtestService(CoreConfigTestFactory.CreateConfig(), result =>
        {
            results.Add(result);
            return Task.CompletedTask;
        });
        var collector = CreateCollector();
        Record(collector, fastId, 80, exit);
        Record(collector, slowId, 300, ExitInfo.TryCreate("8.8.8.8", "US", "Ashburn"));
        Record(collector, failedId, -1, null);
        Record(collector, timeoutId, -2, null);

        await InvokeEmitBest(service, collector);

        await results.Count.Should().BeEqualTo(1);
        var best = results[0];
        await best.IndexId.Should().BeEqualTo(fastId);
        await best.IsBestDelay.Should().BeTrue();
        await best.IsRealDelay.Should().BeTrue();
        await best.DelayMs.Should().BeEqualTo((int?)80);
        await best.ExitCountryCode.Should().BeEqualTo("GB");
        await best.Delay.Should().Contain("80 ms");
        await best.Delay.Should().Contain("🇬🇧");
        await best.Delay.Should().Contain("★");

        var profileExs = await ProfileExManager.Instance.GetProfileExs();
        await profileExs.First(t => t.IndexId == fastId).IsBestDelay.Should().BeTrue();
        await profileExs.First(t => t.IndexId == slowId).IsBestDelay.Should().BeFalse();
        await profileExs.First(t => t.IndexId == fastId).ExitCountryCode.Should().BeEqualTo("GB");
        await profileExs.First(t => t.IndexId == fastId).ExitCity.Should().BeEqualTo("London");
    }

    [Test]
    public async Task EmitBestDelay_NoSuccessfulLine_ShouldEmitNothing()
    {
        var prefix = Guid.NewGuid().ToString("N");
        var results = new List<SpeedTestResult>();
        var service = new SpeedtestService(CoreConfigTestFactory.CreateConfig(), result =>
        {
            results.Add(result);
            return Task.CompletedTask;
        });
        var collector = CreateCollector();
        Record(collector, $"{prefix}-failed", -1, null);
        Record(collector, $"{prefix}-timeout", -2, null);

        await InvokeEmitBest(service, collector);

        await results.Count.Should().BeEqualTo(0);
    }

    [Test]
    public async Task SetTestExitInfoAndBestDelay_ShouldPersistExitFields()
    {
        TestDatabase.Initialize();
        var manager = new ProfileExManager();
        var bestId = Guid.NewGuid().ToString("N");
        var otherId = Guid.NewGuid().ToString("N");

        try
        {
            manager.SetTestDelay(bestId, 97);
            manager.SetTestExitInfo(bestId, ExitInfo.TryCreate("93.184.216.34", "GB", "London"));
            manager.SetTestDelay(otherId, 200);
            manager.SetTestExitInfo(otherId, null);
            manager.SetBestDelay(bestId, [bestId, otherId]);

            await manager.SaveTo();

            var savedFast = await SQLiteHelper.Instance.TableAsync<ProfileExItem>()
                .Where(t => t.IndexId == bestId).FirstAsync();
            await savedFast.ExitIp.Should().BeEqualTo("93.184.216.34");
            await savedFast.ExitCountryCode.Should().BeEqualTo("GB");
            await savedFast.ExitCity.Should().BeEqualTo("London");
            await savedFast.IsBestDelay.Should().BeTrue();
            await savedFast.IpInfo.Should().Contain("93.184.216.34");
            await savedFast.IpInfo.Should().Contain("London");

            var savedOther = await SQLiteHelper.Instance.TableAsync<ProfileExItem>()
                .Where(t => t.IndexId == otherId).FirstAsync();
            await savedOther.IsBestDelay.Should().BeFalse();
            await (savedOther.ExitIp == null).Should().BeTrue();
            await savedOther.IpInfo.Should().BeEqualTo(ExitInfoFormatter.ExitUnknownLabel);
        }
        finally
        {
            await SQLiteHelper.Instance.DeleteAsync(new ProfileExItem { IndexId = bestId });
            await SQLiteHelper.Instance.DeleteAsync(new ProfileExItem { IndexId = otherId });
        }
    }

    private static object CreateCollector()
    {
        var type = typeof(SpeedtestService).Assembly.GetType("ServiceLib.Services.RealDelayCollector")!;
        return Activator.CreateInstance(type, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
            null, null, null)!;
    }

    [Test]
    public async Task EmitBestDelay_FailedExitLookup_ShouldKeepConcreteReason()
    {
        var prefix = Guid.NewGuid().ToString("N");
        var bestId = $"{prefix}-best";
        var failedLookup = ExitLookupResult.Failure(ExitLookupFailureKind.HttpStatus, "HTTP 403",
            sourceUrl: "https://api.ip.sb/geoip", httpStatusCode: 403);

        var results = new List<SpeedTestResult>();
        var service = new SpeedtestService(CoreConfigTestFactory.CreateConfig(), result =>
        {
            results.Add(result);
            return Task.CompletedTask;
        });
        var collector = CreateCollector();
        RecordLookup(collector, bestId, 80, failedLookup);
        RecordLookup(collector, $"{prefix}-other", 300, null);

        await InvokeEmitBest(service, collector);

        await results.Count.Should().BeEqualTo(1);
        var best = results[0];
        await best.IsBestDelay.Should().BeTrue();
        await (best.ExitIp == null).Should().BeTrue();
        await best.IpInfo.Should().Contain("403");
        await best.Delay.Should().Contain("80 ms");
        await best.Delay.Should().Contain("★");
    }

    private static void Record(object collector, string indexId, int storedDelay, ExitInfo? exit)
    {
        RecordLookup(collector, indexId, storedDelay,
            exit == null ? null : ExitLookupResult.FromExit(exit));
    }

    private static void RecordLookup(object collector, string indexId, int storedDelay, ExitLookupResult? lookup)
    {
        var method = collector.GetType().GetMethod("Record")!;
        method.Invoke(collector, [indexId, storedDelay, lookup]);
    }

    private static async Task InvokeEmitBest(SpeedtestService service, object collector)
    {
        var method = typeof(SpeedtestService).GetMethod("EmitBestDelayAsync",
            BindingFlags.Instance | BindingFlags.NonPublic)!;
        await (Task)method.Invoke(service, [collector, CancellationToken.None])!;
    }
}

using ServiceLib.Tests.CoreConfig;

namespace ServiceLib.Tests.Common;

[NotInParallel]
public class RealDelayUtilsTests
{
    [Test]
    [Arguments("300,100,200", 200)]
    [Arguments("100", 100)]
    [Arguments("100,200", 150)]
    [Arguments("10,20,30,40", 25)]
    [Arguments("0,-1,55", 55)]
    public async Task Median_ShouldUseMiddleSample(string samplesCsv, int expected)
    {
        var samples = samplesCsv.Split(',').Select(int.Parse).ToArray();
        await RealDelayUtils.Median(samples).Should().BeEqualTo(expected);
    }

    [Test]
    public async Task Median_NoSuccessfulSample_ShouldReturnNull()
    {
        await (RealDelayUtils.Median([]) == null).Should().BeTrue();
        await (RealDelayUtils.Median([0, -1, -2]) == null).Should().BeTrue();
        await (RealDelayUtils.Median(null) == null).Should().BeTrue();
    }

    [Test]
    public async Task FindBestDelayId_ShouldPickSmallestPositiveWithDeterministicTieBreak()
    {
        var delays = new Dictionary<string, int>
        {
            ["b"] = 120,
            ["a"] = 120,
            ["c"] = 250,
            ["failed"] = -1,
            ["timeout"] = -2,
            ["untested"] = 0,
        };
        await RealDelayUtils.FindBestDelayId(delays).Should().BeEqualTo("a");
        await RealDelayUtils.FindBestDelayId(new Dictionary<string, int> { ["x"] = -1 }).Should().BeNull();
        await RealDelayUtils.FindBestDelayId(new Dictionary<string, int>()).Should().BeNull();
        await RealDelayUtils.FindBestDelayId(null).Should().BeNull();
    }

    [Test]
    public async Task MeasureAsync_ThreeSuccessfulAttempts_ShouldTakeMedian()
    {
        var calls = 0;
        var outcomes = new Queue<Task<int>>(
        [
            Task.FromResult(300),
            Task.FromResult(100),
            Task.FromResult(200),
        ]);

        var measurement = await RealDelayUtils.MeasureAsync(_ =>
        {
            calls++;
            return outcomes.Dequeue();
        });

        await calls.Should().BeEqualTo(3);
        await measurement.Samples.Should().BeEquivalentTo(new[] { 300, 100, 200 }, EqualityComparer<int>.Default);
        await measurement.MedianMs.Should().BeEqualTo(200);
        await measurement.Status.Should().BeEqualTo(RealDelayStatus.Success);
        await measurement.StoredDelay.Should().BeEqualTo(200);
    }

    [Test]
    public async Task MeasureAsync_PartialFailures_ShouldUseMedianOfSuccesses()
    {
        var outcomes = new Queue<Func<Task<int>>>([
            () => Task.FromResult(120),
            () => throw new HttpRequestException("boom"),
            () => Task.FromResult(180),
        ]);

        var measurement = await RealDelayUtils.MeasureAsync(_ => outcomes.Dequeue()());

        await measurement.MedianMs.Should().BeEqualTo(150);
        await measurement.Status.Should().BeEqualTo(RealDelayStatus.Success);
        await measurement.FailureCount.Should().BeEqualTo(1);
    }

    [Test]
    public async Task MeasureAsync_AllTimeouts_ShouldBeTimeoutNotFakeMs()
    {
        var measurement = await RealDelayUtils.MeasureAsync(
            _ => throw new TaskCanceledException("attempt timeout"));

        await (measurement.MedianMs == null).Should().BeTrue();
        await measurement.TimeoutCount.Should().BeEqualTo(3);
        await measurement.Status.Should().BeEqualTo(RealDelayStatus.Timeout);
        await measurement.StoredDelay.Should().BeEqualTo(-2);
    }

    [Test]
    public async Task MeasureAsync_AllFailures_ShouldBeFailureNotFakeMs()
    {
        var measurement = await RealDelayUtils.MeasureAsync(
            _ => throw new HttpRequestException("connection refused"));

        await (measurement.MedianMs == null).Should().BeTrue();
        await measurement.FailureCount.Should().BeEqualTo(3);
        await measurement.Status.Should().BeEqualTo(RealDelayStatus.Failed);
        await measurement.StoredDelay.Should().BeEqualTo(-1);
    }

    [Test]
    public async Task MeasureAsync_NonPositiveResults_ShouldCountAsFailures()
    {
        var measurement = await RealDelayUtils.MeasureAsync(_ => Task.FromResult(-1));
        await measurement.Status.Should().BeEqualTo(RealDelayStatus.Failed);
        await measurement.StoredDelay.Should().BeEqualTo(-1);
    }

    [Test]
    public async Task MeasureAsync_CallerCancellation_ShouldPropagate()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var threw = false;
        try
        {
            await RealDelayUtils.MeasureAsync(_ => Task.FromResult(1), ct: cts.Token);
        }
        catch (OperationCanceledException)
        {
            threw = true;
        }
        await threw.Should().BeTrue();
    }

    [Test]
    public async Task SortKeys_FailuresAndTimeouts_ShouldSortLastInBothDirections()
    {
        var items = new[]
        {
            ("failed", -1),
            ("fast", 45),
            ("timeout", -2),
            ("slow", 250),
            ("untested", 0),
        };

        var ascending = items.OrderBy(t => RealDelayUtils.AscendingSortKey(t.Item2))
            .Select(t => t.Item1).ToList();
        await ascending.Take(2).Should().BeEquivalentTo(new[] { "fast", "slow" }, StringComparer.Ordinal);
        await ascending[0].Should().BeEqualTo("fast");
        await ascending[1].Should().BeEqualTo("slow");

        var descending = items.OrderBy(t => RealDelayUtils.DescendingSortKey(t.Item2))
            .Select(t => t.Item1).ToList();
        await descending[0].Should().BeEqualTo("slow");
        await descending[1].Should().BeEqualTo("fast");
    }

    [Test]
    public async Task GetRealPingMeasurement_FakeHandler_ShouldRunThreeRealAttempts()
    {
        CoreConfigTestFactory.BindAppManagerConfig(CoreConfigTestFactory.CreateConfig());
        var handler = new CountingHandler();
        using var client = new HttpClient(handler, disposeHandler: false);

        var measurement = await ConnectionHandler.GetRealPingMeasurement(client);

        await handler.Calls.Should().BeEqualTo(3);
        await measurement.Samples.Count.Should().BeEqualTo(3);
        await (measurement.MedianMs is > 0).Should().BeTrue();
    }

    [Test]
    public async Task GetRealPingMeasurement_FailingHandler_ShouldFailAfterThreeAttempts()
    {
        CoreConfigTestFactory.BindAppManagerConfig(CoreConfigTestFactory.CreateConfig());
        var handler = new CountingHandler(throwMode: true);
        using var client = new HttpClient(handler, disposeHandler: false);

        var measurement = await ConnectionHandler.GetRealPingMeasurement(client);

        await handler.Calls.Should().BeEqualTo(3);
        await measurement.Status.Should().BeEqualTo(RealDelayStatus.Failed);
        await measurement.StoredDelay.Should().BeEqualTo(-1);
    }

    [Test]
    public async Task GetRealPingMeasurement_TimingOutHandler_ShouldBeTimeout()
    {
        CoreConfigTestFactory.BindAppManagerConfig(CoreConfigTestFactory.CreateConfig());
        var handler = new CountingHandler(timeoutMode: true);
        using var client = new HttpClient(handler, disposeHandler: false);

        var measurement = await ConnectionHandler.GetRealPingMeasurement(client);

        await handler.Calls.Should().BeEqualTo(3);
        await measurement.Status.Should().BeEqualTo(RealDelayStatus.Timeout);
        await measurement.StoredDelay.Should().BeEqualTo(-2);
    }

    private sealed class CountingHandler(bool throwMode = false, bool timeoutMode = false) : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Calls++;
            if (timeoutMode)
            {
                throw new TaskCanceledException("attempt timed out");
            }
            if (throwMode)
            {
                throw new HttpRequestException("connection refused");
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent));
        }
    }
}

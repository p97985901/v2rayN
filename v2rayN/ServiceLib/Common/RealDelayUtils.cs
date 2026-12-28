namespace ServiceLib.Common;

public enum RealDelayStatus
{
    Success,
    Timeout,
    Failed,
}

/// <summary>
/// Outcome of one line's real-delay measurement: the successful samples, how
/// many attempts timed out and how many failed for another reason.
/// </summary>
public sealed record RealDelayMeasurement(
    IReadOnlyList<int> Samples,
    int TimeoutCount,
    int FailureCount)
{
    public int? MedianMs => RealDelayUtils.Median(Samples);

    public RealDelayStatus Status =>
        MedianMs is > 0
            ? RealDelayStatus.Success
            : TimeoutCount > 0
                ? RealDelayStatus.Timeout
                : RealDelayStatus.Failed;

    /// <summary>
    /// Value persisted in ProfileExItem.Delay: median ms on success,
    /// -2 on timeout, -1 on failure. Failed lines never get a fake ms value.
    /// </summary>
    public int StoredDelay => MedianMs ?? (Status == RealDelayStatus.Timeout
        ? RealDelayUtils.TimeoutStoredDelay
        : RealDelayUtils.FailedStoredDelay);
}

/// <summary>
/// Pure helpers for real (full round-trip) delay measurement and sorting.
/// Every attempt is a complete request through the line's own proxy port —
/// tunnel establishment and protocol/TLS handshake included — never a bare
/// TCP-connect estimate. The line delay is the median of the samples.
/// </summary>
public static class RealDelayUtils
{
    public const int DefaultAttempts = 3;
    public const int TimeoutStoredDelay = ExitInfoFormatter.TimeoutStoredDelay;
    public const int FailedStoredDelay = ExitInfoFormatter.FailedStoredDelay;

    /// <summary>
    /// Median of the positive samples; null when there is no successful
    /// sample. For an even sample count the average of the two middle
    /// values (rounded) is used.
    /// </summary>
    public static int? Median(IEnumerable<int>? samples)
    {
        if (samples == null)
        {
            return null;
        }
        var sorted = samples.Where(x => x > 0).OrderBy(x => x).ToList();
        if (sorted.Count == 0)
        {
            return null;
        }
        var middle = sorted.Count / 2;
        if (sorted.Count % 2 == 1)
        {
            return sorted[middle];
        }
        return (int)Math.Round((sorted[middle - 1] + sorted[middle]) / 2.0);
    }

    /// <summary>
    /// The IndexId with the smallest positive delay. Ties are broken by
    /// IndexId (ordinal) so the result is deterministic.
    /// </summary>
    public static string? FindBestDelayId(IReadOnlyDictionary<string, int>? delays)
    {
        if (delays == null || delays.Count == 0)
        {
            return null;
        }
        return delays
            .Where(kv => kv.Value > 0)
            .OrderBy(kv => kv.Value)
            .ThenBy(kv => kv.Key, StringComparer.Ordinal)
            .Select(kv => kv.Key)
            .FirstOrDefault();
    }

    /// <summary>Ascending sort key: real delays first, failures/timeouts/untested last.</summary>
    public static int AscendingSortKey(int storedDelay)
    {
        return storedDelay > 0 ? storedDelay : int.MaxValue;
    }

    /// <summary>
    /// Key for an ascending OrderBy that yields descending real delays with
    /// failures/timeouts/untested last.
    /// </summary>
    public static int DescendingSortKey(int storedDelay)
    {
        return storedDelay > 0 ? -storedDelay : int.MaxValue;
    }

    /// <summary>
    /// Runs <paramref name="attempts"/> real requests sequentially and
    /// aggregates them. An attempt that returns a non-positive value counts
    /// as a failure; an attempt cancelled by its own per-attempt timeout
    /// (not by <paramref name="ct"/>) counts as a timeout; any other
    /// exception counts as a failure. Cancellation of <paramref name="ct"/>
    /// itself is propagated.
    /// </summary>
    public static async Task<RealDelayMeasurement> MeasureAsync(
        Func<CancellationToken, Task<int>> attempt,
        int attempts = DefaultAttempts,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(attempt);
        attempts = Math.Max(1, attempts);

        var samples = new List<int>(attempts);
        var timeoutCount = 0;
        var failureCount = 0;

        for (var i = 0; i < attempts; i++)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var sample = await attempt(ct).ConfigureAwait(false);
                if (sample > 0)
                {
                    samples.Add(sample);
                }
                else
                {
                    failureCount++;
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (OperationCanceledException)
            {
                // The attempt's own timeout fired (its linked token), not ours.
                timeoutCount++;
            }
            catch (TimeoutException)
            {
                timeoutCount++;
            }
            catch (Exception)
            {
                failureCount++;
            }
        }

        return new RealDelayMeasurement(samples, timeoutCount, failureCount);
    }
}

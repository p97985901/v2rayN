namespace ServiceLib.Models.Dto;

public class SpeedTestResult
{
    public string? IndexId { get; set; }

    public string? Delay { get; set; }

    public string? Speed { get; set; }

    public string? IpInfo { get; set; }

    /// <summary>
    /// Numeric stored delay for real-ping results: median ms (&gt;0), -2 for
    /// timeout and -1 for failure. Null for non-delay updates.
    /// </summary>
    public int? DelayMs { get; set; }

    /// <summary>True when Delay/DelayMs comes from the 3-request real-ping measurement.</summary>
    public bool IsRealDelay { get; set; }

    /// <summary>True only on the final "best line" update emitted after a real-ping run.</summary>
    public bool IsBestDelay { get; set; }

    public string? ExitIp { get; set; }

    public string? ExitCountryCode { get; set; }

    public string? ExitCity { get; set; }
}

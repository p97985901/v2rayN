namespace ServiceLib.Models.Entities;

public class ProfileExItem
{
    [PrimaryKey]
    public string IndexId { get; set; }

    public int Delay { get; set; }
    public decimal Speed { get; set; }
    public int Sort { get; set; }
    public string? Message { get; set; }
    public string? IpInfo { get; set; }

    // Real exit observed through this line during the real-delay test.
    // IpInfo keeps the formatted display line for backwards compatibility.
    public string? ExitIp { get; set; }
    public string? ExitCountryCode { get; set; }
    public string? ExitCity { get; set; }
    public bool IsBestDelay { get; set; }
}

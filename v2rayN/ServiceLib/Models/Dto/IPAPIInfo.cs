namespace ServiceLib.Models.Dto;

internal class IPAPIInfo
{
    public string? ip { get; set; }
    public string? clientIp { get; set; }
    public string? ip_addr { get; set; }
    public string? query { get; set; }
    public string? country { get; set; }
    public string? country_name { get; set; }
    public string? country_code { get; set; }
    public string? countryCode { get; set; }
    public string? city { get; set; }
    public string? city_name { get; set; }
    public string? region { get; set; }
    public LocationInfo? location { get; set; }
}

public class LocationInfo
{
    public string? country_code { get; set; }
    public string? country { get; set; }
    public string? city { get; set; }
    public string? name { get; set; }
}

/// <summary>
/// Raw geo-IP result for one exit check. Use <see cref="ToExitInfo"/> for the
/// filtered real exit: fake-IP/private/CGNAT/loopback addresses yield null.
/// </summary>
public readonly record struct IpInfoResult(string Country, string? Ip, string? City = null, string? CountryName = null)
{
    public ExitInfo? ToExitInfo()
    {
        return ExitInfo.TryCreate(Ip, Country, City, CountryName);
    }

    public override string ToString()
    {
        var exit = ToExitInfo();
        return exit != null ? exit.FormatExitLine() : ExitInfoFormatter.ExitUnknownLabel;
    }
}

using System.Globalization;

namespace ServiceLib.Common;

/// <summary>
/// A real public exit observed through a specific proxy line: public IP,
/// ISO country code and city. The country code may be null when the geo-IP
/// service returns a public IP without a usable country.
/// </summary>
public sealed record ExitInfo(string Ip, string? CountryCode, string? City)
{
    public string? ChineseCountryName => CountryCatalog.ChineseNameForCode(CountryCode);

    public string? EnglishCountryName => CountryCatalog.EnglishNameForCode(CountryCode);

    public string FormatExitLine() => ExitInfoFormatter.FormatExitLine(this);

    public string FormatDelayLine(int storedDelay, bool isBest = false)
    {
        return ExitInfoFormatter.FormatDelayLine(storedDelay, CountryCode, isBest);
    }

    /// <summary>
    /// Creates an exit only when the IP is a real public address. Fake-IP
    /// (198.18.0.0/15), private, CGNAT, loopback and other non-public
    /// addresses are rejected so they are never shown as a real exit.
    /// </summary>
    public static ExitInfo? TryCreate(string? ip, string? countryCodeOrName, string? city, string? countryName = null)
    {
        if (!PublicIpUtils.TryParsePublicIp(ip, out var publicIp))
        {
            return null;
        }

        var code = CountryCatalog.NormalizeCode(countryCodeOrName)
            ?? CountryCatalog.NormalizeCode(countryName)
            ?? (CountryCatalog.TryResolveExactName(countryCodeOrName, out var byCode) ? byCode : null)
            ?? (CountryCatalog.TryResolveExactName(countryName, out var byName) ? byName : null);

        var cleanCity = city?.Trim();
        if (cleanCity.IsNullOrEmpty() || cleanCity == "-")
        {
            cleanCity = null;
        }

        return new ExitInfo(publicIp, code, cleanCity);
    }
}

/// <summary>
/// Decides whether an address can be a real public exit IP.
/// </summary>
public static class PublicIpUtils
{
    public static bool IsPublicIp(string? value)
    {
        return TryParsePublicIp(value, out _);
    }

    public static bool TryParsePublicIp(string? value, out string ip)
    {
        ip = string.Empty;
        if (value.IsNullOrEmpty() || !IPAddress.TryParse(value.Trim(), out var address))
        {
            return false;
        }
        if (!IsPublicIp(address))
        {
            return false;
        }
        ip = address.ToString();
        return true;
    }

    /// <summary>
    /// True for the fake-IP benchmarking range 198.18.0.0/15
    /// (198.18.0.0 – 198.19.255.255) assigned by TUN/fake-ip stacks.
    /// </summary>
    public static bool IsFakeIp(string? value)
    {
        if (value.IsNullOrEmpty() || !IPAddress.TryParse(value.Trim(), out var address))
        {
            return false;
        }
        return IsFakeIp(address);
    }

    public static bool IsFakeIp(IPAddress? address)
    {
        if (address == null)
        {
            return false;
        }
        var ip = Unmap(address);
        if (ip.AddressFamily != AddressFamily.InterNetwork)
        {
            return false;
        }
        var bytes = ip.GetAddressBytes();
        return bytes[0] == 198 && (bytes[1] == 18 || bytes[1] == 19);
    }

    public static bool IsPublicIp(IPAddress? address)
    {
        if (address == null)
        {
            return false;
        }
        var ip = Unmap(address);
        if (ip.IsLoopback || IPAddress.IsLoopback(ip) || ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any))
        {
            return false;
        }
        var bytes = ip.GetAddressBytes();
        return ip.AddressFamily == AddressFamily.InterNetworkV6
            ? IsPublicIPv6(bytes)
            : IsPublicIPv4(bytes);
    }

    private static IPAddress Unmap(IPAddress address)
    {
        return address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
    }

    private static bool IsPublicIPv4(byte[] b)
    {
        if (b[0] == 0) // 0.0.0.0/8 "this host on this network"
        {
            return false;
        }
        if (b[0] == 10) // private
        {
            return false;
        }
        if (b[0] == 100 && b[1] >= 64 && b[1] <= 127) // CGNAT 100.64.0.0/10
        {
            return false;
        }
        if (b[0] == 127) // loopback
        {
            return false;
        }
        if (b[0] == 169 && b[1] == 254) // link-local
        {
            return false;
        }
        if (b[0] == 172 && b[1] >= 16 && b[1] <= 31) // private 172.16.0.0/12
        {
            return false;
        }
        if (b[0] == 192 && b[1] == 0 && b[2] == 0) // 192.0.0.0/24 (incl. 192.0.0.0/29)
        {
            return false;
        }
        if (b[0] == 192 && b[1] == 0 && b[2] == 2) // TEST-NET-1 documentation
        {
            return false;
        }
        if (b[0] == 192 && b[1] == 168) // private
        {
            return false;
        }
        if (b[0] == 198 && (b[1] == 18 || b[1] == 19)) // fake-IP / benchmarking 198.18.0.0/15
        {
            return false;
        }
        if (b[0] == 198 && b[1] == 51 && b[2] == 100) // TEST-NET-2 documentation
        {
            return false;
        }
        if (b[0] == 203 && b[1] == 0 && b[2] == 113) // TEST-NET-3 documentation
        {
            return false;
        }
        if (b[0] >= 224) // multicast (224/4) and reserved/broadcast (240/4)
        {
            return false;
        }
        return true;
    }

    private static bool IsPublicIPv6(byte[] b)
    {
        // Only global unicast 2000::/3 is a real public exit today; this
        // rejects loopback, unspecified, link-local/mac, unique-local fc00::/7,
        // multicast ff00::/8, discard/NAT64 and other special ranges up front.
        if ((b[0] & 0xE0) != 0x20)
        {
            return false;
        }
        if (b[0] == 0x20 && b[1] == 0x01 && b[2] == 0x0D && b[3] == 0xB8) // documentation 2001:db8::/32
        {
            return false;
        }
        return true;
    }
}

/// <summary>
/// Formatting of the real-delay and real-exit list cells:
///
///   Delay column: "97 ms 🇬🇧 英国" (plus " ★最佳" for the fastest line)
///   Exit column:  "出口 IP 1.2.3.4 · London", or "出口未知" when no public
///                  exit was observed.
///
/// Stored delays use the historical convention: &gt;0 = ms, 0 = untested,
/// -1 = failed, and -2 = timeout. Timeout/failed never render a fake ms value.
/// </summary>
public static class ExitInfoFormatter
{
    public const int TimeoutStoredDelay = -2;
    public const int FailedStoredDelay = -1;

    public static string CountryDisplayName(string? countryCode)
    {
        var info = CountryCatalog.TryGetByCode(countryCode, out var country) ? country : null;
        if (info == null)
        {
            return CountryCatalog.NormalizeCode(countryCode) ?? string.Empty;
        }
        return IsChineseUiCulture() ? info.ChineseName : info.EnglishName;
    }

    private static bool IsChineseUiCulture()
    {
        var culture = ResUI.Culture ?? CultureInfo.CurrentUICulture;
        return culture.TwoLetterISOLanguageName.Equals("zh", StringComparison.OrdinalIgnoreCase)
            || culture.Name.StartsWith("zh", StringComparison.OrdinalIgnoreCase);
    }

    public static string TimeoutLabel => ResUI.RealDelayTimeout ?? "超时";
    public static string FailedLabel => ResUI.RealDelayFailed ?? "失败";
    public static string BestLabel => ResUI.RealDelayBest ?? "最佳";
    public static string ExitUnknownLabel => ResUI.ExitUnknown ?? "出口未知";

    public static string FormatDelayLine(int storedDelay, string? exitCountryCode, bool isBest = false,
        string? countryDisplayName = null, string? timeoutLabel = null, string? failedLabel = null,
        string? bestLabel = null)
    {
        if (storedDelay == TimeoutStoredDelay)
        {
            return timeoutLabel ?? TimeoutLabel;
        }
        if (storedDelay < 0)
        {
            return failedLabel ?? FailedLabel;
        }
        if (storedDelay == 0)
        {
            return string.Empty;
        }

        var core = $"{storedDelay} ms";
        var code = CountryCatalog.NormalizeCode(exitCountryCode);
        if (code != null)
        {
            var flag = CountryCatalog.FlagForCode(code);
            var name = countryDisplayName ?? CountryDisplayName(code);
            if (flag.IsNotEmpty())
            {
                core += $" {flag}";
            }
            if (name.IsNotEmpty())
            {
                core += $" {name}";
            }
        }
        if (isBest)
        {
            core += $" ★{bestLabel ?? BestLabel}";
        }
        return core;
    }

    public static string FormatExitLine(ExitInfo? exit, string? unknownLabel = null,
        string? formatWithCity = null, string? formatWithoutCity = null)
    {
        if (exit == null || !PublicIpUtils.IsPublicIp(exit.Ip))
        {
            return unknownLabel ?? ExitUnknownLabel;
        }
        if (exit.City.IsNotEmpty())
        {
            return string.Format(formatWithCity ?? ResUI.ExitIpFormat ?? "出口 IP {0} · {1}", exit.Ip, exit.City);
        }
        return string.Format(formatWithoutCity ?? ResUI.ExitIpFormatNoCity ?? "出口 IP {0}", exit.Ip);
    }

    public static string FormatExitLine(string? ip, string? city)
    {
        var exit = ExitInfo.TryCreate(ip, null, city);
        return FormatExitLine(exit);
    }

    /// <summary>
    /// Formats an IpInfo string stored by an older build for display: a
    /// parseable public exit is re-rendered in the new format, a stored
    /// fake/private address becomes "出口未知", and non-IP status text
    /// (e.g. "跳过测试", "None") is shown unchanged.
    /// </summary>
    public static string FormatStoredIpInfo(string? storedIpInfo)
    {
        if (storedIpInfo.IsNullOrEmpty())
        {
            return string.Empty;
        }
        var exit = ParseLegacyIpInfo(storedIpInfo);
        if (exit != null)
        {
            return exit.FormatExitLine();
        }
        return ContainsIpAddress(storedIpInfo) ? ExitUnknownLabel : storedIpInfo;
    }

    public static bool ContainsIpAddress(string? text)
    {
        if (text.IsNullOrEmpty())
        {
            return false;
        }
        foreach (Match match in Regex.Matches(text,
                     @"(?<![0-9A-Fa-f:.])(?:[0-9A-Fa-f]{0,4}:){2,7}[0-9A-Fa-f]{0,4}|(?<![0-9A-Fa-f:.])\d{1,3}(?:\.\d{1,3}){3}(?![0-9A-Fa-f:.])"))
        {
            if (IPAddress.TryParse(match.Value, out _))
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// Parses exit information stored by older builds, e.g.
    /// "🇬🇧(GB) 1.2.3.4", "(GB) 1.2.3.4", a bare IP, or the new
    /// "出口 IP 1.2.3.4 · London" line. Fake/private addresses yield null.
    /// </summary>
    public static ExitInfo? ParseLegacyIpInfo(string? text)
    {
        if (text.IsNullOrEmpty())
        {
            return null;
        }
        var trimmed = text.Trim();
        if (trimmed.Equals(Global.None, StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals(ExitUnknownLabel, StringComparison.Ordinal))
        {
            return null;
        }

        string? ip = null;
        foreach (Match match in Regex.Matches(trimmed,
                     @"(?<![0-9A-Fa-f:.])(?:[0-9A-Fa-f]{0,4}:){2,7}[0-9A-Fa-f]{0,4}|(?<![0-9A-Fa-f:.])\d{1,3}(?:\.\d{1,3}){3}(?![0-9A-Fa-f:.])"))
        {
            if (IPAddress.TryParse(match.Value, out _))
            {
                ip = match.Value;
                break;
            }
        }
        if (ip == null)
        {
            return null;
        }

        string? code = null;
        foreach (Match match in Regex.Matches(trimmed, @"\(([^)]{2,3})\)"))
        {
            var normalized = CountryCatalog.NormalizeCode(match.Groups[1].Value);
            if (normalized != null && CountryCatalog.IsKnownCode(normalized))
            {
                code = normalized;
                break;
            }
        }
        if (code == null)
        {
            var flagCodes = CountryCatalog.ExtractFlagCodes(trimmed);
            code = flagCodes.FirstOrDefault();
        }

        string? city = null;
        var separatorIndex = trimmed.LastIndexOf('·');
        if (separatorIndex >= 0 && separatorIndex + 1 < trimmed.Length)
        {
            city = trimmed[(separatorIndex + 1)..].Trim();
        }

        return ExitInfo.TryCreate(ip, code, city);
    }
}

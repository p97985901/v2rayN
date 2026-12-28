namespace ServiceLib.Common;

/// <summary>
/// Extension methods for country code utilities. The flag is generated from
/// the country code via regional-indicator symbols, so exit countries that
/// are not in a hand-written shortlist still get a correct flag.
/// </summary>
public static class CountryExtension
{
    /// <summary>
    /// Converts a country code (or alias such as UK/USA) to its flag emoji.
    /// Example: "US" -&gt; "🇺🇸", "CN" -&gt; "🇨🇳", "UK" -&gt; "🇬🇧".
    /// Returns null for an empty or invalid code.
    /// </summary>
    public static string? CountryToEmoji(this string? countryCode)
    {
        if (countryCode.IsNullOrEmpty())
        {
            return null;
        }

        var flag = CountryCatalog.FlagForCode(countryCode);
        return flag.IsNotEmpty() ? flag : null;
    }
}

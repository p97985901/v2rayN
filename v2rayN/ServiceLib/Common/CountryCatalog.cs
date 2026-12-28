namespace ServiceLib.Common;

/// <summary>
/// One country/region known to the built-in country catalog.
/// </summary>
public sealed record CountryInfo(string Code, string ChineseName, string EnglishName);

/// <summary>
/// Pure helpers for country codes, names, flags and country search.
///
/// This type intentionally has no UI, database or network dependency so the
/// country-search rules can be unit-tested directly. A query may be a Chinese
/// name (英国), an English name (United Kingdom), an ISO code (GB) or a common
/// alias (UK / USA). When a real exit country is known it takes precedence;
/// otherwise the country is inferred from the profile remarks (flag emoji,
/// code token, Chinese name or English name).
/// </summary>
public static class CountryCatalog
{
    private static readonly CountryInfo[] Countries =
    [
        new("CN", "中国", "China"),
        new("HK", "香港", "Hong Kong"),
        new("TW", "台湾", "Taiwan"),
        new("MO", "澳门", "Macao"),
        new("JP", "日本", "Japan"),
        new("SG", "新加坡", "Singapore"),
        new("KR", "韩国", "South Korea"),
        new("TH", "泰国", "Thailand"),
        new("VN", "越南", "Vietnam"),
        new("ID", "印度尼西亚", "Indonesia"),
        new("PH", "菲律宾", "Philippines"),
        new("MY", "马来西亚", "Malaysia"),
        new("IN", "印度", "India"),
        new("PK", "巴基斯坦", "Pakistan"),
        new("BD", "孟加拉国", "Bangladesh"),
        new("LK", "斯里兰卡", "Sri Lanka"),
        new("KH", "柬埔寨", "Cambodia"),
        new("LA", "老挝", "Laos"),
        new("MM", "缅甸", "Myanmar"),
        new("NP", "尼泊尔", "Nepal"),
        new("US", "美国", "United States"),
        new("CA", "加拿大", "Canada"),
        new("MX", "墨西哥", "Mexico"),
        new("BR", "巴西", "Brazil"),
        new("AR", "阿根廷", "Argentina"),
        new("CL", "智利", "Chile"),
        new("CO", "哥伦比亚", "Colombia"),
        new("PE", "秘鲁", "Peru"),
        new("GB", "英国", "United Kingdom"),
        new("DE", "德国", "Germany"),
        new("FR", "法国", "France"),
        new("IT", "意大利", "Italy"),
        new("ES", "西班牙", "Spain"),
        new("RU", "俄罗斯", "Russia"),
        new("NL", "荷兰", "Netherlands"),
        new("CH", "瑞士", "Switzerland"),
        new("SE", "瑞典", "Sweden"),
        new("NO", "挪威", "Norway"),
        new("DK", "丹麦", "Denmark"),
        new("FI", "芬兰", "Finland"),
        new("PL", "波兰", "Poland"),
        new("CZ", "捷克", "Czechia"),
        new("AT", "奥地利", "Austria"),
        new("GR", "希腊", "Greece"),
        new("PT", "葡萄牙", "Portugal"),
        new("TR", "土耳其", "Turkey"),
        new("UA", "乌克兰", "Ukraine"),
        new("RO", "罗马尼亚", "Romania"),
        new("HU", "匈牙利", "Hungary"),
        new("IE", "爱尔兰", "Ireland"),
        new("BE", "比利时", "Belgium"),
        new("LU", "卢森堡", "Luxembourg"),
        new("IS", "冰岛", "Iceland"),
        new("HR", "克罗地亚", "Croatia"),
        new("RS", "塞尔维亚", "Serbia"),
        new("BG", "保加利亚", "Bulgaria"),
        new("AE", "阿联酋", "United Arab Emirates"),
        new("SA", "沙特阿拉伯", "Saudi Arabia"),
        new("IL", "以色列", "Israel"),
        new("KZ", "哈萨克斯坦", "Kazakhstan"),
        new("QA", "卡塔尔", "Qatar"),
        new("AU", "澳大利亚", "Australia"),
        new("NZ", "新西兰", "New Zealand"),
        new("ZA", "南非", "South Africa"),
        new("EG", "埃及", "Egypt"),
        new("NG", "尼日利亚", "Nigeria"),
        new("KE", "肯尼亚", "Kenya"),
        new("MA", "摩洛哥", "Morocco"),
    ];

    private static readonly Dictionary<string, CountryInfo> ByCode = Countries
        .ToDictionary(c => c.Code, c => c, StringComparer.OrdinalIgnoreCase);

    // Keys are normalized with NormalizeNameKey (letters/digits only, lower-case).
    private static readonly Dictionary<string, string> Aliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["uk"] = "GB",
        ["gbr"] = "GB",
        ["britain"] = "GB",
        ["british"] = "GB",
        ["greatbritain"] = "GB",
        ["england"] = "GB",
        ["usa"] = "US",
        ["america"] = "US",
        ["unitedstatesofamerica"] = "US",
        ["hkg"] = "HK",
        ["hongkong"] = "HK",
        ["chn"] = "CN",
        ["jpn"] = "JP",
        ["sgp"] = "SG",
        ["kor"] = "KR",
        ["korea"] = "KR",
        ["koreasouth"] = "KR",
        ["republicofkorea"] = "KR",
        ["twn"] = "TW",
        ["can"] = "CA",
        ["aus"] = "AU",
        ["deu"] = "DE",
        ["fra"] = "FR",
        ["nld"] = "NL",
        ["ita"] = "IT",
        ["esp"] = "ES",
        ["rus"] = "RU",
        ["che"] = "CH",
        ["swe"] = "SE",
        ["nor"] = "NO",
        ["dnk"] = "DK",
        ["fin"] = "FI",
        ["pol"] = "PL",
        ["cze"] = "CZ",
        ["czechrepublic"] = "CZ",
        ["aut"] = "AT",
        ["grc"] = "GR",
        ["prt"] = "PT",
        ["tur"] = "TR",
        ["turkiye"] = "TR",
        ["ukr"] = "UA",
        ["rou"] = "RO",
        ["hun"] = "HU",
        ["irl"] = "IE",
        ["bel"] = "BE",
        ["lux"] = "LU",
        ["isl"] = "IS",
        ["hrv"] = "HR",
        ["srb"] = "RS",
        ["bgr"] = "BG",
        ["are"] = "AE",
        ["uae"] = "AE",
        ["sau"] = "SA",
        ["isr"] = "IL",
        ["kaz"] = "KZ",
        ["qat"] = "QA",
        ["nzl"] = "NZ",
        ["zaf"] = "ZA",
        ["egy"] = "EG",
        ["nga"] = "NG",
        ["ken"] = "KE",
        ["mar"] = "MA",
        ["macau"] = "MO",
    };

    public static IReadOnlyList<CountryInfo> All => Countries;

    public static bool TryGetByCode(string? code, out CountryInfo? info)
    {
        info = null;
        var normalized = NormalizeCode(code);
        if (normalized == null)
        {
            return false;
        }
        return ByCode.TryGetValue(normalized, out info);
    }

    public static bool IsKnownCode(string? code)
    {
        return code != null && TryGetByCode(code, out _);
    }

    /// <summary>
    /// Normalizes a 2-letter code, a 3-letter code or a known alias/name to a
    /// 2-letter upper-case code. Returns null when the input cannot be a code.
    /// A syntactically valid 2-letter code is returned even if it is not in the
    /// catalog (so flags can still be generated for real exit countries), while
    /// catalog membership is available via <see cref="IsKnownCode"/>.
    /// </summary>
    public static string? NormalizeCode(string? input)
    {
        if (input.IsNullOrEmpty())
        {
            return null;
        }

        var letters = new string(input.Trim().Where(c => c is >= 'A' and <= 'Z' or >= 'a' and <= 'z').ToArray());
        if (letters.Length == 2)
        {
            var upper = letters.ToUpperInvariant();
            return Aliases.TryGetValue(letters.ToLowerInvariant(), out var twoLetterAlias) ? twoLetterAlias : upper;
        }
        if (letters.Length == 3)
        {
            return Aliases.TryGetValue(letters.ToLowerInvariant(), out var aliasCode) ? aliasCode : null;
        }
        if (TryResolveExactName(input, out var byName))
        {
            return byName;
        }
        return null;
    }

    public static string? ChineseNameForCode(string? code)
    {
        return TryGetByCode(code, out var info) ? info?.ChineseName : null;
    }

    public static string? EnglishNameForCode(string? code)
    {
        return TryGetByCode(code, out var info) ? info?.EnglishName : null;
    }

    /// <summary>
    /// Regional-indicator flag emoji generated from the country code, e.g.
    /// "GB" -&gt; "🇬🇧". Returns an empty string for an invalid code.
    /// </summary>
    public static string FlagForCode(string? code)
    {
        var normalized = NormalizeCode(code);
        if (normalized == null || normalized.Length != 2)
        {
            return string.Empty;
        }
        return string.Concat(normalized.Select(c => char.ConvertFromUtf32(0x1F1E6 + c - 'A')));
    }

    private static string NormalizeNameKey(string? value)
    {
        if (value.IsNullOrEmpty())
        {
            return string.Empty;
        }
        return new string(value.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
    }

    /// <summary>
    /// Exact name lookup used for API country fields: Chinese name, English
    /// name or alias must match the whole (normalized) input.
    /// </summary>
    public static bool TryResolveExactName(string? input, out string code)
    {
        code = string.Empty;
        if (input.IsNullOrEmpty())
        {
            return false;
        }
        var key = NormalizeNameKey(input);
        if (key.IsNullOrEmpty())
        {
            return false;
        }
        if (Aliases.TryGetValue(key, out var aliasCode))
        {
            code = aliasCode;
            return true;
        }
        foreach (var country in Countries)
        {
            if (NormalizeNameKey(country.EnglishName) == key
                || string.Equals(country.ChineseName, input.Trim(), StringComparison.Ordinal))
            {
                code = country.Code;
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// Resolves a search query to country codes. An empty result means the
    /// query is not a country query and the caller should use the original
    /// remarks/address substring search.
    /// </summary>
    public static IReadOnlyList<string> ResolveQueryToCountryCodes(string? query)
    {
        if (query.IsNullOrEmpty())
        {
            return Array.Empty<string>();
        }
        var raw = query.Trim();
        var codes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // A pasted flag emoji in the search box.
        foreach (var code in ExtractFlagCodes(raw))
        {
            codes.Add(code);
        }

        // Exact code / alias / Chinese name / English name.
        var letters = new string(raw.Where(c => c is >= 'A' and <= 'Z' or >= 'a' and <= 'z').ToArray());
        if (letters.Length is 2 or 3)
        {
            var normalized = NormalizeCode(raw);
            if (normalized != null && IsKnownCode(normalized))
            {
                codes.Add(normalized);
            }
        }
        if (TryResolveExactName(raw, out var exactNameCode))
        {
            codes.Add(exactNameCode);
        }
        if (codes.Count > 0)
        {
            return codes.OrderBy(c => c, StringComparer.OrdinalIgnoreCase).ToList();
        }

        // Chinese partial containment (e.g. 英国… / …英国, 美 / 美国).
        if (raw.Any(c => c >= '一' && c <= '鿿'))
        {
            foreach (var country in Countries)
            {
                if (raw.Contains(country.ChineseName, StringComparison.Ordinal)
                    || country.ChineseName.Contains(raw, StringComparison.Ordinal))
                {
                    codes.Add(country.Code);
                }
            }
            return codes.OrderBy(c => c, StringComparer.OrdinalIgnoreCase).ToList();
        }

        // English partial containment for queries of at least 3 letters
        // (e.g. "United" -> US/GB/AE, "Kingdom" -> GB).
        var key = NormalizeNameKey(raw);
        if (key.Length >= 3)
        {
            foreach (var country in Countries)
            {
                var englishKey = NormalizeNameKey(country.EnglishName);
                if (englishKey.Contains(key, StringComparison.Ordinal)
                    || key.Contains(englishKey, StringComparison.Ordinal))
                {
                    codes.Add(country.Code);
                }
            }
            foreach (var (alias, aliasCode) in Aliases)
            {
                if (alias.Length >= 3 && (alias.Contains(key, StringComparison.Ordinal)
                    || key.Contains(alias, StringComparison.Ordinal)))
                {
                    codes.Add(aliasCode);
                }
            }
        }
        return codes.OrderBy(c => c, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static bool IsCountryQuery(string? query)
    {
        return ResolveQueryToCountryCodes(query).Count > 0;
    }

    /// <summary>
    /// Decodes regional-indicator flag pairs in text into country codes.
    /// </summary>
    public static IReadOnlyList<string> ExtractFlagCodes(string? text)
    {
        var codes = new List<string>();
        if (text.IsNullOrEmpty())
        {
            return codes;
        }
        var runes = text.EnumerateRunes().Select(r => r.Value).ToList();
        for (var i = 0; i + 1 < runes.Count; i++)
        {
            var first = runes[i];
            var second = runes[i + 1];
            if (first is >= 0x1F1E6 and <= 0x1F1FF && second is >= 0x1F1E6 and <= 0x1F1FF)
            {
                codes.Add(new string([(char)('A' + first - 0x1F1E6), (char)('A' + second - 0x1F1E6)]));
                i++;
            }
        }
        return codes;
    }

    /// <summary>
    /// Infers country codes from profile remarks: flag emoji, Chinese names,
    /// English names and upper-case code tokens (GB, [US], GB-01, us01 …).
    /// </summary>
    public static IReadOnlyCollection<string> ExtractCodesFromRemarks(string? remarks)
    {
        var codes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (remarks.IsNullOrEmpty())
        {
            return codes;
        }

        foreach (var code in ExtractFlagCodes(remarks))
        {
            if (IsKnownCode(code))
            {
                codes.Add(code);
            }
        }

        foreach (var country in Countries)
        {
            if (remarks.Contains(country.ChineseName, StringComparison.Ordinal)
                || remarks.IndexOf(country.EnglishName, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                codes.Add(country.Code);
            }
        }

        // Node names often drop spaces/punctuation in English country names
        // ("UnitedKingdom-01", "HongKong专线", "America-01", "Britain …"):
        // match on the compact letter/digit form so those still count as a
        // country name in the remarks. Short aliases/codes are excluded
        // here (they are handled as tokens below) to avoid false positives.
        var compactRemarks = NormalizeNameKey(remarks);
        if (compactRemarks.Length >= 4)
        {
            foreach (var country in Countries)
            {
                var englishKey = NormalizeNameKey(country.EnglishName);
                if (englishKey.Length >= 4 && compactRemarks.Contains(englishKey, StringComparison.Ordinal))
                {
                    codes.Add(country.Code);
                }
            }
            foreach (var (alias, aliasCode) in Aliases)
            {
                if (alias.Length >= 4 && compactRemarks.Contains(alias, StringComparison.Ordinal))
                {
                    codes.Add(aliasCode);
                }
            }
        }

        foreach (Match match in Regex.Matches(remarks, "[A-Za-z]{2,3}"))
        {
            var token = match.Value;
            var followedByDigit = match.Index + match.Length < remarks.Length
                && char.IsDigit(remarks[match.Index + match.Length]);
            var isUpper = token == token.ToUpperInvariant();
            // Bare lower-case 2-letter words ("in", "on" …) are not treated as
            // codes, but "gb01" style tokens are.
            if (token.Length == 2 && !isUpper && !followedByDigit)
            {
                continue;
            }
            var normalized = NormalizeCode(token);
            if (normalized != null && IsKnownCode(normalized))
            {
                codes.Add(normalized);
            }
        }

        return codes;
    }

    /// <summary>
    /// Country-only matching: a known real exit country wins; otherwise the
    /// country is inferred from the remarks. Returns false for non-country
    /// queries (callers then fall back to the original search).
    /// </summary>
    public static bool MatchesCountryQuery(string? query, string? remarks, string? exitCountryCode)
    {
        return MatchesCountryQuery(query, remarks, exitCountryCode, ResolveQueryToCountryCodes(query));
    }

    internal static bool MatchesCountryQuery(string? query, string? remarks, string? exitCountryCode,
        IReadOnlyList<string> queryCodes)
    {
        if (queryCodes.Count == 0)
        {
            return false;
        }

        var exitCode = NormalizeCode(exitCountryCode);
        if (exitCode != null && exitCountryCode.IsNotEmpty())
        {
            return queryCodes.Contains(exitCode, StringComparer.OrdinalIgnoreCase);
        }

        var remarkCodes = ExtractCodesFromRemarks(remarks);
        return queryCodes.Any(code => remarkCodes.Contains(code, StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Full search-box matching: country queries use country rules, all other
    /// queries keep the original remarks/address substring behaviour.
    /// </summary>
    public static bool MatchesSearch(string? query, string? remarks, string? address, string? exitCountryCode)
    {
        if (query.IsNullOrEmpty())
        {
            return true;
        }
        var queryCodes = ResolveQueryToCountryCodes(query);
        if (queryCodes.Count > 0)
        {
            return MatchesCountryQuery(query, remarks, exitCountryCode, queryCodes);
        }
        var needle = query.Trim();
        return (remarks?.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0)
            || (address?.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0);
    }
}

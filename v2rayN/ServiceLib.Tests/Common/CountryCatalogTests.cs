namespace ServiceLib.Tests.Common;

public class CountryCatalogTests
{
    [Test]
    [Arguments("GB", "🇬🇧")]
    [Arguments("US", "🇺🇸")]
    [Arguments("HK", "🇭🇰")]
    [Arguments("JP", "🇯🇵")]
    [Arguments("gb", "🇬🇧")]
    [Arguments("UK", "🇬🇧")]
    [Arguments("USA", "🇺🇸")]
    [Arguments("MT", "🇲🇹")]
    public async Task FlagForCode_ShouldGenerateRegionalIndicatorFlag(string code, string expected)
    {
        await CountryCatalog.FlagForCode(code).Should().BeEqualTo(expected);
        await code.CountryToEmoji().Should().BeEqualTo(expected);
    }

    [Test]
    [Arguments("GB", "GB")]
    [Arguments("uk", "GB")]
    [Arguments("USA", "US")]
    [Arguments("U.S.A.", "US")]
    [Arguments("HKG", "HK")]
    [Arguments("United Kingdom", "GB")]
    [Arguments("英国", "GB")]
    public async Task NormalizeCode_ShouldHandleCodesAndAliases(string input, string expected)
    {
        await CountryCatalog.NormalizeCode(input).Should().BeEqualTo(expected);
    }

    [Test]
    public async Task ResolveQuery_ShouldAcceptChineseEnglishCodeAndAliases()
    {
        await CountryCatalog.ResolveQueryToCountryCodes("英国").Should().BeEquivalentTo(new[] { "GB" }, StringComparer.Ordinal);
        await CountryCatalog.ResolveQueryToCountryCodes("United Kingdom").Should().BeEquivalentTo(new[] { "GB" }, StringComparer.Ordinal);
        await CountryCatalog.ResolveQueryToCountryCodes("GB").Should().BeEquivalentTo(new[] { "GB" }, StringComparer.Ordinal);
        await CountryCatalog.ResolveQueryToCountryCodes("gb").Should().BeEquivalentTo(new[] { "GB" }, StringComparer.Ordinal);
        await CountryCatalog.ResolveQueryToCountryCodes("UK").Should().BeEquivalentTo(new[] { "GB" }, StringComparer.Ordinal);
        await CountryCatalog.ResolveQueryToCountryCodes("美国").Should().BeEquivalentTo(new[] { "US" }, StringComparer.Ordinal);
        await CountryCatalog.ResolveQueryToCountryCodes("USA").Should().BeEquivalentTo(new[] { "US" }, StringComparer.Ordinal);
        await CountryCatalog.ResolveQueryToCountryCodes("US").Should().BeEquivalentTo(new[] { "US" }, StringComparer.Ordinal);
        await CountryCatalog.ResolveQueryToCountryCodes("香港").Should().BeEquivalentTo(new[] { "HK" }, StringComparer.Ordinal);
        await CountryCatalog.ResolveQueryToCountryCodes("Hong Kong").Should().BeEquivalentTo(new[] { "HK" }, StringComparer.Ordinal);
        await CountryCatalog.ResolveQueryToCountryCodes("HK").Should().BeEquivalentTo(new[] { "HK" }, StringComparer.Ordinal);
        await CountryCatalog.ResolveQueryToCountryCodes("日本").Should().BeEquivalentTo(new[] { "JP" }, StringComparer.Ordinal);
        await CountryCatalog.ResolveQueryToCountryCodes("🇬🇧").Should().BeEquivalentTo(new[] { "GB" }, StringComparer.Ordinal);
    }

    [Test]
    public async Task ResolveQuery_ShouldReturnEmptyForNonCountryQueries()
    {
        await CountryCatalog.ResolveQueryToCountryCodes("my-node").Count.Should().BeEqualTo(0);
        await CountryCatalog.ResolveQueryToCountryCodes("").Count.Should().BeEqualTo(0);
        await CountryCatalog.ResolveQueryToCountryCodes(null).Count.Should().BeEqualTo(0);
        await CountryCatalog.IsCountryQuery("my-node").Should().BeFalse();
        await CountryCatalog.IsCountryQuery("英国").Should().BeTrue();
    }

    [Test]
    public async Task ResolveQuery_PartialUnited_ShouldResolveToUnitedCountries()
    {
        var codes = CountryCatalog.ResolveQueryToCountryCodes("United");
        await codes.Should().Contain("GB");
        await codes.Should().Contain("US");
        await codes.Should().Contain("AE");
    }

    [Test]
    [Arguments("🇬🇧 英国伦敦 01", "GB")]
    [Arguments("[US] Los Angeles", "US")]
    [Arguments("JP-01 Tokyo", "JP")]
    [Arguments("日本大阪", "JP")]
    [Arguments("United Kingdom · London", "GB")]
    [Arguments("🇸🇬 Singapore", "SG")]
    [Arguments("HK香港专线", "HK")]
    [Arguments("UnitedKingdom-01", "GB")]
    [Arguments("HongKong专线", "HK")]
    [Arguments("America-01", "US")]
    [Arguments("Britain · London", "GB")]
    [Arguments("British node", "GB")]
    public async Task ExtractCodesFromRemarks_ShouldFindFlagCodeAndNames(string remarks, string expectedCode)
    {
        var codes = CountryCatalog.ExtractCodesFromRemarks(remarks);
        await codes.Should().Contain(expectedCode);
    }

    [Test]
    public async Task ExtractCodesFromRemarks_LowerCaseWord_ShouldNotBeTreatedAsIndiaCode()
    {
        var codes = CountryCatalog.ExtractCodesFromRemarks("node in EU");
        await codes.Should().NotContain("IN");
    }

    [Test]
    public async Task MatchesCountryQuery_KnownExit_ShouldWinOverRemarks()
    {
        // Remarks say US, real exit is GB: search GB matches, search US does not.
        await CountryCatalog.MatchesCountryQuery("英国", "🇺🇸 美国节点", "GB").Should().BeTrue();
        await CountryCatalog.MatchesCountryQuery("GB", "🇺🇸 美国节点", "GB").Should().BeTrue();
        await CountryCatalog.MatchesCountryQuery("United Kingdom", "🇺🇸 美国节点", "gb").Should().BeTrue();
        await CountryCatalog.MatchesCountryQuery("美国", "🇺🇸 美国节点", "GB").Should().BeFalse();
        await CountryCatalog.MatchesCountryQuery("US", "🇺🇸 美国节点", "GB").Should().BeFalse();
    }

    [Test]
    public async Task MatchesCountryQuery_UnknownExit_ShouldUseRemarks()
    {
        await CountryCatalog.MatchesCountryQuery("英国", "🇬🇧 London 01", null).Should().BeTrue();
        await CountryCatalog.MatchesCountryQuery("GB", "[GB] London", "").Should().BeTrue();
        await CountryCatalog.MatchesCountryQuery("UK", "United Kingdom node", null).Should().BeTrue();
        await CountryCatalog.MatchesCountryQuery("英国", "UnitedKingdom-01", null).Should().BeTrue();
        await CountryCatalog.MatchesCountryQuery("GB", "HongKong专线", null).Should().BeFalse();
        await CountryCatalog.MatchesCountryQuery("美国", "🇬🇧 London", null).Should().BeFalse();
        await CountryCatalog.MatchesCountryQuery("香港", "HK香港专线", null).Should().BeTrue();
        await CountryCatalog.MatchesCountryQuery("HK", "🇯🇵 日本", null).Should().BeFalse();
    }

    [Test]
    public async Task MatchesSearch_ShouldKeepOriginalRemarksAndAddressSearch()
    {
        await CountryCatalog.MatchesSearch("myNode", "MyNode-01", "example.test", null).Should().BeTrue();
        await CountryCatalog.MatchesSearch("EXAMPLE.test", "node", "example.TEST", null).Should().BeTrue();
        await CountryCatalog.MatchesSearch("missing", "node", "example.test", null).Should().BeFalse();
        await CountryCatalog.MatchesSearch("", "node", "example.test", null).Should().BeTrue();
    }

    [Test]
    public async Task MatchesSearch_CountryQuery_ShouldNotFallBackToRemarksSubstring()
    {
        // Exit is known (US), so the GB-looking remarks must not match a GB search.
        await CountryCatalog.MatchesSearch("英国", "🇬🇧 英国", "london.example", "US").Should().BeFalse();
        await CountryCatalog.MatchesSearch("美国", "🇬🇧 英国", "london.example", "US").Should().BeTrue();
    }
}

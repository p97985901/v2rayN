namespace ServiceLib.Tests.Common;

public class ExitInfoUtilsTests
{
    private const string PublicIp = "93.184.216.34";

    [Test]
    [Arguments("93.184.216.34")]
    [Arguments("8.8.8.8")]
    [Arguments("1.1.1.1")]
    [Arguments("100.63.0.1")]
    [Arguments("172.32.0.1")]
    [Arguments("198.20.0.1")]
    [Arguments("2606:4700:4700::1111")]
    [Arguments("2a00:1450:4001::1")]
    public async Task IsPublicIp_ShouldAcceptRealPublicAddresses(string ip)
    {
        await PublicIpUtils.IsPublicIp(ip).Should().BeTrue();
        var parsedOk = PublicIpUtils.TryParsePublicIp(ip, out var parsed);
        await parsedOk.Should().BeTrue();
        await parsed.Should().NotBeEmpty();
    }

    [Test]
    [Arguments("198.18.0.1")] // fake-IP 198.18.0.0/15
    [Arguments("198.18.0.5")]
    [Arguments("198.19.255.255")]
    [Arguments("10.0.0.1")]
    [Arguments("172.16.0.1")]
    [Arguments("172.31.255.1")]
    [Arguments("192.168.1.1")]
    [Arguments("100.64.0.1")] // CGNAT
    [Arguments("100.127.255.1")]
    [Arguments("127.0.0.1")] // loopback
    [Arguments("127.53.0.1")]
    [Arguments("169.254.1.1")] // link-local
    [Arguments("0.0.0.0")]
    [Arguments("224.0.0.1")] // multicast
    [Arguments("255.255.255.255")] // broadcast / reserved
    [Arguments("192.0.2.1")] // TEST-NET-1
    [Arguments("198.51.100.1")] // TEST-NET-2
    [Arguments("203.0.113.1")] // TEST-NET-3
    [Arguments("::1")]
    [Arguments("::")]
    [Arguments("fe80::1")]
    [Arguments("fd00::1")]
    [Arguments("ff02::1")]
    [Arguments("2001:db8::1")]
    [Arguments("")]
    [Arguments("not-an-ip")]
    public async Task IsPublicIp_ShouldRejectFakePrivateAndSpecialAddresses(string ip)
    {
        await PublicIpUtils.IsPublicIp(ip).Should().BeFalse();
    }

    [Test]
    [Arguments("198.18.0.5", true)]
    [Arguments("198.19.0.5", true)]
    [Arguments("198.20.0.5", false)]
    [Arguments("198.17.0.5", false)]
    public async Task IsFakeIp_ShouldDetect198818Slash15(string ip, bool expected)
    {
        await PublicIpUtils.IsFakeIp(ip).Should().BeEqualTo(expected);
    }

    [Test]
    public async Task TryCreate_WithFakeOrPrivateIp_ShouldReturnNull()
    {
        await (ExitInfo.TryCreate("198.18.1.1", "GB", "London") == null).Should().BeTrue();
        await (ExitInfo.TryCreate("10.0.0.1", "GB", "London") == null).Should().BeTrue();
        await (ExitInfo.TryCreate("100.64.1.1", "GB", "London") == null).Should().BeTrue();
        await (ExitInfo.TryCreate(null, "GB", "London") == null).Should().BeTrue();
    }

    [Test]
    public async Task TryCreate_WithPublicIp_ShouldNormalizeCountry()
    {
        var byCode = ExitInfo.TryCreate(PublicIp, "gb", "London");
        await byCode.Should().NotBeNull();
        await byCode!.CountryCode.Should().BeEqualTo("GB");
        await byCode.City.Should().BeEqualTo("London");
        await byCode.ChineseCountryName.Should().BeEqualTo("英国");
        await byCode.EnglishCountryName.Should().BeEqualTo("United Kingdom");

        var byAlias = ExitInfo.TryCreate(PublicIp, "UK", null);
        await byAlias!.CountryCode.Should().BeEqualTo("GB");
        await byAlias.City.Should().BeNull();

        var byName = ExitInfo.TryCreate(PublicIp, null, "Tokyo", "Japan");
        await byName!.CountryCode.Should().BeEqualTo("JP");
    }

    [Test]
    public async Task FormatDelayLine_Success_ShouldShowMsFlagAndCountry()
    {
        var line = ExitInfoFormatter.FormatDelayLine(97, "GB", isBest: false,
            countryDisplayName: "英国", timeoutLabel: "超时", failedLabel: "失败", bestLabel: "最佳");
        await line.Should().BeEqualTo("97 ms 🇬🇧 英国");
    }

    [Test]
    public async Task FormatDelayLine_Best_ShouldMarkBest()
    {
        var line = ExitInfoFormatter.FormatDelayLine(97, "GB", isBest: true,
            countryDisplayName: "英国", timeoutLabel: "超时", failedLabel: "失败", bestLabel: "最佳");
        await line.Should().BeEqualTo("97 ms 🇬🇧 英国 ★最佳");
    }

    [Test]
    public async Task FormatDelayLine_TimeoutAndFailure_ShouldNotShowFakeMs()
    {
        await ExitInfoFormatter.FormatDelayLine(-2, "GB", countryDisplayName: "英国",
            timeoutLabel: "超时", failedLabel: "失败", bestLabel: "最佳").Should().BeEqualTo("超时");
        await ExitInfoFormatter.FormatDelayLine(-1, "GB", countryDisplayName: "英国",
            timeoutLabel: "超时", failedLabel: "失败", bestLabel: "最佳").Should().BeEqualTo("失败");
        await ExitInfoFormatter.FormatDelayLine(0, "GB", countryDisplayName: "英国",
            timeoutLabel: "超时", failedLabel: "失败", bestLabel: "最佳").Should().BeEqualTo("");
    }

    [Test]
    public async Task FormatDelayLine_UnknownCountry_ShouldShowOnlyMs()
    {
        await ExitInfoFormatter.FormatDelayLine(97, null).Should().BeEqualTo("97 ms");
        await ExitInfoFormatter.FormatDelayLine(97, "").Should().BeEqualTo("97 ms");
    }

    [Test]
    public async Task FormatDelayLine_UncataloguedCode_ShouldStillGenerateFlag()
    {
        var line = ExitInfoFormatter.FormatDelayLine(50, "MT", countryDisplayName: "马耳他");
        await line.Should().BeEqualTo("50 ms 🇲🇹 马耳他");
    }

    [Test]
    public async Task FormatExitLine_ShouldShowIpAndCity()
    {
        var exit = ExitInfo.TryCreate(PublicIp, "GB", "London");
        var line = ExitInfoFormatter.FormatExitLine(exit,
            unknownLabel: "出口未知", formatWithCity: "出口 IP {0} · {1}", formatWithoutCity: "出口 IP {0}");
        await line.Should().BeEqualTo($"出口 IP {PublicIp} · London");

        var noCity = ExitInfoFormatter.FormatExitLine(ExitInfo.TryCreate(PublicIp, "GB", null),
            unknownLabel: "出口未知", formatWithCity: "出口 IP {0} · {1}", formatWithoutCity: "出口 IP {0}");
        await noCity.Should().BeEqualTo($"出口 IP {PublicIp}");
    }

    [Test]
    public async Task FormatExitLine_NullOrFake_ShouldBeUnknown()
    {
        await ExitInfoFormatter.FormatExitLine(null, unknownLabel: "出口未知").Should().BeEqualTo("出口未知");
        var fake = new ExitInfo("198.18.1.1", "GB", "London");
        await ExitInfoFormatter.FormatExitLine(fake, unknownLabel: "出口未知").Should().BeEqualTo("出口未知");
    }

    [Test]
    [Arguments("🇬🇧(GB) 93.184.216.34", "93.184.216.34", "GB", null)]
    [Arguments("(US) 8.8.8.8", "8.8.8.8", "US", null)]
    [Arguments("(GB) 198.18.1.1", null, null, null)]
    [Arguments("出口 IP 8.8.8.8 · Ashburn", "8.8.8.8", null, "Ashburn")]
    [Arguments("93.184.216.34", "93.184.216.34", null, null)]
    public async Task ParseLegacyIpInfo_ShouldParseOldFormatsAndFilterFake(string text, string? expectedIp,
        string? expectedCode, string? expectedCity)
    {
        var exit = ExitInfoFormatter.ParseLegacyIpInfo(text);
        if (expectedIp == null)
        {
            await (exit == null).Should().BeTrue();
            return;
        }
        await exit.Should().NotBeNull();
        await exit!.Ip.Should().BeEqualTo(expectedIp);
        await exit.CountryCode.Should().BeEqualTo(expectedCode);
        await exit.City.Should().BeEqualTo(expectedCity);
    }

    [Test]
    public async Task FormatStoredIpInfo_ShouldHideFakeAndKeepStatusText()
    {
        await ExitInfoFormatter.FormatStoredIpInfo("(GB) 198.18.1.1")
            .Should().BeEqualTo(ExitInfoFormatter.ExitUnknownLabel);
        await ExitInfoFormatter.FormatStoredIpInfo("跳过测试").Should().BeEqualTo("跳过测试");
        await ExitInfoFormatter.FormatStoredIpInfo("").Should().BeEqualTo("");
        await ExitInfoFormatter.FormatStoredIpInfo("(GB) 93.184.216.34")
            .Should().BeEqualTo(ExitInfo.TryCreate(PublicIp, "GB", null)!.FormatExitLine());
    }

    [Test]
    public async Task IpInfoResult_ShouldConvertToFilteredExit()
    {
        var good = new IpInfoResult("GB", PublicIp, "London");
        var exit = good.ToExitInfo();
        await exit.Should().NotBeNull();
        await good.ToString().Should().BeEqualTo(exit!.FormatExitLine());

        var fake = new IpInfoResult("GB", "198.18.0.9", "London");
        await (fake.ToExitInfo() == null).Should().BeTrue();
        await fake.ToString().Should().BeEqualTo(ExitInfoFormatter.ExitUnknownLabel);

        var byCountryName = new IpInfoResult("United Kingdom", PublicIp, "London", "United Kingdom");
        await byCountryName.ToExitInfo()!.CountryCode.Should().BeEqualTo("GB");
    }

    [Test]
    public async Task IpInfoResultFrom_ShouldParseGeoIpShapes()
    {
        // ip.sb shape: { ip, country: "GB", city: "London" }
        var ipsb = IpInfoResultFromReflection(new Dictionary<string, object?>
        {
            ["ip"] = PublicIp,
            ["country"] = "GB",
            ["city"] = "London",
        });
        await ipsb.ToExitInfo().Should().NotBeNull();
        await ipsb.City.Should().BeEqualTo("London");
        await ipsb.ToExitInfo()!.CountryCode.Should().BeEqualTo("GB");

        // ipapi.is shape: location.country_code / location.city
        var ipapi = IpInfoResultFromReflection(new Dictionary<string, object?>
        {
            ["ip"] = PublicIp,
            ["location"] = LocationInfo(locationCountryCode: "JP", locationCountry: "Japan", locationCity: "Tokyo"),
        });
        await ipapi.ToExitInfo()!.CountryCode.Should().BeEqualTo("JP");
        await ipapi.ToExitInfo()!.City.Should().BeEqualTo("Tokyo");

        // ip2location shape: country_code / country_name / city_name
        var ip2loc = IpInfoResultFromReflection(new Dictionary<string, object?>
        {
            ["ip"] = PublicIp,
            ["country_code"] = "US",
            ["country_name"] = "United States",
            ["city_name"] = "Ashburn",
        });
        await ip2loc.ToExitInfo()!.CountryCode.Should().BeEqualTo("US");
        await ip2loc.ToExitInfo()!.City.Should().BeEqualTo("Ashburn");

        // Country name only: resolved through the catalog.
        var nameOnly = IpInfoResultFromReflection(new Dictionary<string, object?>
        {
            ["ip"] = PublicIp,
            ["country"] = "United Kingdom",
            ["city"] = "London",
        });
        await nameOnly.ToExitInfo()!.CountryCode.Should().BeEqualTo("GB");

        // Fake-IP from the API must not become a real exit.
        var fake = IpInfoResultFromReflection(new Dictionary<string, object?>
        {
            ["ip"] = "198.18.1.1",
            ["country_code"] = "GB",
            ["city"] = "London",
        });
        await (fake.ToExitInfo() == null).Should().BeTrue();
    }

    [Test]
    public async Task FormatUnknownExitLine_WithReason_ShouldShowConcreteReason()
    {
        var line = ExitInfoFormatter.FormatUnknownExitLine("HTTP 403",
            unknownLabel: "出口未知", reasonFormat: "出口未知（{0}）");
        await line.Should().BeEqualTo("出口未知（HTTP 403）");

        var bare = ExitInfoFormatter.FormatUnknownExitLine(null,
            unknownLabel: "出口未知", reasonFormat: "出口未知（{0}）");
        await bare.Should().BeEqualTo("出口未知");
    }

    [Test]
    public async Task ExitLookupResult_Failure_ShouldFormatAndKeepReason()
    {
        var lookup = ExitLookupResult.Failure(ExitLookupFailureKind.HttpStatus, "HTTP 403",
            sourceUrl: "https://api.ip.sb/geoip", httpStatusCode: 403);
        await lookup.Success.Should().BeFalse();
        await lookup.FailureDisplayReason.Should().BeEqualTo("HTTP 403");
        var line = lookup.FormatIpInfoLine();
        await line.Should().Contain("403");
        await line.Should().NotBeEqualTo(ExitInfoFormatter.ExitUnknownLabel);
        // A stored unknown-with-reason line survives a reload verbatim.
        await ExitInfoFormatter.FormatStoredIpInfo(line).Should().BeEqualTo(line);
    }

    [Test]
    public async Task EffectiveIPApiUrl_NullUsesDefault_EmptyStaysDisabled()
    {
        await ConnectionHandler.GetEffectiveIPApiUrl(null).Should().BeEqualTo(Global.DefaultIPAPIUrl);
        await ConnectionHandler.GetEffectiveIPApiUrl("").Should().BeEqualTo("");
        await ConnectionHandler.IsIPApiEnabled(null).Should().BeTrue();
        await ConnectionHandler.IsIPApiEnabled("").Should().BeFalse();
        await ConnectionHandler.IsIPApiEnabled(" ").Should().BeFalse();
        await ConnectionHandler.ShouldShowIpInfoColumn(null, hideColumnIpInfo: false).Should().BeTrue();
        await ConnectionHandler.ShouldShowIpInfoColumn("", hideColumnIpInfo: false).Should().BeFalse();
        await ConnectionHandler.ShouldShowIpInfoColumn(Global.DefaultIPAPIUrl, hideColumnIpInfo: true).Should().BeFalse();
    }

    [Test]
    public async Task SpeedTestItem_MissingIPApiUrlDefaults_ExplicitEmptyStaysDisabled()
    {
        await new SpeedTestItem().IPAPIUrl.Should().BeEqualTo(Global.DefaultIPAPIUrl);

        var missing = JsonUtils.Deserialize<SpeedTestItem>("{}");
        await missing!.IPAPIUrl.Should().BeEqualTo(Global.DefaultIPAPIUrl);

        var disabled = JsonUtils.Deserialize<SpeedTestItem>("{\"IPAPIUrl\":\"\"}");
        await disabled!.IPAPIUrl.Should().BeEqualTo("");
    }

    private static object LocationInfo(string? locationCountryCode, string? locationCountry, string? locationCity)
    {
        var type = typeof(ConnectionHandler).Assembly.GetType("ServiceLib.Models.Dto.LocationInfo")!;
        var instance = Activator.CreateInstance(type)!;
        type.GetProperty("country_code")!.SetValue(instance, locationCountryCode);
        type.GetProperty("country")!.SetValue(instance, locationCountry);
        type.GetProperty("city")!.SetValue(instance, locationCity);
        return instance;
    }

    private static IpInfoResult IpInfoResultFromReflection(Dictionary<string, object?> properties)
    {
        var apiType = typeof(ConnectionHandler).Assembly.GetType("ServiceLib.Models.Dto.IPAPIInfo")!;
        var instance = Activator.CreateInstance(apiType)!;
        foreach (var (name, value) in properties)
        {
            apiType.GetProperty(name)!.SetValue(instance, value);
        }
        var method = typeof(ConnectionHandler).GetMethod("IpInfoResultFrom",
            BindingFlags.Static | BindingFlags.NonPublic);
        var result = method!.Invoke(null, [instance])!;
        return (IpInfoResult)result;
    }
}

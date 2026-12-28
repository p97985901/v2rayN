using ServiceLib.Tests.CoreConfig;

namespace ServiceLib.Tests.Handler;

[NotInParallel]
public class CountrySearchProfileModelsTests
{
    [Test]
    public async Task ProfileModels_CountryQuery_ShouldMatchRealExitFirstThenRemarks()
    {
        TestDatabase.Initialize();
        CoreConfigTestFactory.BindAppManagerConfig(CoreConfigTestFactory.CreateConfig(ECoreType.Xray));
        await ProfileExManager.Instance.Init();

        var prefix = Guid.NewGuid().ToString("N");
        var subId = $"{prefix}-sub-country";

        // Remarks say US, but the real exit observed through this line is GB.
        var exitGb = CreateProfile($"{prefix}-exit-gb", subId, "🇺🇸 美国线路 A");
        // No exit tested: country must be inferred from the remarks.
        var remarksGb = CreateProfile($"{prefix}-remarks-gb", subId, "🇬🇧 London B");
        var remarksJp = CreateProfile($"{prefix}-remarks-jp", subId, "[JP] Tokyo C");
        var plain = CreateProfile($"{prefix}-plain", subId, "普通节点Dxyz");

        await SQLiteHelper.Instance.InsertAllAsync([exitGb, remarksGb, remarksJp, plain]);
        ProfileExManager.Instance.SetTestDelay(exitGb.IndexId, 97);
        ProfileExManager.Instance.SetTestExitInfo(exitGb.IndexId,
            ExitInfo.TryCreate("93.184.216.34", "GB", "London"));
        ProfileExManager.Instance.SetTestDelay(remarksGb.IndexId, 120);
        ProfileExManager.Instance.SetTestDelay(remarksJp.IndexId, 140);
        ProfileExManager.Instance.SetTestDelay(plain.IndexId, 160);

        try
        {
            var byChinese = await QueryIds(subId, "英国");
            await byChinese.Should().Contain(exitGb.IndexId);
            await byChinese.Should().Contain(remarksGb.IndexId);
            await byChinese.Should().NotContain(remarksJp.IndexId);
            await byChinese.Should().NotContain(plain.IndexId);

            var byEnglish = await QueryIds(subId, "United Kingdom");
            await byEnglish.Should().BeEquivalentTo(byChinese, StringComparer.Ordinal);

            var byAlias = await QueryIds(subId, "UK");
            await byAlias.Should().BeEquivalentTo(byChinese, StringComparer.Ordinal);

            var byCode = await QueryIds(subId, "gb");
            await byCode.Should().BeEquivalentTo(byChinese, StringComparer.Ordinal);

            // Exit country (GB) wins over the US-looking remarks for node A,
            // so a US search matches nothing in this group.
            var byUs = await QueryIds(subId, "美国");
            await byUs.Should().NotContain(exitGb.IndexId);
            await byUs.Should().HaveCount(0);

            var byUsAlias = await QueryIds(subId, "USA");
            await byUsAlias.Should().HaveCount(0);

            var byJp = await QueryIds(subId, "日本");
            await byJp.Should().BeEquivalentTo(new[] { remarksJp.IndexId }, StringComparer.Ordinal);

            var byJpCode = await QueryIds(subId, "JP");
            await byJpCode.Should().BeEquivalentTo(new[] { remarksJp.IndexId }, StringComparer.Ordinal);

            // The exit fields are populated on the returned models.
            var models = await ConfigDbQuery.ProfileModels(subId, "英国");
            var exitModel = models!.First(t => t.IndexId == exitGb.IndexId);
            await exitModel.ExitCountryCode.Should().BeEqualTo("GB");
            await exitModel.ExitCity.Should().BeEqualTo("London");
            await exitModel.Delay.Should().BeEqualTo(97);
            await exitModel.DelayVal.Should().Contain("97 ms");
            await exitModel.DelayVal.Should().Contain("🇬🇧");
            await exitModel.IpInfo.Should().Contain("93.184.216.34");
            await exitModel.IpInfo.Should().Contain("London");
        }
        finally
        {
            foreach (var profile in new[] { exitGb, remarksGb, remarksJp, plain })
            {
                await SQLiteHelper.Instance.DeleteAsync(profile);
                await SQLiteHelper.Instance.DeleteAsync(new ProfileExItem { IndexId = profile.IndexId });
            }
        }
    }

    [Test]
    public async Task ProfileModels_CountryQuery_ShouldMatchRemarksWithoutSpacesOrExit()
    {
        TestDatabase.Initialize();
        CoreConfigTestFactory.BindAppManagerConfig(CoreConfigTestFactory.CreateConfig(ECoreType.Xray));
        await ProfileExManager.Instance.Init();

        var prefix = Guid.NewGuid().ToString("N");
        var subId = $"{prefix}-sub-nospace";
        var gb = CreateProfile($"{prefix}-gb-nospace", subId, "UnitedKingdom-01");
        var hk = CreateProfile($"{prefix}-hk-nospace", subId, "HongKong专线A");
        var us = CreateProfile($"{prefix}-us-alias", subId, "America-01");

        await SQLiteHelper.Instance.InsertAllAsync([gb, hk, us]);
        try
        {
            var byGbChinese = await QueryIds(subId, "英国");
            await byGbChinese.Should().BeEquivalentTo(new[] { gb.IndexId }, StringComparer.Ordinal);

            var byGbEnglish = await QueryIds(subId, "United Kingdom");
            await byGbEnglish.Should().BeEquivalentTo(new[] { gb.IndexId }, StringComparer.Ordinal);

            var byGbCode = await QueryIds(subId, "GB");
            await byGbCode.Should().BeEquivalentTo(new[] { gb.IndexId }, StringComparer.Ordinal);

            var byHk = await QueryIds(subId, "香港");
            await byHk.Should().BeEquivalentTo(new[] { hk.IndexId }, StringComparer.Ordinal);

            var byUs = await QueryIds(subId, "美国");
            await byUs.Should().BeEquivalentTo(new[] { us.IndexId }, StringComparer.Ordinal);

            var byUsa = await QueryIds(subId, "USA");
            await byUsa.Should().BeEquivalentTo(new[] { us.IndexId }, StringComparer.Ordinal);
        }
        finally
        {
            foreach (var profile in new[] { gb, hk, us })
            {
                await SQLiteHelper.Instance.DeleteAsync(profile);
                await SQLiteHelper.Instance.DeleteAsync(new ProfileExItem { IndexId = profile.IndexId });
            }
        }
    }

    [Test]
    public async Task ProfileModels_OriginalSearch_ShouldStillWork()
    {
        TestDatabase.Initialize();
        CoreConfigTestFactory.BindAppManagerConfig(CoreConfigTestFactory.CreateConfig(ECoreType.Xray));
        await ProfileExManager.Instance.Init();

        var prefix = Guid.NewGuid().ToString("N");
        var subId = $"{prefix}-sub-original";
        var plain = CreateProfile($"{prefix}-plain", subId, "普通节点Dxyz");
        var other = CreateProfile($"{prefix}-other", subId, "AnotherNode");

        await SQLiteHelper.Instance.InsertAllAsync([plain, other]);
        try
        {
            var byRemarks = await QueryIds(subId, "普通节点Dxyz");
            await byRemarks.Should().BeEquivalentTo(new[] { plain.IndexId }, StringComparer.Ordinal);

            var byAddress = await QueryIds(subId, "example.test");
            await byAddress.Should().BeEquivalentTo(
                new[] { plain.IndexId, other.IndexId }, StringComparer.Ordinal);

            var noMatch = await QueryIds(subId, "no-such-node-zzz");
            await noMatch.Should().HaveCount(0);
        }
        finally
        {
            foreach (var profile in new[] { plain, other })
            {
                await SQLiteHelper.Instance.DeleteAsync(profile);
                await SQLiteHelper.Instance.DeleteAsync(new ProfileExItem { IndexId = profile.IndexId });
            }
        }
    }

    private static async Task<List<string>> QueryIds(string subId, string filter)
    {
        var models = await ConfigDbQuery.ProfileModels(subId, filter);
        return models!.Select(t => t.IndexId).ToList();
    }

    private static ProfileItem CreateProfile(string indexId, string subid, string remarks) => new()
    {
        IndexId = indexId,
        ConfigType = EConfigType.VLESS,
        Remarks = remarks,
        Address = "example.test",
        Port = 443,
        Subid = subid,
    };
}

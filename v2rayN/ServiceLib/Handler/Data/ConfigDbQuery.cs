namespace ServiceLib.Handler.Data;

public class ConfigDbQuery
{
    public static async Task<List<SubItem>?> SubItems()
    {
        return await SQLiteHelper.Instance.TableAsync<SubItem>().OrderBy(t => t.Sort).ToListAsync();
    }

    public static async Task<List<SubItem>?> SubscriptionSubItems()
    {
        return await SQLiteHelper.Instance.TableAsync<SubItem>()
            .Where(t => t.SubItemType == ESubItemType.Subscription)
            .OrderBy(t => t.Sort)
            .ToListAsync();
    }

    public static async Task<SubItem?> GetSubItem(string? subid)
    {
        return await SQLiteHelper.Instance.TableAsync<SubItem>().FirstOrDefaultAsync(t => t.Id == subid);
    }

    public static async Task<List<ProfileItem>?> ProfileItems(string subid)
    {
        if (subid.IsNullOrEmpty())
        {
            return await SQLiteHelper.Instance.TableAsync<ProfileItem>().ToListAsync();
        }
        else
        {
            return await SQLiteHelper.Instance.TableAsync<ProfileItem>().Where(t => t.Subid == subid).ToListAsync();
        }
    }

    public static async Task<List<string>?> ProfileItemIndexes(string subid)
    {
        return (await ProfileItems(subid))?.Select(t => t.IndexId)?.ToList();
    }

    public static async Task<List<ProfileItemModel>?> ProfileModels(string subid, string filter)
    {
        var sql = @"select a.IndexId
                           ,a.ConfigType
                           ,a.Remarks
                           ,a.Address
                           ,a.Port
                           ,a.Network
                           ,a.StreamSecurity
                           ,a.Subid
                           ,b.remarks as subRemarks
                        from ProfileItem a
                        left join SubItem b on a.subid = b.id
                        where 1=1 ";
        var args = new List<object>();
        if (subid.IsNotEmpty())
        {
            sql += " and a.subid = ?";
            args.Add(subid);
        }

        // A country query (英国 / United Kingdom / GB / UK / USA …) cannot be
        // expressed as a remarks LIKE: lines with a known real exit must match
        // by that exit country, which lives in ProfileExItem. Fetch by
        // subscription only and filter in memory below. Any other filter
        // keeps the original remarks/address LIKE behaviour.
        var countryCodes = CountryCatalog.ResolveQueryToCountryCodes(filter);
        var isCountryQuery = countryCodes.Count > 0;
        if (filter.IsNotEmpty() && !isCountryQuery)
        {
            var likePattern = $"%{filter}%";
            sql += " and (a.remarks like ? or a.address like ?) ";
            args.Add(likePattern);
            args.Add(likePattern);
        }

        var lstModel = await SQLiteHelper.Instance.QueryAsync<ProfileItemModel>(sql, args.ToArray());
        if (lstModel == null)
        {
            return lstModel;
        }

        // Populate the stored real-exit fields (used for country filtering
        // here and as a fallback by the view models' joins).
        try
        {
            var lstProfileExs = await ProfileExManager.Instance.GetProfileExs();
            foreach (var model in lstModel)
            {
                var profileEx = lstProfileExs.FirstOrDefault(t => t.IndexId == model.IndexId);
                if (profileEx == null)
                {
                    continue;
                }
                model.ExitIp = ResolveExitInfo(profileEx)?.Ip ?? string.Empty;
                model.ExitCountryCode = ResolveExitCountryCode(profileEx);
                model.ExitCity = ResolveExitInfo(profileEx)?.City ?? string.Empty;
                model.IsBestDelay = profileEx.IsBestDelay;
                model.Delay = profileEx.Delay;
                model.Speed = profileEx.Speed;
                model.DelayVal = ExitInfoFormatter.FormatDelayLine(profileEx.Delay,
                    model.ExitCountryCode, profileEx.IsBestDelay && profileEx.Delay > 0);
                model.SpeedVal = profileEx.Speed > 0 ? $"{profileEx.Speed}" : profileEx.Message ?? string.Empty;
                model.IpInfo = FormatStoredIpInfo(profileEx);
            }
        }
        catch (Exception ex)
        {
            Logging.SaveLog("ConfigDbQuery", ex);
        }

        if (isCountryQuery)
        {
            lstModel = lstModel
                .Where(model => CountryCatalog.MatchesCountryQuery(filter, model.Remarks, model.ExitCountryCode))
                .ToList();
        }

        return lstModel;
    }

    /// <summary>
    /// Real exit country code stored for a line: the structured field when
    /// present, otherwise parsed back from the legacy IpInfo display string
    /// written by older builds.
    /// </summary>
    internal static string ResolveExitCountryCode(ProfileExItem? profileEx)
    {
        if (profileEx == null)
        {
            return string.Empty;
        }
        if (profileEx.ExitCountryCode.IsNotEmpty())
        {
            return CountryCatalog.NormalizeCode(profileEx.ExitCountryCode) ?? profileEx.ExitCountryCode;
        }
        var legacyExit = ExitInfoFormatter.ParseLegacyIpInfo(profileEx.IpInfo);
        return legacyExit?.CountryCode ?? string.Empty;
    }

    internal static ExitInfo? ResolveExitInfo(ProfileExItem? profileEx)
    {
        if (profileEx == null)
        {
            return null;
        }
        if (profileEx.ExitIp.IsNotEmpty() && PublicIpUtils.IsPublicIp(profileEx.ExitIp))
        {
            var exit = ExitInfo.TryCreate(profileEx.ExitIp, profileEx.ExitCountryCode, profileEx.ExitCity);
            if (exit != null)
            {
                return exit;
            }
        }
        return ExitInfoFormatter.ParseLegacyIpInfo(profileEx.IpInfo);
    }

    internal static string FormatStoredIpInfo(ProfileExItem? profileEx)
    {
        if (profileEx == null)
        {
            return string.Empty;
        }
        var exit = ResolveExitInfo(profileEx);
        return exit != null
            ? exit.FormatExitLine()
            : ExitInfoFormatter.FormatStoredIpInfo(profileEx.IpInfo);
    }

    public static async Task<ProfileItem?> GetProfileItem(string indexId)
    {
        if (indexId.IsNullOrEmpty())
        {
            return null;
        }
        return await SQLiteHelper.Instance.TableAsync<ProfileItem>().FirstOrDefaultAsync(it => it.IndexId == indexId);
    }

    public static async Task<List<ProfileItem>> GetProfileItemsByIndexIds(IEnumerable<string> indexIds)
    {
        var ids = indexIds.Where(id => !id.IsNullOrEmpty()).Distinct().ToList();
        if (ids.Count == 0)
        {
            return [];
        }

        if (ids.Count <= Global.SqliteMaxBatchSize)
        {
            return await SQLiteHelper.Instance.TableAsync<ProfileItem>()
                .Where(it => ids.Contains(it.IndexId))
                .ToListAsync();
        }

        var items = new List<ProfileItem>();
        for (var size = 0; size < ids.Count; size += Global.SqliteMaxBatchSize)
        {
            var chunk = ids.Skip(size).Take(Global.SqliteMaxBatchSize).ToList();
            var chunkItems = await SQLiteHelper.Instance.TableAsync<ProfileItem>()
                .Where(it => chunk.Contains(it.IndexId))
                .ToListAsync();

            items.AddRange(chunkItems);
        }

        return items;
    }

    public static async Task<Dictionary<string, ProfileItem>> GetProfileItemsByIndexIdsAsMap(IEnumerable<string> indexIds)
    {
        var items = await GetProfileItemsByIndexIds(indexIds);
        return items.ToDictionary(it => it.IndexId);
    }

    public static async Task<List<ProfileItem>> GetProfileItemsOrderedByIndexIds(IEnumerable<string> indexIds)
    {
        var ids = indexIds.Where(id => !id.IsNullOrEmpty()).Distinct().ToList();
        var items = await GetProfileItemsByIndexIds(ids);
        var itemMap = items.ToDictionary(it => it.IndexId);

        return ids.Select(itemMap.GetValueOrDefault)
            .Where(item => item != null)
            .ToList();
    }

    public static async Task<ProfileItem?> GetProfileItemViaRemarks(string? remarks)
    {
        if (remarks.IsNullOrEmpty())
        {
            return null;
        }
        return await SQLiteHelper.Instance.TableAsync<ProfileItem>().FirstOrDefaultAsync(it => it.Remarks == remarks);
    }

    public static async Task<List<RoutingItem>?> RoutingItems()
    {
        return await SQLiteHelper.Instance.TableAsync<RoutingItem>().OrderBy(t => t.Sort).ToListAsync();
    }

    public static async Task<RoutingItem?> GetRoutingItem(string id)
    {
        return await SQLiteHelper.Instance.TableAsync<RoutingItem>().FirstOrDefaultAsync(it => it.Id == id);
    }

    public static async Task<List<DNSItem>?> DNSItems()
    {
        return await SQLiteHelper.Instance.TableAsync<DNSItem>().ToListAsync();
    }

    public static async Task<DNSItem?> GetDNSItem(ECoreType eCoreType)
    {
        return await SQLiteHelper.Instance.TableAsync<DNSItem>().FirstOrDefaultAsync(it => it.CoreType == eCoreType);
    }

    public static async Task<List<FullConfigTemplateItem>?> FullConfigTemplateItem()
    {
        return await SQLiteHelper.Instance.TableAsync<FullConfigTemplateItem>().ToListAsync();
    }

    public static async Task<FullConfigTemplateItem?> GetFullConfigTemplateItem(ECoreType eCoreType)
    {
        return await SQLiteHelper.Instance.TableAsync<FullConfigTemplateItem>().FirstOrDefaultAsync(it => it.CoreType == eCoreType);
    }
}

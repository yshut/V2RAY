namespace ServiceLib.Handler;

public static class ConnectionHandler
{
    private static readonly string _tag = "ConnectionHandler";

    public static async Task<string> RunAvailabilityCheck()
    {
        var time = await GetRealPingTimeInfo();
        var ip = time > 0 ? await GetIPInfo() ?? Global.None : Global.None;

        return string.Format(ResUI.TestMeOutput, time, ip);
    }

    private static async Task<string?> GetIPInfo()
    {
        var url = AppManager.Instance.Config.SpeedTestItem.IPAPIUrl;
        if (url.IsNullOrEmpty())
        {
            return null;
        }

        var downloadHandle = new DownloadService();
        var result = await downloadHandle.TryDownloadString(url, true, "");
        if (result == null)
        {
            return null;
        }

        var ipInfo = JsonUtils.Deserialize<IPAPIInfo>(result);
        if (ipInfo == null)
        {
            return null;
        }

        var ip = ipInfo.ip ?? ipInfo.clientIp ?? ipInfo.ip_addr ?? ipInfo.query;
        var country = ipInfo.country_code ?? ipInfo.country ?? ipInfo.countryCode ?? ipInfo.location?.country_code;

        return $"({country ?? "unknown"}) {ip}";
    }

    public static async Task<IpPurityInfo?> GetIpPurityInfo(IWebProxy? webProxy, int downloadTimeout)
    {
        var urls = new List<string>();
        var configUrl = AppManager.Instance.Config.SpeedTestItem.IPAPIUrl;
        if (configUrl.IsNotEmpty())
        {
            urls.Add(configUrl);
        }
        urls.AddRange(Global.IPAPIUrls.Where(t => t.IsNotEmpty()));
        urls = urls.Distinct().ToList();

        IpPurityInfo? fallback = null;
        foreach (var url in urls)
        {
            var result = await DownloadStringByProxy(url, webProxy, downloadTimeout);
            if (result.IsNullOrEmpty())
            {
                continue;
            }

            var info = BuildIpPurityInfo(result);
            if (info is null)
            {
                continue;
            }
            if (info.HasRiskData)
            {
                return info;
            }
            fallback ??= info;
        }

        return fallback;
    }

    private static async Task<string?> DownloadStringByProxy(string url, IWebProxy? webProxy, int timeout)
    {
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(timeout));
            using var client = new HttpClient(new SocketsHttpHandler()
            {
                Proxy = webProxy,
                UseProxy = webProxy != null
            });

            client.DefaultRequestHeaders.UserAgent.TryParseAdd(Utils.GetVersion(false));
            return await client.GetStringAsync(url, cts.Token).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Logging.SaveLog(_tag, ex);
            return null;
        }
    }

    private static IpPurityInfo? BuildIpPurityInfo(string result)
    {
        var ipInfo = JsonUtils.Deserialize<IPAPIInfo>(result);
        var ip = ipInfo?.ip ?? ipInfo?.clientIp ?? ipInfo?.ip_addr ?? ipInfo?.query;
        var country = ipInfo?.country_code ?? ipInfo?.country ?? ipInfo?.countryCode ?? ipInfo?.location?.country_code;

        var json = JsonUtils.ParseJson(result);
        if (json is null)
        {
            return ip.IsNullOrEmpty()
                ? null
                : new IpPurityInfo { Display = $"未知 {(country ?? string.Empty)} {ip}".TrimEx() };
        }

        var hasRiskData = HasAnyProperty(json, "is_bogon", "is_datacenter", "is_tor", "is_proxy", "is_vpn", "is_abuser", "is_crawler", "is_mobile");
        var riskLabels = new List<string>();
        var score = 100;

        ReduceIfTrue(json, "is_bogon", "Bogon", 80, riskLabels, ref score);
        ReduceIfTrue(json, "is_tor", "Tor", 60, riskLabels, ref score);
        ReduceIfTrue(json, "is_abuser", "滥用记录", 45, riskLabels, ref score);
        ReduceIfTrue(json, "is_proxy", "代理", 35, riskLabels, ref score);
        ReduceIfTrue(json, "is_vpn", "VPN", 35, riskLabels, ref score);
        ReduceIfTrue(json, "is_datacenter", "机房", 35, riskLabels, ref score);
        ReduceIfTrue(json, "is_crawler", "爬虫", 20, riskLabels, ref score);

        var isMobile = GetBool(json, "is_mobile") == true;
        var companyType = GetString(json, "company", "type") ?? GetString(json, "company_type");
        if (!companyType.IsNullOrEmpty()
            && companyType.Contains("hosting", StringComparison.OrdinalIgnoreCase)
            && !riskLabels.Contains("机房"))
        {
            riskLabels.Add("Hosting");
            score -= 25;
            hasRiskData = true;
        }

        score = Math.Clamp(score, 0, 100);

        if (!hasRiskData)
        {
            return ip.IsNullOrEmpty()
                ? null
                : new IpPurityInfo
                {
                    Display = $"未知 {(country ?? string.Empty)} {ip}".TrimEx(),
                    Score = -1,
                    HasRiskData = false
                };
        }

        var label = riskLabels.Count > 0
            ? string.Join("/", riskLabels)
            : isMobile ? "移动/低风险" : "住宅/低风险";

        return new IpPurityInfo
        {
            Display = $"{score}% {label} {(country ?? string.Empty)} {ip}".TrimEx(),
            Score = score,
            HasRiskData = true
        };
    }

    private static void ReduceIfTrue(JsonNode json, string name, string label, int value, List<string> riskLabels, ref int score)
    {
        if (GetBool(json, name) == true)
        {
            riskLabels.Add(label);
            score -= value;
        }
    }

    private static bool HasAnyProperty(JsonNode json, params string[] names)
    {
        return names.Any(name => GetNode(json, name) is not null);
    }

    private static bool? GetBool(JsonNode json, string name)
    {
        var node = GetNode(json, name);
        if (node is null)
        {
            return null;
        }
        if (node.GetValueKind() == JsonValueKind.True)
        {
            return true;
        }
        if (node.GetValueKind() == JsonValueKind.False)
        {
            return false;
        }
        return bool.TryParse(node.ToString(), out var value) ? value : null;
    }

    private static string? GetString(JsonNode json, params string[] names)
    {
        var node = json;
        foreach (var name in names)
        {
            node = GetNode(node, name);
            if (node is null)
            {
                return null;
            }
        }
        return node.ToString();
    }

    private static JsonNode? GetNode(JsonNode? json, string name)
    {
        return json is JsonObject obj && obj.TryGetPropertyValue(name, out var node) ? node : null;
    }

    private static async Task<int> GetRealPingTimeInfo()
    {
        var responseTime = -1;
        try
        {
            var port = AppManager.Instance.GetLocalPort(EInboundProtocol.socks);
            var webProxy = new WebProxy($"socks5://{Global.Loopback}:{port}");
            var url = AppManager.Instance.Config.SpeedTestItem.SpeedPingTestUrl;

            for (var i = 0; i < 2; i++)
            {
                responseTime = await GetRealPingTime(url, webProxy, 10);
                if (responseTime > 0)
                {
                    break;
                }
                await Task.Delay(500);
            }
        }
        catch (Exception ex)
        {
            Logging.SaveLog(_tag, ex);
            return -1;
        }
        return responseTime;
    }

    public static async Task<int> GetRealPingTime(string url, IWebProxy? webProxy, int downloadTimeout)
    {
        var responseTime = -1;
        try
        {
            using var cts = new CancellationTokenSource();
            cts.CancelAfter(TimeSpan.FromSeconds(downloadTimeout));
            using var client = new HttpClient(new SocketsHttpHandler()
            {
                Proxy = webProxy,
                UseProxy = webProxy != null
            });

            List<int> oneTime = new();
            for (var i = 0; i < 2; i++)
            {
                var timer = Stopwatch.StartNew();
                await client.GetAsync(url, cts.Token).ConfigureAwait(false);
                timer.Stop();
                oneTime.Add((int)timer.Elapsed.TotalMilliseconds);
                await Task.Delay(100);
            }
            responseTime = oneTime.Where(x => x > 0).OrderBy(x => x).FirstOrDefault();
        }
        catch
        {
        }
        return responseTime;
    }
}

namespace ServiceLib.ViewModels;

public class ResidentialIpViewModel : MyReactiveObject
{
    private string _residentialProxy = string.Empty;

    [Reactive]
    public ProfileItem? SelectedVpnProfile { get; set; }

    public string ResidentialProxy
    {
        get => _residentialProxy;
        set
        {
            this.RaiseAndSetIfChanged(ref _residentialProxy, value);
            TryApplyResidentialProxy(value);
        }
    }

    [Reactive]
    public string ChainRemarks { get; set; } = "住宅IP通道";

    [Reactive]
    public string ResidentialRemarks { get; set; } = "住宅IP";

    [Reactive]
    public string ResidentialProtocol { get; set; } = EConfigType.SOCKS.ToString();

    [Reactive]
    public string Address { get; set; } = string.Empty;

    [Reactive]
    public int Port { get; set; }

    [Reactive]
    public string Username { get; set; } = string.Empty;

    [Reactive]
    public string Password { get; set; } = string.Empty;

    [Reactive]
    public string CoreType { get; set; } = ECoreType.Xray.ToString();

    public IObservableCollection<ProfileItem> VpnProfiles { get; } = new ObservableCollectionExtended<ProfileItem>();

    public List<string> ResidentialProtocols { get; } =
    [
        EConfigType.SOCKS.ToString(),
        EConfigType.HTTP.ToString()
    ];

    public List<string> CoreTypes { get; } =
    [
        ECoreType.Xray.ToString(),
        ECoreType.sing_box.ToString()
    ];

    public ReactiveCommand<Unit, Unit> SaveCmd { get; }

    public ResidentialIpViewModel(Func<EViewAction, object?, Task<bool>>? updateView)
    {
        _config = AppManager.Instance.Config;
        _updateView = updateView;

        SaveCmd = ReactiveCommand.CreateFromTask(SaveAsync);

        _ = Init();
    }

    private void TryApplyResidentialProxy(string? value)
    {
        if (!TryParseResidentialProxy(value, out var address, out var port, out var username, out var password, out var protocol))
        {
            return;
        }

        Address = address;
        Port = port;
        Username = username;
        Password = password;
        if (protocol.IsNotEmpty())
        {
            ResidentialProtocol = protocol;
        }
    }

    private static bool TryParseResidentialProxy(
        string? value,
        out string address,
        out int port,
        out string username,
        out string password,
        out string protocol)
    {
        address = string.Empty;
        port = 0;
        username = string.Empty;
        password = string.Empty;
        protocol = string.Empty;

        var text = value?.Trim();
        if (text.IsNullOrEmpty())
        {
            return false;
        }

        if (TryParseResidentialProxyUri(text, out address, out port, out username, out password, out protocol))
        {
            return true;
        }

        var parts = text.Split(':', 4);
        if (parts.Length != 4 || !int.TryParse(parts[1], out port) || port is <= 0 or >= 65536)
        {
            return false;
        }

        address = parts[0].Trim();
        username = Uri.UnescapeDataString(parts[2].Trim());
        password = Uri.UnescapeDataString(parts[3].Trim());
        return address.IsNotEmpty() && username.IsNotEmpty();
    }

    private static bool TryParseResidentialProxyUri(
        string text,
        out string address,
        out int port,
        out string username,
        out string password,
        out string protocol)
    {
        address = string.Empty;
        port = 0;
        username = string.Empty;
        password = string.Empty;
        protocol = string.Empty;

        var uriText = text.Contains("://") ? text : text.Contains('@') ? $"socks5://{text}" : text;
        if (!Uri.TryCreate(uriText, UriKind.Absolute, out var uri) || uri.Host.IsNullOrEmpty() || uri.Port <= 0)
        {
            return false;
        }

        var scheme = uri.Scheme.ToLowerInvariant();
        protocol = scheme switch
        {
            "http" or "https" => EConfigType.HTTP.ToString(),
            "socks" or "socks4" or "socks5" => EConfigType.SOCKS.ToString(),
            _ => string.Empty
        };

        if (protocol.IsNullOrEmpty() || uri.UserInfo.IsNullOrEmpty())
        {
            return false;
        }

        var userInfo = uri.UserInfo.Split(':', 2);
        address = uri.Host;
        port = uri.Port;
        username = Uri.UnescapeDataString(userInfo[0]);
        password = userInfo.Length > 1 ? Uri.UnescapeDataString(userInfo[1]) : string.Empty;
        return username.IsNotEmpty();
    }

    private async Task Init()
    {
        var profiles = await AppManager.Instance.ProfileItems(string.Empty) ?? [];
        await RepairResidentialProxyChainsAsync(profiles);

        var profileMap = profiles
            .Where(t => !t.IndexId.IsNullOrEmpty())
            .ToDictionary(t => t.IndexId);
        var preferredVpnIndexId = GetResidentialChainVpnIndexId(
                                    profiles.FirstOrDefault(t => t.IndexId == _config?.IndexId),
                                    profileMap)
                                ?? _config?.IndexId;
        var candidates = profiles
            .Where(t => !t.IndexId.IsNullOrEmpty()
                        && IsSelectableVpnProfile(t))
            .OrderBy(t => t.Remarks)
            .ToList();

        VpnProfiles.AddRange(candidates);
        SelectedVpnProfile = candidates.FirstOrDefault(t => t.IndexId == preferredVpnIndexId)
                             ?? candidates.FirstOrDefault();
    }

    private async Task RepairResidentialProxyChainsAsync(List<ProfileItem> profiles)
    {
        var profileMap = profiles
            .Where(t => !t.IndexId.IsNullOrEmpty())
            .ToDictionary(t => t.IndexId);
        var repairedCurrent = false;

        foreach (var chain in profiles.Where(LooksLikeResidentialChain))
        {
            var childItems = Utils.String2List(chain.GetProtocolExtra().ChildItems);
            if (childItems is not { Count: 2 }
                || !profileMap.TryGetValue(childItems[0], out var first)
                || !profileMap.TryGetValue(childItems[1], out var second)
                || !LooksLikeResidentialProxyNode(first)
                || !IsSelectableVpnProfile(second))
            {
                continue;
            }

            chain.SetProtocolExtra(chain.GetProtocolExtra() with
            {
                ChildItems = Utils.List2String([second.IndexId, first.IndexId])
            });
            await ConfigHandler.AddServerCommon(_config, chain, true);
            repairedCurrent |= chain.IndexId == _config?.IndexId;
        }

        if (repairedCurrent)
        {
            AppEvents.ReloadRequested.Publish();
        }
    }

    private static string? GetResidentialChainVpnIndexId(
        ProfileItem? chain,
        IReadOnlyDictionary<string, ProfileItem> profileMap)
    {
        if (chain is null || !LooksLikeResidentialChain(chain))
        {
            return null;
        }

        var childItems = Utils.String2List(chain.GetProtocolExtra().ChildItems);
        if (childItems is not { Count: 2 }
            || !profileMap.TryGetValue(childItems[0], out var first)
            || !profileMap.TryGetValue(childItems[1], out var second))
        {
            return null;
        }

        if (LooksLikeResidentialProxyNode(first) && IsSelectableVpnProfile(second))
        {
            return second.IndexId;
        }
        if (IsSelectableVpnProfile(first) && LooksLikeResidentialProxyNode(second))
        {
            return first.IndexId;
        }

        return null;
    }

    private static bool IsSelectableVpnProfile(ProfileItem item)
    {
        if (item.IndexId.IsNullOrEmpty())
        {
            return false;
        }

        return item.ConfigType is not (EConfigType.Custom or EConfigType.ProxyChain)
               && !LooksLikeResidentialProxyNode(item);
    }

    private static bool LooksLikeResidentialChain(ProfileItem item)
    {
        return item.ConfigType == EConfigType.ProxyChain && HasResidentialRemark(item.Remarks);
    }

    private static bool LooksLikeResidentialProxyNode(ProfileItem item)
    {
        return item.ConfigType is EConfigType.SOCKS or EConfigType.HTTP
               && HasResidentialRemark(item.Remarks);
    }

    private static bool HasResidentialRemark(string? remarks)
    {
        return remarks?.Contains("住宅", StringComparison.OrdinalIgnoreCase) == true
               || remarks?.Contains("Residential", StringComparison.OrdinalIgnoreCase) == true;
    }

    private async Task SaveAsync()
    {
        if (SelectedVpnProfile == null || !IsSelectableVpnProfile(SelectedVpnProfile))
        {
            NoticeManager.Instance.Enqueue("请选择已导入的 VPN 节点。");
            return;
        }

        if (ResidentialRemarks.IsNullOrEmpty())
        {
            NoticeManager.Instance.Enqueue(ResUI.PleaseFillRemarks);
            return;
        }

        if (Address.IsNullOrEmpty())
        {
            NoticeManager.Instance.Enqueue(ResUI.FillServerAddress);
            return;
        }

        if (Port is <= 0 or >= 65536)
        {
            NoticeManager.Instance.Enqueue(ResUI.FillCorrectServerPort);
            return;
        }

        if (!Enum.TryParse<EConfigType>(ResidentialProtocol, out var residentialType)
            || residentialType is not (EConfigType.SOCKS or EConfigType.HTTP))
        {
            NoticeManager.Instance.Enqueue(ResUI.OperationFailed);
            return;
        }

        var residentialNode = new ProfileItem
        {
            ConfigType = residentialType,
            Remarks = ResidentialRemarks.TrimEx(),
            Address = Address.TrimEx(),
            Port = Port,
            Username = Username.TrimEx(),
            Password = Password.TrimEx(),
            IsSub = false
        };

        var addResidentialResult = residentialType switch
        {
            EConfigType.HTTP => await ConfigHandler.AddHttpServer(_config, residentialNode, true),
            _ => await ConfigHandler.AddSocksServer(_config, residentialNode, true)
        };
        if (addResidentialResult != 0)
        {
            NoticeManager.Instance.Enqueue(ResUI.OperationFailed);
            return;
        }

        if (!Enum.TryParse<ECoreType>(CoreType, out var chainCoreType))
        {
            chainCoreType = ECoreType.Xray;
        }

        var chainRemarks = ChainRemarks.IsNullOrEmpty()
            ? $"{ResidentialRemarks.TrimEx()} via {SelectedVpnProfile.Remarks}"
            : ChainRemarks.TrimEx();
        var chainNode = new ProfileItem
        {
            ConfigType = EConfigType.ProxyChain,
            CoreType = chainCoreType,
            Remarks = chainRemarks,
            IsSub = false
        };
        chainNode.SetProtocolExtra(chainNode.GetProtocolExtra() with
        {
            GroupType = EConfigType.ProxyChain.ToString(),
            // Core builders reverse this list, so this becomes:
            // residential outbound dials through the selected VPN outbound.
            ChildItems = Utils.List2String([SelectedVpnProfile.IndexId, residentialNode.IndexId])
        });

        if (await ConfigHandler.AddServerCommon(_config, chainNode, true) != 0)
        {
            NoticeManager.Instance.Enqueue(ResUI.OperationFailed);
            return;
        }

        await ConfigHandler.SetDefaultServerIndex(_config, chainNode.IndexId);
        AppEvents.ProfilesRefreshRequested.Publish();
        AppEvents.ReloadRequested.Publish();
        NoticeManager.Instance.Enqueue("住宅 IP 通道已创建并设为当前节点。");
        _updateView?.Invoke(EViewAction.CloseWindow, null);
    }
}

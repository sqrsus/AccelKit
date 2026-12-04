// ReSharper disable once CheckNamespace
using BD.WTTS.Helpers;
using Org.BouncyCastle.Bcpg.OpenPgp;
using System.Linq;
using dotnetCampus.Ipc.Exceptions;

namespace BD.WTTS.Services;

public sealed partial class ProxyService
#if (WINDOWS || MACCATALYST || MACOS || LINUX) && !(IOS || ANDROID)
    : ReactiveObject, IProxyService
#endif
{
    static readonly Lazy<ProxyService> mCurrent = new(() => new(), LazyThreadSafetyMode.ExecutionAndPublication);

    public static ProxyService Current => mCurrent.Value;

    readonly IReverseProxyService reverseProxyService = IReverseProxyService.Constants.Instance;
    readonly IHostsFileService hostsFileService = IHostsFileService.Constants.Instance;
    readonly IPlatformService platformService = IPlatformService.Instance;

    ProxyService()
    {
        ProxyDomains = new SourceCache<AccelerateProjectGroupDTO, string>(s => s.Name);

        ProxyDomains
            .Connect()
            .ObserveOn(RxSchedulers.MainThreadScheduler)
            .Sort(SortExpressionComparer<AccelerateProjectGroupDTO>.Ascending(x => x.Order).ThenBy(x => x.Name))
            .Bind(out _ProxyDomainsList)
            .Subscribe(_ => SelectGroup = ProxyDomains.Items.FirstOrDefault());

        //this.WhenValueChanged(x => x.ProxyStatus, false)
        //    .ObserveOn(RxSchedulers.MainThreadScheduler)
        //    .Subscribe(async proxyStatusLeft =>
        //    {
        //        bool proxyStatusRight;
        //        if (proxyStatusLeft)
        //        {
        //            var reuslt = await StartProxyServiceAsync();
        //            proxyStatusRight = reuslt.OnStartedShowToastReturnProxyStatus();
        //        }
        //        else
        //        {
        //            var reuslt = await StopProxyServiceAsync();
        //            proxyStatusRight = reuslt.OnStopedShowToastReturnProxyStatus();
        //        }
        //        if (proxyStatusLeft != proxyStatusRight)
        //        {
        //            ProxyStatus = proxyStatusRight;

        //            //UpdateProxyTrayMenuItems();
        //            //{
        //            //    if (ProxyStatus)
        //            //    else
        //            //}
        //        }
        //    });

        var domainChanges = this.ObserveValue(nameof(ProxyDomainsList), static x => x.ProxyDomainsList)
            .ObserveOn(RxSchedulers.MainThreadScheduler)
            .Select(groups => groups is null ? Observable.Empty<bool?>() : groups.ToObservableChangeSet()
                .AutoRefreshOnObservable(static group => group.ObserveValue(nameof(group.ObservableItems), static x => x.ObservableItems).Skip(1))
                .TransformMany(static group => group.ObservableItems ?? [])
                .MergeMany(static item => item.ObserveValue(nameof(item.ThreeStateEnable), static x => x.ThreeStateEnable).Skip(1)));
        Observable.Switch(domainChanges)
            .Subscribe(_ =>
            {
                IsChangeSupportProxyServicesStatus = true;
                ProxySettings.SupportProxyServicesStatus.Value = GetAccelerateEnableAllIds(EnableProxyDomains).ToImmutableHashSet();
            });

    }

    public SourceCache<AccelerateProjectGroupDTO, string> ProxyDomains { get; }

    private readonly ReadOnlyObservableCollection<AccelerateProjectGroupDTO> _ProxyDomainsList;

    public ReadOnlyObservableCollection<AccelerateProjectGroupDTO> ProxyDomainsList => _ProxyDomainsList;

    [Reactive]
    public partial bool IsLoadingAccelerate { get; set; } = true;

    readonly SemaphoreSlim accelerateLoadLock = new(1, 1);

    private AccelerateProjectGroupDTO? _SelectGroup;

    public AccelerateProjectGroupDTO? SelectGroup
    {
        get => _SelectGroup;
        set => this.RaiseAndSetIfChanged(ref _SelectGroup, value);
    }

    public async Task StartOrStopProxyService(bool startOrStop)
    {
        if (startOrStop == ProxyStatus)
        {
            return;
        }
        if (!ProxyStarting)
        {
            ProxyStopping = !startOrStop;
            ProxyStarting = true;
            try
            {
                bool proxyStatusRight;
                if (startOrStop)
                {
                    var result = await StartProxyServiceAsync();
                    proxyStatusRight = await result.OnStartedShowToastReturnProxyStatus();
                }
                else
                {
                    var result = await StopProxyServiceAsync();
                    proxyStatusRight = result.OnStopedShowToastReturnProxyStatus();
                }

                if (startOrStop != proxyStatusRight)
                    startOrStop = proxyStatusRight;

                ProxyStatus = startOrStop;
            }
            finally
            {
                ProxyStarting = false;
                ProxyStopping = false;
            }
        }
    }

    public IEnumerable<AccelerateProjectDTO> GetEnableProxyDomains()
    {
        if (!ProxyDomains.Items.Any_Nullable())
            return [];
        var data = ProxyDomains.Items
            .Where(x => x.Items != null)
            // 仅下发内置规则集中标记为可用的条目，避免不可用规则产生无效监听
            .SelectMany(s => s.Items!.Where(w => w.ThreeStateEnable != false
                && BuiltinAccelerateProjectProvider.Instance.GetStatus(w.Id) is not { IsUsable: false }))
            .Select(item =>
            {
                //过滤部分选中的子项
                if (item.Items.Any_Nullable())
                {
                    return new AccelerateProjectDTO
                    {
                        Name = item.Name,
                        Port = item.Port,
                        MatchDomainNames = item.MatchDomainNames,
                        ForwardDomainNames = item.ForwardDomainNames,
                        IgnoreSSLCertVerification = item.IgnoreSSLCertVerification,
                        FakeServerName = item.FakeServerName,
                        ProxyType = item.ProxyType,
                        ListenDomainNames = item.ListenDomainNames,
                        Checked = item.Checked,
                        Id = item.Id,
                        Order = item.Order,
                        FakeUserAgent = item.FakeUserAgent,
                        Version = item.Version,
                        ThreeStateEnable = item.ThreeStateEnable,
                        // 递归过滤子项
                        Items = item.Items.Where(x => x.ThreeStateEnable != false).ToList()
                    };
                }
                return item;
            });

        return data;
    }

    public IReadOnlyCollection<AccelerateProjectDTO>? EnableProxyDomains => GetEnableProxyDomains().ToImmutableArray();

    /// <summary>
    /// 计算需要对 ClientHello 做分片的主机集合（来源：规则集的 sniBlockMitigation）
    /// <para>分片用于缓解 SNI 型 DPI 阻断：使 ClientHello 中的 SNI 不落在首个 TCP 段。</para>
    /// </summary>
    /// <param name="domains">已启用的加速项目</param>
    /// <returns>分号分隔的 SNI 列表；没有需要分片的规则时返回 <see langword="null"/></returns>
    static string? GetSniFragmentHosts(IReadOnlyCollection<AccelerateProjectDTO>? domains)
    {
        if (!domains.Any_Nullable())
            return null;

        var provider = BuiltinAccelerateProjectProvider.Instance;
        var hosts = domains
            .Where(x => provider.GetStatus(x.Id) is { UseClientHelloFragmentation: true })
            // 分片按 SNI 判定，SNI 即规则中的 MatchDomainNames
            .SelectMany(x => x.DomainNamesArray)
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        return hosts.Length == 0 ? null : string.Join(';', hosts);
    }

    //static IEnumerable<AccelerateProjectDTO>? GetProxyDomainsItems(AccelerateProjectDTO accelerates)
    //{
    //    return accelerates.Items.Where(w => w.Enable).SelectMany(GetProxyDomainsItems);
    //}

    static void EnableProxyDomainsItems(AccelerateProjectDTO accelerates)
    {
        if (accelerates.Items != null)
        {
            foreach (var item in accelerates.Items)
            {
                item.Checked = accelerates.Checked;
                EnableProxyDomainsItems(item);
            }
        }
    }

    TrayAccelerationSession? traySession;
    int readingTrayTraffic;

    [Reactive]
    public partial string? IPv6AddresString { get; set; }

    [Reactive]
    public partial TimeSpan AccelerateTime { get; set; }

    #region HOSTS_PROXY_RUNNING_STATUS

    //const string KEY_HOSTS_PROXY_RUNNING_STATUS = "KEY_HOSTS_PROXY_RUNNING_STATUS";
    //static async void SaveHostsProxyStatus(bool value)
    //{
    //    await ISecureStorage.Instance.SetAsync<bool>(KEY_HOSTS_PROXY_RUNNING_STATUS, value);
    //}

    //public static async Task<bool> GetHostsProxyStatusAsync()
    //{
    //    var r = await ISecureStorage.Instance.GetAsync<bool>(KEY_HOSTS_PROXY_RUNNING_STATUS);
    //    return r;
    //}

    #endregion HOSTS_PROXY_RUNNING_STATUS

    #region 代理状态启动退出

    /// <summary>
    /// 代理启动或停止操作进行中
    /// </summary>
    [Reactive]
    public partial bool ProxyStarting { get; set; }

    /// <summary>
    /// 当前操作是否为停止代理。
    /// </summary>
    [Reactive]
    public partial bool ProxyStopping { get; private set; }

    [Reactive]
    public partial bool ProxyStatus { get; set; }

    #endregion 代理状态启动退出

    static bool IsProgramStartupRunProxy()
    {
        var s = Startup.Instance;

        if (s.IsProxyService &&
            (s.ProxyServiceStatus == OnOffToggle.On ||
                s.ProxyServiceStatus == OnOffToggle.Toggle))
            return true;

        return ProxySettings.ProgramStartupRunProxy.Value;
    }

    /// <summary>
    /// Whether accelerator data and scripts finished initializing, independently of IPC readiness.
    /// </summary>
    public bool IsInitialized { get; private set; }

    public Exception? InitializationException { get; private set; }

    public async Task InitializeAsync()
    {
        IsInitialized = false;
        InitializationException = null;
        this.RaisePropertyChanged(nameof(IsInitialized));
        RegisterProxyTraySwitch();

        try
        {
            await InitializeAccelerateAsync();
        }
        catch (Exception ex)
        {
            InitializationException = ex;
            this.RaisePropertyChanged(nameof(InitializationException));
            Toast.LogAndShowT(ex, nameof(ProxyService),
                msg: "Accelerate init fail.");
            return; // 加速项目初始化失败时，中止初始化
        }

        try
        {
            await RefreshIpv6Support();
        }
        catch (Exception ex)
        {
            Toast.LogAndShowT(ex, nameof(ProxyService),
                msg: "IPv6 refresh fail.");
            // Ipv6 支持刷新失败时，可忽略
        }

        try
        {
            if (IsProgramStartupRunProxy())
            {
                if (platformService.UsePlatformForegroundService)
                {
                    await platformService.StartOrStopForegroundServiceAsync(nameof(ProxyService), true);
                }
                else
                {
                    //ProxyStatus = true;
                    await StartOrStopProxyService(true);
                }
            }
        }
        catch (Exception ex)
        {
            Toast.LogAndShowT(ex, nameof(ProxyService),
                msg: "Program startup run proxy fail.");
            // 程序启动时启动加速服务失败，可忽略
        }

        IsInitialized = true;
        this.RaisePropertyChanged(nameof(IsInitialized));
    }

    bool hasTraySwitch;

    void RegisterProxyTraySwitch()
    {
        if (hasTraySwitch)
            return;

        var state = Observable.Defer(() => Changed
            .Where(static change => change.PropertyName is nameof(ProxyStatus) or nameof(ProxyStarting)
                or nameof(IsInitialized) or nameof(InitializationException))
            .Select(_ => GetTrayState())
            .StartWith(GetTrayState())
            .DistinctUntilChanged());

        IApplication.Instance.UpdateMenuItems(Plugin.Instance.UniqueEnglishName, new TrayMenuItem
        {
            Name = Strings.CommunityFix,
            NameResourceKey = nameof(Strings.CommunityFix),
            ToggleState = state,
            GetAccelerationSession = () => traySession,
            Command = ReactiveCommand.CreateFromTask(ToggleProxyFromTrayAsync,
                state.Select(static value => value is TrayToggleState.Off or TrayToggleState.On).DistinctUntilChanged()),
        });
        hasTraySwitch = true;
    }

    TrayToggleState GetTrayState()
    {
        if (ProxyStarting)
            return ProxyStopping ? TrayToggleState.Stopping : TrayToggleState.Starting;
        if (ProxyStatus)
            return TrayToggleState.On;
        if (IsInitialized)
            return TrayToggleState.Off;
        return InitializationException == null ? TrayToggleState.Preparing : TrayToggleState.Unavailable;
    }

    TrayTrafficSample? ReadTrayTraffic()
    {
        // A closing panel may still have a read in flight when another panel opens.
        if (Interlocked.CompareExchange(ref readingTrayTraffic, 1, 0) != 0)
            return null;
        try
        {
            var flow = reverseProxyService.GetFlowStatistics();
            // The listener reads uploads from clients and writes downloads back to them.
            return flow == null ? null : new(flow.TotalRead, flow.TotalWrite, flow.ReadRate, flow.WriteRate);
        }
        catch (IpcException)
        {
            return null;
        }
        finally
        {
            Volatile.Write(ref readingTrayTraffic, 0);
        }
    }

    async Task ToggleProxyFromTrayAsync()
    {
        try
        {
            if (GetTrayState() is TrayToggleState.Off or TrayToggleState.On)
                await StartOrStopProxyService(!ProxyStatus);
        }
        catch (Exception ex)
        {
            ex.LogAndShowT(nameof(ProxyService));
        }
    }

    public async Task InitializeAccelerateAsync()
    {
        await accelerateLoadLock.WaitAsync();
        IsLoadingAccelerate = true;
        try
        {
            ProxyDomains.Clear();

            // 规则集随程序集一起编译（EmbeddedResource），启动时只读加载：
            // 不再请求服务端接口，也不再读写 LOCAL_ACCELERATE.json 缓存。
            var groups = BuiltinAccelerateProjectProvider.Instance.Reload();
            if (groups.Any_Nullable())
                ProxyDomains.AddOrUpdate(groups);

            if (ProxySettings.SupportProxyServicesStatus.Value.Any_Nullable() && ProxyDomains.Items.Any_Nullable())
            {
                var items = ProxyDomains.Items!.SelectMany(s => s.Items!);
                var enableItems = ProxySettings.SupportProxyServicesStatus.Value;
                RestoreAccelerateEnableAllIds(items, enableItems);
            }

            // 历史版本保存的勾选可能包含当前透传模式不可用的条目，统一回收
            DisableUnavailableRules();
        }
        finally
        {
            IsLoadingAccelerate = false;
            accelerateLoadLock.Release();
        }
    }

    public static bool IsChangeSupportProxyServicesStatus { get; set; }


    /// <summary>
    /// 关闭 SNI 透传模式下不可用的规则
    /// <para>内置规则集为单层结构，这里无需递归处理子项目。</para>
    /// </summary>
    void DisableUnavailableRules()
    {
        if (!ProxyDomains.Items.Any_Nullable())
            return;

        var provider = BuiltinAccelerateProjectProvider.Instance;
        foreach (var item in ProxyDomains.Items!.SelectMany(s => s.Items ?? []))
        {
            if (item.Checked && provider.GetStatus(item.Id) is { IsUsable: false })
                item.Checked = false;
        }
    }

    private IEnumerable<string> GetAccelerateEnableAllIds(IEnumerable<AccelerateProjectDTO>? nodes)
    {
        if (nodes == null)
            return Enumerable.Empty<string>();
        return nodes.Where(s => s.ThreeStateEnable == true).SelectMany(node => new[] { node.Id.ToString() }.Concat(GetAccelerateEnableAllIds(node.Items)));
    }

    private void RestoreAccelerateEnableAllIds(IEnumerable<AccelerateProjectDTO> nodes, IReadOnlyCollection<string> enableItems)
    {
        foreach (var node in nodes)
        {
            if (node.Items.Any_Nullable())
            {
                RestoreAccelerateEnableAllIds(node.Items, enableItems);
                continue;
            }
            if (enableItems.Contains(node.Id.ToString()))
            {
                node.ThreeStateEnable = true;
            }
        }
    }

    Timer? timer;

    public void StartTimer()
    {
        if (traySession is { } session)
            timer ??= new Timer(_ => AccelerateTime = Stopwatch.GetElapsedTime(session.StartedTimestamp),
                null, 0, 1000);
    }

    public void StopTimer()
    {
        if (timer != null)
        {
            timer.Dispose();
            timer = null;
        }
    }

    public static async ValueTask OnExitRestoreHosts()
    {
        var s = Ioc.Get_Nullable<IHostsFileService>();
        if (s != null)
        {
            var needClear = s.ContainsHostsByTag();
            if (needClear)
            {
                await s.OnExitRestoreHosts();
            }
        }
    }



    public async void FixNetwork()
    {
        await OnExitRestoreHosts();

#if WINDOWS
        {
            await platformService.SetAsSystemProxyAsync(false);
            await platformService.SetAsSystemPACProxyAsync(false);
            await reverseProxyService.StopProxyAsync();
            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "cmd.exe",
                    UseShellExecute = false,
                    Arguments = "netsh winsock reset",
                });
            }
            catch
            {
            }
        }
#endif

        Toast.Show(ToastIcon.Success, Strings.FixNetworkComplete);
    }

    /// <summary>
    /// 探测本机 IPv6 出网能力
    /// <para>原实现请求服务端接口返回出口 IPv6 地址；规则集内置化后不再依赖服务端，
    /// 改为本地探测：本机存在全局 IPv6 地址且能连通公网 IPv6 目标才算支持。</para>
    /// </summary>
    public async Task<bool> RefreshIpv6Support()
    {
        var result = await Ipv6SupportProbe.ProbeAsync();
        IPv6AddresString = result.Address;
        return result.Supported;
    }

    public void Dispose()
    {
        Dispose(disposing: true);
        GC.SuppressFinalize(this);
    }

    public async ValueTask DisposeAsync()
    {
        await DisposeAsyncCoreAsync().ConfigureAwait(false);

        Dispose(disposing: false);
        GC.SuppressFinalize(this);
    }

    async void Dispose(bool disposing)
    {
        if (disposing)
        {
            await ExitAsync().ConfigureAwait(false);
        }
    }

    async ValueTask DisposeAsyncCoreAsync()
    {
        await ExitAsync().ConfigureAwait(false);
    }

    public async ValueTask ExitAsync()
    {
        if (ProxyStatus)
        {
            await StopProxyServiceAsync(isExit: true);
        }
        reverseProxyService.Dispose();
    }
}

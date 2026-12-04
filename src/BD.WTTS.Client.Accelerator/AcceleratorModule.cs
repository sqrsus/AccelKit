using BD.WTTS.Properties;
using BD.WTTS.UI.Views.Pages;

namespace BD.WTTS;

/// <summary>
/// 加速器模块入口。
/// <para>取代原先的插件实现：主程序直接调用这里的静态方法完成服务注册、配置装载、
/// 初始化与退出，不再有插件发现、动态加载与 IPC 子进程。</para>
/// </summary>
public static class AcceleratorModule
{
    /// <summary>模块名称，同时用作托盘菜单键与日志目录名</summary>
    public const string ModuleName = AssemblyInfo.Accelerator;

    /// <summary>
    /// 模块数据目录。
    /// <para>与旧版插件保持一致（<c>{AppData}/Plugins/Accelerator</c>），
    /// 改名会导致既有用户的加速设置被重置。</para>
    /// </summary>
    public static string AppDataDirectory { get; } = GetModuleDirectory(IOPath.AppDataDirectory);

    /// <summary>模块缓存目录，路径规则同上</summary>
    public static string CacheDirectory { get; } = GetModuleDirectory(IOPath.CacheDirectory);

    static string GetModuleDirectory(string root)
    {
        var directory = Path.Combine(root, AssemblyInfo.Plugins, ModuleName);
        IOPath.DirCreateByNotExists(directory);
        return directory;
    }

    /// <summary>模块图标（供页面标题栏使用）</summary>
    public static object? Icon => Resources.accelerator;

    static readonly BehaviorSubject<TrayToggleState> trayPreparation = new(TrayToggleState.Loading);

    static readonly TaskCompletionSource servicesReady = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>
    /// 加速服务是否已可用的信号。
    /// <para>初始化失败时保持未完成状态，使界面停留在此状态并允许用户重试。</para>
    /// </summary>
    public static Task ServicesReady => servicesReady.Task;

    static int initializationState;

    /// <summary>
    /// 模块提供的主界面 Tab（由宿主程序加入主窗口导航）。
    /// </summary>
    public static MenuTabItemViewModel CreateMenuTabItem() => new(ModuleName, nameof(Strings.CommunityFix))
    {
        PageType = typeof(MainFramePage),
        IsResourceGet = true,
        IconKey = Icon,
    };

    /// <summary>
    /// 模块的配置项（<see cref="ProxySettings_"/>），装载目录与旧版插件一致。
    /// </summary>
    public static IEnumerable<(Action<IServiceCollection>? @delegate, bool isInvalid, string name)>? GetConfiguration(bool directoryExists)
    {
        var isInvalid = ISettings<ProxySettings_>.Load(directoryExists, out var @delegate, AppDataDirectory);
        yield return (@delegate, isInvalid, ProxySettings_.Name);
    }

    /// <summary>
    /// 配置按需使用的依赖注入服务
    /// </summary>
    public static void ConfigureDemandServices(IServiceCollection services, Startup startup)
    {
        if (startup.HasHttpProxy)
        {
            // 反向代理服务改为进程内实现，不再通过 IPC 从子进程获取
            services.AddSingleton<IPCToastService, ProxyToastService>();
            services.AddDnsAnalysisService();
            services.AddReverseProxyService();
        }

        services.AddSingleton<INetworkTestService, NetworkTestService>();
    }

    /// <summary>
    /// 配置任何进程都必要的依赖注入服务
    /// </summary>
    public static void ConfigureRequiredServices(IServiceCollection services, Startup startup)
    {
        services.AddSingleton<IProxyService>(_ => ProxyService.Current);
    }

    /// <summary>
    /// 启动时初始化（失败只记录日志，不阻断主窗口）
    /// </summary>
    public static async ValueTask InitializeOnStartupAsync()
    {
        try
        {
            await InitializeAsync();
        }
        catch (Exception ex)
        {
            Log.Error(nameof(AcceleratorModule), ex, "Accelerator initialization failed.");
        }
    }

    /// <summary>
    /// 初始化加速服务（界面上的“重试”按钮也会调用）
    /// </summary>
    public static async ValueTask InitializeAsync()
    {
        trayPreparation.OnNext(TrayToggleState.Loading);
        IApplication.Instance.UpdateMenuItems(ModuleName, new TrayMenuItem
        {
            Name = Strings.CommunityFix,
            NameResourceKey = nameof(Strings.CommunityFix),
            ToggleState = trayPreparation,
        });

        // 允许失败后重试：同一时刻只跑一次初始化
        if (Interlocked.CompareExchange(ref initializationState, 1, 0) != 0)
            return;

        try
        {
            await MainThread2.InvokeOnMainThreadAsync(static () => ProxyService.Current.InitializeAsync());
            if (ProxyService.Current.IsInitialized)
            {
                servicesReady.TrySetResult();
            }
            else
            {
                trayPreparation.OnNext(TrayToggleState.Unavailable);
            }
        }
        catch
        {
            trayPreparation.OnNext(TrayToggleState.Unavailable);
            throw;
        }
        finally
        {
            // 失败的尝试不应阻止下一次初始化
            Interlocked.CompareExchange(ref initializationState, 0, 1);
        }
    }

    /// <summary>
    /// 解析程序带参数启动时执行指令
    /// </summary>
    public static async ValueTask OnCommandRun(params string[] commandParams)
    {
        if (commandParams is not ["start"])
            throw new ArgumentException("Unknown accelerator command.", nameof(commandParams));
        await ProxyService.Current.StartOrStopProxyService(true);
    }

    /// <summary>
    /// 进程退出前停止加速并还原系统状态
    /// </summary>
    public static async ValueTask OnExitAsync()
    {
        try
        {
            await ProxyService.Current.ExitAsync();
        }
        catch
        {

        }
    }
}

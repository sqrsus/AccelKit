// ReSharper disable once CheckNamespace
namespace BD.WTTS;

/// <summary>
/// 应用功能模块在启动流程中的挂载点。
/// <para>核心层不直接依赖具体功能模块：由应用入口（<c>Program</c>）重写这些成员，
/// 把加速器模块接入配置装载、依赖注入、主界面与退出流程。当前只有加速器一个模块。</para>
/// </summary>
partial class Startup
{
    /// <summary>
    /// 装载模块的配置项
    /// </summary>
    protected virtual IEnumerable<(Action<IServiceCollection>? @delegate, bool isInvalid, string name)>? GetModuleConfiguration(bool directoryExists) => null;

    /// <summary>
    /// 配置模块按需使用的依赖注入服务
    /// </summary>
    protected virtual void ConfigureModuleDemandServices(IServiceCollection services)
    {
    }

    /// <summary>
    /// 配置模块在任何进程都必要的依赖注入服务
    /// </summary>
    protected virtual void ConfigureModuleRequiredServices(IServiceCollection services)
    {
    }

    /// <summary>
    /// 主窗口创建后初始化模块
    /// </summary>
    protected internal virtual ValueTask InitializeModuleAsync() => default;

    /// <summary>
    /// 模块提供的主界面 Tab（为 <see langword="null"/> 时不添加功能页）
    /// </summary>
    protected internal virtual TabItemViewModel? CreateModuleMainTabItem() => null;

    /// <summary>
    /// 进程结束前释放模块
    /// </summary>
    protected virtual ValueTask OnModuleExitAsync() => default;
}

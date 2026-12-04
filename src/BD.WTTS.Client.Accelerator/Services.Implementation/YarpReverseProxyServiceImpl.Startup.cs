// https://github.com/dotnetcore/FastGithub/blob/2.1.4/FastGithub/Startup.cs

// ReSharper disable once CheckNamespace
namespace BD.WTTS.Services.Implementation;

partial class YarpReverseProxyServiceImpl
{
    /// <summary>
    /// 按启动参数构造 SNI 透传参数
    /// <para>分片主机列表由主进程按内置规则集的 sniBlockMitigation 计算后下发。</para>
    /// </summary>
    SniPassthroughOptions CreateSniPassthroughOptions()
    {
        var options = new SniPassthroughOptions();
        options.Configure(SniFragmentHosts);
        return options;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    void StartupConfigureServices(IServiceCollection services)
    {
        services.Configure<HostOptions>(hostOptions =>
        {
            // Windows 上有一些情况下无法监听某些端口会抛出异常，忽略后台服务中的异常避免整个 Host 中止
            hostOptions.BackgroundServiceExceptionBehavior =
                BackgroundServiceExceptionBehavior.Ignore;
        });

        services.AddConfiguration(this);
        services.AddDomainResolve();
        services.AddReverseProxyHttpClient();
        services.AddReverseProxyServer(CreateSniPassthroughOptions());
        services.AddFlowAnalyze();

        // 进程内吐司通知：原先由 IPC 从主进程取得的服务，现在直接注入本地实现
        services.AddSingleton(toast);

#if WINDOWS && !REMOVE_DNS_INTERCEPT
        if (ProxyMode == ProxyMode.DNSIntercept)
        {
            services.AddPacketIntercept();
        }
#endif
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static void StartupConfigure(IApplicationBuilder app)
    {
        app.UseHttpProxyPac();
        app.UseRequestLogging();
        app.UseHttpReverseProxy();

        app.DisableRequestLogging();
    }
}
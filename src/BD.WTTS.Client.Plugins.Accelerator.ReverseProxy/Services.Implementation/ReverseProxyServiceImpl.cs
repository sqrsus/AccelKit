// ReSharper disable once CheckNamespace
namespace BD.WTTS.Services.Implementation;

abstract class ReverseProxyServiceImpl : IReverseProxySettings
{
    protected const string TAG = "ReverseProxyS";

    public ReverseProxyServiceImpl(
        DnsAnalysisServiceImpl dnsAnalysisServiceImpl,
        DnsDohAnalysisService dnsDohAnalysisService)
    {
        DnsAnalysis = new DnsAnalysisServiceSwitchImpl(this, dnsAnalysisServiceImpl, dnsDohAnalysisService);
    }

    public IDnsAnalysisService DnsAnalysis { get; }

    /// <inheritdoc cref="IReverseProxyService.ProxyRunning"/>
    public abstract bool ProxyRunning { get; }

    /// <inheritdoc cref="IReverseProxyService.ProxyDomains"/>
    public IReadOnlyCollection<AccelerateProjectDTO>? ProxyDomains { get; set; }

    public const ushort DefaultProxyPort = 26501;

    /// <inheritdoc cref="IReverseProxyService.ProxyPort"/>
    public ushort ProxyPort { get; set; } = DefaultProxyPort;

    /// <inheritdoc cref="IReverseProxyService.ProxyIp"/>
    public IPAddress ProxyIp { get; set; } = IReverseProxyService.Constants.DefaultProxyIp;

    /// <inheritdoc cref="IReverseProxyService.ProxyMode"/>
    public ProxyMode ProxyMode { get; set; }

    /// <inheritdoc cref="IReverseProxyService.EnableHttpProxyToHttps"/>
    public bool EnableHttpProxyToHttps { get; set; }

    // TwoLevelAgent(二级代理)

    public bool TwoLevelAgentEnable { get; set; }

    public ExternalProxyType TwoLevelAgentProxyType { get; set; } = IReverseProxyService.Constants.DefaultTwoLevelAgentProxyType;

    public string? TwoLevelAgentIp { get; set; }

    public ushort TwoLevelAgentPortId { get; set; }

    public string? TwoLevelAgentUserName { get; set; }

    public string? TwoLevelAgentPassword { get; set; }

    public string? ProxyDNSAddresses { get; set; }

    public bool IsSupportIpv6 { get; set; }

    public string? ServerSideProxyToken { get; set; }

    /// <inheritdoc cref="IReverseProxySettings.SniFragmentHosts"/>
    public string? SniFragmentHosts { get; set; }

    /// <summary>
    /// 获取一个随机的未使用的端口
    /// </summary>
    /// <returns></returns>
    protected int GetRandomUnusedPort() => SocketHelper.GetRandomUnusedPort(ProxyIp);

    /// <summary>
    /// 自定义异常纪录处理
    /// </summary>
    /// <param name="exception"></param>
    protected virtual void OnException(Exception exception)
    {
        Log.Error(TAG, exception, "OnException");
    }

    public async Task<StartProxyResult> StartProxyAsync(byte[] reverseProxySettings_)
    {
        ReverseProxySettings reverseProxySettings;
        try
        {
            reverseProxySettings = MemoryPackSerializer.Deserialize<ReverseProxySettings>(reverseProxySettings_);
        }
        catch (Exception e)
        {
            OnException(e);
            return StartProxyResultCode.DeserializeReverseProxySettingsFail;
        }

        // Linux 如果是443 需要验证 是否允许使用
        if (OperatingSystem.IsLinux())
        {
            if (string.IsNullOrWhiteSpace(reverseProxySettings.ProxyIp))
                return StartProxyResultCode.Exception;
            if (reverseProxySettings.ProxyMode == ProxyMode.Hosts)
            {
                var inUsePort = SocketHelper.IsUsePort(IPAddress.Parse(reverseProxySettings.ProxyIp!), 443);
                if (inUsePort)
                {
                    return StartProxyResultCode.BindPortError;
                }
            }
        }

        reverseProxySettings.SetValue(this);

        return await StartProxyImpl();
    }

    protected abstract Task<StartProxyResult> StartProxyImpl();

    // IDisposable

    protected abstract void DisposeCore();

    bool disposedValue;

    protected virtual void Dispose(bool disposing)
    {
        if (!disposedValue)
        {
            if (disposing)
            {
                // 释放托管状态(托管对象)
                DisposeCore();
            }

            // 释放未托管的资源(未托管的对象)并重写终结器
            // 将大型字段设置为 null
            disposedValue = true;
        }
    }

    public void Dispose()
    {
        // 不要更改此代码。请将清理代码放入“Dispose(bool disposing)”方法中
        Dispose(disposing: true);
        GC.SuppressFinalize(this);
    }
}

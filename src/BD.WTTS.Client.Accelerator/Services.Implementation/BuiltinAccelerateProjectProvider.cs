using BD.WTTS.Serialization;

// ReSharper disable once CheckNamespace
namespace BD.WTTS.Services.Implementation;

/// <summary>
/// 内置加速规则集提供者
/// <para>规则集文件 <c>Rulesets/accelerate-projects.json</c> 以 EmbeddedResource 方式编译进本程序集，
/// 运行期只读：不再请求服务端接口，也不再读写 <c>LOCAL_ACCELERATE.json</c> 缓存。
/// 修改规则集后需要重新编译才会生效。</para>
/// </summary>
sealed class BuiltinAccelerateProjectProvider
{
    /// <summary>嵌入式资源名称，由 csproj 的 <c>LogicalName</c> 固定，避免受 RootNamespace 影响</summary>
    internal const string ResourceName = "BD.WTTS.Rulesets.accelerate-projects.json";

    /// <summary>透传状态：可用</summary>
    const string StatusUsable = "usable";

    /// <summary>缓解策略：对 ClientHello 做分片发送</summary>
    const string MitigationClientHelloFragmentation = "client-hello-fragmentation";

    public static BuiltinAccelerateProjectProvider Instance { get; } = new();

    readonly object syncRoot = new();

    IReadOnlyList<AccelerateProjectGroupDTO> groups = [];
    IReadOnlyDictionary<Guid, BuiltinRuleStatus> statuses = new Dictionary<Guid, BuiltinRuleStatus>();

    BuiltinAccelerateProjectProvider() => Load();

    /// <summary>
    /// 当前规则集（每次 <see cref="Reload"/> 都会生成新的 DTO 实例）
    /// </summary>
    public IReadOnlyList<AccelerateProjectGroupDTO> Groups
    {
        get
        {
            lock (syncRoot)
                return groups;
        }
    }

    /// <summary>
    /// 获取指定规则的透传可用性；规则不存在时返回 <see langword="null"/>
    /// </summary>
    public BuiltinRuleStatus? GetStatus(Guid id)
    {
        lock (syncRoot)
            return statuses.TryGetValue(id, out var status) ? status : null;
    }

    /// <summary>
    /// 重新从程序集资源读取规则集（供界面「刷新」使用，不访问网络）
    /// </summary>
    public IReadOnlyList<AccelerateProjectGroupDTO> Reload()
    {
        lock (syncRoot)
        {
            Load();
            return groups;
        }
    }

    /// <summary>
    /// 读取并映射内置规则集
    /// </summary>
    void Load()
    {
        try
        {
            using var stream = typeof(BuiltinAccelerateProjectProvider).Assembly
                .GetManifestResourceStream(ResourceName);
            if (stream == null)
            {
                Log.Error(nameof(BuiltinAccelerateProjectProvider),
                    $"内置规则集资源缺失：{ResourceName}");
                groups = [];
                statuses = new Dictionary<Guid, BuiltinRuleStatus>();
                return;
            }

            var document = SystemTextJsonSerializer.Deserialize(stream,
                BuiltinRulesetJsonContext.Default.BuiltinRulesetDocument);

            var resultGroups = new List<AccelerateProjectGroupDTO>();
            var resultStatuses = new Dictionary<Guid, BuiltinRuleStatus>();

            foreach (var groupJson in document?.Groups ?? new List<BuiltinRulesetGroup>())
            {
                var group = new AccelerateProjectGroupDTO
                {
                    Name = groupJson.Name ?? string.Empty,
                    IconUrl = groupJson.IconUrl,
                    Order = groupJson.Order ?? 0,
                    Checked = groupJson.Checked,
                };

                // 先构建列表再整体赋值：AccelerateProjectGroupDTO 依赖 Items 的赋值
                // 来重建 ObservableItems，逐项 Add 到初始化时的列表不会触发界面刷新
                var items = new List<AccelerateProjectDTO>(groupJson.Items?.Count ?? 0);
                foreach (var itemJson in groupJson.Items ?? new List<BuiltinRulesetItem>())
                {
                    var item = new AccelerateProjectDTO
                    {
                        Name = itemJson.Name ?? string.Empty,
                        Id = Guid.TryParse(itemJson.Id, out var id) ? id : Guid.Empty,
                        Port = (ushort)Math.Clamp(itemJson.Port ?? 443, 0, ushort.MaxValue),
                        Order = itemJson.Order ?? 0,
                        ProxyType = ParseProxyType(itemJson.ProxyType),
                        MatchDomainNames = itemJson.MatchDomainNames ?? string.Empty,
                        ListenDomainNames = itemJson.ListenDomainNames ?? string.Empty,
                        ForwardDomainNames = itemJson.ForwardDomainNames ?? string.Empty,
                        FakeServerName = itemJson.FakeServerName,
                        FakeUserAgent = itemJson.FakeUserAgent,
                        IgnoreSSLCertVerification = itemJson.IgnoreSslCertVerification,
                        Version = itemJson.Version ?? string.Empty,
                        // 内置规则集为单层结构，显式给空集合避免下游 null 判断
                        Items = new List<AccelerateProjectDTO>(),
                    };

                    var status = new BuiltinRuleStatus(
                        itemJson.PassthroughStatus,
                        itemJson.PassthroughReason,
                        itemJson.SniBlockMitigation);

                    // 只有 SNI 透传可用的规则默认勾选；其余条目保留不可用原因并默认关闭
                    item.Checked = status.IsUsable;

                    if (item.Id != Guid.Empty)
                        resultStatuses[item.Id] = status;

                    items.Add(item);
                }

                group.Items = items;
                resultGroups.Add(group);
            }

            groups = resultGroups;
            statuses = resultStatuses;

            Log.Info(nameof(BuiltinAccelerateProjectProvider),
                $"内置规则集加载完成：{resultGroups.Count} 个分组 / {resultStatuses.Count} 条规则 / " +
                $"{resultStatuses.Values.Count(x => x.IsUsable)} 条可用");
        }
        catch (Exception ex)
        {
            Log.Error(nameof(BuiltinAccelerateProjectProvider), ex, "加载内置规则集失败");
            groups = [];
            statuses = new Dictionary<Guid, BuiltinRuleStatus>();
        }
    }

    static ProxyType ParseProxyType(string? value)
        => Enum.TryParse<ProxyType>(value, ignoreCase: true, out var result) ? result : ProxyType.Local;

    /// <summary>
    /// 把不可用原因代码转成界面提示文案
    /// <para>TODO[阶段六] 目前为内联中文，收尾时统一迁入字符串资源</para>
    /// </summary>
    public static string DescribeUnavailableReason(BuiltinRuleStatus? status)
    {
        if (status is not { } value || value.IsUsable)
            return string.Empty;

        return value.Reason switch
        {
            "cert-not-covering-origin" => "上游镜像证书未覆盖原域名，需终止 TLS 才能加速",
            "http-redirect-requires-tls-termination" => "该规则依赖 HTTP 重定向，需终止 TLS 才能加速",
            "mirror-unreachable" => "上游镜像地址当前不可达",
            "server-side-accelerate-requires-token" => "该规则依赖服务端中转与令牌，透传模式下不可用",
            _ => "当前加速模式（SNI 透传）下不可用",
        };
    }
}

/// <summary>
/// 单条内置规则的透传可用性
/// </summary>
/// <param name="Status">透传状态：usable / needs-mitm / needs-server / unreachable</param>
/// <param name="Reason">不可用原因代码</param>
/// <param name="SniBlockMitigation">SNI 阻断缓解策略</param>
internal readonly record struct BuiltinRuleStatus(
    string? Status,
    string? Reason,
    string? SniBlockMitigation)
{
    /// <summary>
    /// 是否可在 SNI 透传模式下启用
    /// </summary>
    public bool IsUsable
        => string.Equals(Status, "usable", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 命中该规则时是否需要对 ClientHello 分片发送
    /// </summary>
    public bool UseClientHelloFragmentation
        => IsUsable
        && string.Equals(SniBlockMitigation, "client-hello-fragmentation", StringComparison.OrdinalIgnoreCase);
}

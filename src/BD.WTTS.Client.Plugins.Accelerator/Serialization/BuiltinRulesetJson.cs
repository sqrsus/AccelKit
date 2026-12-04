// ReSharper disable once CheckNamespace
namespace BD.WTTS.Serialization;

// 内置规则集（Rulesets/accelerate-projects.json）的反序列化模型。
// 字段名与规则集文件的 camelCase 键一一对应；未在此声明的字段
//（_schema/_source/_stats/path/originSample/children 等）会被忽略。

/// <summary>
/// 内置规则集文档
/// </summary>
internal sealed class BuiltinRulesetDocument
{
    [JsonPropertyName("groups")]
    public List<BuiltinRulesetGroup>? Groups { get; set; }
}

/// <summary>
/// 内置规则集中的加速项目组
/// </summary>
internal sealed class BuiltinRulesetGroup
{
    [JsonPropertyName("name")]
    public string? Name { get; set; }

    [JsonPropertyName("iconUrl")]
    public string? IconUrl { get; set; }

    [JsonPropertyName("order")]
    public long? Order { get; set; }

    [JsonPropertyName("checked")]
    public bool Checked { get; set; }

    [JsonPropertyName("items")]
    public List<BuiltinRulesetItem>? Items { get; set; }
}

/// <summary>
/// 内置规则集中的单条加速项目
/// </summary>
internal sealed class BuiltinRulesetItem
{
    [JsonPropertyName("name")]
    public string? Name { get; set; }

    [JsonPropertyName("id")]
    public string? Id { get; set; }

    [JsonPropertyName("port")]
    public int? Port { get; set; }

    [JsonPropertyName("order")]
    public long? Order { get; set; }

    /// <summary>代理类型，取值 Local / Redirect / ServerAccelerate</summary>
    [JsonPropertyName("proxyType")]
    public string? ProxyType { get; set; }

    [JsonPropertyName("matchDomainNames")]
    public string? MatchDomainNames { get; set; }

    [JsonPropertyName("listenDomainNames")]
    public string? ListenDomainNames { get; set; }

    [JsonPropertyName("forwardDomainNames")]
    public string? ForwardDomainNames { get; set; }

    [JsonPropertyName("fakeServerName")]
    public string? FakeServerName { get; set; }

    [JsonPropertyName("fakeUserAgent")]
    public string? FakeUserAgent { get; set; }

    [JsonPropertyName("ignoreSSLCertVerification")]
    public bool IgnoreSslCertVerification { get; set; }

    [JsonPropertyName("version")]
    public string? Version { get; set; }

    /// <summary>SNI 透传可用性：usable / needs-mitm / needs-server / unreachable</summary>
    [JsonPropertyName("passthroughStatus")]
    public string? PassthroughStatus { get; set; }

    /// <summary>不可用原因代码，用于界面提示</summary>
    [JsonPropertyName("passthroughReason")]
    public string? PassthroughReason { get; set; }

    /// <summary>SNI 阻断缓解策略：none / client-hello-fragmentation</summary>
    [JsonPropertyName("sniBlockMitigation")]
    public string? SniBlockMitigation { get; set; }
}

/// <summary>
/// 内置规则集的 JSON 序列化上下文（源生成，避免 NativeAOT 下的运行时反射）
/// </summary>
[JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(BuiltinRulesetDocument))]
internal sealed partial class BuiltinRulesetJsonContext : JsonSerializerContext
{
}

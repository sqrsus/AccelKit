// ReSharper disable once CheckNamespace
namespace BD.WTTS.Models;

/// <summary>
/// SNI 透传运行参数
/// <para>阶段三先落地引擎与分片能力；按规则开启分片所需的 <c>sniBlockMitigation</c> 字段
/// 会在规则集内置化（阶段四）时填充本类型</para>
/// </summary>
public sealed class SniPassthroughOptions
{
    /// <summary>
    /// 是否启用 ClientHello 分片
    /// <para>默认关闭：分片会对每个受影响的连接额外引入一次写入延迟</para>
    /// </summary>
    public bool FragmentClientHello { get; set; }

    /// <summary>
    /// 仅对指定主机启用分片；集合为空时表示对全部命中规则的主机生效
    /// </summary>
    public ISet<string> FragmentHosts { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 两次分片写入之间的延迟（毫秒）
    /// <para>延迟过小会被内核合并成同一个 TCP 段，分片随之失效；20ms 在实测中可稳定分离</para>
    /// </summary>
    public int FragmentDelayMilliseconds { get; set; } = 20;

    /// <summary>
    /// 判断指定主机是否需要做 ClientHello 分片
    /// </summary>
    /// <param name="host">SNI</param>
    public bool ShouldFragment(string host)
        => FragmentClientHello && (FragmentHosts.Count == 0 || FragmentHosts.Contains(host));
}

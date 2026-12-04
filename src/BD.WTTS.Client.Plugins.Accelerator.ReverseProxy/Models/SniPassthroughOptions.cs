// ReSharper disable once CheckNamespace
namespace BD.WTTS.Models;

/// <summary>
/// SNI 透传运行参数
/// <para>分片开关由内置规则集的 <c>sniBlockMitigation</c> 字段派生：主进程按启用规则算出
/// 需要分片的主机列表，经 <see cref="IReverseProxySettings.SniFragmentHosts"/> 下发给子进程。</para>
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
    /// 按分号分隔的主机列表配置分片
    /// </summary>
    /// <param name="fragmentHosts">
    /// 需要分片的主机列表（分号分隔，支持 <c>*.example.com</c> 通配）；
    /// 为空表示不分片
    /// </param>
    public void Configure(string? fragmentHosts)
    {
        FragmentHosts.Clear();
        if (!string.IsNullOrWhiteSpace(fragmentHosts))
        {
            foreach (var host in fragmentHosts.Split(';',
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                FragmentHosts.Add(host);
            }
        }
        FragmentClientHello = FragmentHosts.Count > 0;
    }

    /// <summary>
    /// 判断指定主机是否需要做 ClientHello 分片
    /// </summary>
    /// <param name="host">SNI</param>
    public bool ShouldFragment(string host)
    {
        if (!FragmentClientHello)
            return false;

        // 未限定主机时对全部命中规则的连接生效
        if (FragmentHosts.Count == 0)
            return true;

        foreach (var pattern in FragmentHosts)
        {
            if (pattern.StartsWith("*.", StringComparison.Ordinal))
            {
                var suffix = pattern[1..]; // ".example.com"
                if (host.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                    return true;
                // *.example.com 同时匹配裸域 example.com
                if (host.Equals(pattern[2..], StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            else if (host.Equals(pattern, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }
}

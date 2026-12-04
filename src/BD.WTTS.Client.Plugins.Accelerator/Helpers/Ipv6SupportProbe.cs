using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

// ReSharper disable once CheckNamespace
namespace BD.WTTS.Helpers;

/// <summary>
/// IPv6 出网能力本地探测
/// <para>原实现向服务端查询本机出口 IPv6 地址；规则集内置化后不再依赖服务端，
/// 改为两步判断：本机存在全局 IPv6 单播地址 + 该地址能连通公网 IPv6 目标。</para>
/// </summary>
static class Ipv6SupportProbe
{
    /// <summary>
    /// 探测目标：公网 IPv6 服务，任意一个可达即认为 IPv6 出网可用
    /// </summary>
    static readonly IPAddress[] ProbeTargets =
    [
        IPAddress.Parse("2606:4700:4700::1111"), // Cloudflare DNS
        IPAddress.Parse("2001:4860:4860::8888"), // Google DNS
    ];

    /// <summary>
    /// 单次探测超时（毫秒）：多个目标并行执行，总耗时不超过该值
    /// </summary>
    const int ProbeTimeoutMilliseconds = 1200;

    /// <summary>
    /// 探测本机 IPv6 出网能力
    /// </summary>
    /// <returns>
    /// <c>Supported</c> 为是否可用；<c>Address</c> 为本机首个全局 IPv6 地址，
    /// 没有时为空（可能「有地址但不可达」，此时用于界面展示仍有意义）
    /// </returns>
    public static async Task<Ipv6ProbeResult> ProbeAsync()
    {
        var address = FindGlobalUnicastAddress();
        if (address == null)
            return new Ipv6ProbeResult(false, null);

        var reachable = await ProbeConnectivityAsync().ConfigureAwait(false);
        return new Ipv6ProbeResult(reachable, address.ToString());
    }

    static async Task<bool> ProbeConnectivityAsync()
    {
        var tasks = ProbeTargets.Select(TryConnectAsync).ToArray();
        var results = await Task.WhenAll(tasks).ConfigureAwait(false);
        return results.Any(static x => x);
    }

    static async Task<bool> TryConnectAsync(IPAddress target)
    {
        try
        {
            using var socket = new Socket(AddressFamily.InterNetworkV6, SocketType.Stream, ProtocolType.Tcp);
            using var timeout = new CancellationTokenSource(ProbeTimeoutMilliseconds);
            await socket.ConnectAsync(target, 443, timeout.Token).ConfigureAwait(false);
            return true;
        }
        catch
        {
            // 超时、拒绝、网络不可达等一律视为该目标不可用
            return false;
        }
    }

    /// <summary>
    /// 查找本机首个可用的全局 IPv6 单播地址
    /// <para>排除回环、隧道、链路本地、站点本地、组播与 Teredo 地址</para>
    /// </summary>
    static IPAddress? FindGlobalUnicastAddress()
    {
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up)
                    continue;
                if (nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
                    continue;
                if (!nic.Supports(NetworkInterfaceComponent.IPv6))
                    continue;

                foreach (var unicast in nic.GetIPProperties().UnicastAddresses)
                {
                    var ip = unicast.Address;
                    if (ip.AddressFamily != AddressFamily.InterNetworkV6)
                        continue;
                    if (ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal || ip.IsIPv6Multicast || ip.IsIPv6Teredo)
                        continue;
                    if (IPAddress.IPv6Loopback.Equals(ip) || IPAddress.IPv6Any.Equals(ip))
                        continue;
                    return ip;
                }
            }
        }
        catch (NetworkInformationException)
        {
            // 读取网卡信息失败时按「不支持」处理
        }
        return null;
    }
}

/// <summary>
/// IPv6 探测结果
/// </summary>
/// <param name="Supported">本机 IPv6 是否可用于出网</param>
/// <param name="Address">本机首个全局 IPv6 地址</param>
readonly record struct Ipv6ProbeResult(bool Supported, string? Address);

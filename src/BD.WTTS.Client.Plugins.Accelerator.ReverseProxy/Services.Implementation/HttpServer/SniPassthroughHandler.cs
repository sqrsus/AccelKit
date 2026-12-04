// ReSharper disable once CheckNamespace
namespace BD.WTTS.Services.Implementation;

/// <summary>
/// SNI 透传处理器
/// <para>用于 Hosts / DNS 拦截模式下监听 443 端口：不终结 TLS，读取连接首包解析 ClientHello 中的 SNI，
/// 按规则决定上游目标，再把首包与后续字节流原样双向转发</para>
/// <para>相比原 MITM 方案（动态签发域名证书后解密），透传不破坏端到端加密，也不需要在本机安装根证书；
/// 代价是无法改写 HTTP 内容，因此 <see cref="ProxyType.Redirect"/> 与
/// <see cref="ProxyType.ServerAccelerate"/> 类规则在透传模式下不生效，只能按直连处理</para>
/// </summary>
sealed class SniPassthroughHandler
{
    /// <summary>
    /// 读取 ClientHello 的最大字节数，超出视为异常客户端
    /// </summary>
    const int MaxClientHelloLength = 16 * 1024;

    /// <summary>
    /// 初始读取缓冲区大小，容量不足时按需扩容
    /// </summary>
    const int InitialBufferLength = 4096;

    /// <summary>
    /// HTTPS 默认端口
    /// </summary>
    const int DefaultHttpsPort = 443;

    /// <summary>
    /// ClientHello 分片的最小切点：至少越过记录头、握手头、版本与随机数
    /// </summary>
    const int MinFragmentOffset = 5 + 4 + 2 + 32;

    /// <summary>
    /// 等待 ClientHello 的超时时间
    /// </summary>
    static readonly TimeSpan clientHelloTimeout = TimeSpan.FromSeconds(10d);

    /// <summary>
    /// 建立上游连接的单个地址超时时间
    /// </summary>
    static readonly TimeSpan connectTimeout = TimeSpan.FromSeconds(10d);

    readonly IReverseProxyConfig reverseProxyConfig;
    readonly IDomainResolver domainResolver;
    readonly SniPassthroughOptions options;
    readonly ILogger<SniPassthroughHandler> logger;

    public SniPassthroughHandler(
        IReverseProxyConfig reverseProxyConfig,
        IDomainResolver domainResolver,
        SniPassthroughOptions options,
        ILogger<SniPassthroughHandler> logger)
    {
        this.reverseProxyConfig = reverseProxyConfig;
        this.domainResolver = domainResolver;
        this.options = options;
        this.logger = logger;
    }

    /// <summary>
    /// 处理一条 TLS 连接
    /// </summary>
    /// <param name="context">连接上下文</param>
    public async Task InvokeAsync(ConnectionContext context)
    {
        var input = context.Transport.Input;
        var output = context.Transport.Output;
        var cancellationToken = context.ConnectionClosed;

        // 缓冲区所有权交给 clientHello 持有：读取过程中可能扩容，
        // 这样即使中途异常，finally 归还的也是当前实际在用的那一块
        var clientHello = new ClientHelloBuffer(ArrayPool<byte>.Shared.Rent(InitialBufferLength));
        try
        {
            await ReadClientHelloAsync(input, clientHello, cancellationToken);

            if (!clientHello.Success)
            {
                // 未读到可识别的 ClientHello：不转发任何字节，直接断开
                logger.LogWarning("未能从连接首包解析出 TLS ClientHello，已断开连接");
                return;
            }

            if (string.IsNullOrEmpty(clientHello.ServerName))
            {
                // 客户端未发送 server_name，或使用 ECH 时外层 outer name 不可见，无法确定目标
                logger.LogWarning("ClientHello 未携带 SNI，无法确定上游目标，已断开连接");
                return;
            }

            var serverName = clientHello.ServerName;
            ResolveUpstream(serverName, out var upstreamHost, out var upstreamPort);

            using var upstream = await ConnectUpstreamAsync(upstreamHost, upstreamPort, serverName, cancellationToken);

            // 首包必须原样转发给上游，否则 TLS 握手失败
            await WriteClientHelloAsync(
                upstream,
                clientHello.Array.AsMemory(0, clientHello.Length),
                serverName,
                clientHello.ServerNameOffset,
                cancellationToken);

            var upstreamToClient = upstream.CopyToAsync(output, cancellationToken);
            var clientToUpstream = input.CopyToAsync(upstream, cancellationToken);
            await Task.WhenAny(upstreamToClient, clientToUpstream);
        }
        catch (OperationCanceledException)
        {
            // 客户端主动断开或等待首包超时，属正常路径
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "SNI 透传处理异常");
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(clientHello.Array);
        }
    }

    /// <summary>
    /// 根据 SNI 决定上游目标
    /// </summary>
    /// <param name="serverName">客户端声明的 SNI</param>
    /// <param name="host">上游主机（IP 或域名）</param>
    /// <param name="port">上游端口</param>
    void ResolveUpstream(string serverName, out string host, out int port)
    {
        host = serverName;
        port = DefaultHttpsPort;

        var project = TryGetAccelerateProject(serverName);
        if (project == null)
        {
            // 未命中规则：按客户端声明的域名直连
            return;
        }

        switch (project.ProxyType)
        {
            case ProxyType.Local:
                if (!string.IsNullOrWhiteSpace(project.ForwardDomainNames))
                {
                    host = project.ForwardDomainNames.Trim();
                }
                if (project.Port > 0)
                {
                    port = project.Port;
                }
                break;
            case ProxyType.Redirect:
            case ProxyType.ServerAccelerate:
            case ProxyType.DirectSuccess:
            case ProxyType.DirectFailure:
                // 透传只能转发字节流，无法响应 302、也无法改走服务端中转，按直连处理
                logger.LogDebug(
                    "规则 {ServerName} 的代理类型 {ProxyType} 在 SNI 透传模式下不受支持，已按直连处理",
                    serverName, project.ProxyType);
                break;
        }
    }

    /// <summary>
    /// 按 SNI 查找命中的加速条目
    /// </summary>
    AccelerateProjectDTO? TryGetAccelerateProject(string serverName)
    {
        try
        {
            if (reverseProxyConfig.TryGetDomainConfig(serverName, out var domainConfig) &&
                domainConfig is AccelerateProjectDTO project)
            {
                return project;
            }
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "匹配 SNI 规则失败：{ServerName}", serverName);
        }
        return null;
    }

    /// <summary>
    /// 读取连接首包直到可以解析出 SNI
    /// </summary>
    /// <param name="input">客户端输入管道</param>
    /// <param name="clientHello">首包缓冲区（内容与解析结果写回该实例）</param>
    /// <param name="cancellationToken">连接关闭令牌</param>
    async Task ReadClientHelloAsync(
        PipeReader input,
        ClientHelloBuffer clientHello,
        CancellationToken cancellationToken)
    {
        using var timeoutTokenSource = new CancellationTokenSource(clientHelloTimeout);
        using var linkedTokenSource = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken, timeoutTokenSource.Token);
        var token = linkedTokenSource.Token;

        while (true)
        {
            var result = await input.ReadAsync(token);
            if (result.IsCanceled)
            {
                return;
            }

            var sequence = result.Buffer;
            var readLength = (int)sequence.Length;
            if (readLength > 0)
            {
                var required = clientHello.Length + readLength;
                if (required > MaxClientHelloLength)
                {
                    logger.LogWarning("ClientHello 超过 {MaxLength} 字节上限，已断开连接", MaxClientHelloLength);
                    return;
                }
                if (required > clientHello.Array.Length)
                {
                    clientHello.Grow(required);
                }
                // 读出即视为已消费：后续所有转发都使用本缓冲区中的副本
                sequence.CopyTo(clientHello.Array.AsSpan(clientHello.Length));
                clientHello.Length = required;
                input.AdvanceTo(sequence.End);
            }

            var status = TlsClientHelloParser.TryParse(
                clientHello.Array.AsSpan(0, clientHello.Length),
                out var serverName,
                out var serverNameOffset);
            if (status == ClientHelloParseResult.Success)
            {
                clientHello.ServerName = serverName;
                clientHello.ServerNameOffset = serverNameOffset;
                clientHello.Success = true;
                logger.LogDebug(
                    "解析到 SNI={ServerName}，首包长度={Length}，SNI 偏移={Offset}",
                    serverName, clientHello.Length, serverNameOffset);
                return;
            }
            if (status == ClientHelloParseResult.NotTls)
            {
                return;
            }
            if (result.IsCompleted)
            {
                return;
            }
        }
    }

    /// <summary>
    /// 把首包写入上游，必要时按 SNI 位置分片
    /// </summary>
    /// <param name="upstream">上游连接</param>
    /// <param name="clientHello">完整的 ClientHello 字节</param>
    /// <param name="serverName">SNI，用于判断该主机是否启用分片</param>
    /// <param name="serverNameOffset">server_name 扩展的起始偏移，-1 表示不可用</param>
    /// <param name="cancellationToken">取消令牌</param>
    async Task WriteClientHelloAsync(
        Stream upstream,
        ReadOnlyMemory<byte> clientHello,
        string serverName,
        int serverNameOffset,
        CancellationToken cancellationToken)
    {
        // ClientHello 分片：在 SNI 之前切开分两次发送，让首个 TCP 段不含 SNI，
        // 以规避只检查首段的 SNI 型 DPI 阻断。
        // 实测切点若落在 SNI 名称内部，对端会直接 RST，因此只能在扩展边界之前切。
        var fragmentOffset = options.ShouldFragment(serverName) ? serverNameOffset : -1;
        if (fragmentOffset > MinFragmentOffset && fragmentOffset < clientHello.Length)
        {
            await upstream.WriteAsync(clientHello.Slice(0, fragmentOffset), cancellationToken);
            await upstream.FlushAsync(cancellationToken);
            if (options.FragmentDelayMilliseconds > 0)
            {
                // 两次写入若紧邻会被内核合并为同一个 TCP 段，需要留出间隔
                await Task.Delay(options.FragmentDelayMilliseconds, cancellationToken);
            }
            await upstream.WriteAsync(clientHello.Slice(fragmentOffset), cancellationToken);
            await upstream.FlushAsync(cancellationToken);
            logger.LogDebug(
                "ClientHello 分片发送：SNI={ServerName} 切点={Offset} 间隔={Delay}ms",
                serverName, fragmentOffset, options.FragmentDelayMilliseconds);
            return;
        }

        await upstream.WriteAsync(clientHello, cancellationToken);
        await upstream.FlushAsync(cancellationToken);
    }

    /// <summary>
    /// 建立上游连接：IP 直连，域名走 DoH 解析
    /// </summary>
    /// <param name="host">上游主机</param>
    /// <param name="port">上游端口</param>
    /// <param name="serverName">客户端声明的 SNI，仅用于日志</param>
    /// <param name="cancellationToken">取消令牌</param>
    async Task<Stream> ConnectUpstreamAsync(
        string host,
        int port,
        string serverName,
        CancellationToken cancellationToken)
    {
        var innerExceptions = new List<Exception>();
        var loopbackCount = 0;

        if (IPAddress.TryParse(host, out var address))
        {
            logger.LogDebug("{ServerName} => {Address}:{Port}（规则指定 IP）", serverName, address, port);
            return await ConnectSocketAsync(new IPEndPoint(address, port), cancellationToken);
        }

        // 加速域名的解析必须走 DoH：Hosts / DNS 拦截模式下系统 DNS 会把加速域名解析回本机，
        // 直接使用会形成自连接回环
        var dnsEndPoint = new DnsEndPoint(host, port);
        await foreach (var item in domainResolver.ResolveAsync(dnsEndPoint, cancellationToken))
        {
            if (IPAddress.IsLoopback(item))
            {
                loopbackCount++;
                continue;
            }
            try
            {
                var stream = await ConnectSocketAsync(new IPEndPoint(item, port), cancellationToken);
                logger.LogDebug("{ServerName} => {Host}:{Port} ({Address})", serverName, host, port, item);
                return stream;
            }
            catch (Exception ex)
            {
                cancellationToken.ThrowIfCancellationRequested();
                innerExceptions.Add(ex);
            }
        }

        if (innerExceptions.Count == 0 && loopbackCount > 0)
        {
            throw new InvalidOperationException(
                $"域名 {host} 的解析结果全部指向本机（{loopbackCount} 个地址），疑似自连接回环，已放弃连接");
        }

        throw new AggregateException($"Unable to connect to {host}:{port}", innerExceptions);
    }

    /// <summary>
    /// 连接单个终节点
    /// </summary>
    static async Task<Stream> ConnectSocketAsync(IPEndPoint endPoint, CancellationToken cancellationToken)
    {
        var socket = new Socket(endPoint.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
        try
        {
            using var timeoutTokenSource = new CancellationTokenSource(connectTimeout);
            using var linkedTokenSource = CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken, timeoutTokenSource.Token);
            await socket.ConnectAsync(endPoint, linkedTokenSource.Token);
            // 分片依赖两次写入落入不同的 TCP 段，需关闭 Nagle 合并
            socket.NoDelay = true;
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    /// <summary>
    /// ClientHello 缓冲区持有者
    /// <para>缓冲区在读取过程中可能扩容，用持有者统一管理所有权，
    /// 避免扩容后异常路径把旧缓冲区重复归还给 <see cref="ArrayPool{T}"/></para>
    /// </summary>
    sealed class ClientHelloBuffer
    {
        public ClientHelloBuffer(byte[] array)
        {
            Array = array;
        }

        /// <summary>当前使用的池租借缓冲区</summary>
        public byte[] Array { get; private set; }

        /// <summary>首包有效长度</summary>
        public int Length { get; set; }

        /// <summary>解析到的 SNI</summary>
        public string? ServerName { get; set; }

        /// <summary>server_name 扩展在首包中的偏移</summary>
        public int ServerNameOffset { get; set; } = -1;

        /// <summary>是否成功解析出 ClientHello</summary>
        public bool Success { get; set; }

        /// <summary>
        /// 扩容并把旧缓冲区归还到池
        /// </summary>
        /// <param name="required">需要的容量</param>
        public void Grow(int required)
        {
            var newArray = ArrayPool<byte>.Shared.Rent(required);
            Array.AsSpan(0, Length).CopyTo(newArray);
            ArrayPool<byte>.Shared.Return(Array);
            Array = newArray;
        }
    }
}

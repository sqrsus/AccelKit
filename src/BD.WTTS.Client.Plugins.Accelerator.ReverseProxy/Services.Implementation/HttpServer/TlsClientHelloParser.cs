// ReSharper disable once CheckNamespace
namespace BD.WTTS.Services.Implementation;

/// <summary>
/// TLS ClientHello 解析结果
/// </summary>
enum ClientHelloParseResult : byte
{
    /// <summary>
    /// 当前数据不足，需要继续读取
    /// </summary>
    NeedMoreData,

    /// <summary>
    /// 解析成功（SNI 可能为空，表示客户端未携带 server_name 扩展）
    /// </summary>
    Success,

    /// <summary>
    /// 不是 TLS 握手首包（例如明文 HTTP，或 SSLv2 ClientHello）
    /// </summary>
    NotTls,
}

/// <summary>
/// TLS ClientHello 解析器
/// <para>透传模式下代理不能终结 TLS，只能从连接首包里读出 SNI 用于规则匹配；
/// 本类型只解析到 server_name 扩展为止，既不消费数据，也不参与任何握手计算</para>
/// <para>参考 RFC 8446 4.1.2（Client Hello）与 RFC 6066 3（Server Name Indication）</para>
/// </summary>
static class TlsClientHelloParser
{
    /// <summary>
    /// TLS 记录层 content type：handshake
    /// </summary>
    const byte ContentTypeHandshake = 22;

    /// <summary>
    /// 握手类型：ClientHello
    /// </summary>
    const byte HandshakeTypeClientHello = 1;

    /// <summary>
    /// 扩展类型：server_name
    /// </summary>
    const ushort ExtensionTypeServerName = 0;

    /// <summary>
    /// server_name 类型：host_name
    /// </summary>
    const byte ServerNameTypeHostName = 0;

    /// <summary>
    /// 单条 TLS 记录载荷上限（16 KB 明文上限 + TLS 1.3 允许的额外开销）
    /// </summary>
    const int MaxRecordPayloadLength = 16384 + 2048;

    /// <summary>
    /// ClientHello 主体最小长度：版本 2 + 随机数 32 + 会话 ID 长度 1 + 密套件长度 2 + 压缩方法长度 1
    /// </summary>
    const int MinClientHelloBodyLength = 2 + 32 + 1 + 2 + 1;

    /// <summary>
    /// 尝试从连接首包中解析 SNI
    /// </summary>
    /// <param name="data">已读取的连接首包（自 TLS 记录头开始）</param>
    /// <param name="serverName">解析到的 SNI；未携带 server_name 扩展时为 <see langword="null"/></param>
    /// <param name="serverNameOffset">
    /// server_name 扩展在 <paramref name="data"/> 中的起始偏移（指向扩展的 type 字段），
    /// 供 ClientHello 分片定位切点；跨记录分片等无法定位的场景返回 -1
    /// </param>
    /// <returns>解析状态</returns>
    public static ClientHelloParseResult TryParse(
        ReadOnlySpan<byte> data,
        out string? serverName,
        out int serverNameOffset)
    {
        serverName = null;
        serverNameOffset = -1;

        // 记录头：content_type(1) + version(2) + length(2)
        if (data.Length < 5)
        {
            return CheckRecordPrefix(data);
        }

        if (data[0] != ContentTypeHandshake)
        {
            return ClientHelloParseResult.NotTls;
        }

        // TLS 记录层版本固定为 3.x（SSL 3.0 / TLS 1.0 ~ 1.3 均为 0x03xx）
        if (data[1] != 3)
        {
            return ClientHelloParseResult.NotTls;
        }

        // 握手类型
        if (data.Length < 6)
        {
            return ClientHelloParseResult.NeedMoreData;
        }
        if (data[5] != HandshakeTypeClientHello)
        {
            return ClientHelloParseResult.NotTls;
        }

        // 握手头：type(1) + length(3)，length 为 ClientHello 主体长度
        if (data.Length < 9)
        {
            return ClientHelloParseResult.NeedMoreData;
        }
        var handshakeLength = data[6] << 16 | data[7] << 8 | data[8];
        var handshakeTotalLength = 4 + handshakeLength; // 含 4 字节握手头
        if (handshakeLength < MinClientHelloBodyLength)
        {
            return ClientHelloParseResult.NotTls;
        }

        var recordPayloadLength = data[3] << 8 | data[4];
        if (recordPayloadLength <= 0 || recordPayloadLength > MaxRecordPayloadLength)
        {
            return ClientHelloParseResult.NotTls;
        }

        if (data.Length < 5 + handshakeTotalLength)
        {
            return ClientHelloParseResult.NeedMoreData;
        }

        // ClientHello 是否完整落在首条 TLS 记录内。绝大多数客户端都是如此，
        // 此时可以直接原地解析且能给出精确的分片切点；否则需要跨记录聚合，切点无意义。
        var singleRecord = 5 + handshakeTotalLength <= 5 + recordPayloadLength;
        byte[]? rentedBuffer = null;
        try
        {
            ReadOnlySpan<byte> handshake;
            if (singleRecord)
            {
                handshake = data.Slice(5, handshakeTotalLength);
            }
            else
            {
                handshake = AggregateHandshake(data, handshakeTotalLength, out rentedBuffer);
                if (handshake.IsEmpty)
                {
                    // 返回空表示数据不足（外层会继续读取），-1 表示无法给出切点
                    return ClientHelloParseResult.NeedMoreData;
                }
            }

            var status = ParseClientHello(handshake, out serverName, out var offsetInHandshake);
            if (status == ClientHelloParseResult.Success && singleRecord && offsetInHandshake >= 0)
            {
                // handshake 起点在 data 中的偏移为 5，换算回 data 的坐标
                serverNameOffset = 5 + offsetInHandshake;
            }
            return status;
        }
        finally
        {
            if (rentedBuffer != null)
            {
                ArrayPool<byte>.Shared.Return(rentedBuffer);
            }
        }
    }

    /// <summary>
    /// 数据不足 5 字节时，仅根据已有前缀判断是否可能为 TLS 记录
    /// </summary>
    static ClientHelloParseResult CheckRecordPrefix(ReadOnlySpan<byte> data)
    {
        if (data.IsEmpty)
        {
            return ClientHelloParseResult.NeedMoreData;
        }
        if (data[0] != ContentTypeHandshake)
        {
            return ClientHelloParseResult.NotTls;
        }
        if (data.Length >= 2 && data[1] != 3)
        {
            return ClientHelloParseResult.NotTls;
        }
        return ClientHelloParseResult.NeedMoreData;
    }

    /// <summary>
    /// 把跨多条 TLS 记录的握手载荷聚合为连续内存
    /// </summary>
    /// <param name="data">连接首包</param>
    /// <param name="handshakeTotalLength">需要聚合的握手总长度（含握手头）</param>
    /// <param name="rentedBuffer">聚合用的租借缓冲区，由调用方负责归还</param>
    /// <returns>聚合后的握手字节；数据不足时返回空</returns>
    static ReadOnlySpan<byte> AggregateHandshake(ReadOnlySpan<byte> data, int handshakeTotalLength, out byte[]? rentedBuffer)
    {
        rentedBuffer = null;
        var cursor = 0;
        var written = 0;
        var buffer = ArrayPool<byte>.Shared.Rent(handshakeTotalLength);
        while (written < handshakeTotalLength)
        {
            if (cursor + 5 > data.Length)
            {
                ArrayPool<byte>.Shared.Return(buffer);
                return default;
            }
            if (data[cursor] != ContentTypeHandshake)
            {
                ArrayPool<byte>.Shared.Return(buffer);
                return default;
            }
            var recordLength = data[cursor + 3] << 8 | data[cursor + 4];
            if (recordLength <= 0 || recordLength > MaxRecordPayloadLength)
            {
                ArrayPool<byte>.Shared.Return(buffer);
                return default;
            }
            if (cursor + 5 + recordLength > data.Length)
            {
                ArrayPool<byte>.Shared.Return(buffer);
                return default;
            }
            var take = Math.Min(recordLength, handshakeTotalLength - written);
            data.Slice(cursor + 5, take).CopyTo(buffer.AsSpan(written));
            written += take;
            cursor += 5 + recordLength;
        }
        rentedBuffer = buffer;
        return buffer.AsSpan(0, handshakeTotalLength);
    }

    /// <summary>
    /// 解析 ClientHello 主体，定位 server_name 扩展
    /// </summary>
    /// <param name="handshake">从握手头开始的完整 ClientHello</param>
    /// <param name="serverName">SNI</param>
    /// <param name="serverNameOffset">server_name 扩展相对握手起点的偏移</param>
    static ClientHelloParseResult ParseClientHello(
        ReadOnlySpan<byte> handshake,
        out string? serverName,
        out int serverNameOffset)
    {
        serverName = null;
        serverNameOffset = -1;

        // 跳过 4 字节握手头
        var body = handshake.Slice(4);

        // version(2) + random(32)
        var p = 2 + 32;

        // session_id
        if (p >= body.Length)
        {
            return ClientHelloParseResult.NotTls;
        }
        p += 1 + body[p];

        // cipher_suites
        if (p + 2 > body.Length)
        {
            return ClientHelloParseResult.NotTls;
        }
        p += 2 + ReadUInt16(body, p);

        // compression_methods
        if (p >= body.Length)
        {
            return ClientHelloParseResult.NotTls;
        }
        p += 1 + body[p];

        if (p == body.Length)
        {
            // TLS 1.0 / 1.1 允许没有扩展段，此时必然没有 SNI
            return ClientHelloParseResult.Success;
        }
        if (p + 2 > body.Length)
        {
            return ClientHelloParseResult.NotTls;
        }

        // extensions：长度字段之后是若干 (type, length, data)
        var extensionsLength = ReadUInt16(body, p);
        p += 2;
        var extensionsEnd = Math.Min(p + extensionsLength, body.Length);
        while (p + 4 <= extensionsEnd)
        {
            var extensionType = ReadUInt16(body, p);
            var extensionLength = ReadUInt16(body, p + 2);
            var extensionDataOffset = p + 4;
            if (extensionDataOffset + extensionLength > extensionsEnd)
            {
                // 扩展长度越界，视为畸形报文
                break;
            }
            if (extensionType == ExtensionTypeServerName)
            {
                serverName = ParseServerName(body.Slice(extensionDataOffset, extensionLength));
                // 扩展 type 字段相对 body 的偏移 + 4 字节握手头 = 相对握手起点的偏移
                serverNameOffset = 4 + p;
                break;
            }
            p = extensionDataOffset + extensionLength;
        }

        return ClientHelloParseResult.Success;
    }

    /// <summary>
    /// 解析 server_name 扩展，取第一个 host_name
    /// </summary>
    static string? ParseServerName(ReadOnlySpan<byte> extensionData)
    {
        if (extensionData.Length < 2)
        {
            return null;
        }
        var listLength = ReadUInt16(extensionData, 0);
        var end = Math.Min(2 + listLength, extensionData.Length);
        var p = 2;
        while (p + 3 <= end)
        {
            var nameType = extensionData[p];
            var nameLength = ReadUInt16(extensionData, p + 1);
            p += 3;
            if (p + nameLength > end)
            {
                break;
            }
            if (nameType == ServerNameTypeHostName)
            {
                return nameLength == 0 ? null : Encoding.ASCII.GetString(extensionData.Slice(p, nameLength));
            }
            p += nameLength;
        }
        return null;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static int ReadUInt16(ReadOnlySpan<byte> data, int offset) => data[offset] << 8 | data[offset + 1];
}

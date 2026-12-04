namespace BD.WTTS.Helpers;

/// <summary>
/// 描点助手类
/// <para>遥测（Visual Studio App Center）已移除，本类保留为空实现以兼容既有调用点，
/// 不采集、不缓存、不发送任何数据。</para>
/// </summary>
static partial class TracepointHelper
{
    /// <summary>
    /// 跟踪自定义事件（空实现）
    /// </summary>
    /// <param name="name">事件名称</param>
    /// <param name="properties">可选属性</param>
    public static void TrackEvent(string name, IDictionary<string, string>? properties = null)
    {
        // 遥测已移除：此处刻意不做任何事
        _ = name;
        _ = properties;
    }
}

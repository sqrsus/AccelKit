using System.Globalization;
using Avalonia.Data.Converters;

// ReSharper disable once CheckNamespace
namespace BD.WTTS.Converters;

/// <summary>
/// 内置规则可用性转换器：把 <see cref="Guid"/> 规则 Id 映射为界面可用的视觉状态
/// <para>转换参数：<c>CanEnable</c>（是否允许勾选）、<c>IsUnavailable</c>（是否不可用）、
/// <c>Opacity</c>（不可用时降低不透明度）、<c>Reason</c>（不可用原因提示文案）</para>
/// </summary>
public sealed class BuiltinRuleAvailabilityConverter : IValueConverter
{
    /// <summary>
    /// 单例：在 AXAML 中通过 <c>{x:Static}</c> 直接引用，无需注册到资源字典
    /// </summary>
    public static readonly BuiltinRuleAvailabilityConverter Instance = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var key = parameter as string;
        if (value is not Guid id)
            return key == "Opacity" ? 1d : (object)true;

        var status = BuiltinAccelerateProjectProvider.Instance.GetStatus(id);
        var unavailable = status is { IsUsable: false };

        return key switch
        {
            "CanEnable" => !unavailable,
            "IsUnavailable" => unavailable,
            "Opacity" => unavailable ? 0.45d : 1d,
            "Reason" => unavailable
                ? BuiltinAccelerateProjectProvider.DescribeUnavailableReason(status)
                : null,
            _ => !unavailable,
        };
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

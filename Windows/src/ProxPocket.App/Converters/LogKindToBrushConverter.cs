using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using ProxPocket.Core.Models;

namespace ProxPocket.App.Converters;

public sealed class LogKindToBrushConverter : IValueConverter
{
    private static readonly Brush Normal = new SolidColorBrush(Color.FromRgb(0xD8, 0xE4, 0xD8));
    private static readonly Brush Info = new SolidColorBrush(Color.FromRgb(0x9C, 0xC8, 0xD4));
    private static readonly Brush Success = new SolidColorBrush(Color.FromRgb(0x6A, 0xD0, 0x6A));
    private static readonly Brush Warning = new SolidColorBrush(Color.FromRgb(0xE8, 0xC1, 0x5A));
    private static readonly Brush Error = new SolidColorBrush(Color.FromRgb(0xF1, 0x6B, 0x6B));
    private static readonly Brush Hint = new SolidColorBrush(Color.FromRgb(0xA0, 0xA0, 0xA0));
    private static readonly Brush Command = new SolidColorBrush(Color.FromRgb(0x7F, 0xB4, 0xFF));
    private static readonly Brush File = new SolidColorBrush(Color.FromRgb(0xC9, 0x9B, 0xF5));

    static LogKindToBrushConverter()
    {
        Normal.Freeze();
        Info.Freeze();
        Success.Freeze();
        Warning.Freeze();
        Error.Freeze();
        Hint.Freeze();
        Command.Freeze();
        File.Freeze();
    }

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        Pm3OutputKind.Info => Info,
        Pm3OutputKind.Success => Success,
        Pm3OutputKind.Warning => Warning,
        Pm3OutputKind.Error => Error,
        Pm3OutputKind.Hint => Hint,
        Pm3OutputKind.Command => Command,
        Pm3OutputKind.File => File,
        _ => Normal
    };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        DependencyProperty.UnsetValue;
}

public sealed class BoolToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        DependencyProperty.UnsetValue;
}

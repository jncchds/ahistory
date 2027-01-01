using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Layout;

namespace Archive.Ui.Views;

/// <summary>Yours on the right, everyone else's on the left.</summary>
/// <remarks>
/// A converter rather than a property on the message: which side a bubble sits on is how this
/// toolkit draws "said by you", and the view models are shared with a head that draws it in CSS.
/// </remarks>
public sealed class SpeakerAlignment : IValueConverter
{
    public static SpeakerAlignment Instance { get; } = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true ? HorizontalAlignment.Right : HorizontalAlignment.Left;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException("One way only: a bubble's side never decides who said it.");
}

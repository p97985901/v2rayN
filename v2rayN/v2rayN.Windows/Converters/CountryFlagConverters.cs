using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using System.Windows.Media.Imaging;

namespace v2rayN.Converters;

/// <summary>
/// Loads embedded flag PNGs (Resources/Flags/{code}.png) by ISO country
/// code. WPF on Windows renders regional-indicator emoji flags as plain
/// letter pairs, so the delay column shows a real flag image instead.
/// </summary>
public static class CountryFlagImages
{
    private static readonly ConcurrentDictionary<string, BitmapImage?> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static BitmapImage? GetImage(string? countryCode)
    {
        var code = CountryCatalog.NormalizeCode(countryCode)?.ToLowerInvariant();
        if (code.IsNullOrEmpty())
        {
            return null;
        }
        return Cache.GetOrAdd(code, LoadImage);
    }

    private static BitmapImage? LoadImage(string code)
    {
        try
        {
            var uri = new Uri($"pack://application:,,,/Resources/Flags/{code}.png", UriKind.Absolute);
            var streamInfo = Application.GetResourceStream(uri);
            if (streamInfo?.Stream == null)
            {
                return null;
            }

            using var stream = streamInfo.Stream;
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = stream;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch
        {
            return null;
        }
    }
}

public class CountryFlagImageConverter : IValueConverter
{
    public object? Convert(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture)
    {
        return CountryFlagImages.GetImage(value?.ToString());
    }

    public object? ConvertBack(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture)
    {
        return null;
    }
}

public class CountryFlagVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture)
    {
        return CountryFlagImages.GetImage(value?.ToString()) != null ? Visibility.Visible : Visibility.Collapsed;
    }

    public object? ConvertBack(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture)
    {
        return null;
    }
}

/// <summary>
/// Removes regional-indicator flag emoji from the delay text: on Windows
/// they render as two letters, and the template column shows the embedded
/// flag image next to the country name instead.
/// </summary>
public class StripFlagEmojiConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture)
    {
        var text = value?.ToString() ?? string.Empty;
        var withoutFlags = Regex.Replace(text, @"[\uD83C][\uDDE6-\uDDFF]", string.Empty);
        return Regex.Replace(withoutFlags, @"\s+", " ").Trim();
    }

    public object? ConvertBack(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture)
    {
        return null;
    }
}

using System.ComponentModel;
using System.Globalization;
using System.Resources;
using System.Windows.Data;
using System.Windows.Markup;

namespace ReTasked.Localization;

/// <summary>UI strings in English and Polish, both embedded in the main assembly (no satellite assemblies:
/// every extra unsigned PE file is a Smart App Control risk). Polish is used when the UI culture is Polish.</summary>
public static class Loc
{
    public const string EnglishResource = "ReTasked.Localization.Strings.resources";
    public const string PolishResource = "ReTasked.Localization.Strings.pl.resources";

    private static readonly Lazy<IReadOnlyDictionary<string, string>> English = new(() => Load(EnglishResource));
    private static readonly Lazy<IReadOnlyDictionary<string, string>> Polish = new(() => Load(PolishResource));

    private static CultureInfo _culture = CultureInfo.CurrentUICulture;

    /// <summary>The language of the UI. A change updates every {l:Tr} binding without a restart.</summary>
    public static CultureInfo Culture
    {
        get => _culture;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            if (!_culture.Equals(value))
            {
                _culture = value;
                LocSource.Instance.Refresh();
            }
        }
    }

    public static string Get(string key)
    {
        var table = Culture.TwoLetterISOLanguageName == "pl" ? Polish.Value : English.Value;
        return table.TryGetValue(key, out var s) || English.Value.TryGetValue(key, out s) ? s : "[" + key + "]";
    }

    public static IReadOnlyDictionary<string, string> Load(string resourceName)
    {
        using var stream = typeof(Loc).Assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException("Missing embedded resource " + resourceName);
        using var reader = new ResourceReader(stream);
        var d = new Dictionary<string, string>(StringComparer.Ordinal);
        var e = reader.GetEnumerator();
        while (e.MoveNext())
        {
            d[(string)e.Key] = (string)e.Value!;
        }

        return d;
    }
}

/// <summary>Binding source of the XAML strings: raising "Item[]" re-reads every one of them.</summary>
public sealed class LocSource : INotifyPropertyChanged
{
    public static LocSource Instance { get; } = new();

    public event PropertyChangedEventHandler? PropertyChanged;

    public string this[string key] => Loc.Get(key);

    public void Refresh() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(Binding.IndexerName));
}

/// <summary>XAML: <c>Text="{l:Tr Bar.Record}"</c>.</summary>
[MarkupExtensionReturnType(typeof(object))]
public sealed class TrExtension(string key) : MarkupExtension
{
    public string Key { get; } = key;

    public override object ProvideValue(IServiceProvider serviceProvider) =>
        new Binding("[" + Key + "]") { Source = LocSource.Instance, Mode = BindingMode.OneWay }.ProvideValue(serviceProvider);
}

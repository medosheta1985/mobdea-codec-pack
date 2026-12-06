using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using Mobdea.Core.Infrastructure;

namespace Mobdea.App.Localization;

public sealed class LocalizationService : INotifyPropertyChanged
{
    private static readonly Lazy<LocalizationService> LazyInstance = new(() => new LocalizationService());
    private readonly Dictionary<string, Dictionary<string, string>> _cache = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, string> _strings = new(StringComparer.OrdinalIgnoreCase);
    private string _language = "en";

    private LocalizationService()
    {
        _strings = LoadStrings("en");
    }

    public static LocalizationService Instance => LazyInstance.Value;
    public string Language => _language;
    public bool IsRtl => _language.Equals("ar", StringComparison.OrdinalIgnoreCase);
    public FlowDirection FlowDirection => IsRtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
    public string LanguageToggleLabel => IsRtl ? "English" : "العربية";

    public event PropertyChangedEventHandler? PropertyChanged;
    public event EventHandler? LanguageChanged;

    public string this[string key]
    {
        get
        {
            if (string.IsNullOrEmpty(key)) return string.Empty;
            if (_strings.TryGetValue(key, out var value)) return value;
            if (_cache.TryGetValue("en", out var english) && english.TryGetValue(key, out var fallback))
            {
                return fallback;
            }
            return key;
        }
    }

    public string Format(string key, params object?[] args)
    {
        try
        {
            return string.Format(CultureInfo.CurrentCulture, this[key], args);
        }
        catch (FormatException)
        {
            return this[key];
        }
    }

    public void SetLanguage(string language)
    {
        var normalized = string.Equals(language, "ar", StringComparison.OrdinalIgnoreCase) ? "ar" : "en";
        if (string.Equals(_language, normalized, StringComparison.OrdinalIgnoreCase) &&
            _strings.Count > 0)
        {
            return;
        }

        _language = normalized;
        _strings = LoadStrings(normalized);

        var culture = CultureInfo.GetCultureInfo(normalized);
        CultureInfo.CurrentUICulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;

        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item"));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Language)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsRtl)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(FlowDirection)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(LanguageToggleLabel)));
        LanguageChanged?.Invoke(this, EventArgs.Empty);
    }

    private Dictionary<string, string> LoadStrings(string language)
    {
        if (_cache.TryGetValue(language, out var cached))
        {
            return cached;
        }

        var path = Path.Combine(AppContext.BaseDirectory, "Localization", language + ".json");
        Dictionary<string, string>? loaded = null;
        try
        {
            if (File.Exists(path))
            {
                loaded = JsonSerializer.Deserialize<Dictionary<string, string>>(
                    File.ReadAllText(path),
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            }
        }
        catch (Exception ex)
        {
            Log.Null.Warn("Localization", $"Could not load {path}: {ex.Message}");
        }

        loaded ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!string.Equals(language, "en", StringComparison.OrdinalIgnoreCase) && loaded.Count == 0)
        {
            loaded = LoadStrings("en");
        }

        _cache[language] = loaded;
        return loaded;
    }
}

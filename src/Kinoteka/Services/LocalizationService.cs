using System.ComponentModel;
using System.Globalization;
using System.Resources;

namespace Kinoteka.Services;

public sealed class LocalizationService : INotifyPropertyChanged
{
    public static LocalizationService Instance { get; } = new();

    private readonly ResourceManager _resourceManager =
        new("Kinoteka.Resources.Strings", typeof(LocalizationService).Assembly);

    private CultureInfo _currentCulture = new("hr");

    public event PropertyChangedEventHandler? PropertyChanged;

    public CultureInfo CurrentCulture
    {
        get => _currentCulture;
        set
        {
            if (Equals(_currentCulture, value))
                return;

            _currentCulture = value;
            CultureInfo.CurrentUICulture = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
        }
    }

    public string this[string key] => GetString(key);

    public string GetString(string key)
    {
        return _resourceManager.GetString(key, _currentCulture) ?? key;
    }

    public string Format(string key, params object[] args)
    {
        var template = GetString(key);
        return string.Format(_currentCulture, template, args);
    }
}

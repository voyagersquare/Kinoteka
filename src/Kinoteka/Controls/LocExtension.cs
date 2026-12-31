using System.Windows.Data;
using System.Windows.Markup;
using Kinoteka.Services;

namespace Kinoteka.Controls;

/// <summary>
/// XAML markup extension for binding directly to localized strings in Strings.resx.
/// Usage: Text="{ctrl:Loc Key=PlaylistTitle}"
/// </summary>
[MarkupExtensionReturnType(typeof(string))]
public sealed class LocExtension : MarkupExtension
{
    public string Key { get; set; } = string.Empty;

    public LocExtension()
    {
    }

    public LocExtension(string key)
    {
        Key = key;
    }

    public override object ProvideValue(IServiceProvider serviceProvider)
    {
        var binding = new Binding($"[{Key}]")
        {
            Source = LocalizationService.Instance,
            Mode = BindingMode.OneWay
        };
        return binding.ProvideValue(serviceProvider);
    }
}

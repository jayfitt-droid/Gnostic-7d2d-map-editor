using System.Windows.Markup;
using MapEditor.Core.Localization;

namespace MapEditor.App;

[MarkupExtensionReturnType(typeof(string))]
public sealed class TextExtension(string key) : MarkupExtension
{
    public override object ProvideValue(IServiceProvider serviceProvider) => LocalizedText.Shared.Get(key);
}

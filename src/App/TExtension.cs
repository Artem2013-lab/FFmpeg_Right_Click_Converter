using System.Windows.Markup;

namespace FFmpegConverter.App;

/// <summary>Перевод в XAML: Content="{l:T 'Добавить файлы'}".</summary>
[MarkupExtensionReturnType(typeof(string))]
public sealed class TExtension(string text) : MarkupExtension
{
    public override object ProvideValue(IServiceProvider serviceProvider) => Loc.T(text);
}

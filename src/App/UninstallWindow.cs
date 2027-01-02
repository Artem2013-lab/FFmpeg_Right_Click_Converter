using System.Windows;
using System.Windows.Controls;

namespace FFmpegConverter.App;

/// <summary>Полоса удаления для запуска из «Установленных приложений»; сами шаги общие с окном настроек.</summary>
public sealed class UninstallWindow : Window
{
    private readonly ProgressBar _bar = new() { Height = 6, Maximum = 100 };
    private readonly TextBlock _text = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) };

    public UninstallWindow()
    {
        Title = "FFmpeg Converter";
        Width = 420;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        var panel = new StackPanel { Margin = new Thickness(18) };
        panel.Children.Add(_bar);
        panel.Children.Add(_text);
        Content = panel;
        Appearance.Paint(this);
    }

    public void Report(int percent, string text)
    {
        _bar.Value = percent;
        _text.Text = text;
    }

    /// <summary>Удаляет программу, сообщая о шагах. Вызывается из потока интерфейса (ярлык работает через COM).</summary>
    public static async Task RunAsync(bool removeSettings, Action<int, string> show)
    {
        show(5, Loc.T("Удаление программы…"));
        await Task.Delay(100); // дать окну нарисоваться
        Shell.Uninstall(removeSettings, (percent, text) =>
        {
            show(percent, text);
            // Перерисовка между шагами: удаление занимает доли секунды.
            Application.Current.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background);
        });
        Shell.RemoveFilesAfterExit();
        show(100, Loc.T("Программа удалена."));
    }
}

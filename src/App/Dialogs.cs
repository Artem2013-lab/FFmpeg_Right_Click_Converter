using System.Windows;
using System.Windows.Controls;

namespace FFmpegConverter.App;

/// <summary>Свои диалоги: кнопки стандартного MessageBox подписаны языком Windows, а не программы.</summary>
public static class Dialogs
{
    private static (Window Window, StackPanel Body, StackPanel Buttons) Create(Window? owner, string message)
    {
        var body = new StackPanel { Margin = new Thickness(18) };
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 14, 0, 0),
        };
        var window = new Window
        {
            Title = "FFmpeg Converter", Width = 440, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize,
            Content = body, ShowInTaskbar = owner is null,
            WindowStartupLocation = owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner,
        };
        if (owner is { IsVisible: true }) window.Owner = owner;
        body.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap });
        Appearance.Paint(window);
        return (window, body, buttons);
    }

    private static Button Add(StackPanel buttons, string title, Action click)
    {
        var button = new Button { Content = title, MinWidth = 90, Margin = new Thickness(8, 0, 0, 0) };
        button.Click += (_, _) => click();
        buttons.Children.Add(button);
        return button;
    }

    /// <summary>Да / Нет / Отмена. Закрытие крестиком или Esc — «Отмена».</summary>
    public static CloseAnswer Unsaved(Window owner)
    {
        var (window, body, buttons) = Create(owner,
            Loc.T("У вас есть несохранённые изменения настроек. Хотите применить их перед закрытием?"));
        var answer = CloseAnswer.Cancel;
        Add(buttons, Loc.T("Да"), () => { answer = CloseAnswer.Yes; window.Close(); }).IsDefault = true;
        Add(buttons, Loc.T("Нет"), () => { answer = CloseAnswer.No; window.Close(); });
        Add(buttons, Loc.T("Отмена"), window.Close).IsCancel = true;
        body.Children.Add(buttons);
        window.ShowDialog();
        return answer;
    }

    /// <returns>null, если пользователь отказался.</returns>
    public static string? Password(Window? owner, string name, string message)
    {
        var (window, body, buttons) = Create(owner, name + "\n" + message);
        var box = new PasswordBox { Margin = new Thickness(0, 10, 0, 0) };
        string? result = null;
        body.Children.Add(box);
        Add(buttons, Loc.T("Продолжить"), () => { result = box.Password; window.DialogResult = true; }).IsDefault = true;
        Add(buttons, Loc.T("Отмена"), window.Close).IsCancel = true;
        body.Children.Add(buttons);
        window.Loaded += (_, _) => box.Focus();
        window.ShowDialog();
        return result;
    }
}

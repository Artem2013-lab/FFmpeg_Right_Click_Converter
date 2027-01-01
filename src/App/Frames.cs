using System.IO;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace FFmpegConverter.App;

/// <summary>Показ кадров PNG, в том числе по кругу. Один объект на одно поле изображения.</summary>
public sealed class FramePlayer
{
    private readonly System.Windows.Controls.Image _target;
    private readonly DispatcherTimer _timer = new();
    private List<BitmapImage> _frames = [];
    private int _index;

    public FramePlayer(System.Windows.Controls.Image target)
    {
        _target = target;
        _timer.Tick += (_, _) =>
        {
            _index = (_index + 1) % _frames.Count;
            _target.Source = _frames[_index];
        };
    }

    public static BitmapImage Decode(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes);
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.StreamSource = stream;
        image.EndInit();
        image.Freeze();
        return image;
    }

    public void Play(IReadOnlyList<byte[]> pictures, int fps)
    {
        Stop();
        _frames = pictures.Select(Decode).ToList();
        if (_frames.Count == 0) return;
        _target.Source = _frames[0];
        _target.Visibility = System.Windows.Visibility.Visible;
        _timer.Interval = TimeSpan.FromSeconds(1.0 / fps);
        _timer.Start();
    }

    public void Stop()
    {
        _timer.Stop();
        _frames = [];
        _index = 0;
        _target.Source = null;
        _target.Visibility = System.Windows.Visibility.Collapsed;
    }
}

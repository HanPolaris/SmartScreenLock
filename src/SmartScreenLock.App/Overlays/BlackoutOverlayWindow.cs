using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace SmartScreenLock.App.Overlays;

internal sealed class BlackoutOverlayWindow : Window
{
    private readonly TextBlock _hint;

    public BlackoutOverlayWindow(string? wakeKey)
    {
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        Background = Brushes.Black;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        Cursor = wakeKey == null ? Cursors.Arrow : Cursors.None;
        ForceCursor = true;
        Width = Height = 1;
        _hint = new TextBlock
        {
            Text = $"按 {wakeKey} 亮屏   ·   长按 Esc 3 秒强制退出",
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Bottom,
            Foreground = Brushes.White, Opacity = 0
        };
        Content = _hint;
    }

    public void FlashHint()
    {
        _hint.Margin = new Thickness(Random.Shared.Next(-50, 51), 0, 0, Random.Shared.Next(45, 86));
        var animation = new DoubleAnimationUsingKeyFrames();
        animation.KeyFrames.Add(new LinearDoubleKeyFrame(0, TimeSpan.Zero));
        animation.KeyFrames.Add(new LinearDoubleKeyFrame(.35, TimeSpan.FromMilliseconds(200)));
        animation.KeyFrames.Add(new LinearDoubleKeyFrame(.35, TimeSpan.FromSeconds(2)));
        animation.KeyFrames.Add(new LinearDoubleKeyFrame(0, TimeSpan.FromSeconds(2.4)));
        _hint.BeginAnimation(OpacityProperty, animation);
    }
}

using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media.Animation;

namespace H_ADB.Windows;

public partial class SplashWindow : Window
{
    public SplashWindow()
    {
        InitializeComponent();
    }

    public void UpdateProgress(int percent, string statusText)
    {
        int clamped = Math.Clamp(percent, 0, 100);
        SplashProgress.Value = clamped;
        LblPercent.Text = $"{clamped}%";
        LblStatus.Text = statusText;
    }

    public Task FadeInAsync()
    {
        var tcs = new TaskCompletionSource();
        var anim = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        anim.Completed += (_, _) => tcs.TrySetResult();
        BeginAnimation(OpacityProperty, anim);
        return tcs.Task;
    }

    public Task FadeOutAndCloseAsync()
    {
        var tcs = new TaskCompletionSource();
        var anim = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(220))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
        };
        anim.Completed += (_, _) =>
        {
            Close();
            tcs.TrySetResult();
        };
        BeginAnimation(OpacityProperty, anim);
        return tcs.Task;
    }
}

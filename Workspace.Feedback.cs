using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace TabulaImperi;

public partial class Workspace
{
    private DispatcherTimer? noticeTimer;

    private void ShowNotice(string title, string message, bool warning = false)
    {
        var labels = Stack(Text(title, 14, warning ? "DangerInk" : "Green", true), Wrap(message, 13, "Ink"));
        var button = IconButton("E8BB", T("Close notification", "Chiudi avviso"), HideNotice);
        var content = GridOf([-1, 0]);
        labels.Margin = new Thickness(0, 0, 12, 0);
        Put(content, labels);
        Put(content, button, 0, 1);
        var toast = Panel(content, 12);
        toast.Background = Brush("SolidSurface");
        toast.BorderBrush = Brush(warning ? "DangerInk" : "Green");
        toast.Width = 560;
        AutomationProperties.SetLiveSetting(toast, warning ? AutomationLiveSetting.Assertive : AutomationLiveSetting.Polite);
        NoticeHost.Content = toast;
        NoticeHost.Visibility = Visibility.Visible;
        if (noticeTimer == null)
        {
            noticeTimer = new DispatcherTimer();
            noticeTimer.Tick += (_, _) => HideNotice();
        }
        noticeTimer.Stop();
        noticeTimer.Interval = TimeSpan.FromSeconds(warning ? 9 : 5);
        noticeTimer.Start();
    }

    private void HideNotice()
    {
        noticeTimer?.Stop();
        NoticeHost.Visibility = Visibility.Collapsed;
        NoticeHost.Content = null;
    }

    private static void ShowSaved(Button button, Action? completed = null)
    {
        var original = button.Content;
        var accessibleName = AutomationProperties.GetName(button);
        var width = button.Width;
        var background = button.Background;
        var foreground = button.Foreground;
        var flag = new RadialGradientBrush
        {
            Center = new Point(.5, .5), GradientOrigin = new Point(.5, .5), RadiusX = .04, RadiusY = .04,
            GradientStops =
            [
                new GradientStop(System.Windows.Media.Color.FromRgb(139, 225, 168), .70),
                new GradientStop(System.Windows.Media.Color.FromRgb(255, 202, 131), 1)
            ]
        };
        button.Width = Math.Max(button.ActualWidth, 120);
        button.Content = T("Saved", "Salvato");
        AutomationProperties.SetName(button, T("Saved", "Salvato"));
        button.Foreground = Color("#132D20");
        button.Background = flag;
        button.IsHitTestVisible = false;
        button.IsTabStop = false;
        var expand = new DoubleAnimation(1.05, TimeSpan.FromMilliseconds(440)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
        flag.BeginAnimation(RadialGradientBrush.RadiusXProperty, expand);
        flag.BeginAnimation(RadialGradientBrush.RadiusYProperty, expand);
        var returnToNormal = new ColorAnimation(System.Windows.Media.Color.FromRgb(255, 202, 131), TimeSpan.FromMilliseconds(260))
        { BeginTime = TimeSpan.FromMilliseconds(870) };
        returnToNormal.Completed += (_, _) =>
        {
            button.Content = original;
            AutomationProperties.SetName(button, accessibleName);
            button.Width = width;
            button.Background = background;
            button.Foreground = foreground;
            button.IsHitTestVisible = true;
            button.IsTabStop = true;
            completed?.Invoke();
        };
        flag.GradientStops[0].BeginAnimation(GradientStop.ColorProperty, returnToNormal);
    }
}

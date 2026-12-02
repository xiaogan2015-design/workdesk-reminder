using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Shell;
using System.Windows.Threading;

namespace WorkDesk
{
    internal static class WindowFrame
    {
        internal static void OnLoaded(object sender, RoutedEventArgs e)
        {
            var window = sender as Window;
            if (window == null || e.OriginalSource != window || window.WindowStyle == WindowStyle.None ||
                WindowChrome.GetWindowChrome(window) != null) return;
            var chrome = new WindowChrome {
                CaptionHeight = 40, GlassFrameThickness = new Thickness(0),
                ResizeBorderThickness = new Thickness(6), CornerRadius = new CornerRadius(8),
                UseAeroCaptionButtons = false
            };
            WindowChrome.SetWindowChrome(window, chrome);
            window.Template = (ControlTemplate)Application.Current.FindResource("WindowFrame");
            window.ApplyTemplate();
            var frame = (Border)window.Template.FindName("WindowFrameBorder", window);
            Action fitFrame = delegate {
                if (window.WindowState != WindowState.Maximized || window.WindowStyle == WindowStyle.None)
                {
                    frame.Margin = new Thickness(0);
                    chrome.CaptionHeight = window.WindowStyle == WindowStyle.None ? 0 : 40;
                    return;
                }
                var source = PresentationSource.FromVisual(window);
                if (source == null || source.CompositionTarget == null) return;
                var area = System.Windows.Forms.Screen.FromHandle(new WindowInteropHelper(window).Handle).WorkingArea;
                var origin = window.PointToScreen(new Point());
                var end = window.PointToScreen(new Point(window.ActualWidth, window.ActualHeight));
                var scale = source.CompositionTarget.TransformFromDevice;
                var topLeft = scale.Transform(new Point(Math.Max(0, area.Left - origin.X), Math.Max(0, area.Top - origin.Y)));
                var bottomRight = scale.Transform(new Point(Math.Max(0, end.X - area.Right), Math.Max(0, end.Y - area.Bottom)));
                frame.Margin = new Thickness(topLeft.X, topLeft.Y, bottomRight.X, bottomRight.Y);
                chrome.CaptionHeight = 40 + frame.Margin.Top;
            };
            window.SizeChanged += delegate { window.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, fitFrame); };
            var caption = (FrameworkElement)window.Template.FindName("WindowCaption", window);
            caption.SizeChanged += delegate {
                chrome.CaptionHeight = caption.ActualHeight > 0 ? caption.ActualHeight + frame.Margin.Top : 0;
            };
            caption.IsVisibleChanged += delegate { window.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, fitFrame); };
            var close = (Button)window.Template.FindName("WindowClose", window);
            var minimize = (Button)window.Template.FindName("WindowMinimize", window);
            var maximize = (Button)window.Template.FindName("WindowMaximize", window);
            close.Click += delegate { window.Close(); };
            minimize.Click += delegate { SystemCommands.MinimizeWindow(window); };
            maximize.Click += delegate {
                if (window.WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(window);
                else SystemCommands.MaximizeWindow(window);
            };
            Action update = delegate {
                maximize.Content = window.WindowState == WindowState.Maximized ? "\uE923" : "\uE922";
                string label = window.WindowState == WindowState.Maximized ? "还原窗口" : "最大化窗口";
                maximize.ToolTip = label;
                AutomationProperties.SetName(maximize, label);
            };
            window.StateChanged += delegate {
                update();
                window.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, fitFrame);
            };
            window.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, fitFrame);
            update();
        }
    }
}

using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace FortniteCinematicSettings;

public partial class MainWindow
{
    private FrameworkElement? _activePage;
    private static bool SystemMotion => SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast;
    private bool CanAnimate => SystemMotion && MotionOff.IsChecked != true;
    internal double MotionTimeScale { get; init; } = 1;
    private double MotionScale => !CanAnimate ? 0 : MotionTimeScale * (MotionFast.IsChecked == true ? 0.63 : 1);
    private readonly Dictionary<UniformGrid, double> _segmentStart = [];

    private void InitializeMotion()
    {
        _activePage = GraphicsPage;
        StateChanged += (_, _) =>
        {
            bool maximized = WindowState == WindowState.Maximized;
            Shell.Margin = maximized ? new Thickness(SystemParameters.WindowResizeBorderThickness.Left + 4) : new Thickness(0);
            MaximizeButton.Content = maximized ? "\uE923" : "\uE922";
            MaximizeButton.ToolTip = maximized ? "Restore down" : "Maximize";
            System.Windows.Automation.AutomationProperties.SetName(MaximizeButton, (string)MaximizeButton.ToolTip);
        };
        NavigationItems.SizeChanged += (_, _) =>
        {
            if (NavigationItems.Children.OfType<RadioButton>().FirstOrDefault(b => b.IsChecked == true) is { } selected)
                MoveOutline(selected, false);
        };
        Loaded += (_, _) =>
        {
            if (!CanAnimate) return;
            FadeIn(Shell, 165);
            Slide(Shell, 8, 210);
        };
        AddHandler(ToggleButton.CheckedEvent, new RoutedEventHandler(SwitchMotion));
        AddHandler(ToggleButton.UncheckedEvent, new RoutedEventHandler(SwitchMotion));
        PreviewMouseWheel += RouteWheel;
    }

    private void MinimizeClick(object sender, RoutedEventArgs e) => SystemCommands.MinimizeWindow(this);
    private void MaximizeClick(object sender, RoutedEventArgs e)
    {
        if (WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(this);
        else SystemCommands.MaximizeWindow(this);
    }
    private void CloseClick(object sender, RoutedEventArgs e) => SystemCommands.CloseWindow(this);

    private DoubleAnimation Transition(double from, double to, double milliseconds) =>
        new(from, to, TimeSpan.FromMilliseconds(milliseconds * MotionScale))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.Stop
        };

    private void Slide(UIElement element, double from, double duration)
    {
        var slide = new TranslateTransform();
        element.RenderTransform = slide;
        Glide(slide, TranslateTransform.YProperty, from, 0, duration);
    }

    private void Glide(Animatable target, DependencyProperty property, double from, double to, double duration)
    {
        // WPF schedules animation clocks one render tick later. Keep the start pose until then.
        target.BeginAnimation(property, null);
        target.SetValue(property, from);
        var animation = Transition(from, to, duration);
        animation.FillBehavior = FillBehavior.HoldEnd;
        animation.Completed += (_, _) =>
        {
            target.SetValue(property, to);
            target.BeginAnimation(property, null);
        };
        target.BeginAnimation(property, animation);
    }

    private void FadeIn(UIElement element, int duration, int delay = 0)
    {
        Fade(element, 0, 1, duration, delay);
    }

    private void Fade(UIElement element, double from, double to, int duration, int delay = 0, bool restoreTemplate = false)
    {
        element.BeginAnimation(OpacityProperty, null);
        element.Opacity = from;
        var fade = Transition(from, to, duration);
        fade.BeginTime = TimeSpan.FromMilliseconds(delay * MotionScale);
        fade.FillBehavior = FillBehavior.HoldEnd;
        fade.Completed += (_, _) =>
        {
            if (restoreTemplate) element.ClearValue(OpacityProperty);
            else element.Opacity = to;
            element.BeginAnimation(OpacityProperty, null);
        };
        element.BeginAnimation(OpacityProperty, fade);
    }

    private void MoveOutline(RadioButton button, bool animate)
    {
        if (button.ActualHeight <= 0) return;
        double origin = SelectionOffset.Y;
        double target = button.TranslatePoint(new Point(), NavigationItems).Y;
        SelectionOutline.Height = button.ActualHeight;
        if (animate && CanAnimate && Math.Abs(origin - target) > 0.1)
            Glide(SelectionOffset, TranslateTransform.YProperty, origin, target, 215);
        else
        {
            SelectionOffset.BeginAnimation(TranslateTransform.YProperty, null);
            SelectionOffset.Y = target;
        }
    }

    private void SwitchPage(RadioButton button)
    {
        FrameworkElement next = button == QualityNav ? QualityPage :
            button == ChangesNav ? ChangesPage : button == OptimizerNav ? OptimizerPage :
            button == RecoveryNav ? RecoveryPage : button == AppearanceNav ? AppearancePage :
            button == UpdatesNav ? UpdatesPage : GraphicsPage;
        FrameworkElement? previous = _activePage;
        if (next == previous) return;
        _activePage = next;
        var direction = button.TranslatePoint(new Point(), NavigationItems).Y < SelectionOffset.Y ? -1 : 1;
        MoveOutline(button, true);

        // Only the incoming view accepts input. Cancel older clocks on rapid navigation.
        bool animate = IsLoaded && CanAnimate && previous is not null;
        double outgoingOpacity = previous?.Opacity ?? 1;
        foreach (FrameworkElement page in PageHost.Children)
        {
            page.BeginAnimation(OpacityProperty, null);
            page.Opacity = 1;
            page.RenderTransform = Transform.Identity;
            page.Visibility = Show(page == next || (page == previous && animate));
            page.IsHitTestVisible = page == next;
            KeyboardNavigation.SetTabNavigation(page, page == next ? KeyboardNavigationMode.Continue : KeyboardNavigationMode.None);
        }
        if (!animate || previous is null) return;
        previous.Opacity = outgoingOpacity;
        var fade = Transition(outgoingOpacity, 0, 100);
        fade.FillBehavior = FillBehavior.HoldEnd;
        fade.Completed += (_, _) =>
        {
            if (_activePage != previous) previous.Visibility = Visibility.Collapsed;
        };
        previous.BeginAnimation(OpacityProperty, fade);
        FadeIn(next, 138, 28);
        Slide(next, direction * 8, 185);
        FadeIn(PageTitle, 125);
    }

    private void SwitchMotion(object sender, RoutedEventArgs e)
    {
        if (_updating || _loadingAppearance || !IsLoaded) return;
        if (e.OriginalSource is RadioButton { Parent: UniformGrid group, IsVisible: true } choice &&
            choice.Template?.FindName("Tile", choice) is Border tile)
        {
            double left = choice.TranslatePoint(new Point(), group).X;
            if (choice.IsChecked != true)
                _segmentStart[group] = left + ((tile.RenderTransform as TranslateTransform)?.X ?? 0);
            else if (_segmentStart.Remove(group, out var start) && CanAnimate)
            {
                var slide = new TranslateTransform();
                tile.RenderTransform = slide;
                Glide(slide, TranslateTransform.XProperty, start - left, 0, 158);
            }
            return;
        }
        if (!CanAnimate || e.OriginalSource is not CheckBox { IsVisible: true } box ||
            box.Template?.FindName("ThumbSlide", box) is not Grid thumb ||
            box.Template.FindName("OnTrack", box) is not Border track) return;
        bool on = box.IsChecked == true;
        double remaining = thumb.RenderTransform is TranslateTransform current ? current.X : 0;
        var offset = new TranslateTransform();
        thumb.RenderTransform = offset;
        Glide(offset, TranslateTransform.XProperty, remaining + (on ? -18 : 18), 0, 152);
        Fade(track, on ? 0 : 1, on ? 1 : 0, 130, restoreTemplate: true);
    }

    private static void RouteWheel(object sender, MouseWheelEventArgs e)
    {
        if (e.OriginalSource is not Visual source) return;
        for (DependencyObject? parent = source; parent is not null; parent = VisualTreeHelper.GetParent(parent))
        {
            if (parent is not ComboBox combo) continue;
            if (combo.IsDropDownOpen || VisualTreeHelper.GetParent(combo) is not UIElement container) return;
            e.Handled = true;
            container.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta)
                { RoutedEvent = MouseWheelEvent, Source = container });
            return;
        }
    }
}

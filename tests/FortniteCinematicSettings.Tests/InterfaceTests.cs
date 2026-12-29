using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using FortniteCinematicSettings;
using FortniteCinematicSettings.Models;
using FortniteCinematicSettings.Services;

internal static partial class Program
{
    private static IEnumerable<T> Visuals<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var nested in Visuals<T>(child)) yield return nested;
        }
    }

    private static void CheckDropDown(ComboBox combo, bool activate = true)
    {
        var toggle = Visuals<ToggleButton>(combo).Single(t => t.TemplatedParent == combo);
        string name = System.Windows.Automation.AutomationProperties.GetName(combo);
        // Opening IsDropDownOpen directly bypasses the mouse hit target and its binding.
        foreach (var point in new[] { new Point(12, combo.ActualHeight / 2), new Point(combo.ActualWidth / 2, combo.ActualHeight / 2),
                     new Point(combo.ActualWidth - 17, combo.ActualHeight / 2), new Point(combo.ActualWidth - 5, 5) })
        {
            var hit = combo.InputHitTest(point) as DependencyObject;
            while (hit != null && hit != toggle && hit != combo) hit = VisualTreeHelper.GetParent(hit);
            Check(hit == toggle, $"{name}: {point} must hit the toggle ({toggle.ActualWidth}x{toggle.ActualHeight} in {combo.ActualWidth}x{combo.ActualHeight})");
        }
        if (!activate) return;
        int index = combo.SelectedIndex;
        // An actual pointer press moves keyboard focus before the template's toggle runs.
        combo.Focus();
        Pump();
        var peer = new ToggleButtonAutomationPeer(toggle);
        var provider = (IToggleProvider)peer.GetPattern(PatternInterface.Toggle)!;
        provider.Toggle(); Pump();
        var popup = (Popup)combo.Template.FindName("PART_Popup", combo);
        Check(combo.IsDropDownOpen && popup.IsOpen && popup.Child.RenderSize.Height > 0,
            $"{name} trigger opens the popup (checked={toggle.IsChecked}, dropdown={combo.IsDropDownOpen}, popup={popup.IsOpen}, height={popup.Child.RenderSize.Height}, focus={Keyboard.FocusedElement})");
        provider.Toggle(); Pump();
        Check(!combo.IsDropDownOpen && !popup.IsOpen && combo.SelectedIndex == index, $"{name} trigger closes without changing selection");
    }

    private static void TestNewUi(string temp, string output)
    {
        var ini = new IniSettingsService(() => false);
        string path = Path.Combine(temp, "Preview.ini");
        File.WriteAllText(path, Fixture().Replace("137.500000", "144.000000"));
        string original = ini.Fingerprint(path);
        bool confirm = false;
        string prompt = "";
        int requests = 0;
        string version = $"v{UpdateService.CurrentVersion}";
        using var http = new HttpClient(new TestHandler(request =>
        {
            requests++;
            if (version == "offline") throw new HttpRequestException();
            return TestRelease(version, [1, 2, 3]);
        }));
        var window = new MainWindow(path, false, ini, (message, title) => { prompt = title; return confirm; })
        {
            Updater = new UpdateService(http),
            WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = 0, ShowActivated = false,
            Width = 990, Height = 768
        };
        window.Show(); Pump(); Pump();
        T Get<T>(string name) where T : DependencyObject => (T)window.FindName(name);
        void Select(string name) => Get<RadioButton>(name).SetCurrentValue(RadioButton.IsCheckedProperty, true);
        void Click(string name) => Get<Button>(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        void Shot(string name, bool dark = true)
        {
            Pump(); CheckFooter(window);
            Capture(window, Path.Combine(output, name + ".png"), dark);
        }
        var readOnly = Get<CheckBox>("ReadOnlyCheck");
        var recovery = Get<CheckBox>("RecoveryReadOnlyCheck");
        var preset = Get<ComboBox>("PresetBox");
        var apply = Get<Button>("ApplyButton");
        var preview = Get<TextBox>("PreviewBox");
        var nav = Get<StackPanel>("NavigationItems");
        var outline = Get<TranslateTransform>("SelectionOffset");
        var host = Get<Grid>("PageHost");
        var quality = Get<ItemsControl>("SettingsList");
        void Preset(string name) => preset.SelectedItem = preset.Items.Cast<PresetDefinition>().Single(p => p.Name == name);
        void CheckProtection(bool required, bool enabled, string label)
        {
            Check(readOnly.IsChecked == enabled && recovery.IsChecked == enabled, label + ": synchronized");
            Check(readOnly.IsEnabled != required && recovery.IsEnabled != required, label + ": locked while required");
            Check((Get<FrameworkElement>("ProtectionRequiredLabel").Visibility == Visibility.Visible) == required, label + ": required label");
            if (required) Check(!Get<Button>("UnlockButton").IsEnabled, label + ": immediate unlock blocked");
        }
        bool systemMotion = SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast;
        Select("DarkTheme");
        CheckProtection(false, false, "Ordinary preset");
        Check(!apply.IsEnabled && preset.Text == "High", "High loaded without staging");
        Shot("graphics-default-dark");
        CheckDropDown(preset);
        CheckDropDown(Get<ComboBox>("FrameLimitBox"));
        Check(Get<ScrollViewer>("GraphicsPage").ScrollableHeight < 1, "Default graphics screen fits without scrolling");
        Select("LightTheme"); Shot("graphics-default-light", false);
        CheckDropDown(preset);
        CheckDropDown(Get<ComboBox>("FrameLimitBox"));
        Select("DarkTheme");
        Select("UpdatesNav"); Pump(); Pump();
        Check(requests == 0 && Get<CheckBox>("AutomaticUpdates").IsChecked == true, "Automatic checks on by default, fixtures stay offline");
        Check(!Get<FrameworkElement>("Footer").IsVisible && !Get<FrameworkElement>("OptimizerFooter").IsVisible &&
              !Get<Button>("HeaderRefreshButton").IsVisible && Get<TextBlock>("PageTitle").Text == "Updates", "Updates owns the action area");
        Click("CheckUpdatesButton"); Pump();
        Check(requests == 1 && Get<TextBlock>("UpdateStatus").Text == "You're up to date" && !Get<FrameworkElement>("UpdateBadge").IsVisible,
            "Current version correctly reported");
        Capture(window, Path.Combine(output, "updates-dark.png"), true);
        version = "offline";
        Click("CheckUpdatesButton"); Pump();
        Check(Get<TextBlock>("UpdateStatus").Text == "Could not check for updates" && Get<Button>("CheckUpdatesButton").IsEnabled, "Offline check can be retried");
        version = "v99.10.0";
        Click("CheckUpdatesButton"); Pump();
        var install = Get<Button>("InstallUpdateButton");
        Check(Get<FrameworkElement>("UpdateBadge").IsVisible && install.IsVisible && install.IsEnabled, "Available update shown");
        Click("InstallUpdateButton");
        Check(requests == 3 && prompt == "Update and restart" && install.IsEnabled, "Declining an update does not start a download");
        Preset("Photography"); Pump();
        Check(!install.IsEnabled && Get<TextBlock>("UpdateHint").Text.Contains("discard"), "Pending graphics edits block restart");
        window.Width = 760; window.Height = 500; Select("LightTheme"); Pump();
        Capture(window, Path.Combine(output, "compact-updates-light.png"), false);
        Check(install.TranslatePoint(new Point(install.ActualWidth, install.ActualHeight), host).X <= host.ActualWidth &&
              Get<ScrollViewer>("UpdatesPage").ScrollableHeight < 1, "Compact updates page fits");
        Preset("Custom / current"); Pump();
        Check(install.IsEnabled && ini.Fingerprint(path) == original, "Discarding graphics edits re-enables update without writing");
        version = $"v{UpdateService.CurrentVersion}";
        Click("CheckUpdatesButton"); Pump();
        Click("DiscardButton");
        Select("DarkTheme"); Select("GraphicsNav"); window.Width = 990; window.Height = 768; Pump(); Pump();
        double originalY = outline.Y;
        Select("AppearanceNav");
        if (systemMotion)
        {
            Check(outline.Y == originalY, "Selector begins at the previous item without a one-frame jump");
            Check(outline.HasAnimatedProperties, "Sidebar outline uses a live animation");
            Check(Get<ScrollViewer>("AppearancePage").HasAnimatedProperties, "Destination view animates");
            Check(Get<ScrollViewer>("AppearancePage").Opacity == 0, "New page starts invisible before the first animation tick");
            Check(!Get<ScrollViewer>("GraphicsPage").IsHitTestVisible &&
                  KeyboardNavigation.GetTabNavigation(Get<ScrollViewer>("GraphicsPage")) == KeyboardNavigationMode.None, "Outgoing page cannot receive click or tab focus");
        }
        Select("QualityNav"); Select("OptimizerNav"); Select("RecoveryNav"); Select("AppearanceNav");
        Shot("appearance-dark");
        var appearance = Get<ScrollViewer>("AppearancePage");
        Check(appearance.IsVisible && appearance.Opacity == 1 && host.Children.OfType<FrameworkElement>().Count(c => c.IsVisible) == 1, "Rapid navigation settles on one page");
        Check(Math.Abs(outline.Y - Get<RadioButton>("AppearanceNav").TranslatePoint(new Point(), nav).Y) < 0.5, "Selector lands at requested destination");
        Select("MotionOff"); Select("QualityNav");
        Check(!outline.HasAnimatedProperties && !appearance.IsVisible && Get<Grid>("QualityPage").Opacity == 1, "Motion off switches instantly");
        Select("AppearanceNav"); Pump();
        Select("LightOption"); Pump();
        Check(Get<RadioButton>("LightTheme").IsChecked == true, "Appearance drives sidebar theme");
        Select("DarkTheme"); Pump();
        Check(Get<RadioButton>("DarkOption").IsChecked == true, "Sidebar drives appearance theme");
        var tint = Get<Slider>("TintLevel");
        Check(tint.Value == 60, "Default glass tint");
        var track = (System.Windows.Controls.Primitives.Track)tint.Template.FindName("PART_Track", tint);
        var fill = (Border)track.DecreaseRepeatButton.Template.FindName("Fill", track.DecreaseRepeatButton);
        double endOfFill = fill.TranslatePoint(new Point(fill.ActualWidth, 0), track).X;
        double centerOfThumb = track.Thumb.TranslatePoint(new Point(track.Thumb.ActualWidth / 2, 0), track).X;
        Check(Math.Abs(endOfFill - centerOfThumb) <= 1 && endOfFill > 100, $"Tint bar fills to thumb ({endOfFill}/{centerOfThumb})");
        tint.Value = 0;
        Check(Get<Border>("Tint").Opacity == 0, "Backdrop tint can be turned off");
        tint.Value = 100;
        Check(Get<Border>("Tint").Opacity == 1, "Backdrop tint can be raised to maximum");
        Select("SolidChoice");
        Check(!tint.IsEnabled && Get<Border>("Tint").Background == null && window.Background != Brushes.Transparent, "Solid mode disables transparency and tint");
        Select("MicaChoice");
        Check(Get<TextBlock>("MaterialStatus").Text.Length > 0, "Actual material status displayed");
        Select("CompactChoice");
        Check(((Thickness)window.FindResource("RowPadding")).Top == 4, "Compact spacing");
        var swatches = Visuals<RadioButton>(Get<ItemsControl>("AccentPicker")).ToList();
        Check(swatches.Count == 6, "Accent choices available");
        Check(swatches.All(b => b.ActualWidth == b.ActualHeight && b.ActualWidth <= 42), "Theme swatches are not stretched by default styles");
        swatches[3].SetCurrentValue(RadioButton.IsCheckedProperty, true); Pump();
        if (!SystemParameters.HighContrast) Check(((SolidColorBrush)window.FindResource("AccentBrush")).Color.ToString() == "#FF77CBFF", "Sky accent applied");
        Select("MotionFast");
        Click("ResetAppearanceButton"); Pump();
        Check(tint.Value == 60, "Reset appearance resets backdrop tint");
        Check(Get<RadioButton>("SystemTheme").IsChecked == true && Get<RadioButton>("MotionNormal").IsChecked == true &&
              Get<RadioButton>("GlassChoice").IsChecked == true && Get<RadioButton>("ComfortChoice").IsChecked == true, "Reset appearance restores defaults");
        Check(Visuals<RadioButton>(Get<ItemsControl>("AccentPicker")).First().IsChecked == true, "Reset appearance restores first swatch");
        Check(!apply.IsEnabled && ini.Fingerprint(path) == original, "Appearance does not affect game file or pending edits");
        Select("DarkTheme"); Select("GraphicsNav"); Pump(); Pump();
        var vsync = Get<CheckBox>("VSyncCheck");
        var knob = (Grid)vsync.Template.FindName("ThumbSlide", vsync);
        vsync.IsChecked = true;
        if (systemMotion) Check(knob.RenderTransform is TranslateTransform { HasAnimatedProperties: true }, "Toggle knob slides");
        vsync.IsChecked = false;
        Select("PerformanceChoice");
        var perf = Get<RadioButton>("PerformanceChoice");
        var tile = (Border)perf.Template.FindName("Tile", perf);
        if (systemMotion) Check(tile.RenderTransform is TranslateTransform { HasAnimatedProperties: true }, "Segment highlight slides");
        Select("Dx12Choice"); Pump();
        Check(!apply.IsEnabled, "Fast switches restore initial selections");
        var vsyncTrack = (Border)vsync.Template.FindName("OnTrack", vsync);
        Check(vsyncTrack.Opacity == 0 && Math.Abs(((TranslateTransform)knob.RenderTransform).X) < 0.01, "Reversed switch animation returns to off position");
        Preset("Default cinematic");
        CheckProtection(true, true, "Default cinematic");
        Check(!ini.IsReadOnly(path) && ini.Fingerprint(path) == original && ini.FindBackups(path).Count == 0, "Selection stages only");
        Check(Get<ItemsControl>("ChangesList").Items.Count == 12 && Get<TextBlock>("ChangesSummary").Text.Contains("read-only"), "Cinematic review counts file protection once");
        Shot("graphics-staged");
        Select("ChangesNav"); Shot("changes-preview");
        Select("RawChoice"); Pump();
        Check(Get<Grid>("RawPreview").IsVisible && !preview.Text.Contains("ReadOnly") && preview.Text.Contains("sg.FoliageQuality=5"), "INI view excludes file attributes");
        Select("CompareChoice");
        Select("QualityNav"); Shot("quality-dark");
        var qualityDropdowns = Visuals<ComboBox>(quality).ToList();
        Check(qualityDropdowns.Count == 15, "Each quality field renders a dropdown");
        foreach (var combo in qualityDropdowns) CheckDropDown(combo, combo == qualityDropdowns[0]);
        var firstDrop = Visuals<ComboBox>(quality).First();
        var wheel = new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, -120)
            { RoutedEvent = Mouse.PreviewMouseWheelEvent, Source = firstDrop };
        firstDrop.RaiseEvent(wheel); Pump();
        Check(wheel.Handled && Get<ScrollViewer>("QualityScroll").VerticalOffset > 0 &&
              firstDrop.SelectedValue is 5, "Wheel over closed dropdown scrolls without changing a value");
        Select("ChangedQuality"); Pump();
        Check(quality.Items.Count == 11, "Changed-only filter reflects exact numeric changes");
        Get<TextBox>("SearchBox").Text = "sg.ShadowQuality"; Pump();
        Check(quality.Items.Count == 1, "Filter by technical key");
        var drop = Visuals<ComboBox>(quality).Single();
        drop.SelectedValue = 3; Pump();
        Check(quality.Items.Count == 0 && preset.SelectedIndex == 0, "Restoring filtered value removes row and marks custom");
        CheckProtection(false, false, "Custom differs from both protected profiles");
        Get<TextBox>("SearchBox").Text = "foliage"; Pump();
        var reset = Visuals<Button>(quality).Single(b => b.IsVisible && b.ToolTip is string hint && hint.Contains("Foliage"));
        reset.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
        Check(quality.Items.Count == 0 && !preview.Text.Contains("sg.FoliageQuality") && preview.Text.Contains("sg.ShadingQuality=5"),
            "Row reset affects only the selected edit");
        Click("ClearSearch"); Select("AllQuality"); Pump();
        Check(quality.Items.Count == 15, "All rows return after clearing search and filter");
        Preset("Photography");
        CheckProtection(true, true, "Photography");
        Select("GraphicsNav"); Shot("photo-dark");
        Check(Get<TextBlock>("WarningText").Text.Contains("screenshots only"), "Photography warning visible");
        readOnly.IsChecked = false;
        Check(readOnly.IsChecked == true, "Required protection cannot be forced off");
        Click("ApplyButton");
        Check(prompt == "Photography" && !ini.IsReadOnly(path) && ini.Fingerprint(path) == original, "Cancel Photography leaves file unchanged");
        Get<CheckBox>("LumenFixCheck").IsChecked = true;
        CheckProtection(false, false, "Lumen is independent of staged Photography");
        Check(!preview.Text.Contains("sg.FoliageQuality"), "Lumen excludes photo values");
        var illumination = quality.Items.Cast<QualitySetting>().Single(s => s.Key == "DesiredGlobalIlluminationQuality");
        Check(illumination.Value == 5 && illumination.InactiveValue == "3 - High", "Lumen displays its real tier without losing staged Photography");
        Select("QualityNav"); Pump(); Pump();
        Check(!Visuals<ComboBox>(quality).Any(dropdown => dropdown.IsVisible), "Lumen does not show paused quality edits");
        Select("GraphicsNav"); Pump();
        Get<CheckBox>("LumenFixCheck").IsChecked = false;
        Check(illumination.InactiveValue == null && illumination.Value == 5 && ini.Fingerprint(path) == original, "Leaving Lumen restores staged edits without writing");
        CheckProtection(true, true, "Photography reactivated");
        Select("PerformanceChoice");
        CheckProtection(true, true, "Explicit Photography preset in Performance");
        Select("Dx12Choice");
        Preset("Epic");
        CheckProtection(false, false, "Switch back to regular preset");
        recovery.SetCurrentValue(CheckBox.IsCheckedProperty, true);
        CheckProtection(false, true, "Recovery toggle linked");
        Preset("Photography"); Preset("Low");
        CheckProtection(false, true, "Manual protection choice retained");
        readOnly.IsChecked = false;
        Get<CheckBox>("VSyncCheck").IsChecked = true;
        preset.SelectedIndex = 0;
        Check(!preview.Text.Contains("sg.") && preview.Text.Contains("bUseVSync=True"), "Current option resets preset without resetting frame controls");
        Click("DiscardButton");
        Preset("Default cinematic");
        Check(!Get<TextBlock>("OperationText").IsVisible, "Old status dismissed on new edit");
        Click("ApplyButton"); Pump();
        Check(ini.IsReadOnly(path) && !apply.IsEnabled, "Cinematic apply writes and locks file");
        CheckProtection(true, true, "Cinematic reload");
        Click("UnlockButton");
        Check(ini.IsReadOnly(path), "Direct unlock also guarded on click");
        Preset("High");
        CheckProtection(false, false, "Leaving applied cinematic restores prior manual preference");
        Click("ApplyButton"); Pump();
        Check(!ini.IsReadOnly(path) && ini.Fingerprint(path) == original, "Apply High after Cinematic removes automatic protection");
        confirm = true;
        Preset("Photography"); Click("ApplyButton"); Pump();
        Check(ini.IsReadOnly(path) && !apply.IsEnabled && preset.Text == "Photography", "Photography saved with mandatory protection");
        var history = Get<ComboBox>("BackupBox");
        Select("RecoveryNav"); Shot("backup-history");
        CheckDropDown(history);
        Check(history.Items.Count == 3 && history.IsEnabled, "All UI snapshots selectable");
        history.SelectedIndex = 2;
        Click("UndoButton"); Pump();
        Check(prompt == "Restore backup" && ini.Fingerprint(path) == original && !ini.IsReadOnly(path), "Restore original from history");
        Check(history.Items.Count == 4 && !apply.IsEnabled, "Undo preserves replaced file");
        Click("UndoButton"); Pump();
        Check(ini.IsReadOnly(path) && preset.Text == "Photography", "Undo of restore returns protected Photography");
        ini.SetReadOnly(path, false);
        Click("HeaderRefreshButton"); Pump();
        CheckProtection(true, true, "Previously writable Photography");
        Check(apply.IsEnabled && !Get<Button>("DiscardButton").IsEnabled && !ini.IsReadOnly(path), "Writable preset stages protection without writing or a false discard prompt");
        Click("ApplyButton");
        Check(ini.IsReadOnly(path) && !apply.IsEnabled, "Protection-only apply repairs unprotected preset");
        Select("GraphicsNav"); Pump(); Pump();
        window.Width = 760; window.Height = 500; Pump();
        Shot("compact-photo");
        CheckDropDown(preset);
        Select("AppearanceNav"); Shot("compact-appearance");
        Select("QualityNav"); Shot("compact-quality");
        Select("GraphicsNav"); Pump(); Pump();
        window.Width = 1520; window.Height = 1000;
        Get<Grid>("Shell").LayoutTransform = new ScaleTransform(2, 2);
        Pump(); CheckFooter(window);
        Get<Grid>("Shell").LayoutTransform = Transform.Identity;
        window.Close();
        TestConflictingFile(temp);
    }

    private static void TestConflictingFile(string temp)
    {
        string path = Path.Combine(temp, "conflict.ini");
        File.WriteAllText(path, Fixture());
        bool running = false;
        var ini = new IniSettingsService(() => running);
        var window = new MainWindow(path, false, ini, (_, _) => true)
        {
            WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, ShowActivated = false
        };
        window.Show(); Pump();
        var preset = (ComboBox)window.FindName("PresetBox");
        var apply = (Button)window.FindName("ApplyButton");
        var status = (TextBlock)window.FindName("OperationText");
        preset.SelectedIndex = 5;
        running = true;
        apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(status.Text.Contains("Close Fortnite") && !ini.IsReadOnly(path) && ini.FindBackups(path).Count == 0, "Running game blocks protected apply");
        running = false;
        ini.SetReadOnly(path, true);
        apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(status.Text.Contains("protection changed") && ini.IsReadOnly(path) && ini.FindBackups(path).Count == 0, "External protection change blocked");
        ini.SetReadOnly(path, false);
        File.AppendAllText(path, "; changed externally");
        var hash = ini.Fingerprint(path);
        apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(ini.Fingerprint(path) == hash && !ini.IsReadOnly(path) && ini.FindBackups(path).Count == 0, "External content edits prevent write and lock");
        Check(status.Text.Contains("changed outside"), "File conflict explained");
        window.Close();
    }
}

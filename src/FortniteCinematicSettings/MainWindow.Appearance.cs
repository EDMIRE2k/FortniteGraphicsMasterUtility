using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FortniteCinematicSettings.Services;
using Microsoft.Win32;

namespace FortniteCinematicSettings;

public partial class MainWindow
{
    private sealed record Appearance(int Theme = 0, WindowMaterial Material = WindowMaterial.Glass,
        bool Compact = false, int Accent = 0, int Motion = 1, int Tint = 60);

    private sealed record Swatch(string Name, string Color, string LightInk)
    {
        public bool Selected { get; set; }
    }

    private readonly Swatch[] _swatches =
    [
        new("Tangerine", "#FF9C52", "#923A00"),
        new("Rose", "#FF90AA", "#A11A49"),
        new("Lavender", "#C0A6FF", "#5837A2"),
        new("Sky", "#77CBFF", "#005C92"),
        new("Mint", "#6FDABA", "#006348"),
        new("Lemon", "#F4D16D", "#775000")
    ];
    private int _accent;
    private bool _loadingAppearance;
    private readonly System.Windows.Threading.DispatcherTimer _tintSave = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private string AppearancePath => Path.Combine(Path.GetDirectoryName(_themePath)!, "appearance.json");

    private void LoadAppearance()
    {
        _tintSave.Tick += (_, _) => SaveAppearance();
        Closed += (_, _) => { if (_tintSave.IsEnabled) SaveAppearance(); };
        var preferences = new Appearance();
        if (_persistPreferences)
        {
            try
            {
                if (File.Exists(AppearancePath))
                    preferences = JsonSerializer.Deserialize<Appearance>(File.ReadAllText(AppearancePath)) ?? preferences;
                else if (File.Exists(_themePath) && int.TryParse(File.ReadAllText(_themePath), out int theme))
                    preferences = new(Theme: theme);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        }
        SetAppearance(preferences);
    }

    private void SetAppearance(Appearance preferences)
    {
        _loadingAppearance = true;
        try
        {
            (preferences.Theme switch { 1 => LightTheme, 2 => DarkTheme, _ => SystemTheme }).IsChecked = true;
            (preferences.Material switch { WindowMaterial.Mica => MicaChoice, WindowMaterial.Solid => SolidChoice, _ => GlassChoice }).IsChecked = true;
            (preferences.Compact ? CompactChoice : ComfortChoice).IsChecked = true;
            (preferences.Motion switch { 0 => MotionOff, 2 => MotionFast, _ => MotionNormal }).IsChecked = true;
            TintLevel.Value = Math.Clamp(preferences.Tint, 0, 100);
            _accent = preferences.Accent >= 0 && preferences.Accent < _swatches.Length ? preferences.Accent : 0;
            for (int i = 0; i < _swatches.Length; i++) _swatches[i].Selected = i == _accent;
            AccentPicker.ItemsSource = _swatches;
            AccentPicker.Items.Refresh();
        }
        finally { _loadingAppearance = false; }
    }

    private Appearance CurrentAppearance => new(
        LightTheme.IsChecked == true ? 1 : DarkTheme.IsChecked == true ? 2 : 0,
        MicaChoice.IsChecked == true ? WindowMaterial.Mica : SolidChoice.IsChecked == true ? WindowMaterial.Solid : WindowMaterial.Glass,
        CompactChoice.IsChecked == true, _accent, MotionOff.IsChecked == true ? 0 : MotionFast.IsChecked == true ? 2 : 1,
        (int)TintLevel.Value);

    private void ResetAppearance(object sender, RoutedEventArgs e)
    {
        SetAppearance(new());
        AppearanceChanged(sender, e);
    }

    private void AccentChanged(object sender, RoutedEventArgs e)
    {
        if (!_ready || _loadingAppearance || sender is not RadioButton { DataContext: Swatch swatch }) return;
        int index = Array.IndexOf(_swatches, swatch);
        if (index < 0 || index == _accent) return;
        _accent = index;
        AppearanceChanged(sender, e);
    }

    private void AppearanceChanged(object sender, RoutedEventArgs e)
    {
        if (!_ready || _loadingAppearance) return;
        ApplyTheme();
        SaveAppearance();
    }

    private void TintChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_ready || _loadingAppearance) return;
        Tint.Opacity = e.NewValue / 100;
        if (!_persistPreferences) return;
        _tintSave.Stop();
        _tintSave.Start();
    }

    private void SaveAppearance()
    {
        _tintSave.Stop();
        if (!_persistPreferences) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(AppearancePath)!);
            File.WriteAllText(AppearancePath, JsonSerializer.Serialize(CurrentAppearance));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { Notify("Could not save appearance: " + ex.Message, true); }
    }

    private void ApplyTheme()
    {
        if (!_ready) return;
        var prefs = CurrentAppearance;
        var mode = prefs.Theme switch { 1 => ThemeMode.Light, 2 => ThemeMode.Dark, _ => ThemeMode.System };
        if (Application.Current.ThemeMode != mode) Application.Current.ThemeMode = mode;
        bool dark = prefs.Theme == 2 || prefs.Theme == 0 && IsSystemDark();
        bool contrast = SystemParameters.HighContrast;
        var resources = Application.Current.Resources;
        static Color Parse(string value) => (Color)ColorConverter.ConvertFromString(value);
        void Set(string name, string light, string night, Brush highContrast)
        {
            resources[name] = contrast ? highContrast : new SolidColorBrush(Parse(dark ? night : light));
        }
        var ink = SystemColors.WindowTextBrush;
        var paper = SystemColors.WindowBrush;
        var accent = _swatches[prefs.Accent];
        Set("TextPrimaryBrush", "#202326", "#F8F8F9", ink);
        Set("TextSecondaryBrush", "#44494D", "#D1D4D8", ink);
        Set("CardBrush", "#8AFFFFFF", "#17FFFFFF", paper);
        Set("StrokeBrush", "#26000000", "#26FFFFFF", ink);
        Set("FieldBrush", "#10000000", "#1EFFFFFF", SystemColors.ControlBrush);
        Set("HoverBrush", "#19000000", "#29FFFFFF", SystemColors.ControlBrush);
        Set("SelectedBrush", "#FAFFFFFF", "#38FFFFFF", SystemColors.HighlightBrush);
        Set("SelectedTextBrush", "#202326", "#F8F8F9", SystemColors.HighlightTextBrush);
        Set("MenuBrush", "#FBFBFC", "#2C3036", paper);
        Set("SidebarBrush", "#08FFFFFF", "#10000000", paper);
        Set("WarningBrush", "#783800", "#FFD091", ink);
        Set("SuccessBrush", "#005E43", "#99EDC8", ink);
        Set("AccentBrush", accent.Color, accent.Color, SystemColors.HighlightBrush);
        Set("AccentInkBrush", accent.LightInk, accent.Color, ink);
        Set("AccentTextBrush", "#231F1B", "#231F1B", SystemColors.HighlightTextBrush);
        resources["RowPadding"] = new Thickness(16, prefs.Compact ? 4 : 7, 16, prefs.Compact ? 4 : 7);
        resources["RowMinHeight"] = prefs.Compact ? 38d : 44d;
        resources["MenuMotion"] = CanAnimate ? System.Windows.Controls.Primitives.PopupAnimation.Fade : System.Windows.Controls.Primitives.PopupAnimation.None;
        MotionHint.Visibility = Show(!SystemMotion);
        AccentPicker.IsEnabled = !contrast;
        var actual = MicaService.Apply(this, dark, prefs.Material);
        Background = actual == WindowMaterial.Solid
            ? contrast ? paper : new SolidColorBrush(Parse(dark ? "#242629" : "#F2F4F6"))
            : Brushes.Transparent;
        MaterialStatus.Text = actual switch
        {
            WindowMaterial.Glass => "Windows desktop acrylic",
            WindowMaterial.Mica => "Windows wallpaper tint",
            _ when prefs.Material == WindowMaterial.Solid => "Opaque background",
            _ => "Transparency unavailable. Using solid."
        };

        // A translucent tint keeps the real system backdrop visible without sacrificing contrast.
        TintLevel.IsEnabled = actual != WindowMaterial.Solid;
        Tint.Opacity = prefs.Tint / 100.0;
        Tint.Background = actual == WindowMaterial.Solid ? null : new LinearGradientBrush
        {
            StartPoint = new Point(0.16, 0), EndPoint = new Point(0.79, 1),
            GradientStops =
            {
                new(Parse(dark ? "#414162" : "#E1DDF7"), 0),
                new(Parse(dark ? "#284D54" : "#D4EBEF"), 0.34),
                new(Parse(dark ? "#324837" : "#DFEDE0"), 0.66),
                new(Parse(dark ? "#543631" : "#F8E1D6"), 1)
            }
        };
    }

    private static bool IsSystemDark()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return key?.GetValue("AppsUseLightTheme") is int value && value == 0;
    }
}

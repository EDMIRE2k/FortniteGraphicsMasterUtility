using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using FortniteCinematicSettings;
using FortniteCinematicSettings.Services;

internal static partial class Program
{
    // Slow down just the fixture window for consistent sampling, then encode at native speed.
    private const int SampleScale = 4;

    // Optional demonstration: render the actual WPF controls, never the user's desktop or INI.
    private static void RecordMotion(string temp, string output)
    {
        const int width = 990, height = 768, rate = 30;
        string path = Path.Combine(temp, "Motion.ini");
        File.WriteAllText(path, Fixture().Replace("137.500000", "144.000000"));
        var app = new App();
        app.InitializeComponent();
        app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var window = new MainWindow(path, false, new IniSettingsService(() => false), (_, _) => true)
        {
            MotionTimeScale = SampleScale,
            WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = 0,
            Width = width, Height = height, ShowActivated = false
        };
        window.Show();
        T Get<T>(string name) where T : FrameworkElement => (T)window.FindName(name);
        void Select(string name) => Get<RadioButton>(name).IsChecked = true;
        var grid = Get<Grid>("Shell");
        grid.Background = new SolidColorBrush(Color.FromRgb(32, 32, 32));
        Select("DarkTheme");
        for (int i = 0; i < 6; i++) Pump();
        var sequence = new Queue<(int At, Action Update)>([
            (20, () => Get<ComboBox>("PresetBox").SelectedIndex = 5),
            (53, () => Select("QualityNav")),
            (85, () => Select("ChangesNav")),
            (116, () => Select("AppearanceNav")),
            (145, () => Visuals<RadioButton>(Get<ItemsControl>("AccentPicker")).ElementAt(4).SetCurrentValue(RadioButton.IsCheckedProperty, true)),
            (163, () => Select("CompactChoice")),
            (181, () => Select("ComfortChoice")),
            (195, () => Visuals<RadioButton>(Get<ItemsControl>("AccentPicker")).First().SetCurrentValue(RadioButton.IsCheckedProperty, true)),
            (207, () => Select("GraphicsNav")),
            (232, () => Get<ComboBox>("PresetBox").SelectedIndex = 6)
        ]);
        var start = new ProcessStartInfo("ffmpeg") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true };
        foreach (string arg in new[] { "-loglevel", "error", "-n", "-f", "rawvideo", "-pixel_format", "bgra",
            "-video_size", $"{width}x{height}", "-framerate", rate.ToString(), "-i", "pipe:0", "-an", "-c:v",
            "libx264", "-threads", "3", "-preset", "veryfast", "-crf", "15", "-pix_fmt", "yuv420p", "-movflags", "+faststart", output })
            start.ArgumentList.Add(arg);
        using var encoder = Process.Start(start) ?? throw new InvalidOperationException("Install ffmpeg to record a motion preview.");
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        var pixels = new byte[width * height * 4];
        var frames = new DispatcherFrame();
        int frame = 0, renders = 0;
        var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(5) };
        var clock = Stopwatch.StartNew();
        timer.Tick += (_, _) =>
        {
            int target = Math.Min(269, (int)(clock.Elapsed.TotalSeconds * rate / SampleScale));
            if (frame > target) return;
            while (sequence.TryPeek(out var item) && item.At <= target) sequence.Dequeue().Update();
            grid.UpdateLayout();
            bitmap.Clear();
            bitmap.Render(grid);
            bitmap.CopyPixels(pixels, width * 4, 0);
            renders++;
            while (frame <= target)
            {
                encoder.StandardInput.BaseStream.Write(pixels);
                frame++;
            }
            if (frame == 270) { timer.Stop(); frames.Continue = false; }
        };
        timer.Start();
        Dispatcher.PushFrame(frames);
        encoder.StandardInput.Close();
        encoder.WaitForExit();
        Check(encoder.ExitCode == 0 && sequence.Count == 0, "Motion preview encoded");
        Console.WriteLine($"Captured {renders} samples across {frame} frames.");
        window.Close();
        app.Shutdown();
    }
}

using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using FortniteCinematicSettings.Models;

namespace FortniteCinematicSettings.Services;

public sealed record BuildReport(string Summary, string Details);

public static partial class FortniteBuildCheck
{
    [GeneratedRegex(@"LogInit: Build: \+\+Fortnite\+Release-(\d{1,3}\.\d{1,3}(?:\.\d{1,3})?)-CL-(\d{1,12})\b")]
    private static partial Regex Build();
    [GeneratedRegex(@"LogRHI: RHI D3D12 with Feature Level (SM6|ES3_1|ES31) is supported and will be used")]
    private static partial Regex Renderer();
    [GeneratedRegex(@"LogFort: Applied SubMode settings - Nanite ([01]) \| GlobalIllumination (\d{1,2}) \| Reflection (\d{1,2})\b")]
    private static partial Regex Lighting();
    [GeneratedRegex(@"LogConfig: Applying CVar settings from Section \[([A-Za-z]{1,40}Quality)@(\d{1,2}|Cine)\] File \[Scalability\]")]
    private static partial Regex Group();

    public static BuildReport Inspect(IniSnapshot snapshot, string? logPath)
    {
        var keys = SettingsCatalog.CreateQualitySettings().Select(s => (s.Section, s.Key))
            .Concat<(string Section, string Key)>([(SettingsCatalog.MainSection, "bUseNanite"), (SettingsCatalog.MainSection, "bRayTracing"),
                (IniSettingsService.RendererSection, "PreferredRHI"), (IniSettingsService.RendererSection, "PreferredFeatureLevel")]).ToArray();
        var missing = keys.Where(k => !snapshot.Values.ContainsKey(IniSettingsService.Address(k.Section, k.Key))).Select(k => k.Key).ToArray();
        var lines = new List<string> { $"{keys.Length - missing.Length} of {keys.Length} core INI keys present" };
        if (missing.Length > 0) lines.Add("Missing: " + string.Join(", ", missing));
        if (snapshot.Mode is null) lines.Add("Saved renderer not recognized. Choose a supported mode before applying.");
        BuildReport Result(string title) => new(title, string.Join(Environment.NewLine, lines));
        if (logPath is null || !File.Exists(logPath))
            return Result(logPath is null ? "Selected file only" : "No recent Fortnite log found");

        // Sample startup and the end of the session without loading large game logs into memory.
        using var file = new FileStream(logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        const int head = 2 * 1024 * 1024, tail = 4 * 1024 * 1024;
        long length = file.Length;
        bool sampled = length > head + tail;
        string ReadBlock(int size)
        {
            byte[] bytes = new byte[size];
            file.ReadExactly(bytes);
            return Encoding.UTF8.GetString(bytes);
        }
        string start = ReadBlock(sampled ? head : (int)length);
        string end = "";
        if (sampled)
        {
            file.Position = length - tail;
            end = ReadBlock(tail);
        }
        var build = Build().Match(start);
        var renderer = Renderer().Match(start);
        string title = build.Success ? $"Fortnite {build.Groups[1].Value}  /  CL {build.Groups[2].Value}" : "Unrecognized Fortnite build";
        lines.Add($"Last session log: {File.GetLastWriteTime(logPath):g}" + (sampled ? " (sampled)" : ""));
        if (renderer.Success)
        {
            var actual = renderer.Groups[1].Value == "SM6" ? RenderingMode.DirectX12 : RenderingMode.Performance;
            lines.Add("Launch renderer: " + (actual == RenderingMode.DirectX12 ? "DirectX 12 (SM6)" : "Performance (ES3.1)") +
                (snapshot.Mode is null ? "" : snapshot.Mode == actual ? ". Matches saved mode." : ". Differs from saved mode. Check launch arguments or restart Fortnite."));
        }
        else lines.Add("Launch renderer not recorded.");
        var lighting = Lighting().Matches(end).LastOrDefault() ?? Lighting().Matches(start).LastOrDefault();
        if (lighting is not null)
            lines.Add($"Last sampled submode: Nanite {(lighting.Groups[1].Value == "1" ? "on" : "off")}, illumination {lighting.Groups[2].Value}, reflections {lighting.Groups[3].Value}.");
        var groups = new Dictionary<string, string>();
        foreach (string block in new[] { start, end })
            foreach (Match m in Group().Matches(block)) groups["sg." + m.Groups[1].Value] = m.Groups[2].Value;
        var differences = new List<string>();
        int observed = 0;
        foreach (var setting in SettingsCatalog.CreateQualitySettings().Where(s => s.Section == SettingsCatalog.ScalabilitySection))
        {
            if (!groups.TryGetValue(setting.Key, out var logged) ||
                !snapshot.Values.TryGetValue(IniSettingsService.Address(setting.Section, setting.Key), out var saved) ||
                !int.TryParse(saved, out int tier)) continue;
            observed++;
            if (tier.ToString() != logged) differences.Add($"{setting.Name}: saved {tier}, logged {logged}");
        }
        if (observed > 0) lines.Add($"{observed - differences.Count} of {observed} sampled quality groups match the saved number.");
        lines.AddRange(differences);
        lines.Add("Session values can vary by mode or predate edits. Cine is a log label, not proof of a specific INI tier.");
        return Result(title);
    }
}

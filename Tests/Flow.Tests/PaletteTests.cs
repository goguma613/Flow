using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Flow.Tests;

/// <summary>
/// 색은 Palette.axaml 한 곳에 밝은 종이 · 어두운 종이 두 벌로 있다.
/// 한 벌에만 있는 이름, 켜 둔 채 안 바뀌는 색(StaticResource), 읽기 어려운 글자를 여기서 잡는다.
/// </summary>
internal static partial class Program
{
    private static readonly XNamespace X = "http://schemas.microsoft.com/winfx/2006/xaml";

    /// <summary>글자(또는 표시) / 바탕. 비치는 색은 재지 않는다.</summary>
    private static readonly (string Text, string Back)[] ReadablePairs =
    {
        ("TextPrimaryBrush", "PanelBrush"), ("TextBodyBrush", "PanelBrush"), ("TextSecondaryBrush", "PanelBrush"),
        ("TextMutedBrush", "PanelBrush"), ("TextDisabledBrush", "PanelBrush"),
        ("TextPrimaryBrush", "SurfaceActiveBrush"), ("TextSecondaryBrush", "SurfaceActiveBrush"),
        ("TextSecondaryBrush", "SurfaceBrush"), ("TextMutedBrush", "SurfaceBrush"), ("TextDisabledBrush", "SurfaceBrush"),
        ("TextSecondaryBrush", "HoverBrush"), ("TextMutedBrush", "HoverBrush"),
        ("TextSecondaryBrush", "DialogBrush"), ("TextDisabledBrush", "DialogBrush"),
        ("TextPrimaryBrush", "HighlightBrush"), ("TextPrimaryBrush", "HighlightHoverBrush"),
        ("AccentBrush", "AccentDimBrush"), ("AccentBrush", "PanelBrush"),
        ("OnAccentBrush", "AccentBrush"), ("OnAccentBrush", "AccentHoverBrush"), ("OnAccentBrush", "AccentPressedBrush"),
        ("OnStampBrush", "StampBrush"), ("StampBrush", "PanelBrush"), ("OnStrapBrush", "StrapBrush"),
        ("SaturdayBrush", "PanelBrush"), ("SundayBrush", "PanelBrush"),
        ("OverdueTextBrush", "OverdueBgBrush"), ("WarnTextBrush", "WarnBgBrush"), ("InfoTextBrush", "InfoBgBrush"),
    };

    private static void PaletteTests()
    {
        var app = Path.Combine(RepoRoot(), "Flow");
        var palette = XDocument.Load(Path.Combine(app, "Styles", "Palette.axaml"));
        var papers = palette.Descendants().Where(e => e.Name.LocalName == "ResourceDictionary" && e.Attribute(X + "Key") is not null)
            .ToDictionary(e => e.Attribute(X + "Key")!.Value,
                e => e.Elements().Where(b => b.Name.LocalName == "SolidColorBrush")
                    .ToDictionary(b => b.Attribute(X + "Key")!.Value, b => b.Attribute("Color")!.Value));

        Check("종이는 밝은 것과 어두운 것 두 벌", string.Join(",", papers.Keys.Order()), "Dark,Light");
        Check("두 벌의 이름이 같다", string.Join(",", papers["Light"].Keys.Order()), string.Join(",", papers["Dark"].Keys.Order()));

        var still = new List<string>();
        var stray = new List<string>();
        var unknown = new List<string>();
        foreach (var file in Directory.EnumerateFiles(app, "*.axaml", SearchOption.AllDirectories)
                     .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                                 && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")
                                 && Path.GetFileName(f) != "Palette.axaml"))
        {
            var text = Regex.Replace(File.ReadAllText(file), "<!--.*?-->", "", RegexOptions.Singleline);
            var name = Path.GetFileName(file);
            still.AddRange(Regex.Matches(text, @"StaticResource \w+Brush").Select(m => $"{name}: {m.Value}"));
            stray.AddRange(Regex.Matches(text, "(?<!Accent)=\"#[0-9A-Fa-f]{3,8}\"").Select(m => $"{name}: {m.Value}"));
            unknown.AddRange(Regex.Matches(text, @"DynamicResource (\w+Brush)").Select(m => m.Groups[1].Value)
                .Where(k => !papers["Light"].ContainsKey(k)).Select(k => $"{name}: {k}"));
        }

        Check("켜 둔 채 안 바뀌는 색이 없다", string.Join("; ", still.Distinct()), "");
        Check("Palette 밖에 적힌 색이 없다", string.Join("; ", stray.Distinct()), "");
        Check("없는 색 이름을 부르지 않는다", string.Join("; ", unknown.Distinct()), "");

        foreach (var (paper, colors) in papers)
        foreach (var (text, back) in ReadablePairs)
        {
            var ratio = Contrast(colors[text], colors[back]);
            Check($"{paper} · {back} 위의 {text} 가 읽힌다 ({ratio:0.0})", ratio >= 4.5, true);
        }
    }

    private static string RepoRoot()
    {
        var at = new DirectoryInfo(AppContext.BaseDirectory);
        while (at is not null && !File.Exists(Path.Combine(at.FullName, "Flow", "Flow.csproj"))) at = at.Parent;
        return at?.FullName ?? throw new DirectoryNotFoundException("저장소 뿌리를 못 찾았습니다");
    }

    private static double Contrast(string a, string b)
    {
        var (x, y) = (Luminance(a), Luminance(b));
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }

    private static double Luminance(string hex)
    {
        double Channel(int at)
        {
            var c = int.Parse(hex.AsSpan(at, 2), NumberStyles.HexNumber) / 255.0;
            return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }

        return 0.2126 * Channel(1) + 0.7152 * Channel(3) + 0.0722 * Channel(5);
    }
}

using System;
using System.Text.Json;
using Flow.Models;
using Flow.Services;

namespace Flow.Tests;

/// <summary>흰 종이와 어두운 종이 가운데 무엇을 쓸지. 저녁 7시와 아침 7시의 경계를 본다.</summary>
internal static partial class Program
{
    private static void PaperTests()
    {
        static DateTime At(int hour, int minute) => new(2026, 12, 24, hour, minute, 0);

        foreach (var (hour, minute, dark) in new[]
                 {
                     (18, 59, false), (19, 0, true), (23, 59, true), (0, 0, true), (6, 59, true), (7, 0, false), (12, 0, false),
                 })
        {
            Check($"밤만 어둡게 {hour:00}:{minute:00}", PaperRule.IsDark(PaperRule.NightOnly, At(hour, minute)), dark);
            Check($"흰 종이 {hour:00}:{minute:00}", PaperRule.IsDark(PaperRule.Light, At(hour, minute)), false);
            Check($"어두운 종이 {hour:00}:{minute:00}", PaperRule.IsDark(PaperRule.Dark, At(hour, minute)), true);
        }

        Check("모르는 값은 밤만 어둡게", (PaperRule.Normalize(99), PaperRule.Normalize(-1)), (0, 0));

        // 이 칸이 없던 버전이 남긴 파일. 다른 것은 그대로고 종이만 처음 값이어야 한다.
        var old = JsonSerializer.Deserialize(
            """{"WindowLeft":1200,"WindowTop":40,"CompactMode":true,"HotKey":"Ctrl+Shift+F9"}""",
            AppJsonContext.Default.DeviceState)!;
        Check("옛 파일의 종이는 밤만 어둡게", old.PaperMode, PaperRule.NightOnly);
        Check("옛 파일의 다른 값은 그대로", (old.WindowLeft, old.CompactMode, old.HotKey), ((double?)1200, true, "Ctrl+Shift+F9"));
    }
}

using System;

namespace Flow.Services;

/// <summary>
/// 지금 흰 종이를 쓸지 어두운 종이를 쓸지. 순수 함수라 시각을 넣어 시험할 수 있다.
/// 밤낮은 컴퓨터 시계로 본다 — '하루 시작 시각'과는 상관없다.
/// </summary>
public static class PaperRule
{
    /// <summary>밤만 어둡게. 처음 값이라 0 이다 — 이 칸이 없던 옛 파일도 저절로 이것이 된다.</summary>
    public const int NightOnly = 0;
    public const int Light = 1;
    public const int Dark = 2;

    private const int NightFrom = 19;
    private const int NightUntil = 7;

    /// <summary>모르는 값(더 새 버전이 적은 것)은 처음 값으로 본다.</summary>
    public static int Normalize(int mode) => mode is Light or Dark ? mode : NightOnly;

    public static bool IsDark(int mode, DateTime now) => Normalize(mode) switch
    {
        Light => false,
        Dark => true,
        _ => now.Hour is >= NightFrom or < NightUntil
    };
}

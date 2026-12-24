using System;
using System.Linq;
using Flow.Models;
using Flow.Services;

namespace Flow.Tests;

/// <summary>루틴 달력 · 메모의 "2일 전".</summary>
internal static partial class Program
{
    private static void OtherScreensTests()
    {
        var today = new DateOnly(2026, 12, 24); // 목요일
        DayRecord Day(int ago, int done, int of) => new() { Date = today.AddDays(-ago), RoutinesDone = done, RoutinesScheduled = of };
        var days = RoutineCalendar.Build([Day(0, 1, 3), Day(1, 3, 3), Day(2, 0, 3), Day(3, 0, 0), Day(200, 3, 3)], today);
        CalendarDay At(int ago) => days.First(d => d.Date == today.AddDays(-ago));
        Check("달력은 네 줄", days.Count, 28);
        Check("월요일에 시작해 이번 주 일요일에 끝남", (days[0].Date, days[^1].Date), (new DateOnly(2026, 11, 30), new DateOnly(2026, 12, 27)));
        Check("일부 · 모두 · 못 함 · 기록 없음", (At(0).Mark, At(1).Mark, At(2).Mark, At(3).Mark), (DayMark.Part, DayMark.Full, DayMark.None, DayMark.None));
        Check("오늘은 흐리지 않고 내일은 흐림", (At(0).IsFaded, At(-1).IsFaded, At(1).IsFaded), (false, true, false));
        Check("지난달은 흐림", days[0].IsFaded, true);
        Check("풍선 글", (At(1).Tip, At(3).Tip, At(-1).Tip), ("12월 23일 · 루틴 3개 중 3개 했어요", "12월 21일 · 기록 없음", "12월 25일 · 아직 안 온 날"));
        foreach (var sunday in new[] { new DateOnly(2026, 12, 27), new DateOnly(2027, 1, 3) })
            Check($"일요일 {sunday}은 맨 끝 칸", RoutineCalendar.Build([], sunday)[^1].IsToday, true);

        Check("다음 날", (RowWords.NextDay(today, today), RowWords.NextDay(today.AddDays(1), today), RowWords.NextDay(today.AddDays(2), today), RowWords.NextDay(today.AddDays(12), today)),
            ("", "내일", "모레", "1/5 화"));
        var now = new DateTime(2026, 12, 24, 1, 30, 0);
        foreach (var (at, text) in new[]
                 {
                     (now, "방금"), (now.AddMinutes(5), "방금"), (now.AddMinutes(-40), "40분 전"), (now.AddMinutes(-75), "1시간 전"),
                     (now.AddHours(-2), "어제"), (now.AddDays(-2), "2일 전"), (now.AddDays(-6), "6일 전"), (now.AddDays(-7), "12/17"), (now.AddYears(-1), "2025. 12. 24."),
                 })
            Check($"고친 때 {at:g}", RowWords.Ago(at, now), text);
        Check("예시 날짜는 늘 앞날", RowWords.ExampleDate(today), "1/7");
    }
}

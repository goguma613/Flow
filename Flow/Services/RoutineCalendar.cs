using System;
using System.Collections.Generic;
using System.Linq;
using Flow.Models;

namespace Flow.Services;

/// <summary>달력 한 칸. 그날 루틴을 얼마나 했는지.</summary>
public enum DayMark
{
    /// <summary>못 했거나, 할 루틴이 없었거나, 아직 안 온 날.</summary>
    None,
    Part,
    Full
}

public sealed record CalendarDay(DateOnly Date, int Done, int Scheduled, bool IsToday, bool IsFuture, bool IsOtherMonth)
{
    public DayMark Mark => IsFuture || Scheduled <= 0 || Done <= 0 ? DayMark.None
        : Done >= Scheduled ? DayMark.Full : DayMark.Part;

    /// <summary>지난달 날짜와 아직 안 온 날은 흐리게 쓴다.</summary>
    public bool IsFaded => !IsToday && (IsFuture || IsOtherMonth);

    public string DayText => Date.Day.ToString();

    public string Tip
    {
        get
        {
            var day = $"{Date.Month}월 {Date.Day}일";
            if (IsFuture) return $"{day} · 아직 안 온 날";
            return Scheduled <= 0 ? $"{day} · 기록 없음" : $"{day} · 루틴 {Scheduled}개 중 {Done}개 했어요";
        }
    }
}

/// <summary>루틴 탭의 달력. 월요일에 시작하는 네 줄이고 이번 주가 맨 아래다.</summary>
public static class RoutineCalendar
{
    public const int Weeks = 4;

    public static IReadOnlyList<CalendarDay> Build(IEnumerable<DayRecord> history, DateOnly today)
    {
        var byDate = new Dictionary<DateOnly, DayRecord>();
        foreach (var record in history) byDate[record.Date] = record;

        var monday = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
        var first = monday.AddDays(-7 * (Weeks - 1));

        return Enumerable.Range(0, Weeks * 7).Select(i =>
        {
            var date = first.AddDays(i);
            var record = byDate.GetValueOrDefault(date);
            return new CalendarDay(date, record?.RoutinesDone ?? 0, record?.RoutinesScheduled ?? 0,
                date == today, date > today, date.Month != today.Month);
        }).ToList();
    }
}

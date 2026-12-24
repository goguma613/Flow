using System;
using System.Collections.Generic;
using System.Linq;

namespace Flow.Services;

/// <summary>줄 오른쪽에 무엇이 보이는지.</summary>
public enum RightKind
{
    None,
    /// <summary>알림이 왔다. "지금" · "10분 지남"</summary>
    Ringing,
    /// <summary>밀렸다. 테두리 딱지.</summary>
    Overdue,
    /// <summary>시각이나 날짜.</summary>
    When,
    /// <summary>이어 온 날.</summary>
    Streak
}

/// <summary>오늘 화면에 쓰는 말. 순수 함수라 날짜를 넣어 시험할 수 있다.</summary>
public static class RowWords
{
    private static readonly string[] FewDays = ["", "하루", "이틀", "사흘", "나흘", "닷새"];
    private static readonly string[] WeekDays = ["일", "월", "화", "수", "목", "금", "토"];

    public static string Weekday(DateOnly date) => WeekDays[(int)date.DayOfWeek] + "요일";

    public static string Overdue(int days) => days switch
    {
        <= 0 => "",
        < 6 => $"{FewDays[days]} 밀림",
        _ => $"{days}일 밀림"
    };

    /// <summary>
    /// "15시" · "15:30". 새벽은 "새벽 3시"라고 쓴다 —
    /// "3시"라고만 쓰면 오후로 적으려던 사람이 잘못 들어간 것을 모른다.
    /// </summary>
    public static string Clock(TimeOnly time)
    {
        var text = time.Minute == 0 ? $"{time.Hour}시" : $"{time.Hour}:{time.Minute:00}";
        return time.Hour is >= 1 and < 6 ? "새벽 " + text : text;
    }

    /// <summary>알림이 온 뒤 흐른 시간. 몇 분마다 글이 바뀌면 눈에 거슬려 10분씩 끊는다.</summary>
    public static string Ringing(double minutesLate) => minutesLate switch
    {
        < 10 => "지금",
        < 60 => $"{(int)minutesLate / 10 * 10}분 지남",
        _ => $"{(int)minutesLate / 60}시간 지남"
    };

    /// <summary>오늘 목록에서 "오늘"은 군말이라 시각만 쓴다. 앞날은 "내일 18:30" · "12/28 월".</summary>
    public static string When(DateOnly? due, TimeOnly? time, DateOnly today)
    {
        var day = "";
        if (due is { } date && date > today)
        {
            day = (date.DayNumber - today.DayNumber) switch
            {
                1 => "내일",
                2 => "모레",
                _ => $"{date.Month}/{date.Day} {WeekDays[(int)date.DayOfWeek]}"
            };
        }

        var clock = time is { } at ? Clock(at) : "";
        return day.Length > 0 && clock.Length > 0 ? $"{day} {clock}" : day + clock;
    }

    /// <summary>자리가 좁아 하나만 보인다. 앞의 것이 이긴다.</summary>
    public static (RightKind Kind, string Text) Right(string ringing, int overdueDays, string when, int streak, bool everyDay = true)
    {
        if (ringing.Length > 0) return (RightKind.Ringing, ringing);
        if (overdueDays > 0) return (RightKind.Overdue, Overdue(overdueDays));
        if (when.Length > 0) return (RightKind.When, when);
        return streak >= 2 ? (RightKind.Streak, Streak(streak, everyDay)) : (RightKind.None, "");
    }

    /// <summary>"8일째"는 여드레 밀린 것으로도 읽혀서 "연속"을 붙인다. 매일이 아닌 루틴은 날이 아니라 번을 센다.</summary>
    public static string Streak(int count, bool everyDay) => everyDay ? $"{count}일 연속" : $"{count}번 연속";

    /// <summary>루틴 탭에서 오늘 차례가 아닌 루틴이 다음에 오는 날. "모레" · "1/5 화".</summary>
    public static string NextDay(DateOnly next, DateOnly today) => (next.DayNumber - today.DayNumber) switch
    {
        <= 0 => "",
        1 => "내일",
        2 => "모레",
        // 요일이 없으면 단계 수("2/4")로 읽힌다.
        _ => $"{next.Month}/{next.Day} {WeekDays[(int)next.DayOfWeek]}"
    };

    /// <summary>메모를 언제 고쳤는지. "방금" · "40분 전" · "3시간 전" · "어제" · "2일 전" · "11/3".</summary>
    public static string Ago(DateTime at, DateTime now)
    {
        var minutes = (now - at).TotalMinutes;
        if (minutes < 1) return "방금";
        if (minutes < 60) return $"{(int)minutes}분 전";
        var days = DateOnly.FromDateTime(now).DayNumber - DateOnly.FromDateTime(at).DayNumber;
        return days switch
        {
            0 => $"{(int)minutes / 60}시간 전",
            1 => "어제",
            < 7 => $"{days}일 전",
            _ when at.Year == now.Year => $"{at.Month}/{at.Day}",
            _ => $"{at.Year}. {at.Month}. {at.Day}."
        };
    }

    /// <summary>예정 탭의 예시 날짜. 12월에 "9/15" 가 보이면 지난 날로 읽혀서 그때그때 두 주 뒤로 만든다.</summary>
    public static string ExampleDate(DateOnly today)
    {
        var date = today.AddDays(14);
        return $"{date.Month}/{date.Day}";
    }

    /// <summary>적는 중의 미리보기 첫 줄.</summary>
    public static string AddTask(DateOnly due, DateOnly today) => (due.DayNumber - today.DayNumber) switch
    {
        0 => "오늘 할 일에 넣을게요",
        1 => $"내일 {Weekday(due)}에 넣을게요",
        2 => $"모레 {Weekday(due)}에 넣을게요",
        _ when due.Year == today.Year || due.DayNumber - today.DayNumber is > 0 and < 180
            => $"{due.Month}월 {due.Day}일 {Weekday(due)}에 넣을게요",
        _ => $"{due.Year}년 {due.Month}월 {due.Day}일에 넣을게요"
    };

    /// <summary>요일이 비어 있으면 매일이다.</summary>
    public static string AddRoutine(IReadOnlyCollection<DayOfWeek> days) => days.Count is 0 or 7
        ? "매일 하는 루틴으로 넣을게요"
        : $"매주 {string.Join("·", days.OrderBy(d => ((int)d + 6) % 7).Select(d => WeekDays[(int)d]))} 루틴으로 넣을게요";

    public static string AddRoutine(string repeat) => $"{repeat} 루틴으로 넣을게요";

    /// <summary>넣고 난 뒤의 안내. 미리보기와 같은 말이라야 적힌 것과 들어간 것이 같은 줄 안다.</summary>
    public static string Added(string preview) => preview.Replace("넣을게요", "넣었어요");

    /// <summary>루틴이 처음 오는 날.</summary>
    public static string FirstDay(DateOnly first, DateOnly today) => (first.DayNumber - today.DayNumber) switch
    {
        0 => "오늘부터 해요",
        1 => "내일부터 해요",
        _ => $"{first.Month}월 {first.Day}일부터 해요"
    };

    /// <summary>미리보기 둘째 줄의 알림 글. 안 울릴 것은 안 울린다고 적는다.</summary>
    public static string Alarm(TimeOnly time, bool willRing, bool remindersOn)
    {
        var clock = time.Hour is >= 6 and < 12 ? "오전 " + Clock(time) : Clock(time);
        if (!remindersOn) return $"{clock} · 알림은 꺼져 있어요";
        return willRing ? $"{clock}에 알려 드려요" : $"{clock} · 이미 지나서 알림은 없어요";
    }
}

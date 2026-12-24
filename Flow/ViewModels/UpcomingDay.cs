using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using Flow.Services;

namespace Flow.ViewModels;

/// <summary>예정 탭의 하루. 왼쪽에 날짜, 오른쪽에 그날 할 일.</summary>
public sealed partial class UpcomingDay(DateOnly date) : ObservableObject
{
    public DateOnly Date { get; } = date;
    public string DayText { get; } = date.Day.ToString();
    public string WeekdayText { get; } = RowWords.Weekday(date)[..1];
    public bool IsSaturday { get; } = date.DayOfWeek == DayOfWeek.Saturday;
    public bool IsSunday { get; } = date.DayOfWeek == DayOfWeek.Sunday;

    /// <summary>달이 바뀌는 곳에만 "1월". 아니면 빈 글.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMonth))]
    private string _monthText = "";

    /// <summary>맨 위의 날에는 윗줄을 긋지 않는다.</summary>
    [ObservableProperty] private bool _hasRule;

    public bool HasMonth => MonthText.Length > 0;

    public ObservableCollection<TaskRow> Rows { get; } = [];

    /// <summary>
    /// 날짜 묶음을 지금 예정에 맞춘다. 이미 있는 날과 줄은 그대로 둔다 —
    /// 통째로 다시 만들면 고치던 이름이나 누르던 줄이 사라진다.
    /// </summary>
    public static void Sync(ObservableCollection<UpcomingDay> days, IEnumerable<TaskRow> rows, DateOnly today)
    {
        var wanted = rows.GroupBy(r => r.Model.Due ?? today).OrderBy(g => g.Key).ToList();

        for (var i = days.Count - 1; i >= 0; i--)
            if (wanted.All(g => g.Key != days[i].Date)) days.RemoveAt(i);

        var before = today;
        for (var i = 0; i < wanted.Count; i++)
        {
            var date = wanted[i].Key;
            if (i == days.Count || days[i].Date != date) days.Insert(i, new UpcomingDay(date));

            var day = days[i];
            day.HasRule = i > 0;
            day.MonthText = date.Year == before.Year && date.Month == before.Month ? ""
                // 열한 달 넘게 남은 날은 달만 적으면 올해로 읽힌다.
                : date.DayNumber - today.DayNumber > 330 ? $"{date.Year}년 {date.Month}월"
                : $"{date.Month}월";
            Fill(day.Rows, wanted[i].ToList());
            before = date;
        }
    }

    private static void Fill(ObservableCollection<TaskRow> have, IReadOnlyList<TaskRow> want)
    {
        for (var i = have.Count - 1; i >= 0; i--)
            if (!want.Contains(have[i])) have.RemoveAt(i);

        for (var i = 0; i < want.Count; i++)
        {
            if (i < have.Count && ReferenceEquals(have[i], want[i])) continue;
            var at = have.IndexOf(want[i]);
            if (at >= 0) have.Move(at, i);
            else have.Insert(i, want[i]);
        }
    }
}

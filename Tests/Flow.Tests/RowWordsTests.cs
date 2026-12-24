using System;
using Flow.Services;

namespace Flow.Tests;

/// <summary>오늘 화면의 말. 밀림 · 시각 · 오른쪽 글의 순서 · 넣을게요.</summary>
internal static partial class Program
{
    private static void RowWordsTests()
    {
        foreach (var (days, text) in new[]
                 {
                     (-1, ""), (0, ""), (1, "하루 밀림"), (2, "이틀 밀림"), (3, "사흘 밀림"), (4, "나흘 밀림"),
                     (5, "닷새 밀림"), (6, "6일 밀림"), (40, "40일 밀림"),
                 })
            Check($"밀림 {days}", RowWords.Overdue(days), text);

        foreach (var (hour, minute, text) in new[]
                 {
                     (15, 0, "15시"), (15, 30, "15:30"), (9, 5, "9:05"), (0, 0, "0시"), (0, 30, "0:30"),
                     (3, 0, "새벽 3시"), (5, 59, "새벽 5:59"), (6, 0, "6시"), (23, 0, "23시"),
                 })
            Check($"시각 {hour}:{minute:00}", RowWords.Clock(new TimeOnly(hour, minute)), text);

        foreach (var (late, text) in new[]
                 {
                     (-5.0, "지금"), (0.0, "지금"), (9.9, "지금"), (10.0, "10분 지남"), (29.0, "20분 지남"), (59.9, "50분 지남"),
                     (60.0, "1시간 지남"), (150.0, "2시간 지남"),
                 })
            Check($"알림 뒤 {late}분", RowWords.Ringing(late), text);

        var today = new DateOnly(2026, 12, 24); // 목요일
        TimeOnly? none = null;
        Check("오늘 것은 시각만", RowWords.When(today, new TimeOnly(15, 0), today), "15시");
        Check("오늘 것에 시각이 없으면 빈 글", RowWords.When(today, none, today), "");
        Check("날짜도 시각도 없음", RowWords.When(null, none, today), "");
        Check("날짜 없이 시각만", RowWords.When(null, new TimeOnly(9, 0), today), "9시");
        Check("내일", RowWords.When(today.AddDays(1), new TimeOnly(18, 30), today), "내일 18:30");
        Check("모레", RowWords.When(today.AddDays(2), none, today), "모레");
        Check("그 뒤는 날짜와 요일", RowWords.When(today.AddDays(4), none, today), "12/28 월");
        Check("지난 날짜는 밀림이 말한다", RowWords.When(today.AddDays(-3), none, today), "");

        // 오른쪽 글은 하나만. 앞의 것이 이긴다.
        Check("끝낸 것이 먼저", RowWords.Right(true, "지금", 3, "15시", 8), (RightKind.Undo, "되돌리기"));
        Check("그다음 알림", RowWords.Right(false, "지금", 3, "15시", 8), (RightKind.Ringing, "지금"));
        Check("그다음 밀림", RowWords.Right(false, "", 3, "15시", 8), (RightKind.Overdue, "사흘 밀림"));
        Check("그다음 시각", RowWords.Right(false, "", 0, "15시", 8), (RightKind.When, "15시"));
        Check("그다음 이어 온 날", RowWords.Right(false, "", 0, "", 8), (RightKind.Streak, "8일째"));
        Check("하루는 이어 온 것이 아니다", RowWords.Right(false, "", 0, "", 1), (RightKind.None, ""));

        Check("오늘 넣기", RowWords.AddTask(today, today), "오늘 할 일에 넣을게요");
        Check("내일 넣기", RowWords.AddTask(today.AddDays(1), today), "내일 금요일에 넣을게요");
        Check("모레 넣기", RowWords.AddTask(today.AddDays(2), today), "모레 토요일에 넣을게요");
        Check("해가 바뀌어도 가까우면 해를 안 쓴다", RowWords.AddTask(new DateOnly(2027, 1, 5), today), "1월 5일 화요일에 넣을게요");
        Check("먼 다음 해는 해를 쓴다", RowWords.AddTask(new DateOnly(2027, 9, 15), today), "2027년 9월 15일에 넣을게요");
        Check("매일 루틴", RowWords.AddRoutine([]), "매일 하는 루틴으로 넣을게요");
        Check("요일 루틴은 월요일부터", RowWords.AddRoutine([DayOfWeek.Sunday, DayOfWeek.Friday, DayOfWeek.Monday]), "매주 월·금·일 루틴으로 넣을게요");
        Check("루틴 첫날", (RowWords.FirstDay(today, today), RowWords.FirstDay(today.AddDays(1), today), RowWords.FirstDay(new DateOnly(2027, 1, 25), today)),
            ("오늘부터 해요", "내일부터 해요", "1월 25일부터 해요"));

        Check("오후 알림", RowWords.Alarm(new TimeOnly(15, 0), true, true), "15시에 알려 드려요");
        Check("오전 알림", RowWords.Alarm(new TimeOnly(9, 0), true, true), "오전 9시에 알려 드려요");
        Check("새벽 알림", RowWords.Alarm(new TimeOnly(3, 0), true, true), "새벽 3시에 알려 드려요");
        Check("지난 시각", RowWords.Alarm(new TimeOnly(15, 0), false, true), "15시는 이미 지나서 알림은 없어요");
        Check("알림을 꺼 둠", RowWords.Alarm(new TimeOnly(15, 0), true, false), "15시 · 알림은 꺼져 있어요");
    }
}

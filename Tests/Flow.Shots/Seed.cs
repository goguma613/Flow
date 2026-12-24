using System;
using System.IO;
using System.Text.Json;
using Flow.Models;
using Flow.Services;

namespace Flow;

/// <summary>시안에 나온 것과 같은 하루를 임시 폴더에 심는다. 실제 데이터는 건드리지 않는다.</summary>
internal static class Seed
{
    /// <summary><paramref name="change"/> 로 개수나 제목을 바꿔 심을 수 있다.</summary>
    public static void Write(string folder, Action<AppData, DateOnly>? change = null)
    {
        var today = DayEngine.LogicalDate(DateTime.Now, 4);
        var data = new AppData { LastLogicalDate = today };

        // 시험 중에 네트워크로 나가지 않게 한다.
        data.Settings.AutoUpdate = false;
        data.Settings.AutoBackup = false;

        // 비치는 창은 뒤의 검은 바탕이 섞여 색을 견줄 수 없다.
        data.Settings.IdleOpacity = 1.0;

        var memos = new MemoStore(folder, () => true, () => DateTime.Now);
        var deploy = memos.Create(
            "AK넷 정책서 배포\n\n순서대로 하면 20분이면 끝난다. #업무\n\n" +
            "## 준비\n- [x] 원본 엑셀 받기\n- [x] 지난달 파일과 견주기\n\n" +
            "## 배포\n- [ ] 최고값에서 2만원 빼기\n- [ ] 단체방에 올리기\n\n" +
            "> 25일이 주말이면 앞 금요일에 한다.\n\n1. 파일 이름은 날짜로\n2. 지난 파일은 보관함으로\n")!;
        var phones = memos.Create("거래처 연락처\n\n서린 02-123-4567\n백메가 02-987-6543\n#업무")!;
        memos.Create("여행 준비물\n\n- [ ] 여권\n- [ ] 충전기\n- [ ] 상비약\n#집");
        memos.Create("회의에서 나온 말\n\n다음 달부터 월요일 회의는 10시에 시작한다.\n#업무");
        var stretch = memos.Create("저녁 운동 순서\n\n- [ ] 무릎 풀기\n- [ ] 걷기 30분\n- [ ] 물 마시기\n#집")!;
        memos.SetPinned(deploy.Doc.Id, true);
        memos.SetPinned(phones.Doc.Id, true);

        Routine R(string title, int streak, int order, bool done = false) => new()
        {
            Title = title, Streak = streak, BestStreak = Math.Max(streak, 17), Order = order,
            DoneToday = done, LastDoneDate = done ? today : today.AddDays(-1),
        };

        var mail = R("메일 확인", 17, 0);
        mail.Time = new TimeOnly(9, 0);
        data.Routines.Add(mail);
        data.Routines.Add(R("스트레칭 10분", 8, 1));
        data.Routines.Add(R("물 2L 마시기", 4, 2, done: true));
        var run = R("저녁 운동", 1, 3);
        run.Days = [today.DayOfWeek];
        run.MemoId = stretch.Doc.Id;
        data.Routines.Add(run);
        // 오래 이어 온 평일 루틴과 달마다 오는 것. 루틴 탭의 줄이 길 때와 밀렸을 때를 본다.
        var closing = R("정산 마감", 0, 5);
        closing.Archived = true;   // "반복 규칙은 따로 파일에 있다"는 표시
        closing.Repeat = new RepeatRule { Unit = RepeatUnit.MonthDates, MonthDays = [today.AddDays(9).Day], Anchor = today.AddDays(9), Sticky = true };
        data.Routines.Add(closing);
        var weekly = R("주간 보고", 3, 4);
        weekly.Days = [today.AddDays(2).DayOfWeek];
        data.Routines.Add(weekly);

        TaskItem T(string title, int order, Priority p = Priority.None, DateOnly? due = null, TimeOnly? at = null) => new()
        {
            Title = title, Order = order, Priority = p, Due = due, DueTime = at, CreatedDate = today.AddDays(-5),
        };

        var work = T("AK넷 정책서 배포", 0, Priority.High, today);
        work.MemoId = deploy.Doc.Id;
        data.Tasks.Add(work);
        var late = T("카드값 정산", 1, Priority.Medium, today);
        late.CarryOverCount = 3;
        data.Tasks.Add(late);
        // 방금 알림이 온 줄. 자정 언저리에 찍으면 오늘 것이 아니게 되어 안 울릴 수 있다.
        var ringing = T("약 먹기", 9, Priority.None, today, TimeOnly.FromDateTime(DateTime.Now.AddMinutes(-3)));
        ringing.Remind = true;
        data.Tasks.Add(ringing);
        var call = T("김대표님께 전화", 2, Priority.None, today, new TimeOnly(15, 0));
        call.MemoId = phones.Doc.Id;
        data.Tasks.Add(call);
        data.Tasks.Add(T("사무실 프린터 토너를 주문하고 영수증을 경리 담당자에게 보내기", 3, Priority.Low, today));
        data.Tasks.Add(T("책상 정리", 4));

        data.Tasks.Add(T("치과", 5, Priority.None, today.AddDays(1), new TimeOnly(18, 30)));
        data.Tasks.Add(T("거래처 미팅", 8, Priority.None, today.AddDays(1), new TimeOnly(15, 0)));
        data.Tasks.Add(T("여행 숙소 예약", 6, Priority.Medium, today.AddDays(4)));
        data.Tasks.Add(T("세금 신고", 7, Priority.High, today.AddDays(16)));

        for (var i = 1; i < 28; i++)
            data.History.Add(new DayRecord
            {
                Date = today.AddDays(-i), RoutinesScheduled = 4, RoutinesDone = i % 9 == 0 ? 0 : i % 4 == 0 ? 2 : 4, TasksDone = i % 5,
            });

        change?.Invoke(data, today);
        new RepeatStore(folder, () => true).Sync(data);   // 반복 규칙은 data.json 이 아니라 따로 둔다
        File.WriteAllText(Path.Combine(folder, "data.json"),
            JsonSerializer.Serialize(data, AppJsonContext.Default.AppData));
    }
}

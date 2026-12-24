using System;
using System.Collections.ObjectModel;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using Flow.Models;
using Flow.Services;
using Flow.ViewModels;
using Flow.Views;

namespace Flow;

/// <summary>루틴 · 예정 · 메모 탭, 작은 창, 설정과 사용법, 메모 창을 눌러 본다.</summary>
internal static partial class Act
{
    public static int RunRest(string data)
    {
        Start(data);
        RoutineTab();
        UpcomingTab();
        MemoTab();
        Small();
        Panels();
        Stop();
        MemoEditor(data);
        DayGroups();
        return Result();
    }

    private static T Named<T>(string text) where T : Visual => _window.GetVisualDescendants().OfType<T>()
        .First(c => c.IsEffectivelyVisible && c is ContentControl { Content: string s } && s == text);

    private static Visual Of(string title) => _window.GetVisualDescendants().OfType<UserControl>()
        .First(l => l.IsEffectivelyVisible && l.DataContext is RowBase r && r.Title == title);

    private static void Ring(string title) => Click(Of(title).GetVisualDescendants().OfType<Panel>().First(p => p.Classes.Contains("mark")));

    private static void RoutineTab()
    {
        Key(Avalonia.Input.Key.D2, RawInputModifiers.Control);
        var before = _vm.Calendar.First(d => d.IsToday).Done;
        Ring("스트레칭 10분");
        Check("루틴 탭에서 끝내면 달력도", (_vm.AllRoutines.First(r => r.Title == "스트레칭 10분").IsDone, _vm.Calendar.First(d => d.IsToday).Done), (true, before + 1));
        Ring("스트레칭 10분");
        Check("다시 누르면 풀림", _vm.Calendar.First(d => d.IsToday).Done, before);
        var hidden = Of("스트레칭 10분").GetVisualDescendants().OfType<Border>().First(b => b.Classes.Contains("actions"));
        Check("되돌린 자리에 휴지통이 바로 안 나옴", hidden.IsHitTestVisible, false);
        Leave();
        MoveTo((Control)Of("스트레칭 10분"), 0.5);
        Check("떠났다 오면 나옴", hidden.IsHitTestVisible, true);
        _vm.QuickAddText = "매일 책 읽기";
        _vm.QuickAddCommand.Execute(null);
        Settle();
        Check("루틴이 늘어남", _vm.AllRoutines.Any(r => r.Title == "책 읽기"), true);
        _vm.PickRepeatCommand.Execute(null);
        Settle();
        Click(Named<Button>("매월"));
        Click(Named<Button>("저장"));
        _window.KeyTextInput("월세");
        Key(Avalonia.Input.Key.Enter);
        Check("반복을 고르면 바로 제목을 적음", _vm.AllRoutines.FirstOrDefault(r => r.Title == "월세")?.RepeatText.StartsWith("매월"), true);
        Check("낱말을 잇는 곳", Words.Join("최근 20개를 \"밀림\"처럼 A B").Replace("\u2060", "+"), "최+근 20+개+를 \"+밀+림+\"+처+럼 A B");
    }

    private static void UpcomingTab()
    {
        Key(Avalonia.Input.Key.D3, RawInputModifiers.Control);
        Check("날짜 묶음", _vm.UpcomingDays.Count, 3);
        Ring("여행 숙소 예약");
        Check("끝내도 잠깐 제자리에", _vm.UpcomingDays.Count, 3);
        Leave();
        Wait(3.4);
        Check("그날에 남은 것이 없으면 날짜도 사라짐", _vm.UpcomingDays.Count, 2);
        _vm.QuickAddText = "우체국";
        _vm.QuickAddCommand.Execute(null);
        Settle();
        Check("날짜 없이 적으면 내일로", _vm.UpcomingDays[0].Rows.Any(r => r.Title == "우체국"), true);
    }

    private static void MemoTab()
    {
        Key(Avalonia.Input.Key.D4, RawInputModifiers.Control);
        var all = _vm.MemoRows.Count;
        Click(Named<Button>("#집"));
        Check("태그로 추림", (_vm.MemoRows.Count, _vm.MemoCountText), (2, "5개 중 2개"));
        Click(Named<Button>("전체"));
        Check("전체로 돌아옴", _vm.MemoRows.Count, all);
        var search = _window.GetVisualDescendants().OfType<Border>().First(b => b.IsEffectivelyVisible && b.Classes.Contains("searchbox"));
        Click(search.GetVisualDescendants().OfType<TextBox>().First());
        _window.KeyTextInput("서린");
        Wait(0.4);
        Check("찾기", _vm.MemoRows.Count, 1);
        _vm.MemoSearch = "";
    }

    private static void Small()
    {
        Key(Avalonia.Input.Key.D1, RawInputModifiers.Control);
        Key(Avalonia.Input.Key.C, RawInputModifiers.Control | RawInputModifiers.Shift);
        Check("작은 창", (_vm.CompactMode, _vm.ShowSideStrap), (true, true));
        var strap = _window.FindControl<Border>("SideStrap")!;
        var gear = strap.GetVisualDescendants().OfType<Button>().First(b => (string?)ToolTip.GetTip(b) == "설정");
        _window.MouseMove(new Point(42, 60));
        Wait(0.6);
        ClickAt(gear);
        Check("작은 창에서도 설정", _vm.IsSettingsOpen, true);
        Click(Named<Button>("닫기"));
        Check("닫기", _vm.IsSettingsOpen, false);
        _window.Width = 280;
        Settle();
        Check("아주 좁으면 왼쪽 띠를 접음", _vm.ShowSideStrap, false);
        _window.Width = 340;
        Settle();
        Click(strap.GetVisualDescendants().OfType<Button>().First(b => b.Classes.Contains("grow")));
        Check("크게", (_vm.CompactMode, _vm.ShowSideStrap), (false, false));
    }

    private static void Panels()
    {
        _vm.ToggleSettingsCommand.Execute(null);
        Settle();
        var sheet = _window.FindControl<ScrollViewer>("SettingsScroll")!.FindAncestorOfType<Border>()!;
        var behind = 0;
        for (var i = 0; i < 60; i++)
        {
            Key(Avalonia.Input.Key.Tab);
            if (_window.FocusManager?.GetFocusedElement() is Visual on && !sheet.IsVisualAncestorOf(on)) behind++;
        }
        Check("Tab 이 덮인 화면으로 안 감", behind, 0);
        var count = 0;
        foreach (var toggle in _window.GetVisualDescendants().OfType<ToggleButton>().Where(t => t.IsEffectivelyVisible && t.Classes.Contains("switch")).ToList())
        {
            // 부팅 시 켜기는 이 컴퓨터를 건드리고, 컴팩트는 창이 바뀐다.
            var label = ((Visual)toggle.Parent!).GetVisualDescendants().OfType<TextBlock>().First().Text?.Replace("\u2060", "");
            if (label is "컴퓨터를 켜면 같이 켜기" or "컴팩트 모드") continue;
            var was = toggle.IsChecked;
            Click(toggle);
            var flipped = toggle.IsChecked != was;
            Click(toggle);
            if (!flipped || toggle.IsChecked != was) Check($"스위치 {label}", false, true);
            count++;
        }
        Check("스위치가 모두 눌림", count, 6);

        var papers = _window.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("paper")).ToList();
        Click(papers[1]);
        Check("어두운 종이", _vm.IsPaperDark, true);
        Click(papers[0]);
        Check("흰 종이", _vm.IsPaperLight, true);
        Click(Named<Button>("+"));
        Check("하루 시작", _vm.DayStartHourText, "새벽 5시");
        Click(Named<Button>("−"));
        Click(Named<Button>("80%"));
        Check("진하기", _vm.IsOpacityMid, true);

        Click(Named<Button>("다시 보기"));
        Check("설정에서 사용법으로", (_vm.IsSettingsOpen, _vm.IsHelpOpen), (false, true));
        foreach (var fold in _window.GetVisualDescendants().OfType<ToggleButton>().Where(t => t.IsEffectivelyVisible && t.Classes.Contains("helpfold")).ToList())
        {
            var body = (StackPanel)((Panel)fold.Parent!).Children[((Panel)fold.Parent!).Children.IndexOf(fold) + 1];
            Click(fold);
            if (!body.IsVisible) Check($"펼침 {fold.Content}", false, true);
            Click(fold);
            if (body.IsVisible) Check($"접힘 {fold.Content}", true, false);
        }
        Key(Avalonia.Input.Key.Escape);
        Check("Esc 로 닫힘", _vm.IsHelpOpen, false);
    }

    private static void MemoEditor(string data)
    {
        foreach (var sub in System.IO.Directory.GetDirectories(data)) System.IO.Directory.Delete(sub, recursive: true);
        Seed.Write(data);
        using var vm = new MainViewModel();
        var memo = new MemoWindow(vm);
        var old = _window;
        vm.MemoOpenRequested += (id, write) => { if (id is { } at) memo.OpenMemo(at, write); };
        memo.Show();
        Run(memo, vm);
        memo.Close();
        _window = old;
    }

    private static void Run(MemoWindow memo, MainViewModel vm)
    {
        var editor = (MemoEditorViewModel)memo.DataContext!;
        T Find<T>(Func<T, bool> which) where T : Control => memo.GetVisualDescendants().OfType<T>().First(c => c.IsEffectivelyVisible && which(c));
        void Pump() { for (var i = 0; i < 4; i++) { Avalonia.Threading.Dispatcher.UIThread.RunJobs(); memo.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); } }
        void Press(Control control)
        {
            control.BringIntoView();
            Pump();
            var at = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), memo)!.Value;
            memo.MouseMove(at);
            memo.MouseDown(at, MouseButton.Left);
            memo.MouseUp(at, MouseButton.Left);
            Pump();
        }
        Button Text(string text) => Find<Button>(b => b.Content as string == text);

        Pump();
        Press(Find<Button>(b => b.Classes.Contains("newmemo")));
        memo.KeyTextInput("장보기");
        memo.KeyPress(Avalonia.Input.Key.Enter, RawInputModifiers.None, PhysicalKey.None, null);
        Pump();
        memo.KeyTextInput("우유");
        Pump();
        Press(Find<Button>(b => b.Tag as string == "Check"));
        Check("체크 단추는 적던 줄을 바꿈", (editor.EditTitle, editor.EditText), ("장보기", "[ ] 우유"));
        Press(Text("완료"));
        Check("읽는 화면", (editor.IsEditing, editor.ReadTitle, editor.EditedText), (false, "장보기", "방금 고쳤어요"));
        Check("서식 단추는 쓸 때만", memo.FindControl<WrapPanel>("FormatBar")!.IsVisible, false);
        Press(Find<Button>(b => b.Classes.Contains("memocheck")));
        Check("체크", (editor.ReadLines.Last().Checked, editor.HasChecked), (true, true));
        Press(Text("체크 모두 풀기"));
        Check("모두 풀기", editor.HasChecked, false);
        Press(Find<Button>(b => b.Classes.Contains("undodelete")));
        Check("모두 푼 것을 되돌림", (editor.HasChecked, editor.HasDeleted), (true, false));
        Press(Text("체크 모두 풀기"));
        Press(Find<Button>(b => b.Classes.Contains("memocheck")));
        Press(Find<Button>(b => b.Classes.Contains("memocheck")));
        Press(Text("고치기"));
        Pump();
        memo.KeyTextInput(" 두 개");
        Pump();
        Check("고치기를 누르면 글 끝에서 적음", editor.EditText, "[ ] 우유 두 개");
        Press(Find<Button>(b => b.Classes.Contains("undodelete")));
        Check("그사이 고쳤으면 되돌리지 않음", (editor.EditText, editor.DeletedText), ("[ ] 우유 두 개", "그사이 메모가 바뀌어 되돌리지 못했어요"));
        Press(Text("완료"));

        var before = vm.MemoRows.Count;
        Press(Find<Button>(b => (ToolTip.GetTip(b) as string)?.StartsWith("지우기") == true));
        Check("지우면 알려 줌", (vm.MemoRows.Count, editor.HasDeleted, editor.DeletedText), (before - 1, true, "지웠어요 · 장보기"));
        Press(Find<Button>(b => b.Classes.Contains("undodelete")));
        Check("되돌리면 다시 열림", (vm.MemoRows.Count, editor.HasDeleted, editor.ReadTitle), (before, false, "장보기"));

        Press(Find<Button>(b => (ToolTip.GetTip(b) as string)?.StartsWith("지우기") == true));
        editor.ToggleTrashCommand.Execute(null);
        Pump();
        editor.UndoDeleteCommand.Execute(null);
        Pump();
        Check("휴지통을 보다가 되돌려도", (editor.IsTrashView, editor.TrashLabel, editor.ReadTitle), (false, "휴지통 0", "장보기"));

        Press(Find<Button>(b => b.Classes.Contains("memoitem") && b.DataContext is MemoRow { Title: "AK넷 정책서 배포" }));
        Check("다른 메모를 누르면 열림", editor.ReadTitle, "AK넷 정책서 배포");
        Check("연결된 할 일을 말함", editor.LinkText, "할 일 \"AK넷 정책서 배포\"에 연결된 메모예요. 여기서 체크하면 거기에도 체크돼요.");
        Press(Text("고치기"));
        Pump();
        Check("다른 메모의 커서 자리가 남지 않음", memo.FindControl<TextBox>("Writer")!.CaretIndex, editor.EditText.Length);
        Check("쓸 때는 서식 이름이 보임", memo.FindControl<WrapPanel>("FormatBar")!.Classes.Contains("narrow"), false);
        memo.FindControl<TextBox>("Writer")!.CaretIndex = 5;
        Press(Text("완료"));
        Press(Text("고치기"));
        Pump();
        Check("같은 메모는 보던 자리에서", memo.FindControl<TextBox>("Writer")!.CaretIndex, 5);
        Press(Text("완료"));
        Press(Find<Button>(b => ToolTip.GetTip(b) as string == "메모 쓰는 법"));
        Check("쓰는 법", editor.IsHelpOpen, true);
        Press(Text("닫기"));
        Check("쓰는 법 닫기", editor.IsHelpOpen, false);
    }

    private static void DayGroups()
    {
        var today = new DateOnly(2026, 12, 24);
        // 이미 있던 날과 줄은 다시 만들지 않는다. 다시 만들면 고치던 이름이 사라진다.
        using var vm = new MainViewModel();
        TaskRow Row(string title, int after) => new(new TaskItem { Title = title, Due = today.AddDays(after) }, vm, today);
        var a = Row("가", 1);
        var b = Row("나", 1);
        var c = Row("다", 10);
        var far = Row("라", 400);
        var groups = new ObservableCollection<UpcomingDay>();
        UpcomingDay.Sync(groups, [a, c, b, far], today);
        Check("날짜마다 한 묶음", string.Join(" / ", groups.Select(g => g.DayText + g.WeekdayText + string.Concat(g.Rows.Select(r => r.Title)))), "25금가나 / 3일다 / 28금라");
        Check("달이 바뀌는 곳에만 달", (groups[0].MonthText, groups[1].MonthText, groups[2].MonthText), ("", "1월", "2028년 1월"));
        Check("맨 위에는 줄이 없음", (groups[0].HasRule, groups[1].HasRule), (false, true));
        Check("토요일과 일요일", (groups[1].IsSunday, groups[1].IsSaturday), (true, false));
        var kept = groups[1];
        UpcomingDay.Sync(groups, [c, far], today);
        Check("앞날이 빠지면 다음 날이 맨 위", (groups.Count, ReferenceEquals(groups[0], kept), kept.HasRule, kept.MonthText), (2, true, false, "1월"));
        UpcomingDay.Sync(groups, [b, a, c], today);
        Check("차례가 바뀌면 자리만 옮김", (string.Concat(groups[0].Rows.Select(r => r.Title)), ReferenceEquals(groups[1], kept)), ("나가", true));
        UpcomingDay.Sync(groups, [], today);
        Check("다 비면 묶음도 없음", groups.Count, 0);
    }
}

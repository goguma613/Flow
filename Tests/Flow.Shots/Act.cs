using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Flow.Models;
using Flow.Services;
using Flow.ViewModels;
using Flow.Views;

namespace Flow;

/// <summary>
/// 오늘 화면을 진짜 마우스 · 키보드 입력으로 눌러 본다. 그림만 봐서는 단추가 되는지 모른다.
/// 쓰는 법: dotnet run --project Tests/Flow.Shots -- 나올폴더 act
/// </summary>
internal static partial class Act
{
    private static int _bad;
    private static int _seeded;
    private static MainWindow _window = null!;
    private static MainViewModel _vm = null!;

    public static int Run(string data, string outDir)
    {
        Seed.Write(data);
        using (_vm = new MainViewModel())
        {
            ((App)Application.Current!).FollowPaper(_vm);
            _vm.SetPaperModeCommand.Execute(Environment.GetEnvironmentVariable("FLOW_SHOTS_DARK") == "1" ? "2" : "1");
            _window = new MainWindow { DataContext = _vm };
            _window.Show();
            Program.Zoom(_window);
            Settle();

            Check("처음 크기", (_window.Width, _window.Height), (340.0, 710.0));
            Finish(outDir);
            Undo();
            Hover(outDir);
            LongTitle();
            Rename();
            Tabs();
            Strap();
            Add();
            Memo();
            Praise(outDir);
            _window.Close();
        }

        SavedWhileLingering(data);
        return Result();
    }

    private static int Result()
    {
        Console.WriteLine(_bad == 0 ? "눌러 보기: 모두 됨" : $"눌러 보기: {_bad}개 안 됨");
        return _bad == 0 ? 0 : 1;
    }

    // ── 끝내기 ──

    private static void Finish(string outDir)
    {
        var names = new[] { "스트레칭 10분", "카드값 정산", "책상 정리" };
        var before = Tops();
        var left = _vm.LeftCount;
        foreach (var name in names) { Wait(0.5); ClickRing(name); }
        var last = System.Diagnostics.Stopwatch.StartNew();

        if (!Tops().SequenceEqual(before)) Console.WriteLine($"        {string.Join(" ", before)}\n        {string.Join(" ", Tops())}");
        Check("세 개를 끝내는 동안 줄이 안 움직임", Tops().SequenceEqual(before), true);
        Check("끝낸 줄에 되돌리기", names.All(n => UndoOf(n).IsEffectivelyVisible), true);
        Check("남은 개수가 바로 줄어듦", _vm.LeftCount, left - 3);
        Program.Save(_window, "E-끝내는중");

        // 첫째를 끝낸 지 3초가 넘었지만 마지막부터는 아직이다.
        Wait(Math.Max(0, 2.2 - last.Elapsed.TotalSeconds));
        Check("마지막부터 3초 전에는 그대로", Tops().SequenceEqual(before), true);
        ClickRing("카드값 정산");
        Check("다시 누르면 취소", (Row("카드값 정산").IsDone, _vm.LeftCount), (false, left - 2));
        Check("취소해도 줄은 그대로", Tops().SequenceEqual(before), true);
        Wait(2);
        Check("마우스가 목록 위에 있으면 접지 않음", (Has("스트레칭 10분"), Tops().SequenceEqual(before)), (true, true));
        ClickAt(UndoOf("책상 정리"));
        Check("그래서 되돌리기가 제자리에서 눌림", (Row("책상 정리").IsDone, _vm.TodayTasks.Count(t => t.IsDone)), (false, 0));
        ClickRing("책상 정리");
        Leave();
        Wait(3.4);
        Check("마우스가 떠나면 한꺼번에 접힘", (Has("스트레칭 10분"), Has("책상 정리"), Has("카드값 정산")), (false, false, true));
        Check("루틴도 끝낸 일에", _vm.CompletedHeader, "끝낸 일 3개");
    }

    private static void Undo()
    {
        ClickText("끝낸 일 3개");
        Check("끝낸 일이 펼쳐짐", Has("스트레칭 10분"), true);
        ClickRing("스트레칭 10분");
        Check("루틴을 되돌리면 오늘로", _vm.TodayRoutines.Any(r => r.Title == "스트레칭 10분" && !r.IsDone), true);
        ClickRing("책상 정리");
        Check("할 일을 되돌리면 오늘로", _vm.TodayTasks.Any(r => r.Title == "책상 정리" && !r.IsDone), true);
        ClickText("끝낸 일 1개");
        Check("다시 접힘", _vm.ShowCompleted, false);

        ClickText("예정 4개");
        Check("예정이 펼쳐짐", Has("치과"), true);
        Wait(0.2);
        Check("펼친 것이 화면에 보임", OnScreen(Line("치과")), true);
        Program.Save(_window, "E-예정펼침");
        ClickRing("치과");
        Check("예정도 끝나고 제자리에 머묾", (Has("치과"), Row("치과").IsDone), (true, true));
        Leave();
        Wait(3.4);
        Check("예정에서 끝낸 것이 접힘", (Has("치과"), _vm.UpcomingHeader), (false, "예정 3개"));
        ClickText("예정 3개");
    }

    // ── 마우스를 올렸을 때 ──

    private static void Hover(string outDir)
    {
        var line = Line("카드값 정산");
        MoveTo(line, 0.5);
        var actions = line.GetVisualDescendants().OfType<Border>().First(b => b.Classes.Contains("actions"));
        Wait(0.2);
        Check("마우스를 올리면 단추가 보임", actions.Opacity, 1.0);
        Program.Save(_window, "E-올림");

        Click(actions.GetVisualDescendants().OfType<Button>().First());
        var menu = line.GetVisualDescendants().OfType<Button>().First(b => b.ContextMenu is not null).ContextMenu!;
        Check("⋯ 가 메뉴를 연다", menu.IsOpen, true);
        Check("⋯ 를 눌러도 끝나지 않음", Row("카드값 정산").IsDone, false);
        Check("할 일 메뉴", MenuText(menu), "이름 바꾸기 / 중요도 / 루틴으로 옮기기 / 메모 연결 / - / 삭제");
        Program.Save(TopLevel.GetTopLevel(menu)!, "E-메뉴");
        menu.Close();
        Settle();

        var routine = Line("메일 확인").GetVisualDescendants().OfType<Button>().First(b => b.ContextMenu is not null);
        routine.ContextMenu!.Open(routine);
        Settle();
        Check("루틴 메뉴", MenuText(routine.ContextMenu), "이름 바꾸기 / 반복 바꾸기 / 할 일로 옮기기 / 메모 연결 / - / 삭제");
        routine.ContextMenu.Close();
        Settle();

        MoveTo(Line("책상 정리"), 0.5);
        Click(Line("책상 정리").GetVisualDescendants().OfType<Border>().First(b => b.Classes.Contains("actions"))
            .GetVisualDescendants().OfType<Button>().Last());
        Row("약 먹기").DeleteCommand.Execute(null);
        Check("바로 또 누른 것은 안 지움", Has("약 먹기"), true);
        Check("휴지통이 지운다", (Has("책상 정리"), _vm.DeletedText), (false, "지웠어요 · 책상 정리"));
        Program.Save(_window, "E-지웠음");
        Click(_window.GetVisualDescendants().OfType<Button>().First(b => b.Classes.Contains("undodelete")));
        Check("지운 것을 되돌림", (Has("책상 정리"), _vm.HasDeleted), (true, false));

        var task = (TaskRow)Row("책상 정리");
        task.SetPriorityCommand.Execute(Flow.Models.Priority.High);
        Settle();
        Check("중요도를 골라 바꿈", (Row("책상 정리").IsHigh, _vm.TodayTasks.Count(t => t.Title == "책상 정리")), (true, 1));
        Row("책상 정리").DeleteCommand.Execute(null);
        Settle();
    }

    /// <summary>긴 제목이 단추를 덮으면 글이 겹쳐 보이고 눌리지도 않는다.</summary>
    private static void LongTitle()
    {
        const string title = "사무실 프린터 토너를 주문하고 영수증을 경리 담당자에게 보내기";
        bool Reachable(string name)
        {
            MoveTo(Line(title), 0.5);
            return Line(title).GetVisualDescendants().OfType<Border>().First(b => b.Classes.Contains(name)).GetVisualDescendants().OfType<Button>()
                .Where(b => b.IsEffectivelyVisible).All(b => _window.InputHitTest(b.TranslatePoint(new Point(b.Bounds.Width / 2, b.Bounds.Height / 2), _window)!.Value)
                    is Visual hit && (hit == b || b.IsVisualAncestorOf(hit)));
        }
        Check("긴 제목 위에서도 단추가 눌림", Reachable("actions"), true);
        ClickRing(title);
        Check("끝낸 긴 제목 위에서도", Reachable("undo"), true);
        Program.Save(_window, "E-긴제목");
        ClickRing(title);
    }

    private static void Rename()
    {
        ClickRing("스트레칭 10분");
        var row = Row("카드값 정산");
        row.BeginRenameCommand.Execute(null);
        Settle();
        var box = Line("카드값 정산").GetVisualDescendants().OfType<TextBox>().First();
        Check("이름 칸에 커서", box.IsFocused, true);
        _window.KeyTextInput("카드값 내기");
        Leave();
        Wait(3.4);
        Check("새 줄의 제목 크기", Line("카드값 내기").GetVisualDescendants().OfType<TextBlock>().First(t => t.Classes.Contains("title")).FontSize, 15.0);
        Check("고치는 동안 다른 줄이 접혀도 칸이 남음", (Has("스트레칭 10분"), box.IsEffectivelyVisible, box.IsFocused), (false, true, true));
        Key(Avalonia.Input.Key.Enter);
        Check("Enter 로 확정", (Has("카드값 내기"), row.IsEditing), (true, false));
        row.BeginRenameCommand.Execute(null);
        Settle();
        _window.KeyTextInput("엉뚱한 이름");
        Key(Avalonia.Input.Key.Escape);
        Check("Esc 로 취소", (Has("카드값 내기"), row.IsEditing), (true, false));

        // 끝낸 일에 있는 루틴의 이름을 고치는 중에 다른 줄이 접힌다.
        _vm.ShowCompleted = true;
        Settle();
        ClickRing("메일 확인");
        Row("스트레칭 10분").BeginRenameCommand.Execute(null);
        Settle();
        var doneBox = Line("스트레칭 10분").GetVisualDescendants().OfType<TextBox>().First();
        _window.KeyTextInput("스트레");
        Leave();
        Wait(3.4);
        Check("끝낸 일을 고치는 동안에도 칸이 남음", (doneBox.IsEffectivelyVisible, doneBox.IsFocused), (true, true));
        Key(Avalonia.Input.Key.Escape);
        Wait(3.4);
        Check("다 고치면 접힘", _vm.TodayRoutines.Any(r => r.Title == "메일 확인"), false);
        _vm.ShowCompleted = false;
        Settle();

        var line = Line("카드값 내기").GetVisualDescendants().OfType<Button>().First();
        var below = Tops();
        line.Focus(NavigationMethod.Tab);
        Settle();
        Check("Tab 으로 온 줄에 테두리", line.GetVisualDescendants().OfType<Border>().First().BorderThickness, new Thickness(1));
        Check("테두리가 줄을 밀지 않음", Tops().SequenceEqual(below), true);
        _window.Focus();
    }

    // ── 탭 · 철심 띠 · 입력칸 ──

    private static void Tabs()
    {
        var names = new[] { "오늘", "루틴", "예정", "메모" };
        for (var i = 3; i >= 0; i--)
        {
            Click(_window.GetVisualDescendants().OfType<Button>().First(b => b.Classes.Contains("tab") && Equals(b.Content, names[i])));
            Check($"{names[i]} 탭", _vm.SelectedTab, i);
        }
        var keys = new[] { Avalonia.Input.Key.D1, Avalonia.Input.Key.D2, Avalonia.Input.Key.D3, Avalonia.Input.Key.D4 };
        foreach (var i in new[] { 1, 2, 3, 0 })
        {
            Key(keys[i], RawInputModifiers.Control);
            Check($"Ctrl+{i + 1}", _vm.SelectedTab, i);
        }
        Key(Avalonia.Input.Key.C, RawInputModifiers.Control | RawInputModifiers.Shift);
        Check("Ctrl+Shift+C 로 컴팩트", _vm.IsCompact, true);
        var narrow = Lines().First(l => l.DataContext is TaskRow { IsDone: false, HasMemo: false });
        var title = ((RowBase)narrow.DataContext!).Title;
        narrow.BringIntoView();
        Settle();
        var trash = narrow.TranslatePoint(new Point(narrow.Bounds.Width - 22, narrow.Bounds.Height / 2), _window)!.Value;
        _window.MouseMove(trash);
        Settle();
        Check("컴팩트에서는 올려도 오른쪽 글이 남음", narrow.GetVisualDescendants().OfType<Panel>().First(p => p.Classes.Contains("right")).Opacity, 1.0);
        _window.MouseDown(trash, MouseButton.Left);
        _window.MouseUp(trash, MouseButton.Left);
        Settle();
        Check("컴팩트에서 줄 오른쪽을 눌러도 지워지지 않고 끝남", (Has(title), Has(title) && Row(title).IsDone), (true, true));
        var done = narrow.TranslatePoint(new Point(narrow.Bounds.Width - 70, narrow.Bounds.Height / 2), _window)!.Value;
        _window.MouseMove(done);
        Settle();
        _window.MouseDown(done, MouseButton.Left);
        _window.MouseUp(done, MouseButton.Left);
        Settle();
        Check("컴팩트에서 끝낸 줄에도 휴지통이 없음", (Has(title), Has(title) && Row(title).IsDone), (true, false));
        Key(Avalonia.Input.Key.C, RawInputModifiers.Control | RawInputModifiers.Shift);
        Check("다시 누르면 보통", _vm.IsCompact, false);
    }

    private static void Strap()
    {
        Button Icon(int index) => _window.FindControl<Border>("Strap")!.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("strapicon")).ElementAt(index);

        var pinned = _vm.AlwaysOnTop;
        Click(Icon(0));
        Check("고정", _vm.AlwaysOnTop, !pinned);
        Click(Icon(0));
        Click(Icon(1));
        Check("사용법", _vm.IsHelpOpen, true);
        Key(Avalonia.Input.Key.Escape);
        Check("Esc 로 닫힘", _vm.IsHelpOpen, false);
        Click(Icon(2));
        Check("설정", _vm.IsSettingsOpen, true);
        Key(Avalonia.Input.Key.Escape);
        Click(Icon(3));
        Check("숨기기", _window.IsVisible, false);
        _window.SummonToFront();
        Settle();
        Check("다시 부르기", _window.IsVisible, true);
        Check("종료 단추가 있음", ToolTip.GetTip(Icon(4)), (object)"종료");
    }

    private static void Add()
    {
        var box = _window.FindControl<TextBox>("QuickAddBox")!;
        Click(box);
        _window.KeyTextInput("내일 오후 3시 거래처 미팅 !1");
        Settle();
        var tomorrow = RowWords.Weekday(_vm.Today.AddDays(1));
        Check("미리보기", (_vm.PreviewMain, _vm.PreviewSub), ($"내일 {tomorrow}에 넣을게요", "15시에 알려 드려요 · 중요도 높음"));
        var upcoming = _vm.UpcomingTasks.Count;
        Key(Avalonia.Input.Key.Enter);
        Check("Enter 로 넣기", (_vm.UpcomingTasks.Count, _vm.QuickAddText, _vm.HasPreview), (upcoming + 1, "", false));
        Check("넣었다는 말", _vm.StatusText, $"내일 {tomorrow}에 넣었어요");
        _window.KeyTextInput("매주 월요일 회의");
        Settle();
        Check("루틴 미리보기", _vm.PreviewMain, "매주 월 루틴으로 넣을게요");
        _vm.QuickAddText = "";
        Settle();
    }

    private static void Memo()
    {
        Guid? opened = null;
        void Listen(Guid? id, bool write) => opened = id;
        _vm.MemoOpenRequested += Listen;
        Click(Line("김대표님께 전화").GetVisualDescendants().OfType<Button>().First(b => b.Classes.Contains("memolink")));
        Check("메모 아이콘이 메모를 연다", opened, Row("김대표님께 전화").MemoId);
        Check("메모를 열어도 끝나지 않음", Row("김대표님께 전화").IsDone, false);
        _vm.MemoOpenRequested -= Listen;
    }

    private static void Praise(string outDir)
    {
        foreach (var title in _vm.TodayRoutines.Cast<RowBase>().Concat(_vm.TodayTasks).Where(r => !r.IsDone).Select(r => r.Title).ToList())
            ClickRing(title);
        Check("다 했다는 말은 바로", (_vm.LeftWord, _vm.AllDone), ("오늘 할 일을 다 했어요", false));
        Wait(3.4);
        Check("접힌 뒤 도장", (_vm.AllDone, _vm.ShowPraise), (true, true));
        Program.Save(_window, "E-다했음");
    }

    /// <summary>머무는 3초 안에 앱이 꺼져도 끝낸 것은 남는다.</summary>
    private static void SavedWhileLingering(string data)
    {
        Seed.Write(data);
        int seeded;
        using (_vm = new MainViewModel())
        {
            _window = new MainWindow { DataContext = _vm };
            _window.Show();
            Settle();
            ClickRing("카드값 정산");

            // 반복 규칙은 따로 파일에 있다. 되돌릴 수 있는 동안에는 남고, 끄면 지워져야 한다.
            var rules = Path.Combine(data, "repeats");
            int Files() => Directory.Exists(rules) ? Directory.GetFiles(rules).Length : 0;
            _seeded = Files();
            _vm.QuickAddText = "매월 25일 카드 명세서";
            _vm.QuickAddCommand.Execute(null);
            _vm.FlushNow();
            RoutineRow? Monthly() => _vm.AllRoutines.FirstOrDefault(r => r.Title.Contains("명세서"));
            Check("매월 루틴", (Monthly()?.RepeatText, Files()), ("매월 25일", _seeded + 1));
            Monthly()!.DeleteCommand.Execute(null);
            Wait(1.5);
            Check("지워도 규칙은 잠깐 남음", (Monthly() is null, Files()), (true, _seeded + 1));
            _vm.RestoreDeletedCommand.Execute(null);
            _vm.FlushNow();
            Check("되돌리면 반복도 그대로", (Monthly()?.RepeatText, Files()), ("매월 25일", _seeded + 1));
            Monthly()!.DeleteCommand.Execute(null);
            _window.Close();
        }
        Check("끄면 규칙도 지워짐", Directory.GetFiles(Path.Combine(data, "repeats")).Length, _seeded);
        var saved = JsonSerializer.Deserialize(File.ReadAllText(Path.Combine(data, "data.json")), AppJsonContext.Default.AppData)!;
        Check("머무는 동안 꺼도 저장됨", saved.Tasks.First(t => t.Title == "카드값 정산").Done, true);
    }

    // ── 도구 ──

    private static IEnumerable<RowView> Lines() => _window.GetVisualDescendants().OfType<RowView>().Where(l => l.IsEffectivelyVisible);
    private static bool Has(string title) => Lines().Any(l => l.DataContext is RowBase r && r.Title == title);
    private static RowView Line(string title) => Lines().First(l => l.DataContext is RowBase r && r.Title == title);
    private static RowBase Row(string title) => (RowBase)Line(title).DataContext!;

    /// <summary>첫 줄을 기준으로 잰 줄들의 자리. 목록을 굴린 것은 움직인 것으로 치지 않는다.</summary>
    private static List<double> Tops()
    {
        var tops = Lines().Select(l => l.TranslatePoint(default, _window)!.Value.Y).ToList();
        return tops.Select(t => Math.Round(t - tops[0], 1)).ToList();
    }

    private static TextBlock UndoOf(string title) => Line(title).GetVisualDescendants().OfType<TextBlock>().First(t => t.Classes.Contains("undo"));

    private static bool OnScreen(Control control)
    {
        var list = _window.FindControl<ScrollViewer>("ListArea")!;
        var top = control.TranslatePoint(default, list)!.Value.Y;
        return top >= 0 && top + control.Bounds.Height <= list.Bounds.Height + 0.5;
    }

    /// <summary>마우스를 목록 밖(날짜 위)으로 치운다.</summary>
    private static void Leave()
    {
        _window.MouseMove(new Point(170, 60));
        Settle();
    }

    private static void ClickRing(string title)
    {
        var line = Line(title);
        line.BringIntoView();
        Settle();
        ClickAt(line.GetVisualDescendants().OfType<Panel>().First(p => p.Classes.Contains("mark")));
    }

    private static void ClickText(string text)
        => Click(_window.GetVisualDescendants().OfType<Button>().First(b => b.Classes.Contains("fold")
            && b.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == text)));

    private static void Click(Control control)
    {
        control.BringIntoView();
        Settle();
        ClickAt(control);
    }

    private static void ClickAt(Control control)
    {
        var at = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), _window)!.Value;
        var hit = _window.InputHitTest(at) as Visual;
        if (hit is null || (hit != control && !control.IsVisualAncestorOf(hit) && !hit.IsVisualAncestorOf(control)))
            Console.WriteLine($"        가려짐: {at} 에 {hit} ({control})");
        _window.MouseMove(at);
        Settle();
        _window.MouseDown(at, MouseButton.Left);
        _window.MouseUp(at, MouseButton.Left);
        Settle();
    }

    private static void MoveTo(Control control, double x)
    {
        control.BringIntoView();
        Settle();
        _window.MouseMove(control.TranslatePoint(new Point(control.Bounds.Width * x, control.Bounds.Height / 2), _window)!.Value);
        Settle();
    }

    private static void Key(Key key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        _window.KeyPress(key, modifiers, PhysicalKey.None, null);
        _window.KeyRelease(key, modifiers, PhysicalKey.None, null);
        Settle();
    }

    private static string MenuText(ContextMenu menu) => string.Join(" / ", menu.Items.OfType<Control>().Where(i => i.IsVisible)
        .Select(i => i is MenuItem item ? item.Header?.ToString() : "-"));

    private static void Settle()
    {
        for (var i = 0; i < 3; i++)
        {
            Dispatcher.UIThread.RunJobs();
            _window.UpdateLayout();   // 바쁠 때는 그리기가 밀려 자리가 옛것이다
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        }
    }

    /// <summary>진짜 메시지 고리를 돌린다. RunJobs 만 부르면 시계(DispatcherTimer)가 제때 안 울린다.</summary>
    private static void Wait(double seconds)
    {
        var frame = new DispatcherFrame();
        using var stop = new Timer(_ => Dispatcher.UIThread.Post(() => frame.Continue = false), null, (int)(seconds * 1000), Timeout.Infinite);
        Dispatcher.UIThread.PushFrame(frame);
        Settle();
    }

    private static void Check<T>(string name, T actual, T expected)
    {
        var ok = EqualityComparer<T>.Default.Equals(actual, expected);
        if (!ok) _bad++;
        Console.WriteLine(ok ? $"   OK   {name}" : $"  안 됨  {name}: {actual} (바라던 것 {expected})");
    }
}

using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using Flow.Services;
using Flow.ViewModels;
using Flow.Views;

namespace Flow;

/// <summary>절차 펼치기를 눌러 본다. 체크가 메모 파일에 들어가는지까지 본다.</summary>
internal static partial class Act
{
    private const string Deploy = "AK넷 정책서 배포";

    public static int RunSteps(string data)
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

            StepsFolded();
            // 10초마다 훑는 시계가 시험보다 먼저 바뀐 것을 읽으면 그때그때 결과가 달라진다. 훑기는 손으로 부른다.
            ((Avalonia.Threading.DispatcherTimer)typeof(MainViewModel).GetField("_memoScanTimer", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(_vm)!).Stop();
            StepsOpen();
            StepsDaily();
            StepsWithMemoWindow();
            StepsCannotWrite();
            _window.Close();
        }
        StepsLooks(data);
        return Result();
    }

    /// <summary>밀린 줄 · 알림이 온 줄 · 긴 단계 · 들여쓴 단계 · 좁은 창을 그림으로 본다.</summary>
    private static void StepsLooks(string data)
    {
        foreach (var sub in Directory.GetDirectories(data)) Directory.Delete(sub, recursive: true);
        Seed.Write(data, (seed, today) =>
        {
            var memo = new MemoStore(data, () => true, () => DateTime.Now).Create(
                "월말 정산 절차\n\n- [x] 카드사 세 곳에서 이번 달 이용 내역을 엑셀로 내려받아 폴더에 넣기\n  - [x] 신한\n  - [ ] 현대\n- [ ] 영수증이 없는 결제는 담당자에게 물어보고 비고 칸에 적기\n    - [ ] 답이 없으면 전화\n- [ ] 보내기")!;
            seed.Routines.Clear();
            seed.Tasks.RemoveAll(t => t.Title.StartsWith("사무실"));
            var late = seed.Tasks.First(t => t.Title == "카드값 정산");
            late.MemoId = memo.Doc.Id;
            seed.Tasks.First(t => t.Title == "약 먹기").MemoId = memo.Doc.Id;
        });
        using (_vm = new MainViewModel())
        {
            ((App)Application.Current!).FollowPaper(_vm);
            _vm.SetPaperModeCommand.Execute(Environment.GetEnvironmentVariable("FLOW_SHOTS_DARK") == "1" ? "2" : "1");
            typeof(MainViewModel).GetMethod("FireDueReminders", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(_vm, [DateTime.Now]);
            _window = new MainWindow { DataContext = _vm };
            _window.Show();
            Program.Zoom(_window);
            Settle();
            Program.Save(_window, "F-접힘");
            ClickTitle("카드값 정산");
            ClickTitle("약 먹기");
            Leave();
            Program.Save(_window, "F-펼침");
            _window.Width = _window.MinWidth;
            Settle();
            Program.Save(_window, "F-좁음");
            _window.Close();
        }
    }

    private static void StepsFolded()
    {
        Check("몇 개 했는지", Row(Deploy).StepsText, "2/4");
        Check("접힌 줄에는 다음 단계 하나", Shown(Deploy), "최고값에서 2만원 빼기");
        Check("단계가 없는 메모는 아이콘", (Row("김대표님께 전화").HasSteps, Row("김대표님께 전화").ShowMemoIcon), (false, true));

        var tops = Tops();
        ClickStep(Deploy, "최고값에서 2만원 빼기");
        Check("체크하면 메모에 들어감", (Mark(Deploy, "최고값에서 2만원 빼기"), Row(Deploy).StepsText), ('x', "3/4"));
        Check("할 일은 끝나지 않음", Row(Deploy).IsDone, false);
        Check("잠깐은 체크된 모습으로 머묾", Shown(Deploy), "최고값에서 2만원 빼기✓");
        Program.Save(_window, "E-단계체크");
        ClickStep(Deploy, "최고값에서 2만원 빼기");
        Check("바로 다시 누르면 풀림", (Mark(Deploy, "최고값에서 2만원 빼기"), Row(Deploy).StepsText), (' ', "2/4"));
        ClickStep(Deploy, "최고값에서 2만원 빼기");
        Wait(1.5);
        Check("다음 단계로 바뀜", Shown(Deploy), "단체방에 올리기");
        Check("그동안 줄이 안 움직임", Tops().SequenceEqual(tops), true);

        ClickStep(Deploy, "단체방에 올리기");
        Wait(1.6);
        Check("마지막 단계는 마우스가 있는 동안 남음", (Shown(Deploy), Tops().SequenceEqual(tops)), ("단체방에 올리기✓", true));
        Leave();
        Wait(0.8);
        Check("다 하면 사라짐", (Shown(Deploy), Row(Deploy).StepsText, Row(Deploy).IsDone), ("", "4/4", false));
    }

    private static void StepsOpen()
    {
        ClickTitle(Deploy);
        Check("제목을 누르면 펼쳐지고 끝나지 않음", (Row(Deploy).IsStepsOpen, Row(Deploy).IsDone), (true, false));
        Check("모든 단계가 메모 순서로", Shown(Deploy), "원본 엑셀 받기✓|지난달 파일과 견주기✓|최고값에서 2만원 빼기✓|단체방에 올리기✓");
        ClickStep(Deploy, "단체방에 올리기");
        Check("펼친 채 풀기", (Mark(Deploy, "단체방에 올리기"), Row(Deploy).StepsText), (' ', "3/4"));
        Check("할 일에는 매일 스위치가 없음", Row(Deploy).ShowDailySwitch, false);
        Program.Save(_window, "E-펼침");

        // 메모가 바깥에서 바뀌어 줄이 밀렸다.
        var file = FileOf(Deploy);
        File.WriteAllText(file, File.ReadAllText(file).Replace("## 준비", "새로 끼운 줄\n\n## 준비"));
        var rows = Row(Deploy).Steps.ToList();
        _vm.Memos.Scan();
        _vm.RefreshMemoList();
        Check("바깥에서 바뀌어도 단계 줄은 그대로", Row(Deploy).Steps.SequenceEqual(rows), true);
        File.WriteAllText(file, File.ReadAllText(file).Replace("새로 끼운 줄", "새로 끼운 줄\n또 한 줄"));
        ClickStep(Deploy, "단체방에 올리기");
        Check("줄이 밀려도 맞는 단계에", (Mark(Deploy, "단체방에 올리기"), Row(Deploy).StepsText), ('x', "4/4"));
        File.WriteAllText(file, File.ReadAllText(file).Replace("단체방에 올리기", "카페에 올리기"));
        ClickStep(Deploy, "단체방에 올리기");
        Check("글이 바뀌었으면 쓰지 않고 다시 읽음", (Mark(Deploy, "카페에 올리기"), _vm.StatusText), ('x', "메모가 그새 바뀌어 다시 읽었어요"));
        Check("바뀐 글로 보임", Shown(Deploy).Contains("카페에 올리기✓"), true);

        ClickRing(Deploy);
        Check("동그라미는 끝내기", (Row(Deploy).IsDone, Mark(Deploy, "카페에 올리기")), (true, 'x'));
        ClickTitle(Deploy);
        Check("끝낸 줄은 제목을 눌러도 되돌리기", (Row(Deploy).IsDone, Row(Deploy).IsStepsOpen), (false, true));

        // 동그라미 자리는 줄 높이 전체, 너비 32 이상.
        var mark = Line(Deploy).GetVisualDescendants().OfType<Button>().First(b => b.Classes.Contains("ringhit"));
        var line = Line(Deploy).GetVisualDescendants().OfType<Button>().First();
        Check("동그라미를 누르는 자리", (mark.Bounds.Width >= 32, Math.Abs(mark.Bounds.Height - line.Bounds.Height) <= 1), (true, true));

        _vm.SelectTabCommand.Execute("1");
        _vm.SelectTabCommand.Execute("0");
        Settle();
        Check("탭을 다녀와도 펼쳐져 있음", Row(Deploy).IsStepsOpen, true);
        ClickTitle(Deploy);
        Check("다시 누르면 접힘", (Row(Deploy).IsStepsOpen, Shown(Deploy)), (false, ""));

        _vm.CompactMode = true;
        Settle();
        Check("컴팩트에서는 보통 줄", (Row(Deploy).HasSteps, Row(Deploy).ShowMemoIcon), (false, true));
        _vm.CompactMode = false;
        Settle();
        Check("돌아오면 단계도", Row(Deploy).HasSteps, true);
    }

    private static void StepsDaily()
    {
        const string run = "저녁 운동";
        ClickTitle(run);
        Check("루틴에는 매일 스위치", (Row(run).ShowDailySwitch, Row(run).IsMemoDaily), (true, false));
        Program.Save(_window, "E-펼침-루틴");
        var toggle = Line(run).GetVisualDescendants().OfType<ToggleButton>().First();
        Click(toggle);
        Check("켜면 메모의 매일 초기화가 켜짐", (DailyOf(run), toggle.IsChecked, Row(run).ShowDailySwitch), (true, (bool?)true, true));
        Click(toggle);
        Check("잘못 켰으면 바로 끔", (DailyOf(run), toggle.IsChecked), (false, (bool?)false));
        Click(toggle);
        ClickStep(run, "무릎 풀기");
        Check("매일 초기화 메모도 체크됨", (Mark(run, "무릎 풀기"), DailyOf(run), Row(run).IsMemoDaily), ('x', true, true));
        ClickTitle(run);
        ClickTitle(run);
        Check("켜진 뒤 다시 펼치면 스위치가 없음", Row(run).ShowDailySwitch, false);
        ClickTitle(run);
    }

    private static void StepsWithMemoWindow()
    {
        const string run = "저녁 운동";
        ClickTitle(run);
        Click(Line(run).GetVisualDescendants().OfType<Button>().First(b => b.Classes.Contains("memo")));
        var window = (MemoWindow)typeof(MainWindow).GetField("_memoWindow", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(_window)!;
        var editor = (MemoEditorViewModel)window.DataContext!;
        Settle();
        Check("메모 열기", (window.IsVisible, editor.OpenMemoId, Row(run).IsDone), (true, Row(run).MemoId, false));

        ClickStep(run, "걷기 30분");
        Check("읽기로 열린 채 체크하면 창에도", (Mark(run, "걷기 30분"), Row(run).StepsText,
            editor.ReadLines.Any(l => l.Text == "걷기 30분" && l.Checked)), ('x', "2/3", true));

        editor.ToggleEdit();
        Settle();
        ClickStep(run, "물 마시기");
        Check("고치는 중이면 쓰지 않음", (Mark(run, "물 마시기"), Row(run).StepsText, Shown(run)),
            (' ', "2/3", "무릎 풀기✓|걷기 30분✓|물 마시기"));
        Check("까닭을 말함", _vm.StatusText, "메모를 고치는 중이에요 · 다 고친 뒤 체크해 주세요");
        Program.Save(_window, "E-고치는중");
        window.Close();
        Settle();
        ClickStep(run, "물 마시기");
        Check("창을 닫으면 됨", (Mark(run, "물 마시기"), Row(run).StepsText), ('x', "3/3"));
    }

    private static void StepsCannotWrite()
    {
        const string run = "저녁 운동";
        var store = typeof(MainViewModel).GetField("_store", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(_vm)!;
        var waiting = store.GetType().GetProperty("WaitingForFolder")!;
        waiting.SetValue(store, true);
        ClickStep(run, "물 마시기");
        Check("저장 폴더가 없으면 체크가 그대로", (Mark(run, "물 마시기"), Row(run).StepsText), ('x', "3/3"));
        Check("폴더 까닭을 말함", _vm.StatusText, "저장 폴더를 기다리는 중이라 체크하지 못했어요");
        waiting.SetValue(store, false);
    }

    /// <summary>지금 보이는 단계들. 체크된 것은 ✓ 를 붙인다.</summary>
    private static string Shown(string title) => string.Join("|", Line(title).GetVisualDescendants().OfType<Button>()
        .Where(b => b.DataContext is StepRow && b.IsEffectivelyVisible).Select(b => (StepRow)b.DataContext!).Select(s => s.Text + (s.Done ? "✓" : "")));

    private static void ClickStep(string title, string step) => Click(Line(title).GetVisualDescendants().OfType<Button>()
        .First(b => b.DataContext is StepRow s && s.Text == step));

    /// <summary>제목 글 위를 누른다. 동그라미 자리와 겹치지 않는지도 함께 본다.</summary>
    private static void ClickTitle(string title)
    {
        var line = Line(title);
        line.BringIntoView();
        Settle();
        var text = line.GetVisualDescendants().OfType<TextBlock>().First(t => t.Classes.Contains("title"));
        var at = text.TranslatePoint(new Point(3, text.Bounds.Height / 2), _window)!.Value;
        _window.MouseMove(at);
        Settle();
        _window.MouseDown(at, MouseButton.Left);
        _window.MouseUp(at, MouseButton.Left);
        Settle();
    }

    private static string FileOf(string title) => _vm.Memos.Memos.First(m => m.Id == Row(title).MemoId).Path;
    private static bool DailyOf(string title) => _vm.Memos.Load(Row(title).MemoId!.Value)!.Doc.Daily;

    /// <summary>메모 파일에 적힌 그 단계의 체크 칸.</summary>
    private static char Mark(string title, string step) => File.ReadAllLines(FileOf(title)).First(l => l.EndsWith("] " + step))[^(step.Length + 3)];
}

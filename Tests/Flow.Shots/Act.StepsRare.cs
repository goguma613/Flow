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
using Flow.Models;
using Flow.Services;
using Flow.ViewModels;
using Flow.Views;

namespace Flow;

/// <summary>단계의 드문 경우. 코드 검토와 처음 써 본 사람이 찾은 것들이 다시 나오지 않는지 본다.</summary>
internal static partial class Act
{
    public static int RunStepsRare(string data)
    {
        const string run = "저녁 운동";

        Start(data);
        using (new FileStream(FileOf(Deploy), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            File.SetLastWriteTimeUtc(FileOf(Deploy), DateTime.UtcNow.AddSeconds(5));
            _vm.Memos.Scan();
            _vm.RefreshMemoList();
            _vm.QuickAddText = "새 할 일";
            _vm.QuickAddCommand.Execute(null);
            Settle();
            ClickTitle(Deploy);
            Check("메모가 잠긴 채 줄이 다시 만들어져도 제목은 펼치기", (Row(Deploy).IsDone, Row(Deploy).IsStepsOpen), (false, true));
            ClickStep(Deploy, "단체방에 올리기");
            Check("잠긴 메모는 못 썼다고 말함", (Row(Deploy).StepsText, _vm.StatusText), ("2/4", "메모 파일을 쓰지 못했어요 · 잠시 뒤 다시 눌러 주세요"));
        }
        Stop();

        Start(data, (seed, today) =>
        {
            var memo = new MemoStore(data, () => true, () => DateTime.Now).Create("하나\n\n- [x] 가\n- [ ] 나")!;
            seed.Routines.Clear();
            seed.Tasks.Clear();
            foreach (var (title, order) in new[] { ("위", 0), ("아래", 1), ("남의 일", 2) })
                seed.Tasks.Add(new TaskItem { Title = title, Order = order, Due = today, CreatedDate = today, MemoId = order < 2 ? memo.Doc.Id : null });
        });
        {
            var tops = Tops();
            ClickStep("아래", "나");
            Check("같은 메모의 다른 줄도 함께 머묾", (Tops().SequenceEqual(tops), Shown("위"), Shown("아래")), (true, "나✓", "나✓"));
            Leave();
            Wait(1.6);
            Check("함께 사라짐", (Shown("위"), Shown("아래"), Row("남의 일").IsDone), ("", "", false));
        }
        Stop();

        Start(data);
        {
            ClickTitle(run);
            var toggle = Line(run).GetVisualDescendants().OfType<ToggleButton>().First();
            Waiting(true);
            Click(toggle);
            Check("바꾸지 못한 스위치는 제자리로", (toggle.IsChecked, DailyOf(run), _vm.StatusText), ((bool?)false, false, "저장 폴더를 기다리는 중이라 바꾸지 못했어요"));
            Waiting(false);
            _vm.IsMemoDirty = _ => true;
            Click(toggle);
            Check("고치는 중이어도 제자리로", (toggle.IsChecked, DailyOf(run), _vm.StatusText), ((bool?)false, false, "메모를 고치는 중이에요 · 다 고친 뒤 바꿔 주세요"));
            _vm.IsMemoDirty = null;
            Click(toggle);
            Check("그 뒤에는 켜짐", (toggle.IsChecked, DailyOf(run)), ((bool?)true, true));

            var doc = _vm.Memos.Load(Row(run).MemoId!.Value)!.Doc;
            File.WriteAllText(FileOf(run), MemoFormat.Serialize(doc with { Daily = true, Reset = _vm.Today.AddDays(-1) }));
            _vm.Memos.Scan();
            _vm.RefreshMemoList();
            ClickStep(run, "무릎 풀기");
            Check("낮에 받아 온 매일 초기화 메모도 체크됨", (Mark(run, "무릎 풀기"), Row(run).StepsText), ('x', "1/3"));
        }
        Stop();

        Start(data);
        {
            var file = FileOf(Deploy);
            File.WriteAllText(file, File.ReadAllText(file).Replace("최고값에서 2만원 빼기", "확인").Replace("단체방에 올리기", "확인"));
            _vm.Memos.Scan();
            _vm.RefreshMemoList();
            Settle();
            ClickTitle(Deploy);
            File.WriteAllText(file, File.ReadAllText(file).Replace("## 배포", "끼움\n## 배포"));
            Click(Line(Deploy).GetVisualDescendants().OfType<Button>().Last(b => b.DataContext is StepRow));
            Check("글이 같은 단계 가운데 누른 것이 체크됨", string.Join("|", File.ReadAllLines(file).Where(l => l.EndsWith("확인"))), "- [ ] 확인|- [x] 확인");
        }
        Stop();

        Start(data);
        {
            var pins = string.Join("|", _vm.PinnedMemos.Select(p => p.Title));
            var button = Line(Deploy).GetVisualDescendants().OfType<Button>().First(b => b.DataContext is StepRow);
            button.Focus(NavigationMethod.Tab);
            Settle();
            Key(Avalonia.Input.Key.Space);
            Wait(1.6);
            var focused = _window.FocusManager!.GetFocusedElement() as Control;
            Check("키보드로 체크하면 다음 단계에 초점이 남음", (focused?.DataContext as StepRow)?.Text, "단체방에 올리기");
            Check("체크해도 메모 단추의 순서가 그대로", string.Join("|", _vm.PinnedMemos.Select(p => p.Title)), pins);

            _vm.LinkNewMemo(Row("책상 정리"));
            Settle();
            Check("새로 연결한 메모는 바로 쓰기로", (Editor().IsEditing, Editor().OpenMemoId), (true, Row("책상 정리").MemoId));
            Settle();
            var writer = MemoWindow().FocusManager!.GetFocusedElement() as TextBox;
            Check("글 칸에 커서", writer?.Name, "Writer");
            MemoWindow().KeyTextInput("- [ ] 서랍 비우기");
            Settle();
            MemoWindow().Close();
            Settle();
            Check("적은 것이 바로 단계로", (Row("책상 정리").StepsText, Shown("책상 정리")), ("0/1", "서랍 비우기"));
        }
        Stop();
        return Result();
    }

    private static void Start(string data, Action<AppData, DateOnly>? change = null)
    {
        foreach (var sub in Directory.GetDirectories(data)) Directory.Delete(sub, recursive: true);
        if (File.Exists(DeviceStore.FilePath)) File.Delete(DeviceStore.FilePath);
        Seed.Write(data, change);
        _vm = new MainViewModel();
        _window = new MainWindow { DataContext = _vm };
        _window.Show();
        Settle();
        StopScanning();
    }

    private static void Stop()
    {
        _window.Close();
        _vm.Dispose();
    }

    private static T Hidden<T>(object owner, string name)
        => (T)owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(owner)!;

    /// <summary>10초마다 훑는 시계가 시험보다 먼저 바뀐 것을 읽으면 그때그때 결과가 달라진다. 훑기는 손으로 부른다.</summary>
    private static void StopScanning() => Hidden<Avalonia.Threading.DispatcherTimer>(_vm, "_memoScanTimer").Stop();

    private static void Waiting(bool on)
    {
        var store = Hidden<object>(_vm, "_store");
        store.GetType().GetProperty("WaitingForFolder")!.SetValue(store, on);
    }

    private static MemoWindow MemoWindow() => Hidden<MemoWindow>(_window, "_memoWindow");
    private static MemoEditorViewModel Editor() => (MemoEditorViewModel)MemoWindow().DataContext!;
}

using System;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Flow.ViewModels;
using Flow.Views;

namespace Flow;

/// <summary>
/// 위젯을 켜 두고 한 줄씩 시키는 대로 누른다. 처음 보는 사람이 실제로 써 보게 할 때 쓴다.
/// click x y · right x y · move x y · wheel x y 칸 · type 글 · key 이름 · shot 이름 · quit
/// 메모 창이 열리면 그 창을, 닫히면 다시 위젯을 누른다. window 메모 · window 위젯 으로 바꿀 수도 있다.
/// 자리는 두 배로 찍힌 그림의 점이다.
/// </summary>
internal static class Play
{
    private const double Zoom = 2;

    public static int Run(string data)
    {
        Seed.Write(data);
        using var vm = new MainViewModel();
        ((App)Application.Current!).FollowPaper(vm);
        vm.SetPaperModeCommand.Execute("1");
        var window = new MainWindow { DataContext = vm };
        window.Show();
        window.SetRenderScaling(Zoom);

        var onMemo = false;
        Window? seen = null;
        while (true)
        {
            var read = Task.Run(Console.In.ReadLineAsync);
            var frame = new DispatcherFrame();
            read.ContinueWith(_ => Dispatcher.UIThread.Post(() => frame.Continue = false));
            Dispatcher.UIThread.PushFrame(frame);
            if (read.Result is not { } line || line == "quit") break;

            try
            {
                var memo = typeof(MainWindow).GetField("_memoWindow", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                    .GetValue(window) as Window;
                if (line.StartsWith("window "))
                {
                    onMemo = line.Trim() == "window 메모";
                    if (onMemo && memo is null) Console.WriteLine("모르는 말: 메모 창이 열려 있지 않음");
                    continue;
                }
                memo?.SetRenderScaling(Zoom);
                if (memo != seen) onMemo = memo is not null;
                seen = memo;
                Do(onMemo ? memo! : window, line.Trim());
            }
            catch (Exception error) { Console.WriteLine($"못 알아들음: {line} ({error.Message})"); }
        }

        window.Close();
        return 0;
    }

    private static void Do(Window window, string line)
    {
        var space = line.IndexOf(' ');
        var (verb, rest) = space < 0 ? (line, "") : (line[..space], line[(space + 1)..]);
        Point At(int index)
        {
            var n = rest.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            return new Point(double.Parse(n[index]) / Zoom, double.Parse(n[index + 1]) / Zoom);
        }

        switch (verb)
        {
            case "click" or "right":
                var button = verb == "click" ? MouseButton.Left : MouseButton.Right;
                window.MouseMove(At(0));
                Dispatcher.UIThread.RunJobs();
                window.MouseDown(At(0), button);
                window.MouseUp(At(0), button);
                break;
            case "move": window.MouseMove(At(0)); break;
            case "wheel": window.MouseWheel(At(0), new Vector(0, -double.Parse(rest.Split(' ')[2]))); break;
            case "type": window.KeyTextInput(rest); break;
            case "key":
                var key = Enum.Parse<Key>(rest);
                window.KeyPress(key, RawInputModifiers.None, PhysicalKey.None, null);
                window.KeyRelease(key, RawInputModifiers.None, PhysicalKey.None, null);
                break;
            case "shot":
                Program.Save(window, rest);
                Console.WriteLine($"다 찍음 {rest}");
                break;
            default: Console.WriteLine($"모르는 말: {verb}"); break;
        }
        Dispatcher.UIThread.RunJobs();
    }
}

using System;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Styling;
using Avalonia.Threading;
using Flow.Services;
using Flow.ViewModels;
using Flow.Views;

namespace Flow;

/// <summary>
/// 화면을 그림으로 찍는다.
/// 쓰는 법: dotnet run --project Tests/Flow.Shots -- 나올폴더 [light|dark|both]
/// </summary>
internal static class Program
{
    private static string _out = "";

    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Length == 0)
        {
            Console.WriteLine("쓰는 법: Flow.Shots 나올폴더 [light|dark|both]");
            return 1;
        }

        _out = Path.GetFullPath(args[0]);
        Directory.CreateDirectory(_out);
        var which = args.Length > 1 ? args[1] : "both";

        // 쓰는 사람의 폴더를 절대 열지 않도록 늘 새 임시 폴더로 갈아 끼운다. DataStore 를 만지기 전이라야 한다.
        var data = Directory.CreateTempSubdirectory("flow-shots-").FullName;
        Environment.SetEnvironmentVariable("FLOW_DATA_DIR", data);
        Environment.SetEnvironmentVariable("XDG_CONFIG_HOME", Directory.CreateTempSubdirectory("flow-shots-cfg-").FullName);

        BuildAvaloniaApp().SetupWithoutStarting();
        Seed.Write(data);

        foreach (var paper in new[] { "light", "dark" }.Where(p => which is "both" || which == p))
            Shoot(paper);

        Directory.Delete(data, recursive: true);
        return 0;
    }

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .UseSkia()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
        .WithInterFont();

    private static void Shoot(string paper)
    {
        Application.Current!.RequestedThemeVariant = paper == "dark" ? ThemeVariant.Dark : ThemeVariant.Light;

        using var vm = new MainViewModel();
        var window = new MainWindow { DataContext = vm };
        window.Show();

        void Snap(string name) => Save(window, $"{name}-{paper}");

        Snap("1-오늘");
        vm.ToggleCompletedCommand.Execute(null);
        vm.ToggleUpcomingOnTodayCommand.Execute(null);
        vm.QuickAddText = "내일 3시 미팅 !2";
        Snap("2-오늘-적는중");
        vm.QuickAddText = "";
        vm.ToggleCompletedCommand.Execute(null);
        vm.ToggleUpcomingOnTodayCommand.Execute(null);

        vm.SelectTabCommand.Execute("1"); Snap("3-루틴");
        vm.PickRepeatCommand.Execute(null); Snap("4-반복창");
        vm.CloseRepeatEditor();
        vm.SelectTabCommand.Execute("2"); Snap("5-예정");
        vm.SelectTabCommand.Execute("3"); Snap("6-메모탭");
        vm.SelectTabCommand.Execute("0");

        vm.ToggleSettingsCommand.Execute(null); Snap("7-설정");
        for (var group = 0; group < 4; group++)
        {
            vm.ToggleSettingsGroupCommand.Execute(group.ToString());
            Snap($"7-설정-{group}");
        }
        vm.ToggleSettingsCommand.Execute(null);
        vm.ToggleHelpCommand.Execute(null); Snap("8-사용법");
        vm.ToggleHelpCommand.Execute(null);

        vm.CompactMode = true;
        window.Height = 330;
        Snap("9-컴팩트");
        vm.CompactMode = false;

        var memo = new MemoWindow(vm);
        memo.OpenMemo(vm.MemoRows.First(r => r.Title.StartsWith("AK")).Id);
        memo.Show();
        Save(memo, $"A-메모창-{paper}");
        memo.Close();
        window.Close();
    }

    private static void Save(TopLevel window, string name)
    {
        // 배치와 움직임이 가라앉을 때까지 몇 번 돌린다. 색 전환이 0.13초라 그보다 넉넉히.
        for (var i = 0; i < 6; i++)
        {
            Dispatcher.UIThread.RunJobs();
            System.Threading.Thread.Sleep(40);
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        }

        using var frame = window.CaptureRenderedFrame();
        frame?.Save(Path.Combine(_out, name + ".png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
        Console.WriteLine(name);
    }
}

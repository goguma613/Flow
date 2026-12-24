using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Flow.Services;
using Flow.ViewModels;
using Flow.Views;

namespace Flow;

/// <summary>
/// 화면을 그림으로 찍는다.
/// 쓰는 법: dotnet run --project Tests/Flow.Shots -- 나올폴더 [light|dark|both|act|steps|rare|rest|sizes|play]
/// </summary>
internal static class Program
{
    private static string _out = "";

    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Length == 0)
        {
            Console.WriteLine("쓰는 법: Flow.Shots 나올폴더 [light|dark|both|act|steps|rare|rest|sizes|play]");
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

        if (which is "act" or "steps" or "rare" or "rest" or "sizes" or "play")
        {
            var code = which switch { "act" => Act.Run(data, _out), "steps" => Act.RunSteps(data), "rare" => Act.RunStepsRare(data), "rest" => Act.RunRest(data), "sizes" => Sizes.Run(data), _ => Play.Run(data) };
            Directory.Delete(data, recursive: true);
            return code;
        }

        foreach (var paper in new[] { "light", "dark" }.Where(p => which is "both" || which == p))
        {
            // 앞 종이에서 남긴 창 크기 · 울린 알림 · 메모를 지우고 같은 아침에서 다시 시작한다.
            foreach (var sub in Directory.GetDirectories(data)) Directory.Delete(sub, recursive: true);
            if (File.Exists(DeviceStore.FilePath)) File.Delete(DeviceStore.FilePath);
            Seed.Write(data);
            Shoot(paper);
        }

        Directory.Delete(data, recursive: true);

        if (which != "both") return 0;
        var same = true;
        foreach (var paper in new[] { "light", "dark" })
        {
            same &= Same($"1-오늘-{paper}", $"B-바꿈-{paper}");
            same &= Same($"A-메모창-{paper}", $"B-바꿈-메모창-{paper}");
        }
        return same ? 0 : 1;
    }

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .UseSkia()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
        .With(new SkiaOptions { UseOpacitySaveLayer = true })
        .With(Fonts.Options);

    private static void Shoot(string paper)
    {
        using var vm = new MainViewModel();
        ((App)Application.Current!).FollowPaper(vm);
        vm.SetPaperModeCommand.Execute(paper == "dark" ? "2" : "1");

        // 알림은 분이 바뀔 때 울린다. 기다리지 않고 그 일을 바로 시킨다.
        typeof(MainViewModel).GetMethod("FireDueReminders", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(vm, [DateTime.Now]);
        var window = new MainWindow { DataContext = vm };
        window.Show();
        Zoom(window);

        void Snap(string name) => Save(window, $"{name}-{paper}");

        Snap("1-오늘");

        // 켜 둔 채 종이를 바꾼 그림. 처음부터 그 종이로 켠 1 과 같아야 한다(끝에서 Same 이 견준다).
        var other = paper == "dark" ? "light" : "dark";
        void Switch(string to) => vm.SetPaperModeCommand.Execute(to == "dark" ? "2" : "1");
        Switch(other);
        Save(window, $"B-바꿈-{other}");
        Switch(paper);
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
        for (var page = 1; page < 4; page++)
        {
            window.FindControl<ScrollViewer>("SettingsScroll")!.Offset = new Vector(0, page * 500);
            Snap($"7-설정-{page}");
        }
        vm.ToggleSettingsCommand.Execute(null);
        vm.ToggleHelpCommand.Execute(null); Snap("8-사용법");
        vm.ToggleHelpCommand.Execute(null);

        vm.CompactMode = true;
        window.Height = 330;
        Snap("9-컴팩트");
        vm.CompactMode = false;

        // 따로 뜨는 메뉴도 같은 종이 · 같은 글꼴인지.
        vm.SelectTabCommand.Execute("0");
        window.Height = 620;
        Dispatcher.UIThread.RunJobs();
        var row = window.GetVisualDescendants().OfType<Button>()
            .First(b => b.ContextMenu is not null && b.DataContext is TaskRow);
        row.ContextMenu!.Open(row);
        Save(TopLevel.GetTopLevel(row.ContextMenu)!, $"C-메뉴-{paper}");
        row.ContextMenu.Close();

        // 글꼴에 없을 법한 글자와 세 굵기.
        foreach (var weight in new[] { Avalonia.Media.FontWeight.Normal, Avalonia.Media.FontWeight.Medium, Avalonia.Media.FontWeight.Bold })
            Console.WriteLine($"글꼴 {(int)weight} → {new Avalonia.Media.Typeface(Fonts.Body, weight: weight).GlyphTypeface.Weight:D}");
        var glyphs = new Window
        {
            Width = 420, Height = 150, Background = Avalonia.Media.Brushes.White,
            Content = new StackPanel
            {
                Margin = new Thickness(12),
                Children =
                {
                    new TextBlock { Text = "가나다 — → … ⌄ · ▾ ◀ ▶ ↻ ✕ ₩ ㎡ ① 漢字 뷁 😀", FontSize = 18, Foreground = Avalonia.Media.Brushes.Black },
                    new TextBlock { Text = "보통 굵기 Regular 400", FontSize = 18, Foreground = Avalonia.Media.Brushes.Black },
                    new TextBlock { Text = "중간 굵기 Medium 500", FontSize = 18, FontWeight = Avalonia.Media.FontWeight.Medium, Foreground = Avalonia.Media.Brushes.Black },
                    new TextBlock { Text = "굵은 글자 Bold 700", FontSize = 18, FontWeight = Avalonia.Media.FontWeight.Bold, Foreground = Avalonia.Media.Brushes.Black },
                }
            }
        };
        glyphs.Show();
        Save(glyphs, $"D-글자-{paper}");
        glyphs.Close();

        var memo = new MemoWindow(vm);
        memo.OpenMemo(vm.MemoRows.First(r => r.Title.StartsWith("AK")).Id);
        memo.Show();
        Save(memo, $"A-메모창-{paper}");

        Switch(other);
        Save(memo, $"B-바꿈-메모창-{other}");
        memo.Close();
        window.Close();
    }

    /// <summary>보여 줄 그림은 두 배로 찍는다. FLOW_SHOTS_ZOOM=2</summary>
    public static void Zoom(TopLevel window)
    {
        if (double.TryParse(Environment.GetEnvironmentVariable("FLOW_SHOTS_ZOOM"), out var zoom)) window.SetRenderScaling(zoom);
    }

    /// <summary>두 그림이 같은지. 둥근 가장자리는 그릴 때마다 몇 점쯤 달라 그만큼은 넘긴다.</summary>
    private static bool Same(string a, string b)
    {
        using var x = SkiaSharp.SKBitmap.Decode(Path.Combine(_out, a + ".png"));
        using var y = SkiaSharp.SKBitmap.Decode(Path.Combine(_out, b + ".png"));

        var off = 0;
        if (x.Width == y.Width && x.Height == y.Height)
        {
            var (p, q) = (x.Pixels, y.Pixels);
            for (var i = 0; i < p.Length; i++)
                if (Math.Abs(p[i].Red - q[i].Red) + Math.Abs(p[i].Green - q[i].Green) + Math.Abs(p[i].Blue - q[i].Blue) > 24) off++;
        }
        else off = int.MaxValue;

        Console.WriteLine(off < 20 ? $"같음: {b}" : $"다름: {a} ≠ {b} ({off}점)");
        return off < 20;
    }

    public static void Save(TopLevel window, string name)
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

using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Headless;
using Flow.Models;
using Flow.ViewModels;
using Flow.Views;

namespace Flow;

/// <summary>개수 · 너비 · 높이 · 배율을 바꿔 가며 오늘 화면을 찍는다.</summary>
internal static class Sizes
{
    public static int Run(string data)
    {
        const string longTitle = "거래처 세 곳에 지난달 정산 내역을 보내고 답이 안 온 곳은 전화로 확인한 다음 결과를 표에 적어 두기";

        Shot(data, "F-0개", 340, 710, 1, (d, _) => { d.Tasks.Clear(); d.Routines.Clear(); });
        Shot(data, "F-1개", 340, 710, 1, (d, _) => { d.Routines.Clear(); d.Tasks.RemoveRange(1, d.Tasks.Count - 1); });
        Shot(data, "F-20개", 340, 710, 1, (d, today) =>
        {
            for (var i = 0; i < 14; i++) d.Tasks.Add(new TaskItem { Title = i % 5 == 0 ? longTitle : $"할 일 {i + 1}", Order = 20 + i, Due = today, CarryOverCount = i % 4 == 0 ? i : 0 });
        });
        Shot(data, "F-너비280", 280, 600, 1, (d, _) => d.Tasks[1].Title = longTitle);
        Shot(data, "F-너비560", 560, 710, 1, null);
        Shot(data, "F-높이500", 340, 500, 1, null);
        Shot(data, "F-배율125", 340, 710, 1.25, null);
        Shot(data, "F-배율150", 340, 710, 1.5, null);
        foreach (var (name, offset) in new[] { ("토", DayOfWeek.Saturday), ("일", DayOfWeek.Sunday) })
            Shot(data, $"F-{name}요일", 340, 330, 1, null, vm => { vm.IsSaturday = offset == DayOfWeek.Saturday; vm.IsSunday = offset == DayOfWeek.Sunday; vm.IsShort = false; vm.IsCompact = false; });
        return 0;
    }

    private static void Shot(string data, string name, double width, double height, double scale,
        Action<AppData, DateOnly>? change, Action<MainViewModel>? then = null)
    {
        if (System.IO.File.Exists(Services.DeviceStore.FilePath)) System.IO.File.Delete(Services.DeviceStore.FilePath);
        Seed.Write(data, change);
        using var vm = new MainViewModel();
        ((App)Application.Current!).FollowPaper(vm);
        vm.SetPaperModeCommand.Execute("1");
        var window = new MainWindow { DataContext = vm };
        window.Show();
        if (scale != 1) window.SetRenderScaling(scale);
        window.Width = width;
        window.Height = height;
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        then?.Invoke(vm);
        Program.Save(window, name);
        window.Close();
    }
}

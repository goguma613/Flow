using System;

namespace Flow.Services;

// Windows 에서만 되는 것들의 빈 껍데기. 그림을 찍는 데에는 쓰이지 않는다.

public static class Notifier
{
    public static bool CanInterrupt() => false;
    public static bool Show(string title, string body, bool sound) => false;
    public static void HookActivation(Action onActivated) { }
}

public static class StartupService
{
    public static bool IsEnabled() => false;
    public static void SetEnabled(bool enabled) { }
}

public sealed class GlobalHotKey : IDisposable
{
    public GlobalHotKey(Action callback, HotKeyCombo? initial, Action<HotKeyCombo?, bool>? report = null) { }
    public void Rebind(HotKeyCombo? combo) { }
    public void Dispose() { }
}

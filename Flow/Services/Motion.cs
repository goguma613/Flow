using System;
using System.Runtime.InteropServices;

namespace Flow.Services;

/// <summary>Windows 설정에서 '애니메이션 효과'를 껐는지. 끈 사람에게는 도장이 움직이지 않는다.</summary>
public static class Motion
{
    private const int GetClientAreaAnimation = 0x1042;

    public static bool Enabled
    {
        get
        {
            if (!OperatingSystem.IsWindows()) return true;

            try
            {
                return !SystemParametersInfo(GetClientAreaAnimation, 0, out var on, 0) || on != 0;
            }
            catch (Exception)
            {
                // 물어보지 못했으면 켜진 것으로 본다. 도장이 움직이는 것뿐이다.
                return true;
            }
        }
    }

    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SystemParametersInfo(int action, int param, out int value, int flags);
}

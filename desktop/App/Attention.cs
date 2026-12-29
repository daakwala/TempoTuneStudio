using System.Runtime.InteropServices;
using Avalonia.Controls;

namespace TempoTuneStudio.Desktop;

/// <summary>Flashes the app in the Windows taskbar, for when something is ready in the background.</summary>
internal static partial class Attention
{
    private const uint FlashTaskbarUntilOpened = 0x2 | 0xC;

    [StructLayout(LayoutKind.Sequential)]
    private struct FlashInfo
    {
        public uint Size;
        public IntPtr Window;
        public uint Flags;
        public uint Count;
        public uint Timeout;
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool FlashWindowEx(ref FlashInfo info);

    public static void Ask(Window window)
    {
        if (!OperatingSystem.IsWindows() || window.IsActive) return;
        if (window.TryGetPlatformHandle()?.Handle is not { } handle) return;
        var info = new FlashInfo
        {
            Size = (uint)Marshal.SizeOf<FlashInfo>(), Window = handle, Flags = FlashTaskbarUntilOpened, Count = 3
        };
        FlashWindowEx(ref info);
    }
}

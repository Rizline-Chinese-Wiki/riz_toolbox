using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

// Command-line tests only. Windows can report a hidden Unity player as
// unfocused, and posting WM_ACTIVATE can take focus from the user's apps.
// Run opted-in gameplay, reload and Player checks on their own unshown desktop. No input,
// activation, desktop switching or gameplay changes are required.
public sealed class RizControlProbeWindow : IDisposable
{
    private IntPtr _desktop;
    private uint _pid;

    public Process StartLocalTest(string game, string[] arguments)
    {
        if (!Array.Exists(arguments, a => a.StartsWith("--riztoolbox-local-fixture=", StringComparison.Ordinal)))
            throw new InvalidOperationException("Use a LOCAL test fixture in an isolated game copy.");
        return Start(game, arguments, "LOCAL");
    }

    public Process StartReloadTest(string game, string logPath, string tag, bool settings)
    {
        if (!Guid.TryParseExact(tag, "N", out var id) || id == Guid.Empty ||
            !Path.IsPathFullyQualified(logPath) || logPath.Contains('"') ||
            Path.GetFileName(logPath) != "player.log")
            throw new InvalidOperationException("Expected an isolated reload log and fixture ID.");
        var fixture = settings ? "--riztoolbox-settings-fixture=" : "--riztoolbox-reload-fixture=";
        return Start(game, new[] { "-logFile", "\"" + logPath + "\"", fixture + id.ToString("N") }, "reload");
    }

    public Process StartPlayerTest(string game, string logPath)
    {
        if (!Path.IsPathFullyQualified(logPath) || logPath.Contains('"') ||
            Path.GetFileName(logPath) != "player.log" || File.Exists(logPath))
            throw new InvalidOperationException("Expected a new isolated Player log.");
        return Start(game, new[] { "-logFile", "\"" + logPath + "\"" }, "Player");
    }

    private Process Start(string game, string[] arguments, string kind)
    {
        if (_desktop != IntPtr.Zero || _pid != 0)
            throw new InvalidOperationException("A test desktop belongs to just one player.");
        game = Path.GetFullPath(game);
        var exe = Path.Combine(game, "Rizline.exe");
        if (!File.Exists(exe) || exe.Contains(@"\steamapps\common\", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"Use a {kind} test fixture in an isolated game copy.");

        var name = "RizToolbox-LocalTest-" + Guid.NewGuid().ToString("N");
        // READOBJECTS | CREATEWINDOW | ENUMERATE. No SWITCHDESKTOP.
        _desktop = CreateDesktopW(name, IntPtr.Zero, IntPtr.Zero, 0, 0x0043, IntPtr.Zero);
        if (_desktop == IntPtr.Zero) throw new Win32Exception();
        // Start-Process cannot set lpDesktop. Keep STARTF_USESHOWWINDOW
        // and SW_HIDE, inheriting the same environment and no handles.
        var start = new StartupInfo { Size = (uint)Marshal.SizeOf<StartupInfo>(), Desktop = name, Flags = 1, Show = 0 };
        var command = new StringBuilder("\"" + exe + "\" " + string.Join(" ", arguments));
        if (!CreateProcessW(exe, command, IntPtr.Zero, IntPtr.Zero, false, 0, IntPtr.Zero, game, ref start, out var info))
            throw new Win32Exception();
        try
        {
            _pid = info.ProcessId;
            var player = Process.GetProcessById((int)_pid);
            _ = player.Handle; // Retain a waitable process handle before releasing the initial pair.
            return player;
        }
        finally { CloseHandle(info.Thread); CloseHandle(info.Process); }
    }

    public void Dispose()
    {
        if (_desktop == IntPtr.Zero) return;
        if (!CloseDesktop(_desktop)) throw new Win32Exception();
        _desktop = IntPtr.Zero;
    }

    public bool HasPlayer(uint pid) => FindPlayer(pid, this) != IntPtr.Zero;

    public static bool RequestClose(uint pid, RizControlProbeWindow test)
    {
        var player = FindPlayer(pid, test);
        return player != IntPtr.Zero && PostMessageW(player, 0x10, IntPtr.Zero, IntPtr.Zero);
    }

    private static IntPtr FindPlayer(uint pid, RizControlProbeWindow test)
    {
        if (pid == 0 || (test != null && (test._desktop == IntPtr.Zero || test._pid != pid))) return IntPtr.Zero;
        IntPtr player = IntPtr.Zero;
        var name = new StringBuilder(128);
        VisitWindow visit = (window, _) =>
        {
            if (GetWindowThreadProcessId(window, out var owner) != 0 && owner == pid
                && GetClassNameW(window, name, name.Capacity) > 0 && name.ToString() == "UnityWndClass")
            {
                player = window;
                return false;
            }
            return true;
        };
        if (test == null) EnumWindows(visit, IntPtr.Zero);
        else EnumDesktopWindows(test._desktop, visit, IntPtr.Zero);
        return player;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct StartupInfo
    {
        public uint Size;
        public string Reserved, Desktop, Title;
        public uint X, Y, Width, Height, XChars, YChars, Fill, Flags;
        public ushort Show, ReservedSize;
        public IntPtr ReservedData, StandardIn, StandardOut, StandardError;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct ChildInfo { public IntPtr Process, Thread; public uint ProcessId, ThreadId; }

    private delegate bool VisitWindow(IntPtr window, IntPtr context);
    [DllImport("user32.dll")] private static extern bool EnumWindows(VisitWindow visit, IntPtr context);
    [DllImport("user32.dll")] private static extern bool EnumDesktopWindows(IntPtr desktop, VisitWindow visit, IntPtr context);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassNameW(IntPtr window, StringBuilder name, int max);
    [DllImport("user32.dll")] private static extern bool PostMessageW(IntPtr window, uint message, IntPtr first, IntPtr second);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateDesktopW(string name, IntPtr device, IntPtr mode, uint flags, uint access, IntPtr security);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool CloseDesktop(IntPtr desktop);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateProcessW(string exe, StringBuilder command, IntPtr processSecurity, IntPtr threadSecurity,
        bool inherit, uint flags, IntPtr env, string working, ref StartupInfo startup, out ChildInfo info);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
}

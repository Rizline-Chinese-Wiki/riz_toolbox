#requires -Version 7.2
# Shared by the two isolated process probes. Restrict close to the owned Unity window.
if (!('RizControlProbeWindow' -as [type])) {
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
using System.Text;

public static class RizControlProbeWindow
{
    private delegate bool VisitWindow(IntPtr window, IntPtr context);
    [DllImport("user32.dll")] private static extern bool EnumWindows(VisitWindow visit, IntPtr context);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr window, StringBuilder name, int max);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr window, uint message, IntPtr first, IntPtr second);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();

    public static bool RequestClose(uint pid) => Notify(pid, false);
    // Only the isolated song fixture uses this opt-in notification. Unity
    // sees application activation without taking desktop or keyboard focus.
    public static bool NotifyTestActivation(uint pid) => Notify(pid, true);
    private static bool Notify(uint pid, bool activate)
    {
        bool sent = false;
        EnumWindows((window, context) =>
        {
            GetWindowThreadProcessId(window, out var owner);
            if (owner != pid) return true;
            var name = new StringBuilder(128);
            GetClassName(window, name, name.Capacity);
            if (name.ToString() != "UnityWndClass") return true;
            sent = activate
                ? GetForegroundWindow() == window || PostMessage(window, 0x1c, new IntPtr(1), IntPtr.Zero)
                : PostMessage(window, 0x10, IntPtr.Zero, IntPtr.Zero);
            return false;
        }, IntPtr.Zero);
        return sent;
    }
}
'@
}
function Read-Status($path) {
    # Release the file before decoding. The host may replace even a large
    # Developer snapshot while the diagnostic client is reading it.
    try {
        $stream=[IO.File]::Open($path,'Open','Read',[IO.FileShare]'ReadWrite, Delete')
        try {
            $reader=[IO.StreamReader]::new($stream)
            try { $text=$reader.ReadToEnd() } finally { $reader.Dispose() }
        } finally { $stream.Dispose() }
        $text | ConvertFrom-Json -ErrorAction Stop
    } catch [IO.FileNotFoundException] {
    } catch [IO.DirectoryNotFoundException] {
    } catch [IO.IOException] {
        if (!$IsWindows -or $_.Exception.GetBaseException().HResult -ne 0x80070020) { throw }
    }
}
function Wait-Observation([int]$seconds, [scriptblock]$predicate, [string]$label) {
    $elapsed = [Diagnostics.Stopwatch]::StartNew()
    do {
        if ($child.HasExited) { throw "Isolated game exited with code $($child.ExitCode) before $label." }
        if (& $predicate) { return }
        Start-Sleep -Seconds 1
    } while ($elapsed.Elapsed.TotalSeconds -lt $seconds)
    throw "No current observation for $label after $seconds seconds."
}
function Close-IsolatedGame($child,[string]$game,[string]$Out,[ValidateRange(1,180)][int]$ExitWaitSeconds=20) {
    if (!$child.HasExited) {
        $owned = Get-Process -Id $child.Id -ErrorAction SilentlyContinue
        $exe = (Resolve-Path -LiteralPath "$game/Rizline.exe").Path
        if ($owned -and $owned.Path -ieq $exe -and !$child.HasExited -and [RizControlProbeWindow]::RequestClose([uint32]$child.Id)) {
            $null = $child.WaitForExit(1000 * $ExitWaitSeconds)
        }
    }
    [pscustomobject]@{
        processId = $child.Id
        closed = $child.HasExited
        exitCode = if ($child.HasExited) { $child.ExitCode } else { $null }
    } | ConvertTo-Json -Compress | Set-Content -LiteralPath "$Out/closure.json"
    if (!$child.HasExited) { throw "The isolated game window did not close, PID $($child.Id)." }
}

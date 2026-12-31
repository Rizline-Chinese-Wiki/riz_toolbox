using System.Runtime.InteropServices;

namespace RizToolbox.Runtime.Hooks;

internal static class NativeThread
{
    // Only controlled transports run outside Windows.
    internal static uint CurrentId => OperatingSystem.IsWindows()
        ? GetCurrentThreadId() : unchecked((uint)Environment.CurrentManagedThreadId);

    // A leaf read of the calling thread. Never cache it or suppress the GC
    // transition for a game callback, a blocking call or a metadata lookup.
    [DllImport("kernel32.dll", ExactSpelling = true), SuppressGCTransition]
    internal static extern uint GetCurrentThreadId();
}

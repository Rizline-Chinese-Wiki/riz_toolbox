using System.Runtime.InteropServices;
using RizToolbox.Runtime;
using RizToolbox.Runtime.Hooks;
using ImageRegion = RizToolbox.Runtime.Hooks.NativeEngineTransportFirstInstall.ImageRegion;

internal static class ImageRegionChecks
{
    internal static readonly (string Name, Action Run)[] Cases =
    {
        ("image walk reads distinct ranges and never shares result buffers", () => WithImage(ReadAgain)),
        ("image walk checks module and protection on a contained second range", () => WithImage(CheckIdentity)),
        ("image walk handles read-only to code transitions and refuses a partial match", () => WithImage(CheckTransition)),
        ("image walk rejects invalid ranges even after a valid query", () => WithImage(CheckBounds))
    };

    private static void WithImage(Action<IntPtr, IntPtr> verify)
    {
        if (!OperatingSystem.IsWindows() || IntPtr.Size != 8) return;
        var module = NativeLibrary.Load(Path.Combine(Environment.SystemDirectory, "ntdll.dll"));
        try { verify(module, NativeLibrary.GetExport(module, "RtlLookupFunctionEntry")); }
        finally { NativeLibrary.Free(module); }
    }

    private static void ReadAgain(IntPtr module, IntPtr entry)
    {
        var region = new ImageRegion();
        var header = region.Read(module, 2, module, 0x02);
        if (header[0] != 'M' || header[1] != 'Z') throw new InvalidOperationException("Missing module header.");
        header[1] = 0;
        var next = region.Read(module + 1, 1, module, 0x02);
        if (next[0] != 'Z' || region.Read(module, 2, module, 0x02)[1] != 'Z')
            throw new InvalidOperationException("Reused the previous range's byte copy.");
    }

    private static void CheckIdentity(IntPtr module, IntPtr entry)
    {
        var region = new ImageRegion();
        region.Verify(entry, 8, module, 0);
        Reject(ref region, entry + 1, 1, module + 1, 0x20);
        Reject(ref region, entry + 1, 1, module, 0x02);
        region.Verify(entry + 1, 1, module, 0x20);
        var heap = Marshal.AllocHGlobal(32);
        try { Reject(ref region, heap, 1, heap, 0); }
        finally { Marshal.FreeHGlobal(heap); }
    }

    private static void CheckTransition(IntPtr module, IntPtr entry)
    {
        var region = new ImageRegion();
        region.Verify(module, 2, module, 0x02);
        Reject(ref region, module, checked((int)(entry.ToInt64() - module.ToInt64()) + 1), module, 0x02);
        region.Verify(entry, 1, module, 0x20);
        Reject(ref region, module, 2, module, 0x20);
        region.Verify(module, 2, module, 0x02);
    }

    private static void CheckBounds(IntPtr module, IntPtr entry)
    {
        var region = new ImageRegion();
        region.Verify(entry, 1, module, 0x20);
        Reject(ref region, entry, 0, module, 0x20);
        Reject(ref region, entry, -1, module, 0x20);
        Reject(ref region, new IntPtr(-1), 2, module, 0x20);
        Reject(ref region, IntPtr.Zero, 1, module, 0);
        Reject(ref region, entry, 1, IntPtr.Zero, 0);
    }

    private static void Reject(ref ImageRegion region, IntPtr address, int length, IntPtr owner, uint protection)
    {
        try { region.Verify(address, length, owner, protection); }
        catch (UnsupportedSignatureException) { return; }
        throw new InvalidOperationException("A prior image observation allowed an invalid range.");
    }
}

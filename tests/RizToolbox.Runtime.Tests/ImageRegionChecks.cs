using System.Runtime.InteropServices;
using RizToolbox.Runtime;
using RizToolbox.Runtime.Hooks;
using ImageRegion = RizToolbox.Runtime.Hooks.NativeEngineTransportFirstInstall.ImageRegion;

internal static class ImageRegionChecks
{
    internal static readonly (string Name, Action Run)[] Cases =
    {
        ("image walk compares distinct ranges and never reuses an earlier verdict", () => WithImage(ReadAgain)),
        ("image walk compares every byte and reads exact values without per-call allocations", () => WithImage(CheckScratch)),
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
        var header = new byte[] { (byte)'M', (byte)'Z' };
        if (!region.Matches(module, header, module, 0x02)) throw new InvalidOperationException("Missing module header.");
        header[1] = 0;
        if (region.Matches(module, header, module, 0x02) || !region.Matches(module + 1, new byte[] { (byte)'Z' }, module, 0x02))
            throw new InvalidOperationException("Reused an earlier range or comparison.");
    }

    private static void CheckScratch(IntPtr module, IntPtr entry)
    {
        var region = new ImageRegion();
        var header = new byte[1024];
        Marshal.Copy(module, header, 0, header.Length);
        var word = BitConverter.ToUInt64(header);
        if (!region.Matches(module, header, module, 0x02) || region.ReadUInt64(module, module, 0x02) != word)
            throw new InvalidOperationException("Header copy disagrees with the independent read.");
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < header.Length; i++)
        {
            header[i] ^= 1;
            if (region.Matches(module, header, module, 0x02) || region.ReadUInt64(module, module, 0x02) != word)
                throw new InvalidOperationException("A changed byte was accepted.");
            header[i] ^= 1;
        }
        if (GC.GetAllocatedBytesForCurrentThread() != before)
            throw new InvalidOperationException("Image comparisons allocated managed objects.");
        Array.Resize(ref header, header.Length + 1);
        Marshal.Copy(module, header, 0, header.Length);
        if (!region.Matches(module, header, module, 0x02)) throw new InvalidOperationException("Longer comparisons must remain complete.");
        header[^1] ^= 1;
        if (region.Matches(module, header, module, 0x02)) throw new InvalidOperationException("Longer comparison accepted a changed tail.");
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

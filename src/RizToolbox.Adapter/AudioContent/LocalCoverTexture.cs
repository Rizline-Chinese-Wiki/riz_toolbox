using System.Runtime.InteropServices;
using RizToolbox.Runtime;
using A = RizToolbox.Runtime.NativeRuntime.Arg;

namespace RizToolbox.Adapter.AudioContent;

internal static class LocalCoverTexture
{
    internal static void Upload(NativeRuntime api, IntPtr target, PngDecoder.Image image)
    {
        if (!api.Unbox<bool>(api.CallTyped(target, "Reinitialize", new[] { "System.Int32", "System.Int32", "UnityEngine.TextureFormat", "System.Boolean" },
                A.Value(image.Width), A.Value(image.Height), A.Value(UnityEngine.TextureFormat.RGBA32), A.Value(false)))
            || api.Unbox<UnityEngine.TextureFormat>(api.Call(target, "get_format")) != UnityEngine.TextureFormat.RGBA32)
            throw new InvalidDataException("LOCAL cover RGBA32 storage was refused.");
        var pixels = new byte[checked(image.Width * image.Height * 4)];
        for (var y = 0; y < image.Height; y++) for (var x = 0; x < image.Width; x++)
        {
            var c = image.Pixels[y * image.Width + x]; var at = ((image.Height - y - 1) * image.Width + x) * 4;
            pixels[at] = (byte)Math.Round(c.R * 255); pixels[at + 1] = (byte)Math.Round(c.G * 255);
            pixels[at + 2] = (byte)Math.Round(c.B * 255); pixels[at + 3] = (byte)Math.Round(c.Alpha * 255);
        }
        var buffer = Marshal.AllocHGlobal(pixels.Length);
        try { Marshal.Copy(pixels, 0, buffer, pixels.Length); api.CallTyped(target, "LoadRawTextureData", new[] { "System.IntPtr", "System.Int32" }, A.Value(buffer), A.Value(pixels.Length)); }
        finally { Marshal.FreeHGlobal(buffer); }
        api.Call(target, "Apply", A.Value(false), A.Value(true));
    }
}

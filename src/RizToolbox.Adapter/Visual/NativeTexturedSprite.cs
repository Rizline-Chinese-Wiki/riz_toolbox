using RizToolbox.Runtime;
using A = RizToolbox.Runtime.NativeRuntime.Arg;

namespace RizToolbox.Adapter.Visual;

// On Steam 27110683 the Rect-first overload goes to CreateSpriteWithoutTextureScripting.
// Keep the overload and argument order together. Callers retain ownership of the new object.
internal static class NativeTexturedSprite
{
    internal static string[] Signature => new[] { "UnityEngine.Texture2D", "UnityEngine.Rect", "UnityEngine.Vector2", "System.Single" };

    internal static IntPtr CreateMethod(NativeRuntime api) =>
        api.Method(api.Class("UnityEngine.CoreModule.dll", "UnityEngine", "Sprite"), "Create", 4, true, Signature);

    internal static A[] Arguments(IntPtr texture, int width, int height, float pixelsPerUnit = 100f)
    {
        if (texture == IntPtr.Zero || width <= 0 || height <= 0 || !float.IsFinite(pixelsPerUnit) || pixelsPerUnit <= 0)
            throw new ArgumentException("A live texture, positive dimensions and pixels per unit are required.");
        return new[] { A.Ref(texture), A.Value(new NativeRect(0, 0, width, height)),
            A.Value(new Vec2(.5f, .5f)), A.Value(pixelsPerUnit) };
    }

    internal static void VerifyTexture(NativeRuntime api, IntPtr sprite, IntPtr texture)
    {
        if (sprite == IntPtr.Zero || texture == IntPtr.Zero || api.Call(sprite, "get_texture") != texture)
            throw new InvalidDataException("Unity did not retain the requested texture on the sprite.");
    }
}

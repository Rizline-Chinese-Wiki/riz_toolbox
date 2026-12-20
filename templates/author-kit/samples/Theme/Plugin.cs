using RizToolbox.BasicPlugins;
using RizToolbox.Sdk;

namespace Theme;

// Reuse the Player implementation with the ID, dependencies and conflicts
// from this project's plugin.json. All registrations belong to this mod.
public sealed class Plugin : RizMod
{
    private readonly ThemePlugin _inner = new();
    public override void OnEnable(ModContext context) => _inner.Enable(context.Scope);
    public override void OnDisable() => _inner.Disable();
}

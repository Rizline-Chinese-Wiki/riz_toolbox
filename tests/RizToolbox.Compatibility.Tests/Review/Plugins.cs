using BepInEx;
using BepInEx.Unity.IL2CPP;

[BepInPlugin("review.mismatch","Newer provider needed","1.0.0")]
[BepInDependency("fixture.riz.config","2.0.0")]
public sealed class Mismatch : BasePlugin
{
    public override void Load() => throw new InvalidOperationException("Offline inspection must not load plugins.");
}

[BepInPlugin("review.optional","Optional dependency","1.0.0")]
[BepInDependency("missing.soft",BepInDependency.DependencyFlags.SoftDependency)]
public sealed class Optional : BasePlugin
{
    public static Type InteropType => typeof(Il2CppInterop.Runtime.IL2CPP);
    public override void Load() => throw new InvalidOperationException();
}

[BepInPlugin("review.conflict","Conflicting","1.0.0")]
[BepInIncompatibility("fixture.riz.config")]
public sealed class Conflict : BasePlugin
{
    public override void Load() => throw new InvalidOperationException();
}

[BepInPlugin("review.process","Wrong game","1.0.0")]
[BepInProcess("DifferentGame.exe")]
public sealed class Another : BasePlugin
{
    public override void Load() => throw new InvalidOperationException();
}

[BepInPlugin("review.cycle-a","Cycle A","1.0.0")]
[BepInDependency("review.cycle-b")]
public sealed class First : BasePlugin
{
    public override void Load() => throw new InvalidOperationException();
}

[BepInPlugin("review.cycle-b","Cycle B","1.0.0")]
[BepInDependency("review.cycle-a")]
public sealed class Second : BasePlugin
{
    public override void Load() => throw new InvalidOperationException();
}

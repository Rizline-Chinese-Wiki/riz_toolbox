using RizToolbox.Adapter.UiInput;
using RizToolbox.Sdk;

sealed partial class Backend : IStockHudBackend
{
    public bool SupportsHudSections { get; set; } = true;
    internal bool FailHudMount, Expired;
    internal string? HudText;
    internal int HudMounts, HudReleases, Attempts;
    internal bool OnPause;
    internal bool? NativePaused;
    public IStockHudLabel? TryMountHudText(string text, bool paused)
    {
        Attempts++;
        if (FailHudMount || HudText is not null) throw new InvalidOperationException("Cannot mount here.");
        if (NativePaused is bool actual && actual != paused) return null;
        OnPause = paused;
        HudMounts++;
        Expired = false;
        HudText = text;
        return new Hud(this);
    }

    private sealed class Hud : IStockHudLabel
    {
        private readonly Backend backend;
        public Hud(Backend owner) => backend = owner;
        private bool _disposed;
        public bool Present(string text)
        {
            if (_disposed || backend.Expired
                || backend.NativePaused is bool actual && actual != backend.OnPause) return false;
            backend.HudText = text;
            return true;
        }
        public void Dispose()
        {
            if (_disposed) throw new InvalidOperationException("Label released twice.");
            _disposed = true;
            backend.HudReleases++;
            backend.HudText = null;
        }
    }
}

sealed class HudClock : IGameplayClockService
{
    internal int Reads;
    public Result<GameplayClockSnapshot> Read(CancellationToken cancellationToken = default,
        GameplayClockObservationPolicy? observationPolicy = null)
    {
        Reads++;
        return Result<GameplayClockSnapshot>.Fail(new(ErrorCode.NotReady, "No verified seconds."));
    }
    public Result<GameplayTimeConversion> Convert(GameplayTimeConversionRequest request,
        CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Result<GameplayObservedClockConversion> ConvertObserved(GameplayObservedClockConversionRequest request,
        CancellationToken cancellationToken = default) => throw new NotSupportedException();
}

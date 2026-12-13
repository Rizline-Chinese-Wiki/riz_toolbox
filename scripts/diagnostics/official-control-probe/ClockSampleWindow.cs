using RizToolbox.Sdk;

namespace LiveN2;

// Clock.Read performs synchronous native checks. Ordinary control tests need
// a bounded pair around a state change or command, even when a command was refused.
internal sealed class ClockSampleWindow
{
    private readonly bool _continuous;
    private (long Generation, bool Playing, bool Paused, bool HasRateProvider)? _last;
    private double _nextPair;
    private int _remaining;

    internal ClockSampleWindow(bool continuous) => _continuous = continuous;

    internal void NewRun()
    {
        _last = null;
        _remaining = 0;
    }

    internal void AfterCommand() => _remaining = 2;

    internal bool ShouldRead(double now, GameplayControlSnapshot state)
    {
        if (!state.ControllerAvailable || !state.LoadOver || !state.TimeReady || (!state.Paused && !state.Playing))
        {
            // A newly ready clock needs an initial pair, even with the same generation.
            _last = null;
            return false;
        }
        // The first completed Pause can publish the rate provider several ticks
        // after the ordinary game clock became readable. Its publication merits
        // a fresh pair, even if the song is still paused in the same generation.
        var hasRateProvider = state.Operations.Any(operation =>
            operation.Action == GameplayControlAction.SetSpeed && operation.Supported);
        var key = (state.ControllerGeneration, state.Playing, state.Paused, hasRateProvider);
        if (_last != key || (_continuous && now >= _nextPair))
        {
            _last = key;
            _nextPair = now + 5;
            _remaining = 2;
        }
        if (_remaining == 0) return false;
        _remaining--;
        return true;
    }
}

using System.Text.Json;
using RizToolbox.Core.Diagnostics;
using RizToolbox.Sdk;
using A = RizToolbox.Runtime.NativeRuntime.Arg;

namespace RizToolbox.Adapter.AudioContent;

internal sealed partial class NativeLocalStockResultBackend
{
    // Stock LevelOver.Start also persists official scores. Reuse only the two
    // scene-owned AudioSources, their assigned clips and the stock DSP schedule.
    private sealed record ResultTrack(string Field, IntPtr Source, IntPtr Clip, float Volume)
    {
        internal bool ChangedVolume;
        internal bool PlayAttempted;
    }
    private sealed record ResultMusic(LocalRunSessionIdentity Run, int Scene, ResultTrack Intro, ResultTrack Loop,
        double Dsp, double Start, double LoopStart, float Duration, float Volume);

    private ResultMusic? _music;
    private IntPtr _audioSource, _audioClip, _getClip, _playing, _stop, _getVolume, _setVolume;
    private IntPtr Audio(string name) => _api.Class("UnityEngine.AudioModule.dll", "UnityEngine", name);

    private bool Playing(IntPtr source) => _api.InvokeValueWithPublication<bool>(_playing, source);
    private float Volume(IntPtr source) => _api.InvokeValueWithPublication<float>(_getVolume, source);

    private ResultTrack ReadTrack(int scene, string field)
    {
        var source = Field(_bound, field, _audioSource);
        if (!Alive(source)) throw new InvalidOperationException("Expired result music source.");
        using var obj = Reference(_getObject, source, _gameObject, field);
        if (_api.InvokeSceneHandleWithPublication(_sceneOf, obj.Target) != scene)
            throw new InvalidOperationException("The music source belongs to another scene.");
        using var clip = Reference(_getClip, source, _audioClip, field);
        if (!Alive(clip.Target)) throw new InvalidOperationException("Missing result music clip.");
        return new(field, source, clip.Target, Volume(source));
    }

    private void StartMusic(LocalRunSessionSnapshot run)
    {
        try
        {
            _audioSource = Audio("AudioSource");
            _audioClip = Audio("AudioClip");
            _playing = Method(_audioSource, "get_isPlaying", "System.Boolean", 0x1511A10);
            _api.RequireInstanceFieldLayout(Game("InLevelController"), "LevelInformation", "InLevel.LevelInformation", 0x28);
            var level = Require(new IntPtr(run.ControllerIdentity), Game("NormalModeInLevelController"), "ended Level");
            var infoClass = _api.Class("Assembly-CSharp.dll", "InLevel", "LevelInformation");
            var progressClass = _api.Class("Assembly-CSharp.dll", "InLevel", "ProgressControl");
            var info = Field(level, "LevelInformation", infoClass);
            var progress = Field(info, "progressControl", progressClass);
            if (Field(progress, "levelInformation", infoClass) != info) return;
            var song = Field(progress, "audioSource", _audioSource);
            if (!Alive(song) || Playing(song))
            {
                _log.TryLog(LogLevel.Info, "LOCAL left the active or unavailable level audio untouched.");
                return;
            }

            _api.RequireInstanceFieldLayout(_controller, "bgmIntro", "UnityEngine.AudioSource", 0x120);
            _api.RequireInstanceFieldLayout(_controller, "bgmLoop", "UnityEngine.AudioSource", 0x128);
            _getClip = Method(_audioSource, "get_clip", "UnityEngine.AudioClip", 0x15119D0);
            _getVolume = Method(_audioSource, "get_volume", "System.Single", 0x1511B10);
            _setVolume = Method(_audioSource, "set_volume", "System.Void", 0x1511D80, false, "System.Single");
            _stop = Method(_audioSource, "Stop", "System.Void", 0x1511940);
            var play = Method(_audioSource, "PlayScheduled", "System.Void", 0x1511800, false, "System.Double");
            var clock = Method(Audio("AudioSettings"), "get_dspTime", "System.Double", 0x1511700, true);
            var length = Method(_audioClip, "get_length", "System.Single", 0x1511100);
            var applied = Method(Game("SettingsControl"), "get_AppliedMusicVolume", "System.Single", 0x3905D0, true);
            var scene = ResultScene();
            if (scene == 0 || ControllerScene(run.ResultSceneIdentity) != scene) return;
            var intro = ReadTrack(scene, "bgmIntro");
            var loop = ReadTrack(scene, "bgmLoop");
            if (intro.Source == loop.Source || intro.Source == song || loop.Source == song || intro.Clip == loop.Clip
                || Playing(intro.Source) || Playing(loop.Source)) return;
            using var clip = Reference(_getClip, intro.Source, _audioClip, "intro clip");
            if (clip.Target != intro.Clip) return;
            var duration = _api.InvokeValueWithPublication<float>(length, clip.Target);
            var volume = _api.InvokeValueWithPublication<float>(applied, IntPtr.Zero);
            if (!float.IsFinite(duration) || duration <= 0 || !float.IsFinite(volume) || volume is < 0 or > 1) return;
            var dsp = _api.InvokeValueWithPublication<double>(clock, IntPtr.Zero);
            if (!double.IsFinite(dsp) || dsp < 0) return;
            double start = dsp + 0.2f;
            _music = new(run.Identity, scene, intro, loop, dsp, start, start + duration, duration, volume);
            foreach (var track in new[] { intro, loop })
            {
                track.ChangedVolume = track.Volume != volume;
                if (track.ChangedVolume)
                    _api.InvokeVoidWithPublication(_setVolume, track.Source, A.Value(volume));
            }
            intro.PlayAttempted = true;
            _api.InvokeVoidWithPublication(play, intro.Source, A.Value(start));
            loop.PlayAttempted = true;
            _api.InvokeVoidWithPublication(play, loop.Source, A.Value(start + duration));
        }
        catch (Exception error)
        {
            StopMusic(rollback: true);
            _log.TryLog(LogLevel.Warning, "LOCAL result music unavailable. The result page remains usable.", error);
        }
    }

    // Unity can report isPlaying for a scheduled source before the first
    // sample. Read progress once on departure. A failed read must never skip Stop.
    private float? LoopPosition(IntPtr source)
    {
        try
        {
            var time = Method(_audioSource, "get_time", "System.Single", 0x1511AD0);
            var position = _api.InvokeValueWithPublication<float>(time, source);
            if (float.IsFinite(position) && position >= 0) return position;
        }
        catch (Exception error) { _log.TryLog(LogLevel.Warning, "LOCAL result loop time unavailable.", error); }
        return null;
    }

    private void StopMusic(bool rollback = false)
    {
        if (_music is not { } music) return;
        _music = null;
        bool playing = false, stopped = true, volumeMatched = true;
        float? loopSeconds = null;
        foreach (var track in new[] { music.Intro, music.Loop })
        {
            try
            {
                // Reacquire the exact scene-owned component before touching it.
                var current = ReadTrack(music.Scene, track.Field);
                if (current.Source != track.Source || current.Clip != track.Clip)
                    throw new InvalidOperationException("Result music was replaced.");
                volumeMatched &= Math.Abs(current.Volume - music.Volume) <= 0.00001f;
                if (track.PlayAttempted)
                {
                    var active = Playing(current.Source);
                    playing |= active;
                    if (!rollback && active && track == music.Loop) loopSeconds = LoopPosition(current.Source);
                    _api.InvokeVoidWithPublication(_stop, current.Source);
                    stopped &= !Playing(current.Source);
                }
                if (track.ChangedVolume && current.Volume == music.Volume)
                    _api.InvokeVoidWithPublication(_setVolume, current.Source, A.Value(track.Volume));
            }
            catch (Exception error)
            {
                stopped = false;
                _log.TryLog(LogLevel.Warning, "LOCAL result music cleanup failed for " + track.Field, error);
            }
        }
        if (!rollback) _log.TryLog(LogLevel.Info, "LocalResultMusic " + JsonSerializer.Serialize(new {
            localSessionId = music.Run.SessionId, music.Run.RunGeneration, scene = music.Scene,
            dsp = music.Dsp, start = music.Start, loop = music.LoopStart, duration = music.Duration,
            volume = music.Volume, playing, stopped, volumeMatched, loopSeconds
        }));
    }
}

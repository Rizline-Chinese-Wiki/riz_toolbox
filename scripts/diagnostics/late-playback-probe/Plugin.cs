using System;
using RizToolbox.Sdk;

namespace LatePlayback;

// Observe preparation only. Never take a control lease or change the song.
public sealed class Plugin : IRizPlugin
{
    public PluginManifest Manifest => new("fixture.late-playback", new(0, 1, 0), new(1, 8, 0), new(2, 0, 0),
        RequiredCapabilities: new[] { GameplayCapabilityIds.Controls });

    public void Enable(IPluginContext context)
    {
        var service = context.GetService<IGameplayControlService>(GameplayCapabilityIds.Controls).Service
            ?? throw new InvalidOperationException("Late playback service unavailable");
        string? previous = null;
        void Read()
        {
            var stage = service.GetPlaybackPreparation();
            var text = stage.Success ? stage.Value.ToString() : "Error " + stage.Error?.Message;
            if (text == previous) return;
            previous = text;
            context.Log.Log(LogLevel.Info, "Late stock controls " + text);
        }
        Read();
        context.Own(context.Events.Subscribe<FrameUpdate>(_ => Read()));
    }
    public void Disable() { }
}

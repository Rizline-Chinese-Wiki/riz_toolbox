using System.Text.Json;
using RizToolbox.BasicPlugins;
using RizToolbox.Core;
using RizToolbox.Core.Services;
using RizToolbox.Core.Storage;
using RizToolbox.Sdk;
using static Assert;

internal static class ThemePackageChecks
{
    // Only the game-facing graphics and scene objects are controlled. Real
    // storage, scoped capabilities, message proxy, shared binding and mod code.
    public static void Run()
    {
        var temp = Directory.CreateTempSubdirectory("RizTheme-test-");
        try
        {
            var storage = new PluginStorageManager(temp.FullName);
            var themes = Path.Combine(storage.GetDataDirectory("basic.theme"),"Themes");
            Directory.CreateDirectory(Path.Combine(themes,"sky"));
            File.WriteAllBytes(Path.Combine(themes,"sky","sky.png"),Png(2,2));
            var index=Path.Combine(themes,"index.json");
            File.WriteAllBytes(index,JsonSerializer.SerializeToUtf8Bytes(new
            {
                schemaVersion=1,selected="sky",
                items=new object[]
                {
                    new {schemaVersion=1,targetSteamBuildId=27110683,id="sky",name="Sky",
                        background=new{scene="MainMenu",name="Background",png="sky.png"},
                        sprites=new[]{new{scene="MainMenu",name="Duplicate",png="sky.png"}},
                        fonts=new[]{new{scene="MainMenu",name="Title",builtin="Arial.ttf"}}},
                    new {schemaVersion=1,targetSteamBuildId=27110683,id="rose",name="Rose",
                        color="#FF008080",menuButtons=true}
                }
            }));
            using var sprites=new Fixture(VisualTargetKind.Sprite,storage.GetDataDirectory);
            using var fonts=new Fixture(VisualTargetKind.Font,storage.GetDataDirectory);
            var background=sprites.Add("background");
            background.Scene="MainMenu";
            background.Aliases.Add("game.visual/sprite/name/Background");
            var wrong=sprites.Add("other");
            wrong.Scene="LevelList";
            wrong.Aliases.Add("game.visual/sprite/name/Background");
            var left=sprites.Add("left");
            var right=sprites.Add("right");
            foreach(var obj in new[]{left,right})
            {
                obj.Scene="MainMenu";
                obj.Aliases.Add("game.visual/sprite/name/Duplicate");
            }
            var title=fonts.Add("title");
            title.Scene="MainMenu";
            title.Aliases.Add("game.visual/font/name/Title");
            sprites.Refresh();
            fonts.Refresh();
            var main=sprites.Main;
            var log=new Log();
            var events=new EventHub(log);
            var caps=new CapabilityRegistry(new("Steam build 27110683","2022.3.62f2","win-x64","fixture",true),log);
            using var services=new InterPluginServiceRegistry(main,log);
            var colors=new Colors();
            var scene=new Scene();
            caps.Register<IGameStateService>(GameCapabilityIds.Scenes,scene);
            caps.Register<IGameResourceService>(GameCapabilityIds.Resources,colors);
            caps.RegisterScoped<IPluginStorageService>(StorageCapabilityIds.Storage,storage.ForPlugin);
            caps.RegisterScoped<IPluginServices>(InterPluginCapabilityIds.Services,c=>services.ForPlugin(c));
            caps.RegisterScoped<IVisualResourceService>(VisualCapabilityIds.Sprites,sprites.Service.ForPlugin);
            var fontRequests = 0;
            caps.RegisterScoped<IVisualResourceService>(VisualCapabilityIds.Fonts, context =>
            {
                if (++fontRequests == 1) throw new IOException("First scene discovery interrupted.");
                return fonts.Service.ForPlugin(context);
            });
            using var host=new PluginHost(caps,main,events,log,temp.FullName);
            var consumer=new Consumer();
            Check(host.Register(consumer).Success);
            Check(host.Register(new ThemePlugin()).Success);
            Check(host.Enable("test.consumer").Success);
            Check(host.Enable("basic.theme").Success);
            var client=consumer.Client!.Lookup<IPluginDataService>(new("basic.theme.library",new(1,0)));
            if (!client.Available) throw new Exception("Library unavailable: "+client.Error+" "+log.Last);
            var peer=client.Service!;
            int frame=0;
            void Tick()
            {
                main.Pump(32);
                events.Publish(new FrameUpdate(++frame));
                sprites.Refresh(); fonts.Refresh();
            }
            Check(SpinWait.SpinUntil(() =>
            {
                Tick();
                var data=peer.Invoke(new("list"));
                return data.Success && data.Value!.Value=="sky" && data.Value.Fields?.Count==2;
            },TimeSpan.FromSeconds(4)));
            Check(background.Current != background.Original && title.Current == title.Original);
            Equal(1, fontRequests);
            events.Publish(new FrameUpdate(frame + 0.5));
            Equal(1, fontRequests);
            Tick();
            Equal(2, fontRequests);
            Check(background.Current!=background.Original && title.Current==fonts.Backend.Font);
            Check(wrong.Writes==0 && left.Writes==0 && right.Writes==0 && colors.Current is null);
            Equal(2,sprites.Backend.Created.Count); // one shared texture + one sprite
            Result<ServiceData> Select(string id) =>
                peer.Invoke(new("select",new Dictionary<string,string>{{"id",id}}));
            Check(!Select("not-installed").Success);
            for(int n=0;n<10;n++)
            {
                Equal("rose",Need(Select("rose")).Value);
                Tick();
                Check(background.Current==background.Original && title.Current==title.Original);
                Equal(new ResourceColor(1,0,128f/255f,128f/255f),colors.Current);
                Equal("sky",Need(Select("sky")).Value);
                Tick();
                Check(colors.Current is null && background.Current!=background.Original && title.Current==fonts.Backend.Font);
                Equal(2,host.GetResourceCounts().Single(x=>x.PluginId=="basic.theme").Scopes);
                sprites.FlushCleanup(); fonts.FlushCleanup();
            }
            scene.Value=new("LevelList",null,null,false) { SceneGeneration=2,SessionId="theme" };
            events.Publish(new GameSceneChanged("MainMenu","LevelList"){SceneGeneration=2,SessionId="theme"});
            Tick();
            Check(background.Current==background.Original && title.Current==title.Original && wrong.Writes==0);
            Equal("rose",Need(Select("rose")).Value);
            Tick();
            Check(colors.Current is not null && host.Disable("basic.theme").Success && colors.Current is null);
            Check(!consumer.Client.Lookup<IPluginDataService>(new("basic.theme.library",new(1,0))).Available);
            bool withdrawn=false;
            try { peer.Invoke(new("list")); }
            catch(InvalidOperationException error) when(error.Message.Contains("ServiceUnavailable",StringComparison.Ordinal))
            { withdrawn=true; }
            Check(withdrawn);
            using var saved=JsonDocument.Parse(File.ReadAllBytes(index));
            Equal("rose",saved.RootElement.GetProperty("selected").GetString());
            Equal(0,host.GetResourceCounts().Single(x=>x.PluginId=="basic.theme").Scopes);
        }
        finally { temp.Delete(true); }
    }

    private sealed class Log : ILogger
    {
        public string? Last;
        void ILogger.Log(LogLevel level,string message,Exception? exception) => Last=message+exception;
    }
    private sealed class Scene : IGameStateService
    {
        public GameStateSnapshot Value=new("MainMenu",null,null,false){SceneGeneration=1,SessionId="theme"};
        public Result<GameStateSnapshot> GetSnapshot()=>Result<GameStateSnapshot>.Ok(Value);
    }
    private sealed class Consumer : IRizPlugin
    {
        public PluginManifest Manifest=>new("test.consumer",new(1,0),new(1,8));
        public IPluginServices? Client;
        public void Enable(IPluginContext context)=>Client=context.GetService<IPluginServices>(InterPluginCapabilityIds.Services).Service!;
        public void Disable()=>Client=null;
    }
    private sealed class Colors : IGameResourceService
    {
        private const string Button="game.menu/button/start/color";
        public ResourceColor? Current;
        public Result<IReadOnlyList<GameResourceTarget>> GetTargets() =>
            Result<IReadOnlyList<GameResourceTarget>>.Ok(new[]{new GameResourceTarget(Button,"color","start")});
        public Result<IResourceOverride> OverrideColor(GameColorOverrideRequest request)
        {
            Equal(Button,request.ResourceKey);
            Current=request.Color;
            return Result<IResourceOverride>.Ok(new Layer(this));
        }
        private sealed class Layer : IResourceOverride
        {
            private readonly Colors _owner;
            internal Layer(Colors owner)=>_owner=owner;
            public string ResourceKey=>Button;
            public void Dispose()=>_owner.Current=null;
        }
    }
}

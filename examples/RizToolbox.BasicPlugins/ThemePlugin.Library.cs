using System.Globalization;
using RizToolbox.Sdk;

namespace RizToolbox.BasicPlugins;

public sealed partial class ThemePlugin
{
    private IPluginStorageService? _storage;
    private ThemeLibrary? _library;
    private Task<Result<ThemeLibrary?>>? _load;
    private IPluginScope? _assets;
    private bool _needImages, _needFonts;

    private void LoadLibrary(PluginRuntime runtime)
    {
        // Standalone Basic configurations keep using the original color settings.
        // Content packs target one known Steam build.
        var context = runtime.Context;
        if (!context.GameBuild.IsKnownBuild || context.GameBuild.GameVersion != "Steam build " + ThemeContent.Build) return;
        _storage = context.GetService<IPluginStorageService>(StorageCapabilityIds.Storage).Service;
        if (_storage is null) return;
        _load = ReadLibrary(_storage.ReadAsync(PluginStorageArea.Data, ThemeContent.IndexFile, context.Lifetime));
        var services = context.GetService<IPluginServices>(InterPluginCapabilityIds.Services);
        if (services.Available && services.Service is not null)
        {
            var registered = services.Service.Publish<IPluginDataService>(context.PluginId + ".library", new(1,0),
                new LibraryView(this));
            if (!registered.Success) runtime.Fail("theme-library-publish", registered.Error);
        }
    }

    private static async Task<Result<ThemeLibrary?>> ReadLibrary(Task<Result<byte[]>> pending)
    {
        try
        {
            var bytes = await pending.ConfigureAwait(false);
            if (bytes.Success) return Result<ThemeLibrary?>.Ok(ThemeLibrary.Read(bytes.Value!));
            return bytes.Error!.Code == ErrorCode.TargetMissing
                ? Result<ThemeLibrary?>.Ok(null) : Result<ThemeLibrary?>.Fail(bytes.Error);
        }
        catch (Exception error)
        {
            return Result<ThemeLibrary?>.Fail(new(ErrorCode.ContentInvalid,error.Message));
        }
    }

    private bool Ready(PluginRuntime runtime)
    {
        if (_load is null) return true;
        if (!_load.IsCompleted) return false;
        var result = _load.GetAwaiter().GetResult();
        _load = null;
        if (!result.Success)
        {
            _configurationReady = false;
            runtime.Fail("theme-library", result.Error);
            return false;
        }
        if (result.Value is { } library) Select(library);
        return true;
    }

    private void Select(ThemeLibrary library)
    {
        ReleaseTheme();
        _library = library;
        var pack = library.Current;
        _settings = new ThemeSettings
        {
            Color = pack.Color is null ? new(0,0,0,0) : ParseColor(pack.Color),
            Priority = pack.Priority, IncludeMenuButtons = pack.MenuButtons, TargetKeys = pack.Targets.ToArray()
        };
        _configurationReady = true;
        _nextTargetRead = 0;
        _lastWaiting = null;
    }

    private static ResourceColor ParseColor(string hex)
    {
        float Byte(int start) => int.Parse(hex.AsSpan(start,2),NumberStyles.HexNumber,CultureInfo.InvariantCulture)/255f;
        return new(Byte(1),Byte(3),Byte(5),hex.Length==9 ? Byte(7) : 1f);
    }

    private sealed class LibraryView : IPluginDataService
    {
        private readonly ThemePlugin _owner;
        public LibraryView(ThemePlugin owner) => _owner=owner;
        public Result<ServiceData> Invoke(ServiceRequest request)
        {
            if (_owner._runtime is not { IsActive:true } || _owner._storage is null)
                return Result<ServiceData>.Fail(ErrorCode.ScopeExpired,"Theme mod disabled.");
            if (_owner._load is not null)
                return Result<ServiceData>.Fail(ErrorCode.NotReady,"Theme index is loading.",retryable:true);
            if (_owner._library is not { } library)
                return Result<ServiceData>.Fail(ErrorCode.TargetMissing,"No imported theme available.");
            if (request.Operation=="list")
                return Result<ServiceData>.Ok(new(library.Selected,library.Items.ToDictionary(x=>x.Id,x=>x.Name)));
            if (request.Operation!="select" || request.Arguments is not { Count:1 } ||
                !request.Arguments.TryGetValue("id",out var id) || !library.Items.Any(x=>x.Id==id))
                return Result<ServiceData>.Fail(ErrorCode.InvalidArgument,"Unknown installed theme.");
            if (_owner._cleanupUnconfirmed)
                return Result<ServiceData>.Fail(ErrorCode.MutationWriteFailed,"Restart before changing themes.");
            if (id != library.Selected)
            {
                var selected = library with { Selected=id };
                var saved = _owner._storage.Write(PluginStorageArea.Data,ThemeContent.IndexFile,selected.Encode());
                if (!saved.Success) return Result<ServiceData>.Fail(saved.Error!);
                _owner.Select(selected);
            }
            return _owner._cleanupUnconfirmed
                ? Result<ServiceData>.Fail(ErrorCode.MutationWriteFailed,"Saved for next start. Restart required.")
                : Result<ServiceData>.Ok(new(id));
        }
    }

    private void BindAssets(PluginRuntime runtime,ThemeContent pack)
    {
        if (_assets is not { IsActive:true } scope)
        {
            _needImages = pack.Images.Any(x => x.Scene == runtime.Scene);
            _needFonts = pack.Fonts.Any(x => x.Scene == runtime.Scene);
            if (!_needImages && !_needFonts) return;
            scope = _assets = runtime.Context.CreateScope("theme-assets", ScopeLifetime.Scene);
        }
        // A first discovery can fail while the scene is loading. The existing pulse
        // retries only missing services, never an asset that already acquired a lease.
        if (_needImages && runtime.Service<IVisualResourceService>(scope, VisualCapabilityIds.Sprites, "theme-images") is { } sprites)
        {
            _needImages = false;
            foreach (var group in pack.Images.Where(x => x.Scene == runtime.Scene).GroupBy(x => x.Png, StringComparer.Ordinal))
            {
                var texture = sprites.LoadPng(new(VisualFileArea.PluginData,pack.ImagePath(group.Key)));
                if (!texture.Success) { runtime.Fail("theme-png", texture.Error); continue; }
                var sprite = sprites.CreateSprite(texture.Value!.Asset);
                if (!sprite.Success) { runtime.Fail("theme-sprite",sprite.Error); continue; }
                foreach(var image in group) Bind(sprites,sprite.Value!,"sprite",image.Name);
            }
        }
        if (_needFonts && runtime.Service<IVisualResourceService>(scope, VisualCapabilityIds.Fonts, "theme-fonts") is { } text)
        {
            _needFonts = false;
            foreach (var group in pack.Fonts.Where(x => x.Scene == runtime.Scene).GroupBy(x => x.Builtin, StringComparer.Ordinal))
            {
                var font = text.LoadBuiltinFont(group.Key);
                if (!font.Success) { runtime.Fail("theme-font",font.Error); continue; }
                foreach(var label in group) Bind(text,font.Value!,"font",label.Name);
            }
        }

        void Bind(IVisualResourceService service,IVisualAssetLease asset,string kind,string name)
        {
            var query = new TargetQuery(Key:$"game.visual/{kind}/name/{name}",Scene:runtime.Scene);
            var bind = service.BindOverride(query,asset,pack.Priority);
            if (!bind.Success) runtime.Fail("theme-bind-"+kind,bind.Error);
        }
    }
}

using System.Runtime.InteropServices;
using System.Security.Cryptography;
using RizToolbox.Adapter.Gameplay;
using RizToolbox.Runtime;
using RizToolbox.Runtime.Hooks;
using RizToolbox.Sdk;
using A = RizToolbox.Runtime.NativeRuntime.Arg;

namespace RizToolbox.Adapter.UiInput;

internal sealed partial class NativeUiInputBackend
{
    internal const string OpenOfficialLevelList = "game.main-menu.open-official-level-list";
    internal const string ContinueStockTitle = "game.title.continue";
    internal const string SelectOfficialEasy = "game.level-list.select-official-easy/";
    internal const string PlayOfficialEasy = "game.level-list.play-official-easy/";

    private Result NavigateOfficialProbe(string target)
    {
        try
        {
            if (!HasStockNavigationProfile)
                throw new UiBackendException(ErrorCode.UnsupportedBuild, "This command requires the pinned Steam Windows x64 build.");
            if (_readingOfficialChart) throw new UiBackendException(ErrorCode.Conflict, "An official chart operation is already in progress.");
            if (target is OpenOfficialLevelList or ContinueStockTitle)
            {
                _readingOfficialChart = true;
                try
                {
                    if (target == ContinueStockTitle) OpenStockTitle();
                    else OpenStockLevelList();
                }
                finally { _readingOfficialChart = false; }
                return Result.Ok();
            }
            var playing = target.StartsWith(PlayOfficialEasy, StringComparison.Ordinal);
            var chartId = target[(playing ? PlayOfficialEasy.Length : SelectOfficialEasy.Length)..];
            if (!IsOfficialEasyId(chartId)) throw new UiBackendException(ErrorCode.InvalidArgument, "A bounded, exact official EASY chart ID is required.");
            if (playing)
            {
                var observed = ReadOfficialChartSelection();
                if (!observed.Success) return Result.Fail(observed.Error!);
                if (observed.Value!.ChartId != chartId) throw new UiBackendException(ErrorCode.TargetExpired, "The selected chart does not match the requested official chart.");
                var submit = UseOfficialChart(OfficialChartUse.SubmitProbe, observed.Value);
                return submit.Success ? Result.Ok() : Result.Fail(submit.Error!);
            }
            _readingOfficialChart = true;
            try { SelectStockChart(chartId); }
            finally { _readingOfficialChart = false; }
            return Result.Ok();
        }
        catch (UiBackendException error) { return Fail(error.Code, error.Message, error.Code == ErrorCode.NavigationUnavailable); }
        catch (TargetExpiredException error) { return Fail(ErrorCode.TargetExpired, error.Message); }
        catch (Exception error) when (error is MissingMemberException or UnsupportedSignatureException)
        { return Fail(ErrorCode.UnsupportedSignature, error.Message); }
        catch (Exception error) { return Fail(ErrorCode.InternalError, error.Message); }
        Result Fail(ErrorCode code, string message, bool retryable = false)
            => Result.Fail(new(code, message, UiInputCapabilityIds.Navigation, target, retryable));
    }

    internal static bool IsOfficialEasyId(string value) => value.Length is > 9 and <= 160
        && value.StartsWith("chart.", StringComparison.Ordinal) && value.EndsWith(".EZ", StringComparison.Ordinal)
        && value.All(c => c is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or '_' or '.' or '-');

    // Verify the game entry the probe calls. Its own downstream calls stay on
    // the live game route, which may include framework-owned observation hooks.
    private IntPtr StockProbeMethod(IntPtr cls, string method, string returns, string[] parameters, int rva, int length, string sha)
    {
        if (_officialChartBuild?.GameAssemblySha256 == NativeFirstInstallImageProfile.Steam27110683)
        {
            // The pinned windows retain their instruction layout and widths.
            // Bind the new body hashes before invoking any of these methods.
            (rva, sha) = (method, rva, length) switch
            {
                ("OnPointerClick", 0x15D6D50, 0x28) => (0x15D6E80, "9151948e5a1af587547427ade3ec8df4893ec0e4e202847ce868300697d89a6a"),
                ("get_ClipLength", 0x36B440, 0xB0) => (0x36B440, "e383f992824dd7d30afec196971883564aab4fdd8cedf07752b68069e3c5b30e"),
                ("GetFilteredButtonArrayIndex", 0x3EFF40, 0xD0) => (0x3F0070, "7c6c02915c9f393a9cd4c6f67e818cdbba9c2241a507f04309b484769b3f88ae"),
                ("OnButtonClick", 0x3F0790, 0x50) => (0x3F08C0, "9f300bd1e99e21b37c350d17618c0192c0e529e7317065da2cb2f7ed7aa0d4aa"),
                ("ChangeLevel", 0x3BD770, 0x190) => (0x3BD770, "fa2b2a9750a4b75dc734a6bfc45807d68ab6b1715c7c5f9e4aea5328c5b6bd4c"),
                ("SetChartIndex", 0x3A6740, 0x170) => (0x3A6740, "96ecd07e8b7f75169b4c463350927e063b5060a959f257b9734995cbf3a4c2e5"),
                ("TriggerGameStart", 0x3E7260, 0x60) => (0x3E7390, "bea9645bf9d422883c12e310a82331b64541fe135f1cad81b70f6ec1ab8265ef"),
                _ => throw new UnsupportedSignatureException("The current build has no evidence for this navigation method: " + method)
            };
        }
        var module = GameplayClockNativeProfile.RequireMappedModule();
        var info = _api.InspectDeclaredMethod(cls, method, parameters, returns, module);
        var address = IntPtr.Add(module, rva);
        if (info.Entry?.Address != address || info.InflatedMethod || info.GenericMethod || (info.Flags & 0x410) != 0)
            throw new UnsupportedSignatureException("The actual stock navigation method changed: " + method);
        HookTargetValidation.VerifyExecutable(address, module);
        HookTargetValidation.VerifyReadable(address, checked((nuint)length));
        var bytes = new byte[length];
        Marshal.Copy(address, bytes, 0, length);
        if (!Convert.ToHexString(SHA256.HashData(bytes)).Equals(sha, StringComparison.OrdinalIgnoreCase))
            throw new UnsupportedSignatureException("The complete stock navigation body changed: " + method);
        return info.MethodInfo;
    }

    private void OpenStockLevelList()
    {
        if (NavigationReason() is { } reason) throw UnavailableOfficialChart(reason);
        using var menu = Menu();
        var cls = C("Assembly-CSharp.dll", "", "MainMenuControl");
        var page = C("Assembly-CSharp.dll", "", "MainPageButton");
        var predicator = C("Assembly-CSharp.dll", "", "LevelListPredicator");
        if (_api.ObjectClass(menu.Target) != cls) throw UnavailableOfficialChart("The active menu is not the exact stock menu.");
        _api.RequireInstanceFieldLayout(cls, "mainPageButtons", "MainPageButton[]", 0x20);
        _api.RequireInstanceFieldLayout(page, "targetScene", "System.String", 0x48);
        _api.RequireInstanceFieldLayout(page, "predicator", "MainPageButtonPredicator", 0x50);
        using var choices = HoldOfficialObject(_api.Read<IntPtr>(menu.Target, "mainPageButtons"), "stock menu options");
        var buttons = _api.ArrayItems(choices.Target).Take(33).ToArray();
        if (buttons.Length == 0 || buttons.Length > 32) throw UnavailableOfficialChart("The main-menu catalog is outside its expected bound.");
        bool IsOfficialPage(IntPtr pointer)
        {
            if (pointer == IntPtr.Zero) return false;
            using var candidate = HoldOfficialObject(pointer, "stock menu page", page);
            if (_api.ReadString(candidate.Target, "targetScene") != "LevelList") return false;
            using var guard = HoldOfficialObject(_api.Read<IntPtr>(candidate.Target, "predicator"), "stock LevelList predicate", predicator, unity: true);
            return guard.Target != IntPtr.Zero;
        }
        var matches = buttons.Select((pointer, index) => (pointer, index)).Where(value => IsOfficialPage(value.pointer)).ToArray();
        if (matches.Length != 1) throw UnavailableOfficialChart("The actual menu must have exactly one stock LevelList item.");
        var chosen = matches[0];
        var parameters = new[] { "System.Int32" };
        var filtered = StockProbeMethod(cls, "GetFilteredButtonArrayIndex", "System.Int32", parameters, 0x3eff40, 0xd0,
            "24f61d7e8003f01e00eb96dce69defd20eb6dca6d0079e0470a7e4c2744b7779");
        if (_api.InvokeValueWithPublication<int>(filtered, menu.Target, A.Value(chosen.index)) < 0)
            throw UnavailableOfficialChart("The stock LevelList action is hidden.");
        var click = StockProbeMethod(cls, "OnButtonClick", "System.Void", parameters, 0x3f0790, 0x50,
            "9f300bd1e99e21b37c350d17618c0192c0e529e7317065da2cb2f7ed7aa0d4aa");
        using var again = Menu();
        if (NavigationReason() is not null || again.Target != menu.Target || _api.Read<bool>(menu.Target, "_onPredicate")
            || _api.Read<IntPtr>(menu.Target, "mainPageButtons") != choices.Target
            || _api.ArrayItems(choices.Target).Skip(chosen.index).FirstOrDefault() != chosen.pointer || !IsOfficialPage(chosen.pointer))
            throw new TargetExpiredException("The exact stock LevelList menu item changed before dispatch.");
        _api.Invoke(click, menu.Target, A.Value(chosen.index));
    }

    private void SelectStockChart(string chartId)
    {
        var scene = RequireOfficialScene();
        var metadata = _officialChartMetadata ??= new OfficialChartMetadata(this);
        using var list = HoldOfficialObject(_api.ReadStatic<IntPtr>(metadata.LevelList, "instance"), "LevelList", metadata.LevelList, unity: true);
        using var loop = HoldOfficialObject(_api.Read<IntPtr>(list.Target, "levelLoopList"), "official level loop", metadata.Loop, unity: true);
        using var card = HoldOfficialObject(_api.Read<IntPtr>(loop.Target, "levelCardControl"), "official level card", metadata.Card, unity: true);
        using var root = HoldOfficialOwner(loop, scene);
        using var listObject = HoldOfficialOwner(list, scene);
        using var cardObject = HoldOfficialOwner(card, scene);
        void Ready()
        {
            RequireOfficialCardOwners(list, loop, card);
            RequireOfficialInputAvailable(loop, card);
            if (RequireOfficialScene() != scene || _api.ReadStatic<IntPtr>(metadata.LevelList, "instance") != list.Target
                || _api.Read<IntPtr>(list.Target, "levelLoopList") != loop.Target || _api.Read<IntPtr>(loop.Target, "levelCardControl") != card.Target
                || !IsCurrentOfficialOwner(loop, root, scene) || !IsCurrentOfficialOwner(list, listObject, scene)
                || !IsCurrentOfficialOwner(card, cardObject, scene) || !_api.Unbox<bool>(_api.CallStatic(metadata.LevelList, "get_LoadOver")))
                throw UnavailableOfficialChart("The stock disc is not currently loaded and stable.");
        }
        Ready();
        var (levelsClass, levelItem) = BindOfficialList(metadata.Loop, "levels", "Level", 0x68);
        _api.RequireInstanceFieldLayout(metadata.Loop, "targetIndex", "System.Int32", 0x84);
        using var levels = HoldOfficialObject(_api.Read<IntPtr>(loop.Target, "levels"), "active stock disc", levelsClass);
        var size = _api.Read<int>(levels.Target, "_size");
        var version = _api.Read<int>(levels.Target, "_version");
        if (size is < 1 or > 512) throw UnavailableOfficialChart("The active stock disc is outside its expected bound.");
        var index = _api.Read<int>(loop.Target, "targetIndex");
        var current = ((index % size) + size) % size;
        using var currentLevel = HoldOfficialObject(_api.Read<IntPtr>(card.Target, "level"), "current official level");
        if (_api.Invoke(levelItem, levels.Target, A.Value(current)) != currentLevel.Target)
            throw UnavailableOfficialChart("The stock card and loop position do not yet agree.");
        var matchLevel = -1;
        var matchChart = -1;
        var matchVersion = 0;
        for (var song = 0; song < size; ++song)
        {
            using var level = HoldOfficialObject(_api.Invoke(levelItem, levels.Target, A.Value(song)), "official level");
            _api.RequireAssignable(metadata.Level, _api.ObjectClass(level.Target));
            using var charts = HoldOfficialObject(_api.Read<IntPtr>(level.Target, "chartInfos"), "official difficulties", metadata.ChartList);
            var count = _api.Read<int>(charts.Target, "_size");
            var chartVersion = _api.Read<int>(charts.Target, "_version");
            if (count is < 0 or > 16) throw UnavailableOfficialChart("The stock difficulty list is outside its expected bound.");
            for (var difficulty = 0; difficulty < count; ++difficulty)
            {
                if (ReadId(charts, difficulty) != chartId) continue;
                if (matchLevel >= 0) throw UnavailableOfficialChart("The official chart occurs more than once in the active disc.");
                (matchLevel, matchChart, matchVersion) = (song, difficulty, chartVersion);
            }
            if (_api.Read<int>(charts.Target, "_version") != chartVersion || _api.Read<IntPtr>(level.Target, "chartInfos") != charts.Target)
                throw new TargetExpiredException("The official difficulty list changed while searching.");
        }
        if (matchLevel < 0) throw new UiBackendException(ErrorCode.OperationUnsupported, "The requested official chart is absent from the current stock disc.");
        var parameters = new[] { "System.Int32" };
        var method = matchLevel != current
            ? StockProbeMethod(metadata.Loop, "ChangeLevel", "System.Void", parameters, 0x3bd770, 0x190,
                "f484fa8ba0bd3e8d16523aefdaa16a1162c8f0b2375f262f5088e201449eef33")
            : StockProbeMethod(metadata.Card, "SetChartIndex", "System.Void", parameters, 0x3a6740, 0x170,
                "f841da1f4c3f57521e9c1e79144f5283c2d0c4b76f27f8dbb4a9232a56da5418");
        Ready();
        if (_api.Read<IntPtr>(loop.Target, "levels") != levels.Target || _api.Read<int>(levels.Target, "_version") != version
            || _api.Read<int>(levels.Target, "_size") != size || _api.Read<int>(loop.Target, "targetIndex") != index
            || _api.Read<IntPtr>(card.Target, "level") != currentLevel.Target)
            throw new TargetExpiredException("The official disc or card changed before the original selection call.");
        using var destination = HoldOfficialObject(_api.Invoke(levelItem, levels.Target, A.Value(matchLevel)), "target official level");
        using var targetCharts = HoldOfficialObject(_api.Read<IntPtr>(destination.Target, "chartInfos"), "target official difficulties", metadata.ChartList);
        if (_api.Read<int>(targetCharts.Target, "_version") != matchVersion || ReadId(targetCharts, matchChart) != chartId)
            throw new TargetExpiredException("The target official difficulty changed before selection.");
        if (matchLevel != current) _api.Invoke(method, loop.Target, A.Value(matchLevel - current));
        else if (_api.Read<int>(card.Target, "currentChartIndex") != matchChart)
        {
            _api.Invoke(method, card.Target, A.Value(matchChart));
            if (_api.Read<int>(card.Target, "currentChartIndex") != matchChart)
                throw new UiBackendException(ErrorCode.InvalidGameState, "The original difficulty handler declined the requested chart.");
        }

        string ReadId(NativeRuntime.RootHandle charts, int difficulty)
        {
            using var entry = HoldOfficialObject(_api.Invoke(metadata.ChartItem, charts.Target, A.Value(difficulty)), "official difficulty", metadata.Difference);
            using var chart = HoldOfficialObject(_api.Read<IntPtr>(entry.Target, "chartInfo"), "official chart", metadata.Chart);
            return _api.ReadString(chart.Target, "id");
        }
    }
}

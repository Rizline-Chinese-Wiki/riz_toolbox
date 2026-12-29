using RizToolbox.Sdk;

namespace DeveloperPanel;

public sealed partial class Plugin
{
    private IUiControlHandle? _primary, _secondary, _previous, _next;
    private InstalledMod? _selected;
    private bool _canReload;
    private string _feedback = "";
    private string? _feedbackId;
    private long _appliedRevision = -1;
    private (InstalledMod Target, bool Reload)? _queued;
    private Task<OperationResult<ModActivationReceipt>>? _activation;
    private Task<OperationResult<ModReloadReceipt>>? _replacement;

    private void SelectTab(int tab)
    {
        if (_tab == 5 && tab != 5) StopWatching();
        var mod = _modId;
        ClearRelations();
        ClearModifications();
        if ((tab == RelationsTab && _tab == 1) || (_tab == RelationsTab && tab == 1))
            _modId = mod;
        ClearTree();
        _detail = null;
        _tab = tab;
        _part = tab == 1 && _modId != null && _developer.Read().Value is { } snapshot
            ? Math.Max(0, Array.FindIndex(snapshot.Mods.ToArray(), x => x.Id == _modId)) : 0;
        Move(0);
    }

    private void Move(int direction)
    {
        if (Exploring) { SelectSibling(direction); return; }
        if (_tab == 2 && _detail != null && _developer.Read().Value is { } copy)
        {
            var rows = Capabilities(copy).ToArray();
            int index = Array.FindIndex(rows, x => x.Id == _detail);
            if (index >= 0) _detail = rows[(index + direction + rows.Length) % rows.Length].Id;
            else { _detail = null; _part = 0; }
        }
        else if (_volumeLines != null) _volumePart += direction;
        else _part += direction;
        _selected = null;
        _canReload = false;
        _drawAt = 0;
    }

    private IEnumerable<string> ModRows(DeveloperSnapshot snapshot)
    {
        if (snapshot.ObserverStatus is { } status) yield return status;
        _modId = null;
        if (snapshot.Mods.Count == 0) { yield return "尚无模组记录"; yield break; }
        var row = snapshot.Mods[_part];
        _modId = row.Id;
        var manager = _ctx.Optional<IInstalledModService>(ModManagementCapabilityIds.Installed).Service;
        var live = manager?.Read().Value?.FirstOrDefault(x => x.Id == row.Id);
        yield return $"{live?.State ?? row.State}    {row.Id}";
        yield return $"作用域 {row.Scopes?.ToString() ?? "—"}    资源 {row.RetainedResources?.ToString() ?? "—"}    服务 {row.ServiceViews?.ToString() ?? "—"}";
        if (row.Failure is not null || row.Detail is not null) yield return $"{row.Failure}   {row.Detail}";
        if (_feedbackId == row.Id) yield return _feedback;

        bool changed = row.EntryChanged && (_feedbackId != row.Id || snapshot.Revision != _appliedRevision);
        if (row.RestartRequired == true) yield return "文件发生变化，需重启游戏。";
        else if (changed) yield return "检测到新的 DLL。重载只影响当前进程。";
        if (row.Id == _ctx.Id) yield return "请通过 Creator 管理开发面板。";
        else if (live is null) yield return "未获取到当前模组实例。";
        else if (_ctx.Game.GetSnapshot().Value is not { Scene:"LevelList" or "MainMenu" or "FakeMainMenu", IsPlaying:false, RunId:null })
            yield return "请返回选曲页或主菜单后操作。";
        else if (live.State is InstalledModState.Enabling or InstalledModState.Disabling)
            yield return "正在切换状态，请稍候。";
        else
        {
            _selected = live;
            _canReload = changed && live is { State:InstalledModState.Disabled, ExplicitlyDisabled:true };
            if (changed)
                yield return _canReload ? "点击「重载 DLL」并核对原版弹窗。确认后仍需手动启用。" :
                    "先停用该模组，再点击「重载 DLL」。";
            else if (row.RestartRequired != true) yield return "宿主每 5 秒检查一次文件。";
        }
        yield return "翻页选择模组，点「依赖」查看冲突和停用影响。";
    }

    private void Activation()
    {
        if (Exploring) { ParentBranch(); return; }
        if (_tab == ModificationTab && _presentedTab == ModificationTab)
        {
            if (VolumePage) CloseVolumes();
            else LoadVolumes();
            _drawAt = 0;
            return;
        }
        if (_tab != 1) { SelectTab(1); return; }
        if (_selected is null) { SelectTab(0); return; }
        _queued ??= (_selected, false);
    }

    private void Refresh()
    {
        if (_tab == RelationsTab) { _relationLines = null; _drawAt = 0; return; }
        if (_tab == ModificationTab)
        {
            if (_volumeLines == null) _modificationLines = null;
            else LoadVolumes();
            _drawAt = 0;
            return;
        }
        if (_tab == 4) { EnterBranch(); return; }
        if (_tab == 2 && _developer.Read().Value is { } copy)
        {
            var items = Capabilities(copy).ToArray();
            if (_detail == null) _detail = items.ElementAtOrDefault(_part * 10)?.Id;
            else { _part = Math.Max(0, Array.FindIndex(items, x => x.Id == _detail)) / 10; _detail = null; }
        }
        if (_canReload && _selected is { } target) _queued ??= (target, true);
        _drawAt = 0;
    }

    private void ClearActions()
    {
        _queued = null;
        _appliedRevision = -1;
        _detail = null;
        _replacement = null;
        _activation = null;
    }

    // Close the debug overlay before opening a stock modal. Never block an input
    // callback or wait for a task on the game thread.
    private bool AdvanceAction()
    {
        if (_queued is { } action)
        {
            _queued = null;
            if (!_open || _selected != action.Target || _tab != 1) return true;
            ReleasePage();
            _feedbackId = action.Target.Id;
            var manager = _ctx.Optional<IInstalledModService>(ModManagementCapabilityIds.Installed).Service;
            if (manager is null) _feedback = "模组管理服务已退出。";
            else if (action.Reload) _replacement = manager.RequestReloadAsync(action.Target);
            else _activation = manager.RequestActivationAsync(action.Target, action.Target.ExplicitlyDisabled);
            _drawAt = 0;
        }
        if (_activation is { } change)
        {
            if (!change.IsCompleted) return false;
            _activation = null;
            var result = change.GetAwaiter().GetResult();
            _feedback = result.Success ? $"当前状态    {result.Value!.Current.State}" : Explain(result.Error!);
        }
        if (_replacement is { } reload)
        {
            if (!reload.IsCompleted) return false;
            _replacement = null;
            var result = reload.GetAwaiter().GetResult();
            if (result.Success) _appliedRevision = _developer.Read().Value?.Revision ?? -1;
            _feedback = result.Success ? $"已重载 {result.Value!.Sha256[..16]}…    仍停用" : Explain(result.Error!);
        }
        return true;
    }

    private static string Explain(OperationError error) => error.Code switch
    {
        ErrorCode.Cancelled => "已取消。",
        ErrorCode.TargetExpired => "选曲场景或模组已变化，请重新选择。",
        ErrorCode.InvalidGameState => "请返回选曲页或主菜单后操作。",
        ErrorCode.OperationUnsupported => "当前环境或模组不支持此操作。",
        _ => $"{error.Code}    {error.Message}"
    };
}

using RizToolbox.Sdk;

namespace ModManager;

/// <summary>Stock Settings tab and popups only. No filesystem, loader, or Unity reference.</summary>
public sealed partial class Plugin : RizMod
{
    private ModContext _context = null!;
    private IPluginScope? _frames;
    private Func<OperationError?>? _next;
    private Task? _waiting;
    private double? _since;
    private int _page;

    public override void OnEnable(ModContext context)
    {
        _context = context;
        var tab = context.Menu.AddSettingsButton("manager", "模组", () =>
        {
            if (_frames is null) Home();
        });
        if (!tab.Success) throw new InvalidOperationException(tab.Error!.Message);
        context.Events.Subscribe<GameSceneChanged>(_ => Stop());
    }

    public override void OnDisable() => Stop();

    private void Stop()
    {
        _frames?.Dispose();
        _frames = null;
        _next = null;
        _waiting = null;
        _since = null;
    }

    // Original windows leave the stack after their exit animation. Retry only
    // during a transition, never while idle or after changing scenes.
    private void Schedule(Func<OperationError?> next, Task? waitFor = null)
    {
        _next = next;
        _waiting = waitFor;
        _since = null;
        if (_frames is null)
        {
            _frames = _context.CreateScope("transition", ScopeLifetime.Scene);
            _frames.Events.Subscribe<FrameUpdate>(Tick);
        }
    }

    private void Tick(FrameUpdate frame)
    {
        if (_waiting is { IsCompleted: false }) return;
        if (_next is not { } next) { Stop(); return; }
        _since ??= frame.ElapsedSeconds;
        OperationError? error;
        try { error = next(); }
        catch { Stop(); throw; }
        if (!ReferenceEquals(_next, next)) return;
        if (error is not null && (error.Code is ErrorCode.Conflict or ErrorCode.NotReady) &&
            frame.ElapsedSeconds - _since.Value < 2) return;
        Stop();
        if (error is not null) _context.Log.Log(LogLevel.Warning, error.Message);
    }

    // Only an immediate refusal to open the stock confirmation can be retried.
    // Once accepted, wait for that exact task, even if it outlasts the animation.
    private void Request<T>(Func<CancellationToken, Task<OperationResult<T>>> start,
        Action<OperationResult<T>> finish, bool retryBusy = false, Func<bool>? canStart = null)
    {
        Schedule(() =>
        {
            if (canStart?.Invoke() == false) return null;
            var scene = _frames!;
            var work = start(scene.Lifetime);
            if (!scene.IsActive) return null;
            if (retryBusy && work.IsCompletedSuccessfully && work.Result.Error is { Code: ErrorCode.Conflict } busy)
                return busy;

            Schedule(() =>
            {
                if (work.IsCanceled) finish(OperationResult<T>.Fail(ErrorCode.Cancelled, "Request cancelled."));
                else if (work.Exception is { } failure)
                    finish(OperationResult<T>.Fail(ErrorCode.InternalError, failure.GetBaseException().Message));
                else finish(work.Result);
                return null;
            }, work);
            return null;
        });
    }

    private void Menu(string title, string[] items, Action<int?> answer, int selected = 0, Func<bool>? canOpen = null)
        => Schedule(() => canOpen?.Invoke() == false ? null :
            _context.UI.ShowMenu(new("manage", title, items, selected), answer).Error);

    private void Info(string title, string message, Action back, Action? confirm = null, string id = "info")
        => Schedule(() => _context.Menu.ShowMessage(new(id, title, message), answer =>
        {
            if (answer == UiChoiceAnswer.Confirm && confirm != null) confirm();
            else back();
        }).Error);

    private void Home() => Actions("模组", new (string, Action)[]
    {
        ("已安装", () => Installed(0)),
        ("本地内容", Content),
        ("获取模组", OpenPackages),
        ("关于与诊断", About)
    });

    // Keep the label and its action together, including optional rows.
    private void Actions(string title, IReadOnlyList<(string Label, Action Select)> rows,
        Action? back = null, Func<bool>? canOpen = null)
        => Menu(title, rows.Select(row => row.Label).ToArray(), choice =>
        {
            if (choice is int index) rows[index].Select();
            else back?.Invoke();
        }, canOpen: canOpen);

    private int Page<T>(string title, IReadOnlyList<T> items, int page, Func<T,string> label,
        Action<int> navigate, Action<T> select, Action? back = null)
    {
        int size = items.Count <= 4 ? 4 : 3;
        int pages = (items.Count + size - 1) / size;
        page = Math.Clamp(page, 0, pages - 1);
        var rows = new List<(string, Action)>(4);
        foreach (var item in items.Skip(page * size).Take(size))
            rows.Add((Short(label(item), 38), () => select(item)));
        if (pages > 1)
            rows.Add((page + 1 == pages ? "回到第一页" : "下一页", () => navigate((page + 1) % pages)));
        Actions($"{title}    {page + 1}/{pages}", rows, back ?? Home);
        return page;
    }

    private void Error(OperationError reason)
    {
        _context.Log.Log(LogLevel.Warning, reason.Message);
        string message = reason.Code switch
        {
            ErrorCode.TargetExpired => "文件、模组或场景已变化，请重新选择。",
            ErrorCode.ContentInvalid => "无法读取本地目录，请检查 ZIP 和安装记录。",
            ErrorCode.DependencyUnsatisfied => "无法启用，请检查依赖。",
            ErrorCode.ConfigInvalid => "配置读取或保存失败，已保留当前设置。",
            ErrorCode.Conflict => "设置或模组状态发生冲突，请重新打开页面。",
            _ => "操作未完整完成，请检查实时状态和安装器诊断。"
        };
        Info("模组管理", message + "\n" + reason.Code, Home);
    }

    private static string Short(string text, int limit)
    {
        string plain = new(text.Where(c => !char.IsControl(c) && c is not ('<' or '>')).ToArray());
        if (string.IsNullOrWhiteSpace(plain)) return "未命名";
        return plain.Length <= limit ? plain : plain[..(char.IsHighSurrogate(plain[limit-2]) ? limit-2 : limit-1)] + "…";
    }
}

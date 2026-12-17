using RizToolbox.Adapter.AudioContent;
using RizToolbox.Core;
using RizToolbox.Sdk;
using static Assert;

internal static partial class ContentBatchRegression
{
    private static void WaitForPublication(MainThreadDispatcher main, Task task)
    {
        Check(SpinWait.SpinUntil(() => main.PendingCount != 0 || task.IsCompleted, TimeSpan.FromSeconds(10)));
        Check(!task.IsCompleted && main.PendingCount == 1);
    }

    private static T Finish<T>(MainThreadDispatcher main, Task<T> task)
    {
        Check(SpinWait.SpinUntil(() =>
        {
            main.Pump();
            return task.IsCompleted;
        }, TimeSpan.FromSeconds(10)));
        return task.GetAwaiter().GetResult();
    }

    private static void BackgroundSnapshot()
    {
        using var f = new ChartFixture();
        using var c = f.Context();
        var approvals = 0;
        using var store = new LocalContentService(f.Main, new(_ =>
        {
            f.Main.VerifyAccess(); approvals++; return f.Directory;
        }, _ => throw new InvalidOperationException("Unused area accessed.")));
        store.SetChartParser(new CallbackParser(f.Parser, f.Main.VerifyAccess));
        var batch = store.BatchForPlugin(c);
        var deps = new[] { Dep("parent") };
        var requests = new[] { Chart("child", deps), Chart("parent") };
        var task = batch.RegisterBatchAsync(requests);
        deps[0] = Dep("missing"); requests[1] = Chart("changed");
        WaitForPublication(f.Main, task);
        Equal(0, f.Parser.Created.Count); Equal(0, Published(store, c));
        Equal(1, approvals);
        using var group = Need(Finish(f.Main, task));
        Equal("parent", group.Contents[0].Dependencies.Single().Id);
        Equal("parent", group.Contents[1].Content.Id);
        Equal(2, approvals); Equal(2, f.Parser.Created.Count);
        Equal(2, Published(store, c));
        var bounded = new ChangingCount();
        using var extra = Need(Finish(f.Main, batch.RegisterBatchAsync(bounded)));
        Equal(1, bounded.CountReads);
        Equal(ErrorCode.WrongThread, Task.Run(() => batch.RegisterBatchAsync(requests)).GetAwaiter().GetResult().Error!.Code);
    }

    private static void BackgroundConflict()
    {
        using var f = new ChartFixture();
        using var c = f.Context();
        var batch = f.Content.BatchForPlugin(c);
        var parent = f.Register(c, "base");
        var pending = batch.RegisterBatchAsync(new[] { Chart("child", Dep("base")) });
        WaitForPublication(f.Main, pending);
        parent.Dispose();
        using var replacement = f.Register(c, "base");
        Equal(ErrorCode.ContentInvalid, Finish(f.Main, pending).Error!.Code);
        Equal(2, f.Parser.Created.Count);
        var conflict = batch.RegisterBatchAsync(new[] { Chart("one"), Chart("two") });
        WaitForPublication(f.Main, conflict);
        using var other = f.Register(c, "two");
        Equal(ErrorCode.Conflict, Finish(f.Main, conflict).Error!.Code);
        Equal(3, f.Parser.Created.Count); Equal(2, Published(f.Content, c));
    }

    private static void BackgroundChanges()
    {
        using var f = new ChartFixture();
        using var c = f.Context();
        var root = f.Directory;
        using var store = new LocalContentService(f.Main, new(_ => root, _ => null));
        store.SetChartParser(f.Parser);
        var batch = store.BatchForPlugin(c);
        var task = batch.RegisterBatchAsync(new[] { Chart("chart") });
        WaitForPublication(f.Main, task);
        store.SetChartParser(null); store.SetChartParser(f.Parser);
        Equal(ErrorCode.ContentInvalid, Finish(f.Main, task).Error!.Code);
        var moved = batch.RegisterBatchAsync(new[] { Chart("chart") });
        WaitForPublication(f.Main, moved);
        root = Path.Combine(f.Directory, "other");
        Equal(ErrorCode.ContentInvalid, Finish(f.Main, moved).Error!.Code);
        Equal(0, f.Parser.Created.Count); Equal(0, store.RetainedCount);
    }

    private static void BackgroundCancellation()
    {
        using var f = new ChartFixture();
        using var c = f.Context();
        using var cancel = new CancellationTokenSource();
        var view = f.Content.BatchForPlugin(c);
        var queued = view.RegisterBatchAsync(new[] { Chart("queued") }, cancel.Token);
        WaitForPublication(f.Main, queued);
        cancel.Cancel();
        Equal(ErrorCode.Cancelled, Finish(f.Main, queued).Error!.Code);
        Equal(0, f.Parser.Created.Count);
        using var late = new CancellationTokenSource();
        c.OnOwn = x => { if (x is ILocalContentBatchRegistration) late.Cancel(); };
        var prepared = view.RegisterBatchAsync(new[] { Chart("a"), Chart("b") }, late.Token);
        Equal(ErrorCode.Cancelled, Finish(f.Main, prepared).Error!.Code);
        Equal(2, f.Parser.Created.Count);
        Check(f.Parser.Created.All(x => x.Disposed));
        Equal(0, Published(f.Content, c)); Equal(0, f.Content.RetainedCount);
    }

    private static void BackgroundFailure()
    {
        using var f = new ChartFixture();
        using var c = f.Context();
        var batch = f.Content.BatchForPlugin(c);
        var missing = Chart("second") with { File = new(ContentFileArea.Package, "absent.json") };
        var result = Finish(f.Main, batch.RegisterBatchAsync(new[] { Chart("first"), missing }));
        Equal(ErrorCode.ContentInvalid, result.Error!.Code);
        Equal(0, f.Parser.Created.Count);
        using var valid = Need(Finish(f.Main, batch.RegisterBatchAsync(new[] { Chart("first") })));
        Equal(1L, valid.Revision);
    }

    private static void BackgroundQueue()
    {
        using var f = new ChartFixture();
        using var c = f.Context();
        using var cancel = new CancellationTokenSource();
        var batch = f.Content.BatchForPlugin(c);
        var tasks = Enumerable.Range(0, LocalContentService.MaximumPendingBatches)
            .Select(i => batch.RegisterBatchAsync(new[] { Chart("q" + i) }, cancel.Token)).ToArray();
        WaitForPublication(f.Main, tasks[0]);
        var overflow = batch.RegisterBatchAsync(new[] { Chart("overflow") });
        Check(overflow.IsCompleted);
        Equal(ErrorCode.QueueFull, overflow.GetAwaiter().GetResult().Error!.Code);
        cancel.Cancel();
        foreach (var result in Finish(f.Main, Task.WhenAll(tasks))) Equal(ErrorCode.Cancelled, result.Error!.Code);
        Equal(0, f.Parser.Created.Count);
        using var ok = Need(Finish(f.Main, batch.RegisterBatchAsync(new[] { Chart("fresh") })));
        Check(ok.IsPublished && f.Main.PendingCount == 0);
    }

    private static void BackgroundShutdown()
    {
        foreach (var shutdown in new[] { false, true })
        {
            using var f = new ChartFixture();
            using var c = f.Context();
            var pending = f.Content.BatchForPlugin(c).RegisterBatchAsync(new[] { Chart("retired") });
            WaitForPublication(f.Main, pending);
            if (shutdown) f.Content.Dispose(); else c.Dispose();
            Equal(shutdown ? ErrorCode.Cancelled : ErrorCode.ScopeExpired, Finish(f.Main, pending).Error!.Code);
            Equal(0, f.Parser.Created.Count); Equal(0, f.Content.RetainedCount);
        }
    }

    private static void BackgroundWave()
    {
        using var f = new Fixture();
        using var c = f.Context();
        var approved = true;
        using var store = new LocalContentService(f.Main, new(_ =>
        {
            f.Main.VerifyAccess(); return approved ? f.Directory : null;
        }, _ => null));
        var indexed = f.Request("wave") with { FormatVersion = 2 };
        using var group = Need(Finish(f.Main, store.BatchForPlugin(c).RegisterBatchAsync(new[] { indexed, f.Request("pcm") })));
        using var acquired = Need(store.AcquireValidated(group.Contents[0].Content, "test"));
        var wave = (IndexedWave)acquired.Payload;
        wave.Open(default).Release();
        approved = false;
        Throws<InvalidDataException>(() => wave.Open(default));
    }
}

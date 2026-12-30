using RizToolbox.Sdk;

namespace ModManager;

public sealed partial class Plugin
{
    private void OpenPackages()
    {
        if (!_context.Optional<IPackageCatalogService>(PackageCapabilityIds.Catalog).Available)
        {
            Info("获取模组", "退出游戏，打开 RizToolbox.exe。\n选择「导入 ZIP」，选中模组、曲包或主题 ZIP。\n重新启动后查看「已安装」或「本地内容」。", Home);
            return;
        }
        Request(token => _context.Packages.QueryAsync(token), result =>
        {
            if (result.Success) Packages(result.Value!);
            else Error(result.Error!);
        });
    }

    private void Packages(PackageCatalogSnapshot data)
    {
        Actions("获取模组", new (string, Action)[]
        {
            ($"收件箱   {data.Archives.Count}", () => Archives(0, null)),
            ($"更新或卸载   {data.ManagedMods.Count}", () => Managed(0)),
            ($"待办   {data.Pending.Count}", () => Pending(0)),
            (data.Skipped == 0 ? "如何导入" : $"如何导入   已跳过 {data.Skipped} 项", Help)
        }, Home);

        void Help() => Info("导入本地 ZIP",
            "把可信的模组、主题或单曲 ZIP 放入游戏目录的\nBepInEx/RizToolbox/Inbox\n重新打开「获取模组」并选择文件。退出游戏后在安装器「待办」中确认。", Home);

        void Archives(int page, ManagedModPackage? target)
        {
            if (data.Archives.Count == 0) { Help(); return; }
            PackageRequest? Queued(PackageArchive file) => data.Pending.FirstOrDefault(p => p.Archive?.Name == file.Name);
            Page("收件箱", data.Archives, page, x => Label(Queued(x), x.Name), p => Archives(p, target), item =>
            {
                if (Queued(item) is { } queued) Review(queued);
                else ConfirmRequest(target == null ? PackageChange.Import : PackageChange.Update, item, target);
            });
        }
        void Managed(int page)
        {
            if (data.ManagedMods.Count == 0)
            {
                Info("更新或卸载", "没有可管理的外部模组。这里只列出安装器已记录归属的导入包。\n随包功能可在「已安装」启停。", Home);
                return;
            }
            PackageRequest? Queued(ManagedModPackage mod) => data.Pending.FirstOrDefault(p => p.Target?.Id == mod.Id);
            Page("更新或卸载", data.ManagedMods, page, x => Label(Queued(x), $"{x.Id}   v{x.Version}"), Managed, item =>
            {
                if (Queued(item) is { } queued) { Review(queued); return; }
                Actions(Short(item.Id, 38), new (string, Action)[]
                {
                    ("从收件箱更新", () => Archives(0, item)),
                    ("卸载并保留配置", () => ConfirmRequest(PackageChange.Remove, null, item))
                }, () => Managed(page));
            });
        }
        static string Label(PackageRequest? request, string name) =>
            request == null ? name : "待" + ChangeName(request.Change) + "  " + name;
        void Pending(int page)
        {
            if (data.Pending.Count == 0) { Info("待办", "没有待确认的更改。", Home); return; }
            Page("待办", data.Pending, page, x => ChangeName(x.Change) + "  " + (x.Target?.Id ?? x.Archive?.Name),
                Pending, Review);
        }
        void Review(PackageRequest item)
        {
            if (item.RequestedBy != _context.Id)
            {
                Info("待办", "此请求来自 " + Short(item.RequestedBy, 46) + "。请在安装器中确认或撤销。", OpenPackages);
                return;
            }
            ConfirmRequest(item.Change, item.Archive, item.Target, item);
        }
    }

    private static string ChangeName(PackageChange change) => change switch
    {
        PackageChange.Import => "导入", PackageChange.Update => "更新", PackageChange.Remove => "卸载", _ => "未知"
    };

    private void ConfirmRequest(PackageChange change, PackageArchive? file, ManagedModPackage? target,
        PackageRequest? withdraw = null)
    {
        string title = withdraw != null ? "撤销待办" : "申请" + ChangeName(change);
        string message = (target == null ? "" : Short(target.Id, 52) + "  v" + target.Version + "\n") +
            (file == null ? "" : Short(file.Name, 70) + "\n") +
            (withdraw != null ? "撤销这条" + ChangeName(change) + "申请？原文件将保留。" : "加入待办？退出游戏后仍需在安装器确认。");
        Info(title, message, Home, Submit, id: "request");

        void Submit() => Request(token => withdraw != null
            ? _context.Packages.WithdrawAsync(withdraw, token)
            : _context.Packages.RequestAsync(change, file, target, token), result =>
        {
            if (result.Error?.Code == ErrorCode.Conflict)
                Info("获取模组", "申请未完成。请检查待办是否重复或已满，或等当前操作结束后重试。", OpenPackages);
            else if (!result.Success) Error(result.Error!);
            else Info("获取模组", withdraw != null ? "已撤销待办，原文件保留。" :
                "已加入待办。退出游戏后打开 RizToolbox.exe，点「待办」核对并确认。当前模组没有变动。", Home);
        });
    }
}

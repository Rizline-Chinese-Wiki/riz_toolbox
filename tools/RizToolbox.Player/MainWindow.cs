using RizToolbox.Community;
using RizToolbox.Installation;

namespace RizToolbox.Player;

internal sealed class MainWindow : Form
{
    private readonly PlayerBundle _bundle;
    private readonly PlayerInstaller _installer;
    private readonly Banner _banner;
    private readonly Label _title = Caption("游戏目录", 11, true);
    private readonly Label _target = Caption("正在查找 Steam 游戏库…", 9);
    private readonly Label _summary = Caption("随包模组", 11, true);
    private readonly Label _count = Caption("", 9);
    private readonly Label _result = Caption("", 9);
    private readonly TextBox _path = new() { ReadOnly = true, BorderStyle = BorderStyle.FixedSingle,
        BackColor = Color.White, ForeColor = Design.Ink, AccessibleName = "律动轨迹游戏目录" };
    private readonly Button _choose = ActionButton("选择目录");
    private readonly Button _scan = ActionButton("重新检测");
    private readonly Button _install = ActionButton("安装", primary: true);
    private readonly Button _repair = ActionButton("修复");
    private readonly Button _remove = ActionButton("卸载");
    private readonly Button _review = ActionButton("检查旧插件");
    private readonly Button _import = ActionButton("导入 ZIP");
    private readonly Button _requests = ActionButton("待办");
    private readonly Panel _list = new() { BackColor=Color.White, AutoScroll=true, TabStop=false };
    private readonly ProgressBar _busyBar = new() { Style=ProgressBarStyle.Marquee, MarqueeAnimationSpeed=25, Visible=false };
    private readonly Dictionary<string,ModOption> _rows = new(StringComparer.Ordinal);
    private readonly ToolTip _tips = new() { ShowAlways = true, AutoPopDelay = 12000 };
    private InstallStatus? _status;
    private bool _busy;
    private bool _ready;

    internal MainWindow(PlayerBundle bundle, bool preview = false)
    {
        _bundle = bundle;
        _installer = new(bundle);
        var info = bundle.Manifest;
        AutoScaleMode = AutoScaleMode.None;
        Font = Design.Type(10);
        string edition = info.Variant == "LOCAL" ? "本地游玩" : "本地谱仅浏览";
        Text = $"RizToolbox Player   ·   {info.Version} 预览版   ·   {edition}";
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Design.Paper;
        _banner = new(edition, $"预览版 {info.Version}   ·   Steam {info.TargetSteamBuildId}   ·   Windows x64");
        _target.ForeColor = Design.Muted;
        _target.TextAlign = _count.TextAlign = ContentAlignment.MiddleRight;
        _count.ForeColor = Design.Blue;
        _remove.ForeColor = Color.FromArgb(160, 54, 51);
        _result.AccessibleRole = AccessibleRole.StatusBar;
        _result.ForeColor = Design.Muted;
        _result.AutoEllipsis = true;
        _result.UseMnemonic = false;
        _tips.SetToolTip(_scan,"重新检查游戏版本、运行文件和随包模组，重置未保存的选择。");
        _tips.SetToolTip(_review,"查看 BepInEx 旧插件的版本、依赖与冲突。不会加载插件。");
        _tips.SetToolTip(_repair,"重新写入缺失或有改动的运行文件，并保留改动备份。");
        _tips.SetToolTip(_requests,"核对游戏中申请的 ZIP、更新和卸载。逐项确认后才执行。");
        _tips.SetToolTip(_import,"导入可信的模组、主题或本地谱 ZIP。选择同 ID 的更高版本可更新通过 Player 导入的模组。");
        _tips.SetToolTip(_remove,"保留自行导入的内容和模组配置。");
        Controls.AddRange([_banner,_title,_target,_path,_choose,_scan,_summary,_count,_list,_busyBar,
            _result,_import,_requests,_repair,_remove,_review,_install]);
        int order = 0;
        foreach (Control control in Controls) control.TabIndex = order++;
        foreach (var mod in info.Mods)
        {
            var row = new ModOption(mod.Title, mod.Description) { Checked=mod.Enabled, TabIndex=_rows.Count };
            row.CheckedChanged += (_,_) => UpdateSummary();
            _tips.SetToolTip(row,mod.Id + Environment.NewLine + mod.Description);
            _rows.Add(mod.Id,row);
            _list.Controls.Add(row);
        }
        _choose.Click += async (_,_) =>
        {
            using var dialog = new FolderBrowserDialog { Description = "选择包含 Rizline.exe 的目录",
                UseDescriptionForTitle = true, ShowNewFolderButton = false, InitialDirectory = _path.Text };
            if (dialog.ShowDialog(this)==DialogResult.OK) await RefreshGame(dialog.SelectedPath);
        };
        _scan.Click += async (_,_) => await RefreshGame(_path.Text);
        _install.Click += async (_,_) => await ApplyChanges(false);
        _repair.Click += async (_,_) => await ApplyChanges(true);
        _remove.Click += async (_,_) => await RemovePlayer();
        _review.Click += async (_,_) => await ReviewPlugins(false);
        _import.Click += async (_,_) => await ImportArchive();
        _requests.Click += async (_,_) => await ReviewPending();
        FormClosing += (_,e) => { if (_busy && e.CloseReason==CloseReason.UserClosing) e.Cancel=true; };
        if (!preview) Shown += async (_,_) => await RefreshGame(null);
        var area = Screen.FromPoint(Cursor.Position).WorkingArea;
        MinimumSize = SizeFromClientSize(new(Math.Min(D(728),area.Width-D(36)), Math.Min(D(500),area.Height-D(60))));
        ClientSize = new(Math.Min(D(880),area.Width-D(36)), Math.Min(D(650),area.Height-D(66)));
        _ready=true;
        PerformLayout();
        SetStatus(null);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _tips.Dispose();
        base.Dispose(disposing);
    }
    private int D(int value) => LogicalToDeviceUnits(value);
    internal static Label Caption(string text,int size,bool bold=false) => new()
    {
        Text=text, Font=Design.Type(size,bold), ForeColor=Design.Ink, AutoSize=false,
        TextAlign=ContentAlignment.MiddleLeft, UseMnemonic=false, AutoEllipsis=true
    };
    internal static Button ActionButton(string text,bool primary=false)
    {
        var control = new Button
        {
            Text=text, UseVisualStyleBackColor=false, FlatStyle=FlatStyle.Flat, Cursor=Cursors.Hand,
            BackColor=primary ? Design.Blue : Color.White, ForeColor=primary ? Color.White : Design.Ink,
            Font=Design.Type(9.5f,primary)
        };
        control.FlatAppearance.BorderColor = primary ? Design.Blue : Color.FromArgb(196,211,224);
        control.FlatAppearance.MouseOverBackColor = primary ? Color.FromArgb(0,89,177) : Design.Sky;
        return control;
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        if (!_ready) return;
        var w = ClientSize.Width;
        var h = ClientSize.Height;
        var pad = D(28);
        var right = w-pad;
        var bw = D(100);
        var bh = D(36);
        var gap = D(10);
        var y = D(119);
        _banner.SetBounds(0,0,w,D(75));
        _title.SetBounds(pad,D(84),D(116),D(31));
        _target.SetBounds(pad+D(116),D(84),w-pad*2-D(116),D(31));
        _choose.SetBounds(right-bw*2-gap,y,bw,bh);
        _scan.SetBounds(right-bw,y,bw,bh);
        _path.SetBounds(pad,y+(bh-_path.PreferredHeight)/2,_choose.Left-pad-gap,_path.PreferredHeight);
        _summary.SetBounds(pad,D(171),D(155),D(30));
        _count.SetBounds(pad+D(160),D(171),w-2*pad-D(160),D(30));
        _list.SetBounds(pad,D(207),w-pad*2,Math.Max(D(70),h-D(327)));
        var rowHeight = D(45);
        var scroll = _list.Height < rowHeight*_rows.Count;
        var width = _list.Width - (scroll ? SystemInformation.VerticalScrollBarWidth + D(2) : 0);
        _list.SuspendLayout();
        try
        {
            var top = _list.AutoScrollPosition.Y;
            int i=0;
            foreach (var row in _rows.Values) row.SetBounds(0,top+rowHeight*i++,width,rowHeight);
            _list.AutoScrollMinSize=new(0,rowHeight*_rows.Count);
        }
        finally { _list.ResumeLayout(); }
        _busyBar.SetBounds(pad,h-D(117),w-pad*2,D(4));
        _result.SetBounds(pad,h-D(108),w-pad*2,D(35));
        var bottom = h-D(62);
        _import.SetBounds(pad,bottom,D(104),D(40));
        _requests.SetBounds(_import.Right+gap,bottom,D(76),D(40));
        _repair.SetBounds(_requests.Right+gap,bottom,D(68),D(40));
        _remove.SetBounds(_repair.Right+gap,bottom,D(68),D(40));
        _review.SetBounds(_remove.Right+gap,bottom,D(110),D(40));
        _install.SetBounds(right-D(182),bottom,D(182),D(40));
    }

    private void UpdateSummary()
    {
        _count.Text=$"已选 {_rows.Values.Count(r=>r.Checked)} / {_rows.Count}     ·     未选中的模组将停用";
    }

    private void SetStatus(InstallStatus? state)
    {
        _status=state;
        if (state != null)
        {
            _path.Text = state.Directory;
            _tips.SetToolTip(_path,state.Directory);
            foreach (var (id, row) in _rows) row.Checked=state.Choices[id];
        }
        var match = state?.Fingerprint==_bundle.Fingerprint;
        bool ready = state is { Supported:true, NeedsRecovery:false, Running:false, ActivationError:null, MaintenanceBlock:null } &&
            (!state.HasBepInEx || state.CanMigrate);
        bool needsRepair = state is { RepairFiles.Count: > 0 };
        _target.Text=state switch
        {
            null => "选择包含 Rizline.exe 的游戏目录",
            { NeedsRecovery:true } => "检测到未完成的安装，请先恢复",
            { Running:true } => "游戏正在运行，请退出后重新检测",
            { Supported:false } => "游戏文件不匹配，已停用安装",
            { ActivationError:not null } => "无法读取模组配置",
            { MaintenanceBlock:not null } => "当前无法更新或修复",
            { RepairFiles.Count: > 0 } => $"发现 {state.RepairFiles.Count} 个文件需要修复",
            { HasBepInEx:true, CanMigrate:false } => "此 BepInEx 环境不支持迁移",
            { HasBepInEx:true } => "发现 BepInEx be.789，可备份后迁移",
            { Installed:true } => match ? "已安装   ·   当前版本" : "已安装   ·   有可用更新",
            _ => "游戏版本匹配   ·   可以安装"
        };
        _target.ForeColor=needsRepair || state?.MaintenanceBlock != null ? Color.FromArgb(164,56,30) :
            ready ? Color.FromArgb(0,116,103) : Design.Muted;
        _choose.Enabled=_scan.Enabled=!_busy;
        _repair.Enabled=!_busy && ready && state!.Installed;
        _remove.Enabled=!_busy && state is { Running:false, Installed:true, NeedsRecovery:false };
        _requests.Enabled=_import.Enabled=!_busy && ready && !needsRepair && state!.Installed && match;
        _review.Visible=state is { NeedsRecovery:false } && (state.HasBepInEx || state.PreservedBepInEx);
        _review.Enabled=!_busy && state is { NeedsRecovery:false } && (state.HasBepInEx || state.PreservedBepInEx);
        _install.Enabled=!_busy && ((ready && !needsRepair) || state is { NeedsRecovery:true, Running:false });
        _install.Text=state switch
        {
            { NeedsRecovery:true } => "恢复上次安装",
            { MaintenanceBlock:not null } => "暂不可用",
            { RepairFiles.Count: > 0 } => "请先修复",
            { CanMigrate:true } => "备份并迁移",
            { Installed:true } => match ? "保存模组选择" : "更新并保存",
            _ => "安装 RizToolbox"
        };
        _list.Enabled=!_busy && ready;
        UpdateSummary();
    }

    private void Notice(string message,bool warning=false)
    {
        _result.Text=message;
        _result.ForeColor=warning ? Color.FromArgb(164,56,30) : Design.Muted;
        _tips.SetToolTip(_result,message);
    }
    private bool Confirm(string title,string text) =>
        MessageBox.Show(this,text,title,MessageBoxButtons.YesNo,MessageBoxIcon.Warning,
            MessageBoxDefaultButton.Button2)==DialogResult.Yes;

    private async Task RefreshGame(string? game)
    {
        if (_busy) return;
        _path.Text=game??"";
        await RunBusy("正在检测游戏版本和安装记录…",async () =>
        {
            if (string.IsNullOrWhiteSpace(game)) game=await Task.Run(SteamLibrary.FindRizline);
            if (string.IsNullOrEmpty(game))
            {
                _path.Text="";
                SetStatus(null);
                return "未在 Steam 游戏库中找到律动轨迹，请手动选择目录。";
            }
            _path.Text=game;
            var status = await Task.Run(()=>_installer.InspectForMaintenance(game));
            SetStatus(status);
            if (status.NeedsRecovery) return "恢复会回滚中断的操作，并核对变更前的文件。";
            if (status.Running) return "请先退出律动轨迹，再点「重新检测」检查安装文件。";
            if (!status.Supported) return "仅支持 Steam 27110683。游戏更新后，请先获取适配的 Player。";
            if (status.ActivationError != null) return status.ActivationError;
            if (status.MaintenanceBlock != null) return status.MaintenanceBlock;
            if (status.RepairFiles.Count > 0)
            {
                var missing = status.RepairFiles.Count(f => f.Missing);
                return $"缺少 {missing} 个文件，{status.RepairFiles.Count - missing} 个已改动。点「修复」核对文件并确认。";
            }
            if (status.Installed && !status.Running && status.Fingerprint==_bundle.Fingerprint)
            {
                try
                {
                    int count = await Task.Run(() => _installer.Catalog(game).Pending.Count);
                    if (count > 0) return $"有 {count} 项游戏内申请，请点击「待办」逐项核对。";
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
                { return "无法读取本地收件箱。检查文件夹后点击「重新检测」。"; }
            }
            if (status.HasBepInEx) return "仅保留原有插件和配置。迁移后暂不加载旧插件，卸载时恢复原入口。";
            return status.Installed ? "修改开关后请保存，下次从 Steam 启动时生效。" :
                "安装后照常从 Steam 启动游戏。可以随时回来更改模组选择。";
        }, resetOnFailure:true);
    }

    private async Task RunBusy(string text,Func<Task<string>> perform,bool resetOnFailure=false,bool keepSelection=false)
    {
        if (_busy) return;
        var selection=keepSelection ? _rows.ToDictionary(e=>e.Key,e=>e.Value.Checked) : null;
        _busy=true;
        _busyBar.Visible=true;
        UseWaitCursor=true;
        _choose.Enabled=_scan.Enabled=_install.Enabled=_repair.Enabled=_remove.Enabled=_import.Enabled=_requests.Enabled=_review.Enabled=_list.Enabled=false;
        Notice(text);
        try { Notice(await perform()); }
        catch (Exception error)
        {
            if (resetOnFailure) SetStatus(null);
            else { var game=_path.Text; try { SetStatus(await Task.Run(()=>_installer.InspectForMaintenance(game))); } catch { SetStatus(null); } }
            Notice(error.Message,true);
            MessageBox.Show(this,error.Message,"操作未完成",MessageBoxButtons.OK,MessageBoxIcon.Warning);
        }
        finally
        {
            _busy=false;
            _busyBar.Visible=false;
            UseWaitCursor=false;
            SetStatus(_status);
            if (selection != null)
                foreach (var pair in selection) _rows[pair.Key].Checked=pair.Value;
        }
    }

    private async Task<bool> ReviewPlugins(bool migrate)
    {
        if (_status is not { } state) return false;
        var accepted=false;
        await RunBusy("正在读取旧插件的声明…",async ()=>
        {
            var report=await Task.Run(()=>CommunityCatalog.Inspect(Path.Combine(state.Directory,"BepInEx")));
            UseWaitCursor=false;
            _busyBar.Visible=false;
            using var dialog=new CommunityWindow(report,migrate);
            accepted=dialog.ShowDialog(this)==DialogResult.OK && migrate;
            return migrate && !accepted ? "已取消迁移，原有文件保持不变。" :
                $"识别了 {report.Recognized} 个旧插件入口，未加载任何旧插件。";
        },keepSelection:true);
        return accepted;
    }

    private async Task ApplyChanges(bool repair)
    {
        if (_status is not { } status) return;
        if (status.NeedsRecovery)
        {
            await Change("正在恢复上次安装…",()=>{ _installer.Recover(status.Directory); return "已恢复到操作前的状态。"; });
            return;
        }
        if (status.CanMigrate && !await ReviewPlugins(true)) return;
        if (repair && !Confirm("修复安装", RepairNotice(status))) return;
        var choices = _rows.ToDictionary(x=>x.Key,x=>x.Value.Checked,StringComparer.Ordinal);
        await Change("正在验证安装文件并应用选择…",()=>
        {
            var report = _installer.Apply(status.Directory,choices,status.CanMigrate,repair);
            return report.BackupPath!=null ? "已完成。原文件备份在 " + report.BackupPath :
                $"已保存，更新了 {report.Updated} 个文件。请从 Steam 启动游戏。";
        });
    }

    private string RepairNotice(InstallStatus status)
    {
        var files = status.RepairFiles;
        var lines = files.Take(8).Select(f => (f.Missing ? "缺少    " : "改动    ") + f.Path);
        var details = files.Count == 0 ? "" : string.Join("\n", lines) +
            (files.Count > 8 ? $"\n另有 {files.Count - 8} 个文件" : "") + "\n\n";
        var update = status.Fingerprint == _bundle.Fingerprint ? "" : "同时会更新至此安装器附带的版本。";
        return details + "将补回缺少的文件，备份并还原改动过的随包文件，保存当前模组选择。" + update + "继续吗？";
    }

    private async Task RemovePlayer()
    {
        if (_status is not { } state || !Confirm("卸载 RizToolbox",
            "将移除框架和随包模组，并恢复先前备份的启动文件。自行导入的模组、曲谱与存档会保留。\n\n确认卸载吗？")) return;
        await Change("正在卸载并核对恢复文件…",()=>
        {
            var report=_installer.Uninstall(state.Directory);
            return $"已卸载，移除了 {report.Removed} 个文件，恢复了 {report.Updated} 个文件。";
        });
    }

    private async Task Change(string message,Func<string> action)
    {
        var game=_path.Text;
        await RunBusy(message,async ()=>
        {
            var result=await Task.Run(action);
            SetStatus(await Task.Run(()=>_installer.InspectForMaintenance(game)));
            return result;
        });
    }

    private static string CapabilityNotes(OfflineItem item)
    {
        if (item.CapabilityNotes.Length == 0) return "";
        var lines = item.CapabilityNotes.Take(5).Select(x => x.Length <= 100 ? x : x[..97] + "…");
        return "\n\n" + string.Join("\n", lines) +
            (item.CapabilityNotes.Length > 5 ? $"\n另有 {item.CapabilityNotes.Length - 5} 条提示" : "");
    }

    private async Task ReviewPending()
    {
        if (_status is not { } state) return;
        IPackageInstaller packages = _installer;
        bool theme = false;
        await RunBusy("正在读取游戏中的待办…", async () =>
        {
            var snapshot = await Task.Run(() => packages.Catalog(state.Directory));
            if (snapshot.Pending.Count == 0)
                return snapshot.Skipped > 0 ? $"暂无有效待办，跳过了 {snapshot.Skipped} 个异常条目。" :
                    "暂无待办。可用「导入 ZIP」直接安装，或在游戏的「获取模组」中选择收件箱。";
            UseWaitCursor = false;
            _busyBar.Visible = false;
            using var window = new PackageWindow(snapshot.Pending);
            var answer = window.ShowDialog(this);
            if (window.Selected is not { } selected || answer is not (DialogResult.OK or DialogResult.Ignore))
                return "未更改待办。";
            if (answer == DialogResult.Ignore)
            {
                if (!Confirm("撤销待办", PackageWindow.LabelFor(selected)+"\n\n仅移除本条待办，保留源文件和已安装内容。继续吗？"))
                    return "已保留待办。";
                await Task.Run(() => packages.Dismiss(state.Directory, selected));
                return "已撤销待办。";
            }
            _busyBar.Visible = true;
            UseWaitCursor = true;
            var review = await Task.Run(() => packages.Review(state.Directory, selected));
            UseWaitCursor = false;
            _busyBar.Visible = false;
            var archive = review.Archive;
            var detail = archive == null ? "只移除安装器登记的模组文件，保留配置与存档。" :
                archive.Title + (archive.Dependencies.Length > 0 ? "\n依赖    " + string.Join("、",archive.Dependencies) : "") + CapabilityNotes(archive) +
                "\n\nSHA-256    " + archive.Sha256 + "\n\n" +
                (archive.IsMod ? "此模组能执行本机代码，请确认可信。" +
                    (selected.Target == null ? "导入后将自动启用。" : "将替换当前版本，保留启停选择。") :
                 archive.IsTheme ? "将启用并切换到此主题。" : "同名曲目将自动编号，原曲保留。");
            if (!Confirm("确认" + PackageWindow.Verb(selected), PackageWindow.LabelFor(selected) +
                    "\n发起模组    " + selected.RequestedBy + "\n\n" + detail + "\n\n确认执行此项操作？"))
                return "已保留待办，未修改安装。";
            UseWaitCursor = true;
            _busyBar.Visible = true;
            var applied = await Task.Run(() => packages.ApplyConfirmed(state.Directory, review));
            theme = archive?.IsTheme == true;
            var updated = await Task.Run(() => _installer.InspectForMaintenance(state.Directory));
            SetStatus(updated);
            if (archive is { IsMod:false, IsTheme:false }) return SongNotice(applied, updated);
            return "已" + PackageWindow.Verb(selected) + " " +
                (theme ? archive!.Title : Path.GetFileName(applied)) + "，下次启动游戏时生效。";
        },keepSelection:true);
        if (theme && _rows.TryGetValue("basic.theme",out var row)) row.Checked=true;
    }

    private async Task ImportArchive()
    {
        if (_status is not { } state) return;
        using var dialog = new OpenFileDialog { Filter="RizToolbox 模组、主题或曲谱 (*.zip)|*.zip",
            Title="导入或更新模组，导入主题或曲谱", CheckFileExists=true };
        if (dialog.ShowDialog(this)!=DialogResult.OK) return;
        var file = dialog.FileName;
        await RunBusy("正在检查 ZIP 文件…",async ()=>
        {
            var review=await Task.Run(()=>_installer.ReviewArchive(state.Directory, file));
            var item=review.Archive;
            var update=review.Previous != null;
            var detail=review.Previous is { } previous ?
                $"模组    {previous.Id}\n当前版本    v{previous.Version}\n新版本    v{item.ModVersion}" : item.Title;
            var question=update ? "模组可以执行本机代码，请确认新版来源可信。\n将替换当前版本，保留原有启停选择。确认更新此模组吗？" :
                item.IsTheme ? "将启用「自定义主题」并切换到此主题。保留已导入的其他主题，确认导入吗？" :
                item.IsMod ? "模组可以执行本机代码，请仅安装信任的模组。导入并启用此模组吗？" :
                "同名曲目会自动编号并保留两份。确认导入吗？";
            var dependencies=item.Dependencies.Length>0 ? "\n依赖 " + string.Join("、",item.Dependencies) :
                update ? "\n依赖    无" : "";
            UseWaitCursor=false;
            _busyBar.Visible=false;
            if (!Confirm((update ? "更新模组 " : "导入 ") + item.Id,
                    detail + dependencies + CapabilityNotes(item) + "\n\nSHA-256  " + item.Sha256 + "\n\n" + question))
                return update ? "已取消更新，原有模组保持不变。" : "已取消导入。";
            UseWaitCursor=true;
            _busyBar.Visible=true;
            var installed=await Task.Run(()=>_installer.ApplyArchive(state.Directory, review));
            if (update) return $"已将 {item.Id} 更新至 v{item.ModVersion}，保留了原有启停选择。";
            if (item.IsTheme) return "已导入主题「" + item.Title + "」，下次启动游戏时生效。";
            if (!item.IsMod) return SongNotice(installed, state);
            return "已导入 " + Path.GetFileName(installed) + "，下次从 Steam 启动时生效。";
        },keepSelection:true);
    }

    private static string SongNotice(string installed, InstallStatus state)
    {
        // Import preserves saved choices. Unsaved checkboxes may differ.
        var next = (state.Choices["sample.local-library"], state.Choices["tools.local-catalog"]) switch
        {
            (true, true) => "请在「开始」的选曲页切换到「本地谱」",
            (false, true) => "请勾选「本地曲库」并保存",
            (true, false) => "请勾选「本地谱入口」并保存",
            _ => "请勾选「本地曲库」和「本地谱入口」并保存"
        };
        return $"已导入 {Path.GetFileName(installed)}。{next}。";
    }

    internal object CheckLayout(string output)
    {
        SetStatus(new(@"D:\SteamLibrary\steamapps\common\Rizline",true,false,false,false,false,false,null,
            _bundle.Manifest.Mods.ToDictionary(m=>m.Id,m=>m.Enabled)));
        Notice("安装后照常从 Steam 启动游戏。可以随时回来更改模组选择。");
        FormBorderStyle=FormBorderStyle.None;
        static void CreateHandles(Control parent)
        {
            _=parent.Handle;
            foreach (Control child in parent.Controls) CreateHandles(child);
        }
        CreateHandles(this);
        var sizes = new List<object>();
        foreach (var (w,h) in new[] { (880,650),(728,500) })
        {
            ClientSize=new(D(w),D(h));
            PerformLayout();
            if (_list.Bottom > _result.Top || _install.Left<=_review.Right || _review.Left<=_remove.Right ||
                _requests.Left<=_import.Right || _requests.Right>=_repair.Left ||
                _install.Bottom>ClientSize.Height || _path.Right>_choose.Left || _list.HorizontalScroll.Visible ||
                _rows.Values.Any(row=>row.Width>_list.Width || row.Height<D(35)))
                throw new InvalidOperationException("Player controls overlap.");
            using var image = new Bitmap(ClientSize.Width,ClientSize.Height);
            DrawToBitmap(image, ClientRectangle);
            if (image.GetPixel(D(6),D(6)).ToArgb()!=Design.Ink.ToArgb())
                throw new InvalidOperationException("The Player banner was not rendered.");
            if (!_banner.DetailsFit)
                throw new InvalidOperationException("Player edition or build information was clipped.");
            image.Save(Path.Combine(output,$"player-{w}.png"),System.Drawing.Imaging.ImageFormat.Png);
            sizes.Add(new { Width=ClientSize.Width,Height=ClientSize.Height,Mods=_rows.Count,Scroll=_list.VerticalScroll.Visible });
        }
        var fresh = _status!;
        if (!_install.Enabled || _remove.Enabled || _import.Enabled || _repair.Enabled)
            throw new InvalidOperationException("Fresh installation controls are not ready.");
        SetStatus(fresh with { HasBepInEx=true, CanMigrate=true });
        if (!_review.Enabled || !_install.Enabled) throw new InvalidOperationException("Cannot review a migration.");
        SetStatus(fresh with { HasBepInEx=true, CanMigrate=false });
        if (!_review.Enabled || _install.Enabled) throw new InvalidOperationException("Unsafe migration action.");
        var installed = fresh with { Installed=true, Fingerprint=_bundle.Fingerprint };
        SetStatus(installed);
        foreach (var library in new[] { true, false })
        foreach (var catalog in new[] { true, false })
        {
            var choices = installed.Choices.ToDictionary(pair => pair.Key, pair => pair.Value);
            choices["sample.local-library"] = library;
            choices["tools.local-catalog"] = catalog;
            var note = SongNotice(Path.Combine(output, "my-song-2"), installed with { Choices = choices });
            if (!note.StartsWith("已导入 my-song-2。", StringComparison.Ordinal) ||
                note.Contains("「本地曲库」") != !library || note.Contains("「本地谱入口」") != !catalog ||
                note.Contains("「开始」") != (library && catalog))
                throw new InvalidOperationException("Song import guidance differs from the installed choices.");
        }
        if (!_install.Enabled || !_remove.Enabled || !_import.Enabled || !_requests.Enabled || !_repair.Enabled)
            throw new InvalidOperationException("Maintenance controls unavailable.");
        var damaged = installed with { RepairFiles = [new("missing.dll", true), new("edited.dll", false)] };
        SetStatus(damaged);
        if (_install.Enabled || !_remove.Enabled || _import.Enabled || _requests.Enabled || !_repair.Enabled ||
            !_target.Text.Contains("2 个文件") || !RepairNotice(damaged).Contains("missing.dll") ||
            !RepairNotice(damaged).Contains("edited.dll"))
            throw new InvalidOperationException("Damaged installations must offer repair before updates and imports.");
        SetStatus(installed with { MaintenanceBlock="本地游玩版" });
        if (_install.Enabled || !_remove.Enabled || _repair.Enabled || _import.Enabled || _requests.Enabled || _list.Enabled)
            throw new InvalidOperationException("The wrong Player edition must still allow safe removal.");
        SetStatus(installed with { Running=true });
        if (_install.Enabled || _remove.Enabled || _import.Enabled || _requests.Enabled || _repair.Enabled)
            throw new InvalidOperationException("Changes are available during gameplay.");
        SetStatus(installed with { Supported=false });
        if (_install.Enabled || !_remove.Enabled || _import.Enabled || _repair.Enabled)
            throw new InvalidOperationException("Unknown builds must still allow safe removal.");
        SetStatus(fresh with { NeedsRecovery=true, Supported=false });
        if (!_install.Enabled || _remove.Enabled || _import.Enabled || _repair.Enabled || _list.Enabled)
            throw new InvalidOperationException("Recovery mode must block installation.");
        return sizes;
    }
}

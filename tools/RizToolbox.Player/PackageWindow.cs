using RizToolbox.Sdk;
using static RizToolbox.Player.MainWindow;

namespace RizToolbox.Player;

/// <summary>Shows proposals only. Review reopens the source ZIP and asks the player separately.</summary>
internal sealed class PackageWindow : Form
{
    private readonly Label _heading = Caption("待办", 16, true);
    private readonly Label _notice = Caption("逐项核对后再确认。正在运行的游戏不会加载新文件。", 10);
    private readonly Label _caption = Caption("待核对的内容", 11, true);
    private readonly Label _count = Caption("", 9);
    private readonly Button _dismiss = ActionButton("撤销此项");
    private readonly Button _inspect = ActionButton("核对内容", true);
    private readonly Button _close = ActionButton("关闭");
    private readonly ListBox _items = new()
    {
        BackColor = Color.White, BorderStyle=BorderStyle.None, IntegralHeight=false,
        AccessibleName="游戏内请求", DrawMode=DrawMode.OwnerDrawFixed
    };
    private readonly TextBox _body = new()
    {
        ReadOnly=true, Multiline=true, ScrollBars=ScrollBars.Vertical, WordWrap=true,
        BackColor=Color.White, ForeColor=Design.Ink, BorderStyle=BorderStyle.None,
        AccessibleName="游戏内请求的模组、来源、版本与摘要"
    };
    private bool _ready;
    internal PackageRequest? Selected => _items.SelectedItem as PackageRequest;
    internal static string Verb(PackageRequest r) => r.Change switch
    {
        PackageChange.Import => "导入", PackageChange.Update => "更新", PackageChange.Remove => "卸载",
        _ => throw new InvalidDataException("未知待办。")
    };
    internal static string LabelFor(PackageRequest r) => Verb(r) + "    " +
        (r.Target is { } mod ? mod.Id+"   v"+mod.Version : r.Archive?.Name);

    internal PackageWindow(IReadOnlyList<PackageRequest> requests)
    {
        Text = "RizToolbox   ·   待办";
        StartPosition=FormStartPosition.CenterParent;
        Font=Design.Type(10);
        AutoScaleMode=AutoScaleMode.None;
        BackColor=Design.Paper;
        MinimizeBox=false;
        _count.Text=$"{requests.Count} 项";
        _count.TextAlign=ContentAlignment.MiddleRight;
        _count.ForeColor=Design.Blue;
        _notice.ForeColor=Design.Muted;
        _items.ItemHeight=D(44);
        _items.Format += (_,e)=> { if (e.ListItem is PackageRequest item) e.Value=LabelFor(item); };
        _items.FormattingEnabled=true;
        _items.DrawItem += DrawItem;
        _items.SelectedIndexChanged += (_,_) => ShowDetails();
        _items.Items.AddRange(requests.ToArray());
        _dismiss.DialogResult=DialogResult.Ignore;
        _inspect.DialogResult=DialogResult.OK;
        _close.DialogResult=DialogResult.Cancel;
        CancelButton=_close;
        Controls.AddRange([_heading,_count,_notice,_items,_caption,_body,_dismiss,_inspect,_close]);
        if (_items.Items.Count>0) _items.SelectedIndex=0;
        ShowDetails();
        var area = Screen.PrimaryScreen!.WorkingArea;
        MinimumSize=SizeFromClientSize(new(Math.Min(D(648),area.Width-D(42)),Math.Min(D(458),area.Height-D(70))));
        ClientSize=new(Math.Min(D(808),area.Width-D(42)),Math.Min(D(588),area.Height-D(70)));
        _ready=true;
        PerformLayout();
    }

    private void DrawItem(object? sender,DrawItemEventArgs e)
    {
        if (e.Index<0 || _items.Items[e.Index] is not PackageRequest row) return;
        var bounds=e.Bounds;
        bool selected=(e.State & DrawItemState.Selected)!=0;
        using var paper=new SolidBrush(selected ? Design.Sky : Color.White);
        e.Graphics.FillRectangle(paper,bounds);
        var color=row.Change==PackageChange.Remove ? Color.FromArgb(153,54,47) : Design.Blue;
        Design.TextLine(e.Graphics,Verb(row),Font,color,new(D(14),bounds.Top,D(65),bounds.Height));
        Design.TextLine(e.Graphics,row.Target?.Id??row.Archive!.Name,Font,Design.Ink,
            new(D(79),bounds.Top,bounds.Width-D(222),bounds.Height));
        var tail=row.Target is { } target ? "v"+target.Version : $"{row.Archive!.Bytes/1048576.0:F2} MiB";
        Design.TextLine(e.Graphics,tail,Font,Design.Muted,
            new(bounds.Width-D(132),bounds.Top,D(116),bounds.Height),right:true);
        if ((e.State & DrawItemState.Focus)!=0) e.DrawFocusRectangle();
    }

    private void ShowDetails()
    {
        _inspect.Enabled = _dismiss.Enabled = Selected != null;
        if (Selected is not { } r) { _body.Clear(); return; }
        var lines = new List<string> { "发起模组    " + r.RequestedBy };
        if (r.Target is { } target) lines.Add($"当前版本    {target.Id}    v{target.Version}");
        if (r.Archive is { } file)
        {
            lines.Add($"收件箱    {file.Name}    {file.Bytes:N0} 字节");
            lines.Add("申请时的 SHA-256    " + r.ArchiveSha256);
        }
        else lines.Add("只卸载该模组。保留存档、模组配置和源文件。");
        _body.Lines = lines.ToArray();
    }

    private int D(int value) => LogicalToDeviceUnits(value);
    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        if (!_ready) return;
        int pad=D(24), right=ClientSize.Width-pad, w=right-pad, bottom=ClientSize.Height-D(60);
        _heading.SetBounds(pad,D(12),D(120),D(37));
        _count.SetBounds(right-D(100),D(12),D(100),D(37));
        _notice.SetBounds(pad,D(48),w,D(30));
        _items.SetBounds(pad,D(86),w,Math.Max(D(60), bottom-D(256)));
        _caption.SetBounds(pad,_items.Bottom+D(8),w,D(32));
        _body.SetBounds(pad,_caption.Bottom+D(4),w,bottom-_caption.Bottom-D(20));
        _dismiss.SetBounds(pad,bottom,D(112),D(36));
        _inspect.SetBounds(right-D(128),bottom,D(128),D(36));
        _close.SetBounds(_inspect.Left-D(110),bottom,D(96),D(36));
    }

    internal static void CheckLayout(string output)
    {
        var file = new PackageArchive("Sea Glass.zip",5033164,1);
        var mod = new ManagedModPackage("sample.demo",new(1,0,0),new string('a',64));
        PackageRequest Row(PackageChange change,PackageArchive? archive,ManagedModPackage? previous) =>
            new(Guid.NewGuid(),"riz.mod-manager",change,archive,archive==null?null:new string('b',64),previous);
        using var dialog = new PackageWindow([Row(PackageChange.Import,file,null),
            Row(PackageChange.Update,file,mod),Row(PackageChange.Remove,null,mod)]);
        dialog.FormBorderStyle=FormBorderStyle.None;
        _ = dialog.Handle;
        foreach (Control control in dialog.Controls) _=control.Handle;
        foreach (var (w,h) in new[]{(808,588),(648,458)})
        {
            dialog.ClientSize=new Size(dialog.D(w),dialog.D(h));
            dialog.PerformLayout();
            if (dialog._items.Bottom >= dialog._caption.Top || dialog._body.Bottom >= dialog._inspect.Top ||
                dialog._items.Height < dialog._items.ItemHeight*3 || dialog._dismiss.Right>=dialog._close.Left ||
                dialog._inspect.Left<=dialog._close.Right || dialog.AcceptButton!=null ||
                dialog.Selected?.Change!=PackageChange.Import || !dialog._body.Text.Contains("SHA-256"))
                throw new InvalidOperationException("Package review has unsafe or clipped controls.");
            using var image=new Bitmap(dialog.ClientSize.Width,dialog.ClientSize.Height);
            dialog.DrawToBitmap(image,dialog.ClientRectangle);
            image.Save(Path.Combine(output,$"pending-{w}.png"),System.Drawing.Imaging.ImageFormat.Png);
        }
        dialog._items.SelectedIndex=2;
        if (!dialog._body.Text.Contains("保留存档") || dialog._body.Text.Contains(".zip"))
            throw new InvalidOperationException("Removal shows stale archive details.");
    }
}

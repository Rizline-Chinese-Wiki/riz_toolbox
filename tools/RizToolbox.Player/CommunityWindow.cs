using System.Globalization;
using RizToolbox.Community;
using static RizToolbox.Player.MainWindow;

namespace RizToolbox.Player;

internal sealed class CommunityWindow : Form
{
    private readonly Label _title = Caption("旧插件检查", 15, true);
    private readonly Label _count = Caption("", 9);
    private readonly Label _notice = Caption("", 9);
    private readonly Label _description = Caption("插件详情", 10, true);
    private readonly Button _close = ActionButton("关闭");
    private readonly Button _confirm = ActionButton("备份并迁移", true);
    private readonly ListBox _plugins = new()
    {
        BackColor=Color.White, BorderStyle=BorderStyle.None, IntegralHeight=false,
        AccessibleName="BepInEx 插件列表", DrawMode=DrawMode.OwnerDrawFixed
    };
    private readonly TextBox _details = new()
    {
        ReadOnly=true, Multiline=true, ScrollBars=ScrollBars.Vertical, WordWrap=true,
        BackColor=Color.White, ForeColor=Design.Ink, BorderStyle=BorderStyle.None,
        AccessibleName="文件、依赖和检查结果"
    };
    private readonly bool _migrate;
    private bool _ready;

    internal CommunityWindow(CommunityReport report, bool migrate)
    {
        _migrate=migrate;
        Text="RizToolbox   ·   BepInEx " + report.Engine;
        AutoScaleMode=AutoScaleMode.None;
        StartPosition=FormStartPosition.CenterParent;
        Font=Design.Type(10);
        BackColor=Design.Paper;
        MinimizeBox=false;
        _count.Text=$"识别 {report.Recognized} 个入口    /    {report.WithIssues} 项需检查    /    {report.RequiresInterop} 项引用游戏类型";
        _count.TextAlign=ContentAlignment.MiddleRight;
        _count.ForeColor=Design.Blue;
        _notice.ForeColor=Design.Muted;
        _notice.Text=migrate
            ? "迁移会备份并替换启动文件，保留原插件和配置。此预览版不加载旧插件。卸载 Player 可恢复原入口。"
            : "仅检查文件声明，无法确认插件运行效果。此预览版不加载旧插件。";
        _plugins.ItemHeight=D(40);
        _plugins.DisplayMember=nameof(CommunityItem.Name);
        _plugins.DrawItem+=DrawPlugin;
        _plugins.SelectedIndexChanged+=(_,_)=>SelectPlugin();
        _plugins.Items.AddRange(report.Items);
        _confirm.Visible=migrate;
        _confirm.DialogResult=DialogResult.OK;
        _close.Text=migrate ? "取消" : "关闭";
        _close.DialogResult=DialogResult.Cancel;
        CancelButton=_close;
        Controls.AddRange([_title,_count,_plugins,_description,_details,_notice,_close,_confirm]);
        if (report.Items.Length!=0) _plugins.SelectedIndex=0;
        else _details.Text="未找到旧插件。检查范围为 BepInEx/plugins 下框架目录以外的 DLL。";
        var area=Screen.FromPoint(Cursor.Position).WorkingArea;
        MinimumSize=SizeFromClientSize(new(Math.Min(D(660),area.Width-D(36)),Math.Min(D(470),area.Height-D(66))));
        ClientSize=new(Math.Min(D(818),area.Width-D(36)),Math.Min(D(604),area.Height-D(66)));
        _ready=true;
        PerformLayout();
    }

    private static string Clean(string value)
    {
        // File names and metadata are untrusted. Keep one row per field even with control characters.
        var text=value.Length>2048 ? value[..2048]+"…" : value;
        return new string(text.Select(c=>char.GetUnicodeCategory(c) is UnicodeCategory.Control or
            UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator ? ' ' : c).ToArray());
    }

    private int D(int v)=>LogicalToDeviceUnits(v);

    private void DrawPlugin(object? sender,DrawItemEventArgs e)
    {
        if (e.Index<0 || _plugins.Items[e.Index] is not CommunityItem item) return;
        var selected=(e.State&DrawItemState.Selected)!=0;
        var bounds=e.Bounds;
        using var fill=new SolidBrush(selected ? Design.Sky : Color.White);
        e.Graphics.FillRectangle(fill,bounds);
        var left=D(14);
        var split=bounds.Width-D(147);
        var nameEnd=Math.Max(left+1,split*2/3);
        Design.TextLine(e.Graphics,Clean(item.Name),Font,Design.Ink,
            new(left,bounds.Y,nameEnd-left-D(6),bounds.Height));
        Design.TextLine(e.Graphics,Clean(item.Version??"—"),Font,Design.Muted,
            new(nameEnd,bounds.Y,split-nameEnd,bounds.Height));
        Design.TextLine(e.Graphics,item.State,Font,item.Issues.Length>0 ? Color.FromArgb(148,66,26) : Design.Blue,
            new(split,bounds.Y,bounds.Width-split-left,bounds.Height),right:true);
        if ((e.State & DrawItemState.Focus)!=0) e.DrawFocusRectangle();
    }

    private void SelectPlugin()
    {
        if (_plugins.SelectedItem is not CommunityItem item) return;
        _description.Text=Clean(item.Id??item.Name);
        var lines=new List<string>();
        foreach (var issue in item.Issues) lines.Add("提示    "+Clean(issue));
        if (item.GameReferences.Length>0)
            lines.Add("引用    "+Clean(string.Join("、",item.GameReferences))+"（需要匹配的类型绑定）");
        if (item.Issues.Length==0 && item.GameReferences.Length==0)
            lines.Add("已识别插件声明。尚未验证运行兼容性。");
        lines.Add("文件    "+Clean(item.File));
        if (item.Dependencies.Length>0) lines.Add("依赖    "+Clean(string.Join("、",item.Dependencies)));
        if (item.Sha256.Length!=0) lines.Add("SHA-256    "+item.Sha256);
        _details.Lines=lines.ToArray();
        _details.Select(0,0);
        _details.ScrollToCaret();
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        if (!_ready) return;
        var pad=D(24);
        var right=ClientSize.Width-pad;
        var bottom=ClientSize.Height-D(59);
        var width=right-pad;
        _title.SetBounds(pad,D(11),D(139),D(42));
        _count.SetBounds(_title.Right,D(11),right-_title.Right,D(42));
        _plugins.ItemHeight=D(40);
        _plugins.SetBounds(pad,D(62),width,Math.Max(D(56),bottom-D(287)));
        _description.SetBounds(pad,_plugins.Bottom+D(6),width,D(31));
        _details.SetBounds(pad,_description.Bottom+D(4),width,D(118));
        _notice.SetBounds(pad,_details.Bottom+D(4),width,bottom-_details.Bottom-D(8));
        _confirm.SetBounds(right-D(148),bottom,D(148),D(37));
        _close.SetBounds((_migrate ? _confirm.Left-D(12) : right)-D(94),bottom,D(94),D(37));
    }

    internal void CheckLayout(string output)
    {
        FormBorderStyle=FormBorderStyle.None;
        _=Handle;
        foreach (Control control in Controls) _=control.Handle;
        foreach (var (w,h) in new[] { (818,604),(660,470) })
        {
            ClientSize=new(D(w),D(h));
            PerformLayout();
            if (_confirm.Left<=_close.Right || _notice.Bottom>=_confirm.Top || _notice.Height<D(42) ||
                _plugins.Bottom>=_details.Top || _plugins.Height<_plugins.ItemHeight ||
                _details.Text.Length==0 || _confirm.Bottom>=ClientSize.Height || AcceptButton==_confirm)
                throw new InvalidOperationException("Community inspection controls overlap or have unsafe defaults.");
            using var image=new Bitmap(ClientSize.Width,ClientSize.Height);
            DrawToBitmap(image,ClientRectangle);
            image.Save(Path.Combine(output,$"plugins-{w}.png"),System.Drawing.Imaging.ImageFormat.Png);
        }
    }
}

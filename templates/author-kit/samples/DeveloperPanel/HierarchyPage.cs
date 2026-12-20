using RizToolbox.Sdk;

namespace DeveloperPanel;

public sealed partial class Plugin
{
    // Only click handlers ask Unity for children. Normal panel redraws and
    // moving the highlight within the current page reuse detached rows.
    private readonly Stack<(DeveloperUiNode Parent, int Index)> _parents = new();
    private DeveloperUiPage? _tree;
    private int _cursor;
    private string? _treeError;
    private bool Exploring => _tab == 4 && (_tree is not null || _treeError is not null);

    private void ClearTree()
    {
        _parents.Clear();
        _tree = null;
        _treeError = null;
        _cursor = 0;
    }

    private void ReadBranch(DeveloperUiNode? parent, int index)
    {
        _drawAt = 0;
        var result = _ctx.UI.ReadUiChildren(parent, index / 8 * 8);
        if (!result.Success)
        {
            ClearTree();
            _treeError = result.Error!.Code switch
            {
                ErrorCode.TargetExpired or ErrorCode.InvalidArgument => "控件已改变。请重新读取当前场景。",
                ErrorCode.OperationUnsupported => "此场景或版本暂未开放层级查看。",
                ErrorCode.CapabilityUnavailable => "请启用有效的 Creator 开发会话。",
                _ => $"无法读取层级  {result.Error.Code}  {result.Error.Message}"
            };
            return;
        }
        _treeError = null;
        _tree = result.Value!;
        _cursor = Math.Min(index, Math.Max(0, _tree.Parent.ChildCount - 1));
    }

    private void EnterBranch()
    {
        if (_tree == null) { ReadBranch(null, 0); return; }
        if (_tree.Children.Count == 0) { ReadBranch(_tree.Parent, 0); return; }
        var node = _tree.Children[_cursor - _tree.Offset];
        if (node.ChildCount == 0) { ReadBranch(_tree.Parent, _cursor); return; }
        _parents.Push((_tree.Parent, _cursor));
        ReadBranch(node, 0);
    }

    private void ParentBranch()
    {
        if (_parents.TryPop(out var level)) ReadBranch(level.Parent, level.Index);
        else { ClearTree(); _drawAt = 0; }
    }

    private void SelectSibling(int direction)
    {
        if (_tree == null || _tree.Parent.ChildCount <= 1) return;
        var total = _tree.Parent.ChildCount;
        int next = (_cursor + direction + total) % total;
        if (next < _tree.Offset || next >= _tree.Offset + _tree.Children.Count)
            ReadBranch(_tree.Parent, next);
        else { _cursor = next; _drawAt = 0; }
    }

    private void DrawTree()
    {
        var page = _tree;
        string title = page == null ? "原版界面层级" : Plain($"{page.Scene}    /    {page.Parent.Name}    ·    第 {_parents.Count} 层");
        string footer = page == null || page.Parent.ChildCount == 0 ? "无子项" : $"{_cursor + 1} / {page.Parent.ChildCount}    ·    只读";
        string first = _parents.Count == 0 ? "概览" : "上一级";
        string second = page == null ? "重读" : page.Children.Count > 0 &&
            page.Children[_cursor - page.Offset].ChildCount > 0 ? "进入" : "刷新";
        string lines = _treeError != null ? Plain(_treeError) : page == null || page.Children.Count == 0 ?
            "此处没有子项。" : string.Join("\n", page.Children.Select((node, i) =>
            {
                var index = i + page.Offset;
                string state = !node.Active ? "隐藏" : node.Interactable == false ? "禁用" :
                    node.Interactable == true ? "可操作" : "活动";
                return Plain($"{(index == _cursor ? "▶" : "  ")}  {index + 1}    {node.Component}    {state}    {node.ChildCount} 子项    {node.Name}");
            }));
        Present(title, lines, footer, first, second, true);
    }
}

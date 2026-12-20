using RizToolbox.Adapter.UiInput;
using RizToolbox.Sdk;

sealed partial class Backend : IUiHierarchyBackend
{
    internal int TreeReads, TreeItems, TreeReleases, TreeChanged;
    internal bool RejectTree, FaultInTree;
    internal Action? WhenReadingTree;

    public IUiHierarchyItem OpenUiHierarchy()
    {
        TreeReads++;
        if (RejectTree) throw new UiBackendException(ErrorCode.OperationUnsupported, "Unsupported surface");
        return new Item(this, 0, 0);
    }

    private sealed class Item : IUiHierarchyItem
    {
        private readonly Backend _owner;
        private readonly int _depth, _id;
        private bool _closed;
        internal Item(Backend owner, int depth, int id)
        {
            (_owner, _depth, _id) = (owner, depth, id);
            owner.TreeItems++;
        }
        public int Identity => _id;
        public int ChildCount => _depth == 0 ? 2 : _depth == 1 ? 11 : _depth > 2 || _id % 100 == 0 ? 1 : 0;

        public DeveloperUiNode Describe()
        {
            if (_closed) throw new InvalidOperationException("Read expired hierarchy row");
            if (_depth > 1)
            {
                _owner.WhenReadingTree?.Invoke();
                if (_owner.FaultInTree && _id % 100 == 1)
                    throw new UiBackendException(ErrorCode.TargetExpired, "Disposed control");
            }
            if (_depth == 0) return new("LevelList", "Scene", true, null, 2);
            if (_depth == 1) return new("Canvas", "Canvas", true, null, ChildCount);
            var index = _id % 100;
            return new(index == 1 ? "<b>Back</b>\nextra" : "Node" + _id, "Button", index != 2, index != 1, ChildCount);
        }
        public IUiHierarchyItem Child(int index)
        {
            if (_closed || index < 0 || index >= ChildCount) throw new InvalidOperationException("Bad child lookup");
            return new Item(_owner, _depth + 1, _depth == 0 ? index + 1 + _owner.TreeChanged :
                _depth == 1 ? _id * 100 + index : 10000 + _depth);
        }
        public void Dispose()
        {
            if (_closed) throw new InvalidOperationException("Hierarchy released twice");
            _closed = true;
            _owner.TreeReleases++;
        }
    }
}

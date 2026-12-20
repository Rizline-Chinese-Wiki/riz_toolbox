using RizToolbox.Adapter.AudioContent;
using RizToolbox.Adapter.Visual;
using RizToolbox.Core.Diagnostics;
using RizToolbox.Core.Mutation;
using RizToolbox.Core.Targets;
using RizToolbox.Runtime;
using RizToolbox.Sdk;
using A = RizToolbox.Runtime.NativeRuntime.Arg;
using Root = RizToolbox.Runtime.NativeRuntime.RootHandle;

namespace RizToolbox.Adapter.UiInput;

internal sealed partial class NativeUiInputBackend
{
    private readonly Func<LocalContentService>? _songContent;

    // Do not create a Level or call ChangeLevel here. That path writes the
    // selected ID to DomainWrapper and requests the game's Addressable assets.
    // LevelList owns all geometry, masks, typography and difficulty components.
    private sealed class StockSongView : IStockSongView
    {
        private readonly NativeUiInputBackend _owner;
        private NativeRuntime Api => _owner._api;
        private readonly Root _canvas;
        private readonly Stack<IDisposable> _leases = new();
        private readonly List<Root> _copies = new();
        private readonly Stack<IDisposable> _observers = new();
        private readonly SemanticTargetRegistry _targets;
        private readonly MutationCoordinator _changes;
        private readonly int _scene, _disc;
        private readonly Root _list, _loop, _card;
        private readonly Root _cardView, _mask;
        private readonly Root _play, _favorite;
        private readonly Root[] _difficultyButtons;
        private readonly Root _message, _indicator, _indicatorObject;
        private readonly NativeLocalMetadataFactory _metadata;
        private readonly IntPtr _canvasGroup;
        private LocalSongSnapshot? _indicatedSong;
        private int _indicatedChart = -1;
        private readonly Row _main;
        private readonly List<(Row Row, int Offset)> _rows = new();
        private readonly Dictionary<RizlineUIAction, Root> _shortcuts = new();
        private readonly IntPtr _time, _binding;
        private int _inputFrame;
        private UiSongList? _view;
        private UiSongCommand? _command;
        private bool _disposed;
        private readonly IntPtr _buttonType, _textType, _imageType, _scrollType, _difficultyType;

        internal StockSongView(NativeUiInputBackend owner, Root canvas)
        {
            _owner = owner;
            _canvas = canvas;
            _scene = owner.RequireOfficialScene();
            var logger = owner._log ?? throw new NotSupportedException("No scoped UI logger.");
            _targets = new(owner._main, logger);
            _changes = new(_targets, owner._main, logger);
            try
            {
                var meta = owner._officialChartMetadata ?? throw new NotSupportedException("No LevelList metadata.");
                _metadata = new(Api, owner._main, owner._officialChartBuild!, GetModuleHandle("GameAssembly.dll"));
                _time = owner.C("UnityEngine.CoreModule.dll", "UnityEngine", "Time");
                _binding = Game("ShortcutKeyBinding");
                owner.RequireMethod(_time, "get_frameCount", true, "System.Int32");
                owner.RequireMethod(_binding, "WasShortcutPressedThisFrame", false, "System.Boolean");
                Api.RequireInstanceFieldLayout(_binding, "action", "RizlineUIAction", 0x20);
                _canvasGroup = owner.C("UnityEngine.UIModule.dll", "UnityEngine", "CanvasGroup");
                _buttonType = Ui("Button");
                _imageType = Ui("Image");
                _textType = Ui("Text");
                _scrollType = Game("TextScrollControl");
                _difficultyType = Game("DifficultyListItem");
                owner.RequireMethod(_scrollType, "set_Text", false, "System.Void", "System.String");
                owner.RequireMethod(_difficultyType, "SetInfo", false, "System.Void", "System.String", "System.String", "System.Int32");
                owner.RequireMethod(_difficultyType, "SetVisible", false, "System.Void", "System.Boolean");
                Api.RequireInstanceFieldLayout(_scrollType, "text", "UnityEngine.UI.Text", 0x58);
                Api.RequireInstanceFieldLayout(_scrollType, "text2", "UnityEngine.UI.Text", 0x60);
                Api.RequireInstanceFieldLayout(_difficultyType, "levelNameText", "UnityEngine.UI.Text", 0x28);
                Api.RequireInstanceFieldLayout(_difficultyType, "lvText", "UnityEngine.UI.Text", 0x30);
                var indicator = Game("LevelListDifficultyIndicatorControl");
                foreach (var method in new[] { "JumpTo", "MoveTo" })
                    owner.RequireMethod(indicator, method, false, "System.Void", "Level", "System.Int32", "System.Int32");
                Api.RequireInstanceFieldLayout(Game("LevelMetadata"), "level", "Level", 0x10);
                Api.RequireInstanceFieldLayout(meta.LevelList, "selectedDiscIndex", "System.Int32", 0x68);
                Api.RequireInstanceFieldLayout(meta.LevelList, "changingDisc", "System.Boolean", 0x70);
                Api.RequireInstanceFieldLayout(meta.LevelList, "leave", "System.Boolean", 0x72);
                _list = Hold(Api.ReadStatic<IntPtr>(meta.LevelList, "instance"), "list", meta.LevelList);
                _loop = Hold(Api.Read<IntPtr>(_list.Target, "levelLoopList"), "loop", meta.Loop);
                _card = Hold(Api.Read<IntPtr>(_loop.Target, "levelCardControl"), "card", meta.Card);
                _disc = Api.Read<int>(_list.Target, "selectedDiscIndex");
                owner.RequireOfficialCardOwners(_list, _loop, _card);
                using var current = owner.ParentCanvas(_card.Target);
                if (current.Target != canvas.Target || !Current() || Api.Unbox<bool>(Api.Call(_loop.Target, "get_Dragging")))
                    throw new TargetExpiredException("Wait for the original list to settle.");

                // Clone only presentation descendants. No second LevelCardControl,
                // LevelLoopList, DiscTabControl, EventSystem or screen canvas.
                var card = Keep(owner.HoldOfficialOwner(_card, _scene));
                var loop = Keep(owner.HoldOfficialOwner(_loop, _scene));
                var originalCard = Child(card, "Content");
                var originalMask = Child(loop, "Mask");
                using var stage = owner.NewRect("RizToolbox.Local.Staging", owner.Transform(card.Target));
                try
                {
                    Active(stage, false);
                    _cardView = Copy(originalCard, stage);
                    _mask = Copy(originalMask, stage);
                    Active(Child(_cardView, "Configs"), false);
                    Active(Child(_cardView, "LevelsForDiscO"), false);
                    Active(Child(_cardView, "SelectLevelSEPlayers"), false);
                    Active(Child(_cardView, "Details/Stars"), false);
                    var levels = Child(_cardView, "Levels");
                    Active(levels, true);
                    var group = Component(levels, _canvasGroup);
                    Api.Call(group.Target, "set_alpha", A.Value(1f));
                    Api.Call(group.Target, "set_interactable", A.Value(true));
                    Api.Call(group.Target, "set_blocksRaycasts", A.Value(true));
                    _indicatorObject = Child(levels, "SelectIndicator");
                    _indicator = Component(_indicatorObject, indicator);
                    Active(_indicatorObject, false);
                    _main = BindRow(_cardView, "Levels/List");
                    _play = Child(levels, "PlayButton");
                    _favorite = Child(_cardView, "Fav");
                    Bind(_play, new(UiSongCommandKind.Play));
                    Bind(_favorite, new(UiSongCommandKind.Favorite));
                    CopyShortcut(_play, RizlineUIAction.Confirm);
                    CopyShortcut(_favorite, RizlineUIAction.AddFavorite);
                    _difficultyButtons = _main.Difficulties.Select(x => Hold(Api.Call(x.Target, "get_gameObject"), "difficulty")).ToArray();
                    for (var index = 0; index < _difficultyButtons.Length; index++)
                        Bind(_difficultyButtons[index], new(UiSongCommandKind.Chart, index));

                    // Keep the original vertical layout and central selected row.
                    for (var offset = -3; offset <= 6; offset++)
                    {
                        var name = offset == 0 ? "SelectedLevelListItem" : $"LevelListItem ({(offset < 0 ? offset + 4 : offset + 3)})";
                        var row = Child(_mask, "Position/Content/" + name);
                        _rows.Add((BindRow(row, "DifficultyStatus"), offset));
                        if (offset != 0) Bind(row, new(UiSongCommandKind.Select, offset));
                        if (offset is -1 or 1) CopyShortcut(row, offset == -1 ? RizlineUIAction.Up : RizlineUIAction.Down);
                    }
                    _message = Component(Child(_cardView, "Details/Score/num"), _textType);
                    PrepareScoreFields();
                    Install(card, loop, originalCard, originalMask);
                }
                finally
                {
                    if (owner.Alive(stage.Target)) Api.CallStatic(owner._object, "Destroy", A.Ref(stage.Target));
                }
            }
            catch { Dispose(); throw; }
        }

        [System.Runtime.InteropServices.DllImport("kernel32", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        private static extern IntPtr GetModuleHandle(string name);

        private IntPtr Game(string name) => _owner.C("Assembly-CSharp.dll", "", name);
        private IntPtr Ui(string name) => _owner.C("UnityEngine.UI.dll", "UnityEngine.UI", name);
        private Root Keep(Root root) { _leases.Push(root); return root; }
        private Root Hold(IntPtr value, string name, IntPtr type = default)
            => Keep(_owner.HoldOfficialObject(value, name, type, unity: true));
        private Root Component(Root go, IntPtr type) => Hold(_owner.GetComponent(go.Target, type), "view component", type);
        private Root Child(Root parent, string path)
        {
            var transform = Api.CallTyped(_owner.Transform(parent.Target), "Find", new[] { "System.String" }, Api.Str(path));
            using var child = _owner.HoldOfficialObject(transform, path, unity: true);
            return Hold(Api.Call(child.Target, "get_gameObject"), path);
        }
        private void Active(Root go, bool value) => Api.Call(go.Target, "SetActive", A.Value(value));

        private Root Copy(Root source, Root stage)
        {
            var instantiate = Api.Method(_owner._object, "Instantiate", 3, true,
                new[] { "UnityEngine.Object", "UnityEngine.Transform", "System.Boolean" });
            var clone = Api.Invoke(instantiate, IntPtr.Zero, A.Ref(source.Target), A.Ref(_owner.Transform(stage.Target)), A.Value(false));
            if (clone == source.Target || clone == IntPtr.Zero) throw new InvalidOperationException("Missing independent stock template.");
            var owned = Api.Root(clone);
            _copies.Add(owned);
            Active(owned, false);
            return owned;
        }

        private bool Current()
        {
            if (_disposed || _owner.SceneName != "LevelList" || !_owner.Alive(_canvas.Target) ||
                !_owner.Alive(_list.Target) || !_owner.Alive(_loop.Target) || !_owner.Alive(_card.Target)) return false;
            var type = _owner._officialChartMetadata!.LevelList;
            return _owner.RequireOfficialScene() == _scene && Api.ReadStatic<IntPtr>(type, "instance") == _list.Target &&
                Api.Read<IntPtr>(_list.Target, "levelLoopList") == _loop.Target &&
                Api.Read<IntPtr>(_loop.Target, "levelCardControl") == _card.Target &&
                !Api.Read<bool>(_list.Target, "changingDisc") && !Api.Read<bool>(_list.Target, "leave") &&
                Api.Read<int>(_list.Target, "selectedDiscIndex") == _disc;
        }

        private void Bind(Root go, UiSongCommand command)
        {
            var button = Component(go, _buttonType);
            // A scene clone carries serialized persistent callbacks. Replace the
            // event on this inactive copy before any player input can reach it.
            var clickType = Api.NestedClass(_buttonType, "ButtonClickedEvent");
            using var click = Api.NewExact(clickType, Array.Empty<string>());
            Api.Call(button.Target, "set_onClick", A.Ref(click.Target));
            if (Api.Call(button.Target, "get_onClick") != click.Target ||
                Api.Unbox<int>(Api.Call(click.Target, "GetPersistentEventCount")) != 0)
                throw new UnsupportedSignatureException("Copied button retained a stock action.");
            Api.Call(button.Target, "set_interactable", A.Value(true));
            _observers.Push(_owner.RegisterButtonActivation(button.Target, () =>
            {
                if (_disposed || _view is null || _command is not null || !_owner.Active(button.Target) ||
                    !Api.Unbox<bool>(Api.Call(button.Target, "IsInteractable"))) return;
                _command = ResolveSongCommand(_view, command);
            }));
        }

        private void CopyShortcut(Root go, RizlineUIAction expected)
        {
            var binding = Component(go, _binding);
            if (Api.Read<RizlineUIAction>(binding.Target, "action") != expected)
                throw new UnsupportedSignatureException("The stock slot's shortcut changed.");
            // Observe the existing mapping; the clone must never run a second
            // shortcut Update or call an original song listener.
            Api.Call(binding.Target, "set_enabled", A.Value(false));
            _shortcuts.Add(expected, binding);
        }

        public UiSongCommand? TakeCommand()
        {
            if (!Current()) return new(UiSongCommandKind.Return);
            var command = _command;
            _command = null;
            var frame = Api.Unbox<int>(Api.CallStatic(_time, "get_frameCount"));
            if (frame == _inputFrame || _view is null) return null;
            _inputFrame = frame;
            try { _owner.RequireOfficialInputAvailable(_loop, _card); }
            catch (UiBackendException error) when (error.Code == ErrorCode.NavigationUnavailable) { return null; }
            if (command is not null || _view.Songs.Count == 0) return command;

            // Unity can flush several device updates in one frame. Use the
            // game's edge query on the captured bindings once for that frame.
            var pressed = RizlineUIAction.None;
            foreach (var pair in _shortcuts)
            {
                if (!Api.Unbox<bool>(Api.Call(pair.Value.Target, "WasShortcutPressedThisFrame"))) continue;
                if (pressed != RizlineUIAction.None) return null; // No ambiguous move-and-play.
                pressed = pair.Key;
            }
            return ResolveStockShortcut(_view, pressed);
        }

        private readonly Stack<IDisposable> _writes = new();

        private void Pause(Root target, string property, string getter, string setter, bool value)
        {
            bool Alive() => _owner.Alive(target.Target);
            bool Read() => Api.Unbox<bool>(Api.Call(target.Target, getter));
            if (Read() == value) return;
            var key = $"level-list/{_scene}/{_owner.InstanceId(target)}/{property}";
            var registration = _targets.Register(key, Read, Alive);
            if (!registration.Success) throw new InvalidOperationException(registration.Error!.Message);
            var channel = _changes.Register(registration.Value!, property, next => Api.Call(target.Target, setter, A.Value(next)),
                MutationStrategy.Exclusive, ExternalWritePolicy.PreserveExternalAndInvalidate);
            if (!channel.Success) throw new InvalidOperationException(channel.Error!.Message);
            var lease = channel.Value!.AcquireExclusive("rizline.game.song-list", value);
            if (!lease.Success) throw new InvalidOperationException(lease.Error!.Message);
            _writes.Push(lease.Value!);
            if (Read() != value) throw new InvalidOperationException("Could not suspend the stock list input.");
        }

        private void Install(Root card, Root loop, Root originalCard, Root originalMask)
        {
            if (!Current() || _owner.ObjectScene(originalMask) != _scene || _owner.ObjectScene(originalCard) != _scene)
                throw new TargetExpiredException("The source page changed while preparing the list.");
            var loopType = _owner._officialChartMetadata!.Loop;
            Api.RequireInstanceFieldLayout(loopType, "slidingArea", "SlidingArea", 0x60);
            Api.RequireInstanceFieldLayout(loopType, "scrollbar", "OpenScrollbar", 0x58);
            var slider = Hold(Api.Read<IntPtr>(_loop.Target, "slidingArea"), "stock slide", Game("SlidingArea"));
            var scroll = Hold(Api.Read<IntPtr>(_loop.Target, "scrollbar"), "stock scrollbar", Game("OpenScrollbar"));
            var scrollGo = Hold(Api.Call(scroll.Target, "get_gameObject"), "scrollbar object");

            // The card itself has two shortcuts outside of its Content child.
            // Suspend those as well as the stock drag handler while their own
            // display is hidden. A different game's write always wins.
            var bindings = _binding;
            using var siblings = Api.Root(Api.CallTyped(card.Target, "GetComponentsInternal",
                new[] { "System.Type", "System.Boolean", "System.Boolean", "System.Boolean", "System.Boolean", "System.Object" },
                A.Ref(Api.Type(bindings)), A.Value(false), A.Value(false), A.Value(true), A.Value(false), A.Ref(IntPtr.Zero)));
            var shortcuts = Api.ArrayItems(siblings.Target).Take(3).Select(x => Hold(x, "card shortcut", bindings)).ToArray();
            if (shortcuts.Length != 2) throw new UnsupportedSignatureException("Unexpected card shortcut count.");
            foreach (var binding in shortcuts)
            {
                var action = Api.Read<RizlineUIAction>(binding.Target, "action");
                if (action is not (RizlineUIAction.Left or RizlineUIAction.Right) || !_shortcuts.TryAdd(action, binding))
                    throw new UnsupportedSignatureException("The two chart-direction bindings changed.");
            }
            _inputFrame = Api.Unbox<int>(Api.CallStatic(_time, "get_frameCount"));
            foreach (var control in shortcuts.Append(slider)) Pause(control, "enabled", "get_enabled", "set_enabled", false);
            foreach (var source in new[] { originalCard, originalMask, scrollGo })
                Pause(source, "active", "get_activeSelf", "SetActive", false);
            foreach (var (clone, parent) in new[] { (_cardView, card), (_mask, loop) })
            {
                Api.CallTyped(_owner.Transform(clone.Target), "SetParent", new[] { "UnityEngine.Transform", "System.Boolean" },
                    A.Ref(_owner.Transform(parent.Target)), A.Value(false));
                Active(clone, true);
            }
        }

        private sealed record Row(Root? Visibility, Root Title, Root Artist, Root Cover, Root[] Difficulties);

        private Row BindRow(Root item, string group)
        {
            var title = Component(Child(item, "Title"), _scrollType);
            var artist = Component(Child(item, "Artist"), _scrollType);
            var cover = Child(item, "Cover/Mask/Cover");
            var image = Component(cover, _imageType);
            // A copied loader is not a new Addressables consumer. Don't request
            // any stock asset by a mod ID or keep the source item's picture.
            var loader = Component(cover, Game("DynamicImageLoader"));
            Api.Call(loader.Target, "set_enabled", A.Value(false));
            if (Api.Read<IntPtr>(loader.Target, "currentAssetRef") != IntPtr.Zero ||
                Api.Read<IntPtr>(loader.Target, "loadingAssetRef") != IntPtr.Zero)
                throw new UnsupportedSignatureException("A cloned cover still owns an original Addressables request.");
            Api.Call(image.Target, "set_sprite", A.Ref(IntPtr.Zero));
            foreach (var scroller in new[] { title, artist })
                foreach (var field in new[] { "text", "text2" })
                {
                    var text = Hold(Api.Read<IntPtr>(scroller.Target, field), "scroll label", _textType);
                    Api.Call(text.Target, "set_supportRichText", A.Value(false));
                }
            var slots = new[] { "DifficultyListItem", "DifficultyListItem (1)", "DifficultyListItem (2)" }
                .Select(name => Component(Child(item, group + "/" + name), _difficultyType)).ToArray();
            foreach (var slot in slots)
                foreach (var field in new[] { "levelNameText", "lvText" })
                {
                    var text = Hold(Api.Read<IntPtr>(slot.Target, field), "difficulty label", _textType);
                    Api.Call(text.Target, "set_supportRichText", A.Value(false));
                }
            // In this build the stock VerticalLayoutGroup owns the row positions.
            // Removing unused entries would move the centre item. Suppress the
            // whole unused clone, including input, without changing its layout.
            var visibility = item == _cardView ? null :
                Hold(_owner.Component(item.Target, _canvasGroup), "row visibility", _canvasGroup);
            return new(visibility, title, artist, image, slots);
        }

        private Root? _hits, _bad, _miss, _accuracy, _favControl;
        private void PrepareScoreFields()
        {
            // Acc has an inactive TMP alternative with the same name. Select
            // the enabled UGUI text on this copy, never the original card.
            _hits = Component(Child(_cardView, "Details/Hit/num"), _textType);
            _bad = Component(Child(_cardView, "Details/Bad/num"), _textType);
            _miss = Component(Child(_cardView, "Details/Miss/num"), _textType);
            _favControl = Component(_favorite, Game("ModButtonControl"));
            var details = Child(_cardView, "Details");
            var transform = _owner.Transform(details.Target);
            var count = Api.Unbox<int>(Api.Call(transform, "get_childCount"));
            if (count is < 1 or > 32) throw new UnsupportedSignatureException("Unknown score detail layout.");
            for (var index = 0; index < count; index++)
            {
                using var child = Api.Root(Api.Call(transform, "GetChild", A.Value(index)));
                if (_owner.ObjectName(child) != "Acc") continue;
                using var obj = Api.Root(Api.Call(child.Target, "get_gameObject"));
                if (Api.Unbox<bool>(Api.Call(obj.Target, "get_activeSelf"))) _accuracy = Component(obj, _textType);
            }
            if (_accuracy is null) throw new UnsupportedSignatureException("No stock accuracy label.");
        }

        private static string Line(string value, int length = 80)
        {
            value = value.Replace('\n', ' ').Replace('\r', ' ').Trim();
            if (value.Length <= length) return value;
            if (char.IsHighSurrogate(value[length - 1])) --length;
            return value[..length] + "…";
        }

        public void Present(UiSongList list)
        {
            if (!Current()) throw new TargetExpiredException("LevelList changed while displaying songs.");
            if (_view is { } previous && SameSongView(previous, list)) return;
            _command = null;
            _view = list;
            var n = list.Songs.Count;
            var activeCovers = new HashSet<LocalContentSnapshot>();
            foreach (var (row, delta) in _rows)
            {
                var index = SongRowIndex(n, list.SelectedIndex, delta);
                Show(row, index < 0 ? null : list.Songs[index], 0, false, activeCovers);
            }
            var entry = n == 0 ? null : list.Songs[list.SelectedIndex];
            Show(_main, entry, Math.Max(0, list.ChartIndex), true, activeCovers);
            Indicate(entry?.Song, list.ChartIndex);
            foreach (var key in _covers.Keys.Where(k => !activeCovers.Contains(k)).ToArray())
            {
                _covers[key].Dispose();
                _covers.Remove(key);
            }
            Active(_play, entry is not null && list.CanPlay);
            Active(_favorite, entry is not null);
            if (entry is not null) Api.Call(_favControl!.Target, "set_State", A.Value(entry.Favorite ? 1 : 0));
            void Number(Root field, string text) => Api.Call(field.Target, "set_text", Api.Str(text));
            var result = list.LastResult is { Skipped: false, EndReason: RunEndReason.Completed or RunEndReason.Failed } run
                ? run : null;
            var local = list.LocalRecord?.Best ?? list.LocalRecord?.Latest;
            Number(_message, (local?.Score ?? result?.Score)?.ToString() ?? "—");
            // The captured counters are separate. Only the game's own score
            // model can supply a Hit total or accuracy for this field.
            Number(_hits!, "—");
            Number(_bad!, (local?.Bad ?? result?.Bad)?.ToString() ?? "—");
            Number(_miss!, (local?.Miss ?? result?.Miss)?.ToString() ?? "—");
            Number(_accuracy!, "—");
        }

        private void Indicate(LocalSongSnapshot? song, int index)
        {
            if (ReferenceEquals(song, _indicatedSong) && index == _indicatedChart) return;
            if (song is null || LocalChartPlaybackMetadataValidation.CopyOptional(song.Charts[index].Playback) is not { } playback)
            {
                Active(_indicatorObject, false);
                _indicatedSong = null;
                _indicatedChart = -1;
                return;
            }

            // JumpTo / MoveTo read the theme and AT width from chartInfos[0]
            // on our isolated Level. The game owns the spacing and animation.
            var chart = song.Charts[index];
            using var metadata = _metadata.Create(LocalChartPlaybackMetadataValidation.Describe(song, chart, playback));
            var level = Api.Read<IntPtr>(metadata.Pointer, "level");
            if (level == IntPtr.Zero || Api.ObjectClass(level) != Game("Level"))
                throw new UnsupportedSignatureException("No isolated Level for the difficulty indicator.");
            var slot = song.Charts.Count > 3 ? 1 : index;
            Active(_indicatorObject, true);
            Api.Call(_indicator.Target, ReferenceEquals(song, _indicatedSong) ? "MoveTo" : "JumpTo",
                A.Ref(level), A.Value(0), A.Value(slot));
            _indicatedSong = song;
            _indicatedChart = index;
        }

        private void Show(Row row, UiSongRow? entry, int selected, bool main, HashSet<LocalContentSnapshot> used)
        {
            if (row.Visibility is { } group)
            {
                Api.Call(group.Target, "set_alpha", A.Value(entry is null ? 0f : 1f));
                Api.Call(group.Target, "set_interactable", A.Value(entry is not null));
                Api.Call(group.Target, "set_blocksRaycasts", A.Value(entry is not null));
            }
            var song = entry?.Song;
            var title = entry is null ? main ? "暂无本地曲目" : "" : entry.Title;
            var artist = entry is null ? "" : song!.Artist;
            if (main && !string.IsNullOrWhiteSpace(_view!.Notice)) artist = _view.Notice;
            Api.Call(row.Title.Target, "set_Text", Api.Str(Line(title)));
            Api.Call(row.Artist.Target, "set_Text", Api.Str(Line(artist)));
            var cover = song is null ? IntPtr.Zero : Cover(song.Cover, used);
            Api.Call(row.Cover.Target, "set_sprite", A.Ref(cover));
            Api.Call(row.Cover.Target, "set_enabled", A.Value(cover != IntPtr.Zero));
            for (var i = 0; i < row.Difficulties.Length; i++)
            {
                var slot = row.Difficulties[i].Target;
                var index = main ? ChartSlot(song?.Charts.Count ?? 0, selected, i) : i;
                var visible = song is not null && (uint)index < (uint)song.Charts.Count;
                if (visible)
                {
                    var chart = song!.Charts[index];
                    var name = Line(chart.Name, 12);
                    var level = Line(chart.Playback?.DifficultyText ?? "", 8);
                    Api.Call(slot, "SetInfo", Api.Str(name), Api.Str(level), A.Value(0));
                }
                Api.Call(slot, "SetVisible", A.Value(visible));
                if (main)
                {
                    var button = _owner.GetComponent(_difficultyButtons[i].Target, _buttonType);
                    Api.Call(button, "set_interactable", A.Value(visible && index != selected));
                }
            }
        }


        private readonly Dictionary<LocalContentSnapshot, CoverSprite> _covers = new();
        private IntPtr Cover(LocalContentSnapshot snapshot, HashSet<LocalContentSnapshot> used)
        {
            used.Add(snapshot);
            if (_covers.TryGetValue(snapshot, out var cached)) return cached.Sprite;
            var content = _owner._songContent?.Invoke();
            if (content is null) return IntPtr.Zero;
            using var lease = content.AcquireValidated(snapshot.Content, "level-list-cover").Value;
            if (lease is null || !ReferenceEquals(lease.Snapshot, snapshot) || lease.Payload is not PngDecoder.Image image)
                return IntPtr.Zero;
            var cover = new CoverSprite(_owner, image);
            _covers.Add(snapshot, cover);
            return cover.Sprite;
        }

        private sealed class CoverSprite : IDisposable
        {
            private readonly NativeUiInputBackend _owner;
            private Root? _texture, _sprite;
            internal IntPtr Sprite => _sprite!.Target;
            internal CoverSprite(NativeUiInputBackend owner, PngDecoder.Image image)
            {
                _owner = owner;
                try
                {
                    var api = owner._api;
                    var texture = owner.C("UnityEngine.CoreModule.dll", "UnityEngine", "Texture2D");
                    _texture = api.NewExact(texture, new[] { "System.Int32", "System.Int32" }, A.Value(image.Width), A.Value(image.Height));
                    LocalCoverTexture.Upload(api, _texture.Target, image);
                    var sprite = owner.C("UnityEngine.CoreModule.dll", "UnityEngine", "Sprite");
                    var create = api.Method(sprite, "Create", 4, true,
                        new[] { "UnityEngine.Rect", "UnityEngine.Vector2", "System.Single", "UnityEngine.Texture2D" });
                    _sprite = api.Root(api.Invoke(create, IntPtr.Zero, A.Value(new NativeRect(0, 0, image.Width, image.Height)),
                        A.Value(new Vec2(.5f, .5f)), A.Value(100f), A.Ref(_texture.Target)));
                }
                catch { Dispose(); throw; }
            }
            private void Release(Root? obj)
            {
                if (obj is null) return;
                try { if (_owner.Alive(obj.Target)) _owner._api.CallStatic(_owner._object, "Destroy", A.Ref(obj.Target)); }
                finally { obj.Dispose(); }
            }
            public void Dispose()
            {
                try { Release(_sprite); }
                finally { Release(_texture); }
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _command = null;
            _view = null;
            void Release(Action release)
            {
                try { release(); }
                catch (Exception error) { _owner._log?.TryLog(LogLevel.Warning, "Game song list cleanup continued.", error); }
            }
            while (_observers.TryPop(out var button)) Release(button.Dispose);
            foreach (var clone in _copies) Release(() => _owner.Destroy(clone));
            foreach (var cover in _covers.Values) Release(cover.Dispose);
            _covers.Clear();
            while (_writes.TryPop(out var write)) Release(write.Dispose);
            Release(_changes.Dispose);
            Release(_targets.Dispose);
            while (_leases.TryPop(out var root)) Release(root.Dispose);
        }
    }

    // These positions come from the stock LevelList mask (three before its
    // centre, the selected item and six after). Small catalogs never repeat a
    // track just to fill the mask.
    internal static int SongRowIndex(int count, int selected, int offset)
    {
        if ((uint)selected >= (uint)count || count <= 0 || offset < -3 || offset > 6) return -1;
        var before = Math.Min(3, (count - 1) / 2);
        if (offset < -before || offset > count - 1 - before) return -1;
        return (selected + offset + count) % count;
    }

    internal static int ChartSlot(int count, int selected, int slot)
    {
        if (count < 1 || (uint)selected >= (uint)count || (uint)slot >= 3) return -1;
        if (count <= 3) return slot < count ? slot : -1;
        return (selected + slot - 1 + count) % count;
    }

    // These are the serialized RizlineUIAction values, never physical keys.
    internal static UiSongCommand? ResolveStockShortcut(UiSongList view, RizlineUIAction action)
    {
        if ((uint)view.SelectedIndex >= (uint)view.Songs.Count) return null;
        var count = view.Songs[view.SelectedIndex].Song.Charts.Count;
        if ((uint)view.ChartIndex >= (uint)count) return null;
        return action switch
        {
            RizlineUIAction.Confirm when view.CanPlay => new(UiSongCommandKind.Play),
            RizlineUIAction.Left or RizlineUIAction.Right when count > 1 => new(UiSongCommandKind.Chart,
                (view.ChartIndex + (action == RizlineUIAction.Left ? -1 : 1) + count) % count),
            RizlineUIAction.Up or RizlineUIAction.Down when view.Songs.Count > 1 => new(UiSongCommandKind.Select,
                (view.SelectedIndex + (action == RizlineUIAction.Up ? -1 : 1) + view.Songs.Count) % view.Songs.Count),
            RizlineUIAction.AddFavorite => new(UiSongCommandKind.Favorite),
            _ => null
        };
    }

    internal static UiSongCommand? ResolveSongCommand(UiSongList view, UiSongCommand command)
    {
        if (command.Kind == UiSongCommandKind.Return) return command;
        if ((uint)view.SelectedIndex >= (uint)view.Songs.Count) return null;
        switch (command.Kind)
        {
            case UiSongCommandKind.Select:
                var position = SongRowIndex(view.Songs.Count, view.SelectedIndex, command.Index);
                return position < 0 ? null : command with { Index = position };
            case UiSongCommandKind.Chart:
                var chart = ChartSlot(view.Songs[view.SelectedIndex].Song.Charts.Count, view.ChartIndex, command.Index);
                return chart < 0 || chart == view.ChartIndex ? null : command with { Index = chart };
            case UiSongCommandKind.Play: return view.CanPlay ? command : null;
            case UiSongCommandKind.Favorite: return command;
            default: return null;
        }
    }

    internal static bool SameSongView(UiSongList a, UiSongList b)
        => a.SelectedIndex == b.SelectedIndex && a.ChartIndex == b.ChartIndex &&
            a.CanPlay == b.CanPlay && a.Notice == b.Notice && a.LastResult == b.LastResult && a.LocalRecord == b.LocalRecord &&
            a.Songs.Count == b.Songs.Count && a.Songs.Zip(b.Songs).All(x =>
                ReferenceEquals(x.First.Song, x.Second.Song) && x.First.Title == x.Second.Title && x.First.Favorite == x.Second.Favorite);
}

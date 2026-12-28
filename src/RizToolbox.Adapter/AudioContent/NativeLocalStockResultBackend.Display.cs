using System.Globalization;
using RizToolbox.Runtime;
using A = RizToolbox.Runtime.NativeRuntime.Arg;

namespace RizToolbox.Adapter.AudioContent;

internal sealed partial class NativeLocalStockResultBackend
{
    private IntPtr _details, _setTitle, _titleText, _setInfo, _setSprite, _setText, _speed, _objectName;
    private IntPtr _displayName, _lv, _status, _text, _scroll, _difficulty, _image, _result, _metadata, _sprite;

    // Do not invoke Start/ProcessLevelMetadata/ProcessWorkshopLevelMetadata:
    // those paths also write best scores, achievements or offset preferences.
    private void InspectDisplay()
    {
        _scroll = Game("TextScrollControl");
        _difficulty = Game("DifficultyListItem");
        _image = Ui("Image");
        _text = Ui("Text");
        _sprite = Unity("Sprite");
        _result = Game("InsideLevelResult");
        _metadata = Game("LevelMetadata");
        _details = Method(_controller, "SetDetails", "System.Void", 0x3D0140, false, "InsideLevelResult");
        _setTitle = Method(_scroll, "set_Text", "System.Void", 0x393FE0, false, "System.String");
        _titleText = Method(_scroll, "get_Text", "System.String", 0x393F30);
        _setInfo = Method(_difficulty, "SetInfo", "System.Void", 0x3A4FE0, false,
            "System.String", "System.String", "System.Int32");
        _setSprite = Method(_image, "set_sprite", "System.Void", 0x15F0670, false, "UnityEngine.Sprite");
        _setText = Method(_text, "set_text", "System.Void", 0x1784EC0, false, "System.String");
        _objectName = Method(Unity("Object"), "get_name", "System.String", 0x1540960);
        _speed = Method(Game("SettingsControl"), "get_Speed", "System.Single", 0x390D30, true);
        _displayName = Method(_metadata, "get_LevelDisplayName", "System.String", 0x377510);
        _lv = Method(_metadata, "get_Lv", "System.String", 0x377690);
        _status = Method(_metadata, "get_Status", "System.Int32", 0x377810);
        _api.RequireInstanceFieldLayout(_result, "metadata", "ILevelMetadata", 0x10);
        _api.RequireInstanceFieldLayout(_result, "coverReference", "IResourceReference<UnityEngine.Sprite>", 0x18);
        _api.RequireInstanceFieldLayout(_controller, "coverReference", "IResourceReference<UnityEngine.Sprite>", 0x158);
        _api.RequireInstanceFieldLayout(_controller, "musicReference", "IResourceReference<UnityEngine.AudioClip>", 0x160);
        _api.RequireInstanceFieldLayout(_controller, "levelOverInfo", "InsideLevelResult", 0x168);
        _api.RequireInstanceFieldLayout(_controller, "title", "TextScrollControl", 0x30);
        _api.RequireInstanceFieldLayout(_controller, "artist", "TextScrollControl", 0x38);
        _api.RequireInstanceFieldLayout(_controller, "difficultyListItem", "DifficultyListItem", 0x40);
        _api.RequireInstanceFieldLayout(_controller, "cover", "UnityEngine.UI.Image", 0x50);
        _api.RequireInstanceFieldLayout(_controller, "noteSpeed", "UnityEngine.UI.Text", 0xA8);
    }

    private void CheckNonOwning(IntPtr owner)
    {
        if (_api.ReadWithPublication<IntPtr>(owner, "coverReference") != IntPtr.Zero
            || _api.ReadWithPublication<IntPtr>(owner, "musicReference") != IntPtr.Zero
            || _api.ReadWithPublication<IntPtr>(owner, "levelOverInfo") != IntPtr.Zero)
            throw new InvalidOperationException("LevelOver unexpectedly owns a stock result or resource reference.");
    }

    private void SetCover(IntPtr result, IntPtr image)
    {
        // OnDestroy releases any IResourceReference stored on LevelOverControl.
        // Borrow just the Sprite from the retained LOCAL capture through the
        // same verified closed wrapper as NativeResourceReferenceFactory.
        var reference = _api.ReadWithPublication<IntPtr>(result, "coverReference");
        var contract = _api.InspectMetadataFieldClass(_result, "coverReference", "IResourceReference<UnityEngine.Sprite>");
        var type = _api.ReflectSingleReferenceGenericClass(Game("ResourceReference`1"), _sprite,
            "ResourceReference<UnityEngine.Sprite>", contract.FieldClass.Class);
        Require(reference, type.Class, "LOCAL cover");
        var getter = _api.InspectDeclaredMethod(type.Class, "get_Resource", Array.Empty<string>(), "UnityEngine.Sprite", _module);
        _api.InvokeReferenceWithPublication(getter.MethodInfo, reference, sprite =>
        {
            Require(sprite, _sprite, "cover sprite");
            if (!Alive(sprite)) throw new InvalidOperationException("The LOCAL cover expired.");
            _api.InvokeVoidWithPublication(_setSprite, image, A.Ref(sprite));
            if (_api.ReadWithPublication<IntPtr>(image, "m_Sprite") != sprite)
                throw new InvalidOperationException("The original cover image did not adopt the LOCAL sprite.");
        });
    }

    private string Text(IntPtr field) => _api.TextWithPublication(_api.ReadWithPublication<IntPtr>(field, "m_Text"));
    private static string Label(string text) => text.Replace('<', '＜').Replace('>', '＞').Replace('\r', ' ').Replace('\n', ' ');

    public void Show(long receiver, LocalRunCapturedResult result, LocalRunSessionSnapshot run, LocalRunDisplay display, string summary)
    {
        if (_buttons is not null || receiver == 0 || receiver != _bound.ToInt64())
            throw new InvalidOperationException("LOCAL results require their original, newly bound page.");
        var actual = Require(new IntPtr(result.NativeResultIdentity), _result, "captured native result");
        var song = Field(actual, "metadata", _metadata);
        if (song.ToInt64() != run.MetadataIdentity || run.Identity != result.Session || run.ResultSceneIdentity != receiver)
            throw new InvalidOperationException("A different song owns the captured result.");
        CheckNonOwning(_bound);

        var tween = Field(_bound, "shortcutHintOutro", Game("TweenInfo"));
        _api.InvokeReferenceWithPublication(_getObject, tween, p => _buttons = _api.Root(Require(p, _gameObject, "shortcut canvas")));
        if (_buttons is null || !Alive(_buttons.Target) || ReadString(_objectName, _buttons.Target) != "BottomCanvas")
            throw new InvalidOperationException("The persistent shortcut canvas could not be identified.");

        var title = Field(_bound, "title", _scroll);
        var artist = Field(_bound, "artist", _scroll);
        var difficulty = Field(_bound, "difficultyListItem", _difficulty);
        var label = "本地谱 · " + Label(display.Title);
        var credit = Label(display.Artist) + (string.IsNullOrWhiteSpace(summary) ? "" : "    " + Label(summary));
        var name = ReadString(_displayName, song);
        var lv = ReadString(_lv, song);
        var status = _api.InvokeValueWithPublication<int>(_status, song);
        var speed = _api.InvokeValueWithPublication<float>(_speed, IntPtr.Zero);
        if (status != 0 || !float.IsFinite(speed))
            throw new InvalidOperationException("Unexpected LOCAL score status or note speed.");

        SetCover(actual, Field(_bound, "cover", _image));
        _api.InvokeVoidWithPublication(_setTitle, title, _api.Str(label));
        _api.InvokeVoidWithPublication(_setTitle, artist, _api.Str(credit));
        _api.InvokeVoidWithPublication(_setInfo, difficulty, _api.Str(Label(name.Length > 0 ? name : display.ChartName)),
            _api.Str(Label(lv)), A.Value(status));
        _api.InvokeVoidWithPublication(_setText, Field(_bound, "noteSpeed", _text),
            _api.Str(speed.ToString("0.0", CultureInfo.InvariantCulture)));
        _api.InvokeVoidWithPublication(_details, _bound, A.Ref(actual));
        CheckNonOwning(_bound);
        if (ReadString(_titleText, title) != label || ReadString(_titleText, artist) != credit
            || Text(Field(_bound, "miss", _text)) != result.Copy.Miss.ToString(CultureInfo.InvariantCulture)
            || Text(Field(_bound, "bad", _text)) != result.Copy.Bad.ToString(CultureInfo.InvariantCulture)
            || string.IsNullOrWhiteSpace(Text(Field(_bound, "score", _text))))
            throw new InvalidOperationException("The original LevelOver controls do not show the captured LOCAL result.");
        _menu.SetResultPageInput(receiver, enabled: true);
        StartMusic(run);
    }
}

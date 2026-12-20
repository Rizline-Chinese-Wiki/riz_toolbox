"""Read only the Steam 27110683 UI objects used for LOCAL (optional UnityPy 1.24.2).

Run against a local game copy. Prints a JSON summary, never exports any asset.
This checks serialized wiring. It cannot certify live input, transitions or layout.
"""
import argparse
from hashlib import sha256
import json
from pathlib import Path
import struct

FILES = {
    "GameAssembly.dll": "426a5482c4a6f67055ef0d1e9ef67b246e4334dc8fc776d5071367da5e2307ba",
    "Rizline_Data/globalgamemanagers.assets": "0b40ece56a0a01b0aa91d3ccfca44144177bc1507db23b0d6a9e75483112149f",
    "Rizline_Data/level0": "885a5f05cab9e83b9c59ea17964077c8934d54c119fd19c833f4f71ebbf2b1c0",
    "Rizline_Data/level2": "db333ad0c4ebd568579cf8d7af5143ac15f43354c52c543a732201440e554133",
    "Rizline_Data/level4": "24c3708c2c72ccb0c775a82ff7820c88bda76a3bd429f23cf7db2bf692cb60a4",
    "Rizline_Data/level7": "4890358b86301b4c9886262c3f33b3dd698e35b59545a5940435e02087715758",
    "Rizline_Data/sharedassets0.assets": "31c08ad304e70c3ab8a9073bfba77011d47edc3d614f766dc2a3d919f2872e86",
    "Rizline_Data/sharedassets4.assets": "9ce70e43cce6526d2850af368d46994bb37c3758745f919ee104de3215a98f88",
}


def require(condition, name):
    if not condition:
        raise ValueError("Unexpected original game UI: " + name)


def integer(obj, offset):
    return struct.unpack_from("<i", obj.get_raw_data(), offset)[0]


def pointer(obj, offset, asset=None):
    file_id, path_id = struct.unpack_from("<iq", obj.get_raw_data(), offset)
    source = obj.assets_file.externals[file_id - 1].path if file_id else None
    require(source == asset and path_id > 0, f"reference {obj.path_id} + {offset}")
    return path_id


def inspect(game):
    for name, expected in FILES.items():
        path = game / name
        require(path.is_file() and sha256(path.read_bytes()).hexdigest() == expected, name)
    import UnityPy

    def load(name):
        env = UnityPy.load((game / "Rizline_Data" / name).read_bytes())
        return {obj.path_id: obj for obj in env.objects}

    classes = {key: obj.read(check_read=False).m_ClassName
               for key, obj in load("globalgamemanagers.assets").items() if obj.type.name == "MonoScript"}

    def kind(obj):
        if obj.type.name != "MonoBehaviour":
            return obj.type.name
        return classes[obj.read(check_read=False).m_Script.m_PathID]

    def tree(objects, root):
        result = {}

        def walk(key, parent):
            go = objects[key].read()
            node = parent + go.m_Name
            components = [objects[item.component.m_PathID] for item in go.m_Component]
            if go.m_IsActive or node not in result:
                result[node] = components
            for child in components[0].read().m_Children:
                walk(objects[child.m_PathID].read().m_GameObject.m_PathID, node + "/")

        walk(root, "")
        return result

    def component(nodes, path, name):
        matches = [obj for obj in nodes[path] if kind(obj) == name]
        require(len(matches) == 1, path + " " + name)
        return matches[0]

    level = load("level4")
    controller = component(tree(level, 156), "SceneControl", "LevelListControl")
    card = tree(level, 71)
    loop = tree(level, 15)
    tabs = tree(level, 83)
    selector = component(tabs, "DiscSelector", "DiscTabControl")
    items = component(loop, "LevelList", "LevelLoopList")
    control = component(card, "Card", "LevelCardControl")
    require(pointer(controller, 32) == selector.path_id and pointer(controller, 56) == items.path_id, "list owners")
    require(pointer(items, 68) == control.path_id and pointer(control, 356) == items.path_id, "card and list owners")
    require(pointer(items, 228) == component(loop, "LevelList/Scrollbar Vertical", "OpenScrollbar").path_id and
            pointer(items, 240) == component(loop, "LevelList", "SlidingArea").path_id, "scroll owners")
    require(pointer(selector, 48) == tabs["DiscSelector/Discs"][0].path_id, "disc parent")
    prefab = tree(load("sharedassets4.assets"), 169)
    button = component(prefab, "DiscTabItem", "Button")
    require(pointer(selector, 36, "sharedassets4.assets") == button.path_id and integer(button, 308) == 0,
            "blank original DiscTabItem")
    component(prefab, "DiscTabItem", "Text")
    component(tabs, "DiscSelector/Discs", "HorizontalLayoutGroup")

    settings = tree(level, 433)
    settings_control = component(settings, "Settings", "LevelListSettingsControl")
    canvas = level[14].read()
    require(pointer(controller, 44) == settings_control.path_id and not level[433].read().m_IsActive and
            settings["Settings"][0].read().m_Father.m_PathID == canvas.m_Component[0].component.m_PathID,
            "LevelList owns initially closed Settings under its canvas")
    group = "Settings/Window/TopBar/SettingSelector/Setting"
    component(settings, group, "HorizontalLayoutGroup")
    members = ("GameplayTabItem", "VisualTabItem", "DisplayTabItem", "SoundTabItem")
    require(len(settings[group][0].read().m_Children) == len(members), "original settings page count")
    for item in members:
        tab = group + "/" + item
        component(settings, tab, "Text")
        component(settings, tab, "Button")
        require(settings[tab][0].read().m_SizeDelta.y == prefab["DiscTabItem"][0].read().m_SizeDelta.y == 60,
                "matching tab height")

    main = load("level2")
    component(tree(main, 78), "MainMenuCanvas", "MainMenuControl")
    menu = tree(main, 43)
    require(main[43].read().m_IsActive and not menu["SettingCanvas"][0].read().m_Father.m_PathID,
            "separate active menu settings root")
    for kind_name in ("Canvas", "GraphicRaycaster", "DontDestroyOnLoad"):
        component(menu, "SettingCanvas", kind_name)
    menu_control = component(menu, "SettingCanvas/Settings", "LevelListSettingsControl")
    require(not main[243].read().m_IsActive and menu_control.path_id == 2247, "menu settings start closed")
    menu_group = "SettingCanvas/" + group
    component(menu, menu_group, "HorizontalLayoutGroup")
    children = menu[menu_group][0].read().m_Children
    require(len(children) == len(members) and integer(menu_control, 308) == 4, "main settings tab count")
    for index, name in enumerate(members):
        item = menu_group + "/" + name
        tab = component(menu, item, "Button")
        label = component(menu, item, "Text")
        require([kind(c) for c in menu[item]] ==
                ["RectTransform", "CanvasRenderer", "Text", "Button", "MultiLanguageTextLoader"],
                name + " components before cloning")
        require(children[index].m_PathID == menu[item][0].path_id and
                pointer(menu_control, 312 + index * 12) == tab.path_id and
                pointer(tab, 296) == label.path_id and integer(tab, 308) == 0 and
                menu[item][0].read().m_SizeDelta.y == 60, name + " button references and callbacks")
    gameplay_tab = menu_group + "/GameplayTabItem"
    require(len(menu[gameplay_tab][0].read().m_Children) == 1 and
            [kind(c) for c in menu[gameplay_tab + "/Click Area Expander"]] ==
            ["RectTransform", "CanvasRenderer", "Image"], "menu tab child is a plain hit area")

    def row(nodes, path, group, main=False):
        for child in ("Title", "Artist"):
            text = component(nodes, path + "/" + child, "TextScrollControl")
            for offset in (76, 88):
                require(kind(level[pointer(text, offset)]) == "Text", child + " label")
        for name in ("DynamicImageLoader", "Image"):
            component(nodes, path + "/Cover/Mask/Cover", name)
        for suffix in ("", " (1)", " (2)"):
            child = path + "/" + group + "/DifficultyListItem" + suffix
            slot = component(nodes, child, "DifficultyListItem")
            for offset, name in ((84, "Text"), (96, "Text"), (120, "CanvasGroup")):
                require(kind(level[pointer(slot, offset)]) == name, child + " " + name)
            if main:
                component(nodes, child, "Button")

    root = "Card/Content"
    row(card, root, "Levels/List", True)
    for child in ("Configs", "LevelsForDiscO", "SelectLevelSEPlayers", "Details/Stars"):
        require(root + "/" + child in card, child)
    for field in ("Score/num", "Hit/num", "Miss/num", "Bad/num", "Acc"):
        component(card, root + "/Details/" + field, "Text")
    indicator = component(card, root + "/Levels/SelectIndicator", "LevelListDifficultyIndicatorControl")
    require(pointer(control, 256) == indicator.path_id, "stock difficulty indicator")
    component(card, root + "/Levels", "CanvasGroup")
    component(card, root + "/Fav", "ModButtonControl")
    play = component(card, root + "/Levels/PlayButton", "Button")
    require(pointer(play, 312) == control.path_id and b"PlayLevel" in play.get_raw_data(), "original Play listener")
    component(card, root + "/Fav", "Button")
    moves = [(integer(b, 32), integer(b, -8)) for b in card["Card"] if kind(b) == "ShortcutKeyBinding"]
    require(sorted(moves) == [(3, 0), (4, 1)], "MoveChartIndex direction")
    actions = {key for key, _ in moves}
    for path, expected in (("Levels/PlayButton", 1), ("Fav", 17)):
        action = integer(component(card, root + "/" + path, "ShortcutKeyBinding"), 32)
        require(action == expected, path + " original shortcut")
        actions.add(action)

    rows = "LevelList/Mask/Position/Content"
    component(loop, rows, "VerticalLayoutGroup")
    for delta in range(-3, 7):
        suffix = delta + (4 if delta < 0 else 3)
        child = "SelectedLevelListItem" if delta == 0 else f"LevelListItem ({suffix})"
        path = rows + "/" + child
        require(loop[path][0].read().m_AnchoredPosition.y == -42 - delta * 99, path + " order")
        component(loop, path, "LevelListItem")
        row(loop, path, "DifficultyStatus")
        if delta:
            component(loop, path, "Button")
        if abs(delta) == 1:
            action = integer(component(loop, path, "ShortcutKeyBinding"), 32)
            require(action == (5 if delta < 0 else 6), "adjacent song mapping")
            actions.add(action)

    factory = component(tree(load("level0"), 8), "WindowControl", "WindowCanvasControl")
    require(integer(factory, 32) == 4, "popup list length")
    shared = load("sharedassets0.assets")
    popup = tree(shared, 36)
    window = component(popup, "WindowCanvas (1)", "WindowControl")
    require(pointer(factory, 48, "sharedassets0.assets") == window.path_id, "two-choice popup template #1")
    for field, offset in (("Title", 32), ("Text", 44)):
        label = component(popup, "WindowCanvas (1)/Window/" + field, "Text")
        require(pointer(window, offset) == label.path_id, "popup " + field)
    body = popup["WindowCanvas (1)/Window/Text"][0].read()
    require((body.m_SizeDelta.x, body.m_SizeDelta.y) == (700, 250) and not body.m_Children and
            abs(body.m_AnchoredPosition.x - 470) < .01 and abs(body.m_AnchoredPosition.y + 15) < .01 and
            (body.m_Pivot.x, body.m_Pivot.y) == (.5, .5), "empty original popup message layout")
    for name, answer in (("Button", 1), ("Button (1)", 0)):
        button = component(popup, "WindowCanvas (1)/Window/ButtonPanel/" + name, "Button")
        require(pointer(button, 312) == window.path_id and b"Submit" in button.get_raw_data() and
                integer(button, -20) == answer, name + " WindowControl.Submit")
    # The two child canvases have identical names. Locate the HUD from the
    # controller's score fields and the pause surface from its separate owner.
    shared = load("sharedassets4.assets")
    normal = component(tree(shared, 430), "NormalModeController", "NormalModeInLevelController")
    # Keep the two gameplay branches independent even though Unity names both
    # siblings Canvas. Inspect only direct children of the verified controller.
    owner = tree(shared, 430)["NormalModeController"][0].read()
    require([shared[ref.m_PathID].read().m_GameObject.m_PathID for ref in owner.m_Children] == [431, 247],
            "gameplay and pause sibling indices")
    result_scene = load("level7")
    roots = []
    for scene_name, assets, index, root_name, anchor in (
        ("MainMenu", main, 78, "MainMenuCanvas", "Predicators"),
        ("MainMenu", main, 43, "SettingCanvas", "Settings"),
        ("LevelList", level, 14, "Canvas", "Settings"),
        ("LevelList", level, 174, "BottomCanvas", "ShortcutHint"),
        ("LevelOver", result_scene, 11, "Canvas", "Result"),
        ("LevelOver", result_scene, 93, "BottomCanvas", "ShortcutHint"),
    ):
        nodes = tree(assets, index)
        component(nodes, root_name, "Canvas")
        transform = nodes[root_name][0]
        require(assets[index].read().m_IsActive and not transform.read().m_Father.m_PathID and
                nodes[root_name + "/" + anchor][0].read().m_Father.m_PathID == transform.path_id,
                scene_name + " hierarchy root " + root_name)
        roots.append(scene_name + "/" + root_name)

    ui_root, pause_root = pointer(normal, 848), 247
    hud = tree(shared, ui_root)
    pause_tree = tree(shared, pause_root)
    require(ui_root == 431 and shared[ui_root].read().m_Name == shared[pause_root].read().m_Name == "Canvas" and
            all(nodes["Canvas"][0].read().m_Father.m_PathID == tree(shared, 430)["NormalModeController"][0].path_id
                for nodes in (hud, pause_tree)), "distinct normal mode HUD and pause canvases")
    for offset, side in ((1472, "Left"), (1484, "Right")):
        path = f"Canvas/Panel/TopInformation/ScoreDisplay{side}/TextValue{side}/Value"
        require(pointer(normal, offset) == component(hud, path, "TextMeshProUGUI").path_id, side + " score owner")
    details = hud["Canvas/DetailedInformation"][0].read()
    require((details.m_SizeDelta.x, details.m_SizeDelta.y) == (1920, 1080), "HUD dimensions")
    artist_path = "Canvas/DetailedInformation/Songinfo/Artist"
    artist = hud[artist_path]
    require(pointer(normal, 1240) == component(hud, artist_path, "Text").path_id and
            sorted(map(kind, artist)) == ["CanvasRenderer", "RectTransform", "Text"] and
            not artist[0].read().m_Children and artist[0].read().m_SizeDelta.y == 30 and
            artist[0].read().m_AnchoredPosition.x == -40, "plain song artist label and margins")
    pause = component(pause_tree, "Canvas/Content/PauseUI", "PauseUIControl")
    require(pointer(normal, 44) == pause.path_id and pointer(pause, 32) == normal.path_id, "pause controller ownership")
    panel = hud["Canvas/Panel"][0].read()
    require((panel.m_SizeDelta.x, panel.m_SizeDelta.y, panel.m_LocalScale.x) == (1080, 1920, .5625) and
            panel.m_AnchoredPosition.x == details.m_AnchoredPosition.x == 0, "centered note panel")
    title_path = "Canvas/Content/PauseUI/Illustration/Title"
    buttons_path = "Canvas/Content/PauseUI/Buttons"
    pause_artist = pause_tree[title_path + "/Artist"]
    require(pointer(pause, 56) == component(pause_tree, title_path, "Text").path_id and
            pointer(pause, 68) == component(pause_tree, title_path + "/Artist", "Text").path_id and
            pointer(pause, 272) == component(pause_tree, buttons_path, "NavigationItemGroup").path_id,
            "pause title, artist and button navigation are owned by the same controller")
    title, label, buttons = (pause_tree[part][0].read() for part in (title_path, title_path + "/Artist", buttons_path))
    require(sorted(map(kind, pause_artist)) == ["CanvasRenderer", "RectTransform", "Text"] and not label.m_Children and
            (title.m_SizeDelta.x, title.m_SizeDelta.y, title.m_AnchoredPosition.x) == (550, 80, 550) and
            (label.m_SizeDelta.x, label.m_SizeDelta.y, round(label.m_AnchoredPosition.y, 1)) == (550, 53, -62.7) and
            (buttons.m_AnchoredPosition.x, buttons.m_SizeDelta.x) == (0, 388), "plain pause caption and navigation gap")
    return {"steamBuild": 27110683, "status": "PASS", "evidence": "serialized game UI only",
            "hierarchyRoots": roots,
            "hud": {"canvas": ui_root, "pauseCanvas": pause_root, "text": artist_path, "pauseText": title_path + "/Artist",
                    "size": [1920, 1080]},
            "files": FILES, "tabPersistentActions": 0, "rowOffsets": list(range(-3, 7)),
            "cardDifficultySlots": 3, "originalActions": sorted(actions),
            "settingsTabs": list(members), "mainSettingsTabs": list(members),
            "mainTabPersistentActions": 0, "mainTabHasTranslator": True, "popupBody": [700, 250],
            "popupType": 1, "confirm": 1, "cancel": 0}


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("game", type=Path)
    print(json.dumps(inspect(parser.parse_args().game), indent=2))

"""Extract fixed stock scene references and persistent calls without running Unity."""

import argparse
import hashlib
import json
import struct
from pathlib import Path

import UnityPy


FILE_HASHES = {
    "level6": "e95ea6ba4b09ade889b087fc91addc7cfa89274b367477927550759d4dd188bc",
    "sharedassets6.assets": "f1b0d3f042283db011c4c1f94c34d10d41ae3c494080462b314616f5fb5221e8",
    "globalgamemanagers.assets": "0b40ece56a0a01b0aa91d3ccfca44144177bc1507db23b0d6a9e75483112149f",
}


def require(condition, message):
    if not condition:
        raise ValueError(message)


def number(data, offset):
    return struct.unpack_from("<i", data, offset)[0]


def reference(data, offset):
    return struct.unpack_from("<iq", data, offset)


def component(objects, path_id, class_name, game_object_name):
    reader = objects[path_id]
    value = reader.read(check_read=False)
    require(reader.type.name == "MonoBehaviour" and value.m_Name == ""
            and value.m_Script.read().m_ClassName == class_name
            and value.m_GameObject.read().m_Name == game_object_name, f"Unexpected component {path_id}")
    return reader, value


def unity_string(data, position):
    length = number(data, position)
    require(0 <= length <= len(data) - position - 4, "Invalid verified UnityEvent string length")
    end = position + 4 + length
    return data[position + 4:end].decode("utf-8"), (end + 3) & ~3


def persistent_calls(reader, offset):
    data = reader.get_raw_data()
    count = number(data, offset)
    require(0 <= count <= 4, "Unexpected persistent call count")
    position = offset + 4
    calls = []
    for _ in range(count):
        target = reference(data, position)
        assembly_type, position = unity_string(data, position + 12)
        method, position = unity_string(data, position)
        mode = number(data, position)
        _, position = unity_string(data, position + 16)  # mode, argument Object PPtr, argument type
        _, position = unity_string(data, position + 8)   # int, float, string
        call_state = number(data, position + 4)         # aligned bool and call state
        position += 8
        require(mode == 1 and call_state == 2, "Expected a runtime-only, void persistent call")
        calls.append((target, assembly_type.split(", ", 1)[0], method))
    return calls, position


def inspect(root, pool_index=1):
    for name, expected in FILE_HASHES.items():
        actual = hashlib.sha256((root / name).read_bytes()).hexdigest()
        require(actual == expected, f"Unrecognized stock file {name}")
    scene = {row.path_id: row for row in UnityPy.load(str(root / "level6")).objects}
    assets = {row.path_id: row for row in UnityPy.load(str(root / "sharedassets6.assets")).objects}
    level, _ = component(scene, 188, "LevelControl", "LevelInformation")
    level_bytes = level.get_raw_data()
    prefabs = number(level_bytes, 80)
    require(prefabs == 3, "Unexpected note prefab count")
    pools = 80 + 4 + 12 * prefabs + 24
    require(number(level_bytes, pools) == 4, "Unexpected notePools count")
    variants = {
        0: (228, 142, 23, "NoteRenderer", 177, (170, 144, 185, 162), (83, 129, 134, 130)),
        1: (198, 160, 47, "DragRenderer", 184, (149, 153), (108, 125)),
    }
    pool_id, child_id, game_object, renderer_name, trigger_id, tween_ids, tween_targets = variants[pool_index]
    require(reference(level_bytes, pools + 4 + 12 * pool_index) == (0, pool_id), "notePools entry differs")
    pool, _ = component(scene, pool_id, "EasyPool", "pool" if pool_index == 0 else "pool (1)")
    require(pool.assets_file.externals[2].path == "sharedassets6.assets", "Unexpected prefab asset file")
    require(reference(pool.get_raw_data(), 32) == (3, child_id) and number(pool.get_raw_data(), 44) == 40,
            "Stock renderer prefab or poolSize differs")

    child, child_meta = component(assets, child_id, "EasyPoolChild", renderer_name)
    trigger, trigger_meta = component(assets, trigger_id, "EventTrigger", renderer_name)
    require(child_meta.m_GameObject.m_PathID == trigger_meta.m_GameObject.m_PathID == game_object,
            "The renderer and trigger do not share their GameObject")
    actual_tweens = []
    for pair in child_meta.m_GameObject.read().m_Component:
        pointer = pair.component if hasattr(pair, "component") else pair[1]
        row = assets[pointer.m_PathID]
        if row.type.name == "MonoBehaviour" and row.read(check_read=False).m_Script.read().m_ClassName == "TweenInfo":
            actual_tweens.append(pointer.m_PathID)
    require(sorted(actual_tweens) == sorted(tween_ids), "The prefab GameObject has different TweenInfo siblings")
    child_bytes = child.get_raw_data()
    require(reference(child_bytes, 32) == (0, 0) and number(child_bytes, 0x38) == 1,
            "targetComponent or trigger count differs")
    child_calls, child_end = persistent_calls(child, 0x3C)
    require(child_calls == [((0, trigger_id), "EventTrigger", "StartEvents"),
                            ((0, child_id), "InLevel.EasyPoolChild", "SetDirty")], "Unexpected child trigger calls")
    trigger_bytes = trigger.get_raw_data()
    automatic_and_conditional_trigger_flags = [number(trigger_bytes, position) for position in range(0x20, 0x34, 4)]
    require(automatic_and_conditional_trigger_flags == [0] * 5 and number(trigger_bytes, 0x34) == 1,
            "Unexpected EventTrigger flags or trigger count")
    trigger_calls, trigger_end = persistent_calls(trigger, 0x38)
    require(trigger_calls == [((0, tween_id), "TweenInfo", "Play") for tween_id in tween_ids],
            "Unexpected ordered EventTrigger tween calls")
    tween_rows = []
    for index, (tween_id, target_id) in enumerate(zip(tween_ids, tween_targets)):
        tween, tween_meta = component(assets, tween_id, "TweenInfo", renderer_name)
        tween_bytes = tween.get_raw_data()
        returns = index == len(tween_ids) - 1
        require(tween_meta.m_GameObject.m_PathID == game_object and reference(tween_bytes, 0x20) == (0, target_id),
                "Unexpected TweenInfo member or target")
        require(struct.unpack_from("<ff", tween_bytes, 0x2C) == (1.0, 0.0)
                and number(tween_bytes, 0x34) == 2 and number(tween_bytes, 0x48) == (3 if index == 0 else 7)
                and [number(tween_bytes, offset) for offset in (0x4C, 0x50, 0x54)] == [0, 0, int(returns)],
                "Unexpected stock TweenInfo fields")
        starts, next_event = persistent_calls(tween, 0x94)
        completes, after_complete = persistent_calls(tween, next_event)
        progress_calls, auto_play = persistent_calls(tween, after_complete)
        completion_message, _ = unity_string(tween_bytes, auto_play + 4)
        require(not progress_calls and number(tween_bytes, auto_play) == 0 and completion_message == "",
                "Unexpected TweenInfo onTween listener, auto-play flag, or completion message")
        require(not starts and completes == ([((0, child_id), "InLevel.EasyPoolChild", "ReturnToPool")] if returns else []),
                "Unexpected TweenInfo start or completion calls")
        tween_rows.append({"pathId": tween_id, "targetComponentPathId": target_id,
                           "serializedTweenType": number(tween_bytes, 0x48), "completionCalls": completes,
                           "completionMessage": completion_message})
    offsets = [struct.unpack_from("<f", data, offset)[0] for data, offset in
               ((child_bytes, child_end), (trigger_bytes, trigger_end))]
    require(offsets == [0.0, 0.0], "The two serialized trigger offsets are no longer zero")
    return {
        "sourceHashes": FILE_HASHES,
        "levelControlPathId": 188,
        "notePoolIndex": pool_index,
        "poolPathId": pool_id,
        "poolSize": 40,
        **({"dragRendererGameObjectPathId": game_object} if pool_index == 1 else {"noteRendererGameObjectPathId": game_object}),
        "prefabPathId": child_id,
        "emptyTargetComponent": True,
        "tweenPathIds": tween_ids,
        "tweens": tween_rows,
        "eventTriggerPathId": trigger_id,
        "automaticAndConditionalTriggerFlags": automatic_and_conditional_trigger_flags,
        "childTriggerCalls": child_calls,
        "eventTriggerCalls": trigger_calls,
        "completionCalls": tween_rows[-1]["completionCalls"],
        "serializedReturnTweenDuration": 1.0,
        "serializedTriggerOffsets": offsets,
    }


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("data_directory", type=Path, help="Directory containing the original, unmodified Rizline_Data files")
    parser.add_argument("--pool-index", type=int, choices=(0, 1), default=1)
    args = parser.parse_args()
    print(json.dumps(inspect(args.data_directory, args.pool_index), indent=2))

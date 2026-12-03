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
    require(0 <= count <= 2, "Unexpected persistent call count")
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


def inspect(root):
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
    require(reference(level_bytes, pools + 4 + 12) == (0, 198), "notePools[1] differs")
    pool, _ = component(scene, 198, "EasyPool", "pool (1)")
    require(pool.assets_file.externals[2].path == "sharedassets6.assets", "Unexpected prefab asset file")
    require(reference(pool.get_raw_data(), 32) == (3, 160) and number(pool.get_raw_data(), 44) == 40,
            "DragRenderer prefab or poolSize differs")

    child, child_meta = component(assets, 160, "EasyPoolChild", "DragRenderer")
    first_tween, first_meta = component(assets, 149, "TweenInfo", "DragRenderer")
    end_tween, end_meta = component(assets, 153, "TweenInfo", "DragRenderer")
    trigger, trigger_meta = component(assets, 184, "EventTrigger", "DragRenderer")
    require(all(value.m_GameObject.m_PathID == 47 for value in (child_meta, first_meta, end_meta, trigger_meta)),
            "The render and event components do not share GameObject 47")
    child_bytes = child.get_raw_data()
    require(reference(child_bytes, 32) == (0, 0) and number(child_bytes, 0x38) == 1,
            "targetComponent or trigger count differs")
    child_calls, child_end = persistent_calls(child, 0x3C)
    require(child_calls == [
        ((0, 184), "EventTrigger", "StartEvents"),
        ((0, 160), "InLevel.EasyPoolChild", "SetDirty"),
    ], "Unexpected child trigger calls")
    trigger_bytes = trigger.get_raw_data()
    require(number(trigger_bytes, 0x34) == 1, "Unexpected EventTrigger trigger count")
    trigger_calls, trigger_end = persistent_calls(trigger, 0x38)
    require(trigger_calls == [((0, 149), "TweenInfo", "Play"), ((0, 153), "TweenInfo", "Play")],
            "Unexpected EventTrigger tween calls")
    tween_bytes = end_tween.get_raw_data()
    require(number(tween_bytes, 0x54) == 1 and number(tween_bytes, 0x94) == 0,
            "return tween no longer enables onComplete with an empty onStart")
    completion_calls, _ = persistent_calls(end_tween, 0x98)
    require(completion_calls == [((0, 160), "InLevel.EasyPoolChild", "ReturnToPool")],
            "Unexpected completion call")
    offsets = [struct.unpack_from("<f", data, offset)[0] for data, offset in
               ((child_bytes, child_end), (trigger_bytes, trigger_end))]
    require(offsets == [0.0, 0.0], "The two serialized trigger offsets are no longer zero")
    return {
        "sourceHashes": FILE_HASHES,
        "levelControlPathId": 188,
        "notePoolIndex": 1,
        "poolPathId": 198,
        "poolSize": 40,
        "dragRendererGameObjectPathId": 47,
        "prefabPathId": 160,
        "emptyTargetComponent": True,
        "tweenPathIds": [first_tween.path_id, end_tween.path_id],
        "eventTriggerPathId": trigger.path_id,
        "childTriggerCalls": child_calls,
        "eventTriggerCalls": trigger_calls,
        "completionCalls": completion_calls,
        "serializedReturnTweenDuration": struct.unpack_from("<f", tween_bytes, 0x2C)[0],
        "serializedTriggerOffsets": offsets,
    }


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("data_directory", type=Path, help="Directory containing the original, unmodified Rizline_Data files")
    print(json.dumps(inspect(parser.parse_args().data_directory), indent=2))

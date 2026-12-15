"""Offline verification of the Steam 27110683 LOCAL port. No game is started.

Supply the two unmodified GameAssembly files and directories containing the
matching dump.cs and script.json. The report contains no game code.
"""
import argparse
import json
import re
import struct
from pathlib import Path

import pefile

from inspect_stock_operation_port import IMAGE_SHA, NEW_SCRIPT_SHA, OLD_SCRIPT_SHA, read_methods, require, sha

OLD_IMAGE = "853d6530d694079cf1cd596b3362c5bcb647da211541a008d7463999bc5b1b79"
DUMPS = ("092cdb96914ccb7af3f31d9d2e703e00dd6ddff63fd559f11ac6b42e6635c1cb",
         "5ba2bdf35002c89de92d167c25413c72f6a2ea5d3d872f89b05e26fbcc6523ec")
# These shifts are assertions for two exact images, never runtime discovery.
ANCHORS = {
    0: (0x36b0e0, 0x371810, 0x371e20, 0x375300, 0x3757b0, 0x3757c0, 0x377890,
        0x38a460, 0x38a700, 0x38b2d0, 0x38b310, 0x38b350, 0x390a80, 0x390b90,
        0x3956f0, 0x39b4d0, 0x39b5a0, 0x3af0a0, 0x3af250, 0x3b1b60, 0x3b2d70,
        0x3bea60, 0x3bed10, 0x3bed80, 0x3bedf0, 0x3c0310, 0x3c0c00, 0x3c1310,
        0x3c1930, 0x3c1960, 0x3c5900, 0x3c5a00, 0x3c5a40, 0x3c5c40, 0x3ce020),
    0x90: (0x3cff20, 0x3d0b20),
    0x130: (0x3e0d00, 0x3e5190, 0x3e8030, 0x3ea580, 0x400700, 0x400fe0, 0x402170,
            0x402670, 0x48a3e0, 0x48a730, 0x48a950, 0x48a980, 0xf70660, 0x1534390,
            0x1536400, 0x1538ab0, 0x1538eb0, 0x1538ef0, 0x1539010, 0x153d380,
            0x153d490, 0x153e680, 0x153faa0, 0x15409b0, 0x1549e50, 0x154e1d0,
            0x154e5b0, 0x1559790, 0x155a7f0, 0x155a830, 0x155a8b0, 0x155efd0,
            0x1560470, 0x1560d80, 0x1561340, 0x1563a60, 0x1563cf0, 0x15642e0),
}
SHARED = {0x36c310: "JudgeData$$.ctor", 0x374d80: "System.Delegate$$get_Target"}
# Return PCs for the checked Workshop loader, cutout and Tween call sites.
CALLS = {
    0x3c113d: (0x3e0d00, 0x3e0e30), 0x3c1256: (0x375300, 0x375300),
    0x3befda: (0x3ae340, 0x3ae340), 0x3bf0b2: (0x3ae480, 0x3ae480),
    0x3beaaa: (0x153d490, 0x153d5c0), 0x38a60c: (0x3ae340, 0x3ae340),
    0x38a6b2: (0x153d380, 0x153d4b0),
    **{pc: (0xbc0ff0, 0xbc1120) for pc in (0x395c07, 0x3962ab, 0x397f8a, 0x397fbf, 0x398026)},
}


def fields(directory, expected):
    raw = (directory / "dump.cs").read_bytes()
    require(sha(raw) == expected, "Unexpected type dump")
    return re.sub(rb"// RVA: 0x[\da-fA-F]+", b"// RVA:", raw)


def read_call(image, pc):
    call = image.get_data(pc - 5, 5)
    require(len(call) == 5 and call[0] == 0xe8, f"Missing direct call ending at {pc:#x}")
    return pc + struct.unpack_from("<i", call, 1)[0]


def inspect(previous, current, old_dump, new_dump):
    require((sha(previous.read_bytes()), sha(current.read_bytes())) == (OLD_IMAGE, IMAGE_SHA),
            "Expected the 25977441 and 27110683 game images")
    require(fields(old_dump, DUMPS[0]) == fields(new_dump, DUMPS[1]), "Types, field offsets or signatures differ")
    src, _, old_hash = read_methods(old_dump / "script.json")
    dst, signatures, new_hash = read_methods(new_dump / "script.json")
    require((old_hash, new_hash) == (OLD_SCRIPT_SHA, NEW_SCRIPT_SHA), "Unexpected method dumps")
    for shift, sites in ANCHORS.items():
        for addr in sites:
            matches = set().union(*(signatures.get(s, set()) for s in src[addr]))
            require(matches == {addr + shift}, f"Expected a unique match at {addr + shift:#x}")
    for addr, name in SHARED.items():
        aliases = [s for s in src[addr] if s[0] == name]
        require(len(aliases) == 1 and signatures[aliases[0]] == {addr}, f"Ambiguous alias for {name}")
    require(any(name == "UnityEngine.JsonUtility$$FromJson" for name, _ in dst[0x1580460]), "Missing JSON parser")
    root = Path(__file__).resolve().parents[2] / "src"
    local = root / "RizToolbox.Adapter/AudioContent"
    broker = root / "RizToolbox.Runtime/Hooks/ExactHookBroker.NativeInitialization.CodeIdentity.cs"
    slices = {
        local / "NativeLocalRunInitializationSettingsBackend.cs": [(0x390a80, 112), (0x390b90, 80)],
        local / "NativeLocalCutoutCoroutineBackend.cs": [(0x3af250, 64), (0x39b5a0, 64), (0x38a700, 16)],
        broker: [(0x3bedf0, 64), (0x3ea6b0, 10644)],
    }
    with pefile.PE(str(previous), fast_load=True) as old, pefile.PE(str(current), fast_load=True) as new:
        for pc, pair in CALLS.items():
            require((read_call(old, pc), read_call(new, pc)) == pair, f"Call target changed at {pc:#x}")
        for path, blocks in slices.items():
            text = path.read_text(encoding="utf-8")
            for rva, length in blocks:
                block = new.get_data(rva, length)
                require(len(block) == length and sha(block) in text, f"Body mismatch in {path.name} at {rva:#x}")
    return dict(steamBuildId=27110683, gameAssemblySha256=IMAGE_SHA, fieldLayoutEqual=True,
                entries=sum(map(len, ANCHORS.values())), moved=sum(len(v) for k, v in ANCHORS.items() if k),
                sharedAliases=len(SHARED), directCalls=len(CALLS), bodyDigests=sum(map(len, slices.values())),
                originalJsonParser=True, runtimeVerified=False)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ("previous", "current", "old_dump", "new_dump"):
        parser.add_argument(name, type=Path)
    print(json.dumps(inspect(**vars(parser.parse_args())), indent=2))

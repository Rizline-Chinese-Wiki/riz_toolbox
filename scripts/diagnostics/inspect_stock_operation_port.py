"""Compare the native first-install operation table with Steam build 27110683.

The closed UnityEvent<Single> is absent from the open method dump. Resolve it
through the shipped IL2CPP API in this process. Run against a clean Steam depot.
Only method metadata and disk PE bytes are read. No game method is called.
"""
import argparse
import ctypes
import hashlib
import json
import os
from pathlib import Path
import runpy
import struct

import capstone
import pefile


SCRIPTS = Path(__file__).resolve().parents[1]
PROFILE = SCRIPTS.parent / "native/RizToolbox.JudgeContext/FirstInstallProfile.h"
IMAGE_SHA = "426a5482c4a6f67055ef0d1e9ef67b246e4334dc8fc776d5071367da5e2307ba"
METADATA_SHA = "2845f071c9e1f6d9bba33a2d1521ac09637b9f4c4be1c3291d5429040ffae1b3"
OLD_SCRIPT_SHA = "a51cc6ee5881110fbeb884679b13d20bce4ac4df9055bf535f3cdc476bf35d10"
NEW_SCRIPT_SHA = "4c878c69f40ce48cf878333b79509971d89a512bdcb0b5b967297a580f406529"


def sha(data):
    return hashlib.sha256(data).hexdigest()


def require(condition, reason):
    if not condition:
        raise ValueError(reason)


def closed_event(game):
    ptr = ctypes.c_void_p
    text = ctypes.c_char_p
    with os.add_dll_directory(str(game)):
        lib = ctypes.CDLL(str(game / "GameAssembly.dll"))

    def api(name, returns, *args):
        fn = getattr(lib, "il2cpp_" + name)
        fn.restype, fn.argtypes = returns, args
        return fn

    def present(value, name):
        require(value, f"Missing IL2CPP metadata for {name}")
        return value

    api("set_data_dir", None, text)(str(game / "Rizline_Data/il2cpp_data").encode("utf-8"))
    domain = present(api("init", ptr, text)(b"Rizline"), "domain")
    assembly = present(api("domain_assembly_open", ptr, ptr, text)(domain, b"Assembly-CSharp"), "assembly")
    image = present(api("assembly_get_image", ptr, ptr)(assembly), "assembly image")
    tween = present(api("class_from_name", ptr, ptr, text, text)(image, b"", b"TweenInfo"), "TweenInfo")
    field = present(api("class_get_field_from_name", ptr, ptr, text)(tween, b"onTween"), "onTween")
    field_type = present(api("field_get_type", ptr, ptr)(field), "onTween type")
    type_name = api("type_get_name", text, ptr)
    require(type_name(field_type) == b"UnityEngine.Events.UnityEvent<System.Single>", "onTween type changed")
    klass = present(api("class_from_type", ptr, ptr)(field_type), "closed UnityEvent")
    method = present(api("class_get_method_from_name", ptr, ptr, text, ctypes.c_int)(klass, b"Invoke", 1), "Invoke")
    flags = api("method_get_flags", ctypes.c_uint32, ptr, ctypes.POINTER(ctypes.c_uint32))
    require(api("method_get_class", ptr, ptr)(method) == klass and not flags(method, ctypes.byref(ctypes.c_uint32())) & 0x10,
            "Invoke is not declared on this instance")
    returns = present(api("method_get_return_type", ptr, ptr)(method), "return type")
    param = present(api("method_get_param", ptr, ptr, ctypes.c_uint32)(method, 0), "parameter")
    require(type_name(returns) == b"System.Void" and type_name(param) == b"System.Single", "Unexpected Invoke signature")
    return present(ptr.from_address(method).value, "Invoke entry") - lib._handle


def read_methods(path):
    data = path.read_bytes()
    rows = json.loads(data)["ScriptMethod"]
    by_address, by_signature = {}, {}
    for row in rows:
        signature = row["Name"], row["Signature"]
        by_address.setdefault(row["Address"], set()).add(signature)
        by_signature.setdefault(signature, set()).add(row["Address"])
    return by_address, by_signature, sha(data)


def listener_sites(old_pe, pe, source, destination, functions):
    # The Invoke entry and the stock InvokableCall target have independent IL2CPP identities.
    # Overloads that share machine code must all still resolve to one destination address.
    def mapped(old):
        signatures = source[old]
        targets = {rva for sig in signatures for rva in destination[sig]}
        require(len(targets) == 1, f"Ambiguous listener entry originally at {old:#x}")
        return targets.pop()

    old_start = 0x15642e0
    start = mapped(old_start)
    receiver = mapped(0x154e5b0)
    _, end, unwind = functions[start]
    asm = capstone.Cs(capstone.CS_ARCH_X86, capstone.CS_MODE_64)
    instructions = {i.address: i for i in asm.disasm(pe.get_data(start, end - start), start)}
    sites = []
    for label, offset, width, following in (
        ("mid", 0x13b, 5, 0), ("listener0", 0x190, 5, 6),
        ("listener1", 0x1e2, 5, 9), ("listener2", 0x23f, 6, 9)
    ):
        rva = start + offset
        inst = instructions.get(rva)
        require(inst and inst.size == width and rva + width + following in instructions, f"Invalid {label} boundary")
        window = pe.get_data(rva, width + following)
        reference = old_pe.get_data(old_start + offset, width + following)
        if label in ("listener0", "listener1"):
            require(window[0] == 0xe8 and reference[0] == 0xe8 and window[width:] == reference[width:],
                    f"Changed listener call or continuation at {rva:#x}")
            require(rva + width + struct.unpack_from("<i", window, 1)[0] == receiver,
                    f"Listener call no longer reaches the mapped InvokableCall entry at {rva:#x}")
        else:
            require(window == reference, f"Changed {label} instruction sequence")
        sites.append(dict(site=label, rva=rva, returnRva=rva + width, instructionBytes=width,
                          postBytes=following, windowSha256=sha(window)))
    return dict(rva=start, endRva=end, unwindRva=unwind, directListenerRva=receiver, sites=sites)


def inspect(old_game, game, old_script, new_script):
    dll = (game / "GameAssembly.dll").read_bytes()
    metadata = game / "Rizline_Data/il2cpp_data/Metadata/global-metadata.dat"
    require(sha(dll) == IMAGE_SHA and sha(metadata.read_bytes()) == METADATA_SHA, "Wrong destination build")
    prior = runpy.run_path(str(SCRIPTS / "verify-first-install-operation-profile.py"))["verify"](old_game, PROFILE)
    source, _, old_dump_hash = read_methods(old_script)
    _, dest, new_dump_hash = read_methods(new_script)
    require((old_dump_hash, new_dump_hash) == (OLD_SCRIPT_SHA, NEW_SCRIPT_SHA),
            "Expected the paired runtime method dumps for 25977441 and 27110683, respectively")
    pe = pefile.PE(data=dll, fast_load=True)
    exception = pe.OPTIONAL_HEADER.DATA_DIRECTORY[3]
    functions = {}
    for rf in struct.iter_unpack("<III", pe.get_data(exception.VirtualAddress, exception.Size)):
        require(rf[0] not in functions, "Duplicate runtime function start")
        functions[rf[0]] = rf
    event_rva = closed_event(game)
    rows = []
    for original in prior["operations"]:
        old = original["rva"]
        if original["id"] == 25:
            method, signature = "UnityEngine.Events.UnityEvent<System.Single>$$Invoke", "System.Void Invoke(System.Single)"
            start = event_rva
        else:
            names = source.get(old, set())
            require(len(names) == 1, f"Missing or ambiguous source signature at {old:#x}")
            method, signature = next(iter(names))
            starts = dest.get((method, signature), set())
            require(len(starts) == 1, f"Missing or ambiguous destination for {method}")
            start = next(iter(starts))
        require(start in functions, f"No primary runtime function for {method} at {start:#x}")
        _, end, unwind = functions[start]
        require(end > start, f"Invalid function length for {method}")
        body = pe.get_data(start, end - start)
        require(len(body) == end - start, f"Incomplete PE read for {method}")
        rows.append(dict(id=original["id"], kind=original["kind"], slot=original["slot"], method=method,
                         signature=signature, oldRva=old, rva=start, endRva=end, unwindRva=unwind,
                         bodyBytes=len(body), bodySha256=sha(body), sameBody=sha(body) == original["bodySha256"]))
    ordered = sorted(rows, key=lambda row: row["rva"])
    require(len(ordered) == 26 and all(a["endRva"] <= b["rva"] for a, b in zip(ordered, ordered[1:])),
            "Destination operation entries overlap or are missing")
    with pefile.PE(str(old_game), fast_load=True) as old_pe:
        listeners = listener_sites(old_pe, pe, source, dest, functions)
    parent = functions[event_rva]
    cursor = parent[1]
    continuations = []
    for old in prior["operationContinuations"]:
        require(cursor in functions, "Missing contiguous Single-event continuation")
        start, end, unwind = functions[cursor]
        header = pe.get_data(unwind, 4)
        require(len(header) == 4 and header[0] == 0x21, "Missing version 1 chained unwind")
        parent_offset = (4 + 2 * header[2] + 3) & ~3
        unwind_bytes = pe.get_data(unwind, parent_offset + 12)
        require(struct.unpack_from("<III", unwind_bytes, parent_offset) == parent, "Wrong chained unwind parent")
        require(end - start == old["bodyBytes"], "Single continuation extent changed; inspect before porting spans")
        continuations.append(dict(rva=start, endRva=end, unwindRva=unwind, unwindSha256=sha(unwind_bytes),
                                  bodySha256=sha(pe.get_data(start, end - start))))
        cursor = end
    return dict(buildId=27110683, gameAssemblySha256=IMAGE_SHA, metadataSha256=METADATA_SHA,
                oldMethodDumpSha256=old_dump_hash, newMethodDumpSha256=new_dump_hash,
                operations=rows, singleEventContinuations=continuations, unityEventListeners=listeners,
                productionAdmissionVerified=False)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--old-assembly", type=Path, required=True)
    parser.add_argument("--new-game", type=Path, required=True)
    parser.add_argument("--old-script", type=Path, required=True)
    parser.add_argument("--new-script", type=Path, required=True)
    parser.add_argument("--output-json", type=Path, help="Write evidence to a fresh JSON file (UTF-8, LF).")
    args = parser.parse_args()
    try:
        result = inspect(args.old_assembly, args.new_game.resolve(), args.old_script, args.new_script)
        output = json.dumps(result, indent=2) + "\n"
        if args.output_json:
            with args.output_json.open("x", encoding="utf-8", newline="\n") as handle:
                handle.write(output)
        else:
            print(output, end="")
    except (OSError, ValueError, KeyError, pefile.PEFormatError) as error:
        parser.exit(2, f"{parser.prog}: {error}\n")

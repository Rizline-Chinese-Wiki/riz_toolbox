"""Generate local build inputs for the fixed Steam 27110683 first-install helper."""

import argparse
import hashlib
import json
from pathlib import Path
import re
import struct

import pefile


ROOT = Path(__file__).resolve().parent.parent
NATIVE = ROOT / "native/RizToolbox.JudgeContext"
EVIDENCE = ROOT / "docs/validation/steam-27110683"
IMAGE_SHA256 = "426a5482c4a6f67055ef0d1e9ef67b246e4334dc8fc776d5071367da5e2307ba"
PDATA_SHA256 = "d45394b7c0e19dc767400a167b96019a0f66196eece8a8d1e68082e8fa315a47"


def require(condition, message):
    if not condition:
        raise ValueError(message)


def sha(data):
    return hashlib.sha256(data).hexdigest()


def byte_values(data):
    return ", ".join(f"0x{byte:02x}" for byte in data)


def array(name, data):
    return f"inline constexpr unsigned char {name}[]{{{byte_values(data)}}};\n"


def numeric(values):
    return ", ".join(f"{value:#x}" for value in values)


def unpack_checked(pe, row, table):
    start, end, unwind = (row[key] for key in ("rva", "endRva", "unwindRva"))
    require(table.get(start) == (end, unwind), f"Unexpected function boundary at {start:#x}")
    body = pe.get_data(start, end - start)
    header = pe.get_data(unwind, 4)
    unwind_size = (4 + 2 * header[2] + 3) & ~3
    flags = header[0] >> 3
    if flags & 4:
        unwind_size += 12
    elif flags & 3:
        unwind_size += 4
    return body, pe.get_data(unwind, unwind_size)


def generate(image_path, output):
    image = image_path.read_bytes()
    require(sha(image) == IMAGE_SHA256, "Expected the exact Steam 27110683 GameAssembly.dll")
    pe = pefile.PE(data=image, fast_load=True)
    exception = pe.OPTIONAL_HEADER.DATA_DIRECTORY[3]
    pdata = pe.get_data(exception.VirtualAddress, exception.Size)
    require(sha(pdata) == PDATA_SHA256, "The exception directory differs")
    functions = {start: (end, unwind) for start, end, unwind in struct.iter_unpack("<III", pdata)}
    operation_data = (EVIDENCE / "operation-port.json").read_bytes()
    operations = json.loads(operation_data)
    tween = json.loads((EVIDENCE / "tween-span-port.json").read_bytes())
    require(operations["gameAssemblySha256"] == tween["newGameAssemblySha256"] == IMAGE_SHA256
            and tween["operationEvidenceSha256"] == sha(operation_data), "Evidence inputs belong to different images")
    rows = operations["operations"]
    require([row["id"] for row in rows] == list(range(26)), "Expected the 26 fixed operation roles")
    table_source = (NATIVE / "FirstInstallCandidate27110683.Table.h").read_text(encoding="utf-8")
    native_hashes = re.findall(r'"([0-9a-f]{64})",\s*"([0-9a-f]{64})"', table_source)
    require(len(native_hashes) == 29, "Missing body and unwind hashes in the native table")

    # The published ABI and Dobby are shared. Validate the exact repeated init
    # and runtime windows before copying their declarations from the old profile.
    old = (NATIVE / "FirstInstallProfile.h").read_text(encoding="utf-8")
    def old_bytes(name):
        return bytes(int(value, 0) for value in re.search(rf"{name}\[\]\{{([^}}]+)\}}", old)[1].split(","))

    init, runtime_export, runtime = 0x2841C0, 0x2845E0, 0x2AF0E0
    for name, rva in (("InitPrefix", init), ("RuntimeExportPrefix", runtime_export), ("RuntimePrefix", runtime)):
        expected = old_bytes(name)
        require(pe.get_data(rva, len(expected)) == expected, f"{name} differs")
    for start, end, unwind, name in ((init, 0x2841E8, 0x1CE4D38, "InitUnwind"),
                                     (runtime, 0x2AF14E, 0x1DD1D24, "RuntimeUnwind")):
        expected = old_bytes(name)
        require(functions[start] == (end, unwind) and pe.get_data(unwind, len(expected)) == expected, f"{name} differs")
    pe.parse_data_directories(directories=[0])
    exports = {symbol.name: symbol.address for symbol in pe.DIRECTORY_ENTRY_EXPORT.symbols}
    require(exports[b"il2cpp_init"] == init and exports[b"il2cpp_runtime_invoke"] == runtime_export
            and runtime_export + 5 + struct.unpack_from("<i", old_bytes("RuntimeExportPrefix"), 1)[0] == runtime,
            "The fixed runtime exports differ")

    listener = operations["unityEventListeners"]
    mid, *sites = listener["sites"]
    unity, unity_end, unity_unwind = (listener[key] for key in ("rva", "endRva", "unwindRva"))
    require(functions[unity] == (unity_end, unity_unwind), "UnityEvent.Invoke function boundary differs")
    require(pe.get_data(unity_unwind, len(old_bytes("UnityUnwind"))) == old_bytes("UnityUnwind"),
            "UnityEvent.Invoke unwind layout differs")
    for site in listener["sites"]:
        require(sha(pe.get_data(site["rva"], site["instructionBytes"] + site["postBytes"])) == site["windowSha256"],
                f"Listener window differs for {site['site']}")

    core = ["#pragma once\n#include <cstdint>\nnamespace RizFirstInstallProfile {\n"]
    def scalar(name, value):
        core.append(f"inline constexpr std::uint32_t {name} = {value:#x};\n")

    for name, value in {
        "ImageSize": pe.OPTIONAL_HEADER.SizeOfImage, "TimeDateStamp": pe.FILE_HEADER.TimeDateStamp,
        "PdataRva": exception.VirtualAddress, "PdataSize": exception.Size, "InitRva": init, "RuntimeRva": runtime,
        "RuntimeExportRva": runtime_export, "UnityRva": unity, "UnityEndRva": unity_end, "UnityUnwindRva": unity_unwind,
        "MidRva": mid["rva"], "MidReturnRva": mid["returnRva"], "ListenerDirectRva": listener["directListenerRva"],
        "SingleMidReturnRva": tween["singleMidReturnRva"], "SingleLoopRva": tween["singleLoopContinuationRva"],
    }.items():
        scalar(name, value)
    for name in ("DobbyImageSize", "DobbyPrepareRva", "DobbyCommitRva"):
        scalar(name, int(re.search(rf"{name} = (0x[0-9a-f]+);", old)[1], 16))
    core.append(array("GameSha256", bytes.fromhex(IMAGE_SHA256)))
    for name in ("InitPrefix", "RuntimePrefix", "RuntimeExportPrefix", "InitUnwind", "RuntimeUnwind", "UnityUnwind",
                 "DobbySha256", "DobbyPreparePrefix", "DobbyCommitPrefix"):
        core.append(array(name, old_bytes(name)))
    core.append(array("UnityPrefix", pe.get_data(unity, len(old_bytes("UnityPrefix")))))
    core.append(array("MidWindow", pe.get_data(mid["rva"] - 11, len(old_bytes("MidWindow")))))
    for key, name in (("rva", "ListenerSourceRva"), ("returnRva", "ListenerReturnRva"),
                      ("instructionBytes", "ListenerSourceWidth"), ("postBytes", "ListenerPostWidth")):
        core.append(f"inline constexpr std::uint32_t {name}[3]{{{numeric(row[key] for row in sites)}}};\n")
    for name, start, length, width in (("ListenerSourceBytes", "rva", "instructionBytes", 6),
                                       ("ListenerPostBytes", "returnRva", "postBytes", 9)):
        values = ["{" + byte_values(pe.get_data(row[start], row[length]).ljust(width, b"\0")) + "}" for row in sites]
        core.append(f"inline constexpr unsigned char {name}[3][{width}]{{{', '.join(values)}}};\n")

    spans = [row for row in tween["spans"] if row["family"] == "single"]
    require([row["id"] for row in spans] == list(range(7))
            and [row["width"] for row in spans] == [9, 6, 9, 5, 9, 6, 9], "Single event shape differs")
    for span in spans:
        require(sha(pe.get_data(span["rva"], span["width"])) == span["oldSha256"] == span["sha256"],
                f"Single event bytes differ for {span['name']}")
    core.append(f"inline constexpr std::uint32_t SingleSpanRva[7]{{{numeric(row['rva'] for row in spans)}}};\n")
    core.append(f"inline constexpr std::uint32_t SingleReturnRva[3]{{{numeric(tween['singleReturnRvas'])}}};\n")
    for name in ("OperationProfile", "OperationContinuationProfile"):
        core.append(re.search(rf"struct {name} \{{[^}}]+\}};", old)[0] + "\n")
    core.append("inline constexpr std::uint32_t OperationCount = 26, ExpectedWrites = 64, OperationContinuationCount = 3;\n")

    continuations = operations["singleEventContinuations"]
    require(len(continuations) == 3, "Expected three Single event continuations")
    rows_with_bytes = []
    for index, (row, expected) in enumerate(zip(rows + continuations, native_hashes)):
        body, unwind = unpack_checked(pe, row, functions)
        require((sha(body), sha(unwind)) == expected and sha(body) == row["bodySha256"],
                f"Native operation code or unwind differs for row {index}")
        if index >= 26:
            parent = rows[25]
            require(struct.unpack("<III", unwind[-12:]) == tuple(parent[k] for k in ("rva", "endRva", "unwindRva")),
                    "Single event continuation has a different parent")
        read_length = max(32, len(body)) if index < 26 else len(body)
        rows_with_bytes.append((pe.get_data(row["rva"], read_length), unwind))
    for index, (body, unwind) in enumerate(rows_with_bytes):
        name = f"Operation{index}" if index < 26 else f"Operation25Continuation{index - 26}"
        core.extend((array(name + "Bytes", body), array(name + "Unwind", unwind)))
    scalar("MaximumOperationBytes", max(len(body) for body, _ in rows_with_bytes[:26]))
    for table, cpp_type, table_rows in (("Operations", "OperationProfile", rows),
                                        ("OperationContinuations", "OperationContinuationProfile", continuations)):
        core.append(f"inline constexpr {cpp_type} {table}[]{{\n")
        for index, row in enumerate(table_rows):
            fields = (index, row["kind"], row["slot"]) if table == "Operations" else (25, index)
            name = f"Operation{index}" if table == "Operations" else f"Operation25Continuation{index}"
            values = (*fields, row["rva"], row["endRva"], row["unwindRva"])
            core.append(f"  {{{numeric(values)}, {name}Bytes, sizeof({name}Bytes), {name}Unwind, sizeof({name}Unwind)}},\n")
        core.append("};\n")
    core.append("}\nnamespace RizFirstInstallTweenProfile {\n")
    for index in range(20, 25):
        for suffix in ("Bytes", "Unwind"):
            core.append(f"using RizFirstInstallProfile::Operation{index}{suffix};\n")
    core.append("}\n")

    old_source = (NATIVE / "TweenSourceProfile.h").read_text(encoding="utf-8")
    source_rows = [row for row in tween["spans"] if row["family"] == "source"]
    require([row["id"] for row in source_rows] == list(range(22)), "Expected 22 Tween source spans")
    source = ["#pragma once\n#include <cstdint>\nnamespace RizTweenSourceProfile {\n",
              re.search(r"struct Site \{[^}]+\};", old_source)[0] + "\n"]
    for field, name in (("rva", "UpdateRva"), ("endRva", "UpdateEndRva"), ("unwindRva", "UpdateUnwindRva")):
        source.append(f"inline constexpr std::uint32_t {name} = {rows[23][field]:#x};\n")
    for span in source_rows:
        body = pe.get_data(span["rva"], span["width"])
        require(span["endRva"] - span["rva"] == len(body) and sha(body) == span["sha256"],
                f"Tween source bytes differ for {span['name']}")
        source.append(array(f"Site{span['id']}Bytes", body))
    source.append("inline constexpr std::uint32_t SiteCount = 22;\ninline constexpr Site Sites[SiteCount]{\n")
    for span in source_rows:
        name = f"Site{span['id']}Bytes"
        values = (span["id"], span["rva"], span["endRva"], span["deadContinuationRva"] or 0)
        source.append(f"  {{{numeric(values)}, {name}, sizeof({name})}},\n")
    source.append("};\n}\n")
    output.mkdir()
    for name, body in (("FirstInstall", core), ("TweenSource", source)):
        (output / f"Steam27110683{name}.generated.h").write_text("".join(body), encoding="utf-8", newline="\n")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--game-assembly", required=True, type=Path)
    parser.add_argument("--output", required=True, type=Path)
    args = parser.parse_args()
    try:
        generate(args.game_assembly, args.output)
    except (KeyError, OSError, ValueError, pefile.PEFormatError) as error:
        parser.exit(2, f"{parser.prog}: {error}\n")

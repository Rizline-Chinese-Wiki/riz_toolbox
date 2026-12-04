"""Compare declared IL2CPP methods against raw AMD64 PE files without loading either.

Supply one dump.cs generated from each GameAssembly.dll. The report compares
exact .pdata runtime-function extents and records both input hashes. It is
static evidence for manual review and grants no production admission.
"""

import argparse
from collections import Counter, defaultdict
from dataclasses import dataclass
import hashlib
import json
from pathlib import Path
import re
import struct

import pefile


DEFAULT_METHODS = (
    "GameManager::Update",
    "Pigeon.MUGToolkit.Core.MUGMusicPlayer::GetTime",
    "InLevel.ProgressControl::Update",
    "InLevel.ProgressControl::Play",
    "InLevel.ProgressControl::RealTimeToChartTime",
    "InLevel.ProgressControl::ChartTimeToRealTime",
    "Pigeon.MUGToolkit.Core.MUGMusicPlayer::Pause",
    "Pigeon.MUGToolkit.Core.MUGMusicPlayer::ReplayScheduled",
    "Pigeon.MUGToolkit.Core.MUGMusicPlayer::ResumeScheduled",
    "NormalModeInLevelController::Pause",
    "PauseUIControl::Pause",
    "PauseUIControl::Resume",
    "InLevel.GetJudgeControl::GetJudge",
    "NormalModeInLevelController::GetJudge",
    "<CheckHold>d__32::MoveNext",
    "UnityEngine.MonoBehaviour::StartCoroutine",
)

TYPE = re.compile(r"^(?:\w+\s+)*(?:class|struct|enum|interface)\s+(\S+)")
ADDRESS = re.compile(r"//\s*RVA:\s*(0x[0-9a-fA-F]+|-1)\b(?:\s+Offset:\s*(0x[0-9a-fA-F]+|-1)\b)?")
METHOD = re.compile(r"(?P<head>.+?)\((?P<parameters>.*)\)\s*(?:;|\{\s*\})?\s*$")
MODIFIERS = set("public private protected internal static abstract virtual override sealed "
                "extern new unsafe readonly async final".split())
PRIMITIVES = dict(zip(
    "void bool byte sbyte char short ushort int uint long ulong float double decimal string object".split(),
    "Void Boolean Byte SByte Char Int16 UInt16 Int32 UInt32 Int64 UInt64 Single Double Decimal String Object".split(),
))
TYPE_TOKEN = re.compile(r"(?<![\w.])\w+(?![\w.])")
RUNTIME_FUNCTION = struct.Struct("<III")


def sha256(data):
    return hashlib.sha256(data).hexdigest()


def canonical_type(value):
    # Built-in aliases are common in Il2CppDumper. Keep all other names as
    # written because an unqualified type can denote several managed types.
    return TYPE_TOKEN.sub(
        lambda token: "System." + PRIMITIVES[token[0]] if token[0] in PRIMITIVES else token[0],
        re.sub(r"\s+", "", value),
    )


def parameter_types(value):
    fields = []
    start = 0
    depth = 0
    for index, character in enumerate(value):
        if character in "<[(":
            depth += 1
        elif character in ">])":
            depth -= 1
            if depth < 0:
                raise ValueError(f"Unbalanced parameter declaration {value!r}")
        elif character == "," and depth == 0:
            fields.append(value[start:index])
            start = index + 1
    if value.strip():
        fields.append(value[start:])
    if depth:
        raise ValueError(f"Unbalanced parameter declaration {value!r}")
    types = []
    for field in fields:
        declaration = field.split(" = ", 1)[0].strip()
        parameter_type, name = declaration.rsplit(None, 1)
        if not re.fullmatch(r"(?:<[^\s,<>]*>)?[^\s<>,\[\]()]*", name):
            raise ValueError(f"Unrecognized parameter declaration {declaration!r}")
        for modifier in ("ref", "out", "in"):
            if parameter_type.startswith(modifier + " "):
                parameter_type = parameter_type[len(modifier) + 1:] + "&"
                break
        types.append(canonical_type(parameter_type.removeprefix("params ")))
    return tuple(types)


@dataclass(frozen=True)
class Method:
    owner: str
    name: str
    return_type: str
    parameters: tuple[str, ...]
    rva: int
    offset: int | None
    is_static: bool | None
    line: int

    @property
    def selector(self):
        return f"{self.owner}::{self.name}"

    @property
    def signature(self):
        return f"{self.return_type} {self.selector}({', '.join(self.parameters)})"


def read_methods(source):
    methods = []
    skipped_addresses = 0
    namespace = owner = ""
    pending = None
    for line_number, raw_line in enumerate(source.splitlines(), 1):
        line = raw_line.strip()
        if line.startswith("// Namespace:"):
            namespace = line.partition(":")[2].strip()
            owner = ""
            pending = None
        elif match := TYPE.match(line):
            owner = ".".join(filter(None, (namespace, match[1])))
        elif line.startswith("}"):
            pending = None
            if not raw_line[0].isspace():
                owner = ""
        elif owner:
            declaration, _, _ = line.partition("//")
            offset_match = ADDRESS.search(line)
            if offset_match and not declaration.strip():
                pending = offset_match
                continue
            if not declaration.strip() or line.startswith("["):
                continue
            address = offset_match or pending
            pending = None
            if not address or address[1] == "-1" or int(address[1], 16) == 0:
                continue
            declaration = METHOD.fullmatch(declaration.strip())
            if not declaration:
                skipped_addresses += 1
                continue
            head = declaration["head"].split()
            while head and head[0] in MODIFIERS:
                head.pop(0)
            if len(head) < 2:
                skipped_addresses += 1
                continue
            try:
                parameters = parameter_types(declaration["parameters"])
            except ValueError:
                skipped_addresses += 1
                continue
            is_static = True if "static" in declaration["head"].split() else (False if not offset_match else None)
            offset = address[2]
            methods.append(Method(
                owner, head[-1], canonical_type(" ".join(head[:-1])), parameters, int(address[1], 16),
                int(offset, 16) if offset and offset != "-1" else None, is_static, line_number,
            ))
    if not methods:
        raise ValueError("No address-bearing declarations found in dump.cs")
    return methods, skipped_addresses


class CodeImage:
    def __init__(self, data):
        self.data = data
        self.pe = pefile.PE(data=data, fast_load=True)
        if self.pe.FILE_HEADER.Machine != 0x8664 or self.pe.OPTIONAL_HEADER.Magic != 0x20B:
            raise ValueError("AMD64 PE32+ GameAssembly required")
        directories = self.pe.OPTIONAL_HEADER.DATA_DIRECTORY
        if len(directories) < 4:
            raise ValueError("PE has no exception directory")
        directory = directories[3]
        if not directory.VirtualAddress or not directory.Size or directory.Size % RUNTIME_FUNCTION.size:
            raise ValueError("PE has no complete AMD64 exception directory")
        begin = directory.VirtualAddress
        pdata_offset = self.file_offset(begin, begin + directory.Size)
        if pdata_offset is None:
            raise ValueError("PE exception directory is not backed by one complete file range")
        pdata = data[pdata_offset:pdata_offset + directory.Size]
        self.exception_directory = {
            "rva": begin, "fileOffset": pdata_offset, "bytes": len(pdata), "sha256": sha256(pdata),
        }
        self.functions = tuple(
            row for row in RUNTIME_FUNCTION.iter_unpack(pdata)
            if row != (0, 0, 0)
        )
        if not self.functions or any(begin >= end or not unwind for begin, end, unwind in self.functions):
            raise ValueError("PE exception directory has invalid runtime-function entries")

    def file_offset(self, begin, end, executable=False):
        sections = [
            section for section in self.pe.sections
            if section.VirtualAddress <= begin < end <= section.VirtualAddress + (
                section.Misc_VirtualSize or section.SizeOfRawData
            )
        ]
        if len(sections) != 1:
            return None
        section = sections[0]
        offset = begin - section.VirtualAddress
        raw = section.PointerToRawData + offset
        if offset + end - begin > section.SizeOfRawData or raw + end - begin > len(self.data):
            return None
        if executable and not section.Characteristics & 0x20000000:
            return None
        return raw

    def evidence(self, method):
        result = {"rva": method.rva, "dumpLine": method.line, "static": method.is_static,
                  "dumpFileOffset": method.offset}
        offset = self.file_offset(method.rva, method.rva + 1, executable=True)
        if offset is None:
            return result | {"bodyStatus": "entry_not_in_file_backed_executable_section"}
        result["fileOffset"] = offset
        if method.offset is not None and method.offset != offset:
            return result | {"bodyStatus": "dump_file_offset_mismatch"}
        matches = [row for row in self.functions if row[0] <= method.rva < row[1]]
        if len(matches) > 1:
            return result | {"bodyStatus": "overlapping_runtime_functions"}
        if not matches:
            return result | {"bodyStatus": "no_runtime_function"}
        begin, end, unwind = matches[0]
        result["runtimeFunction"] = {"beginRva": begin, "endRva": end, "unwindRva": unwind}
        if begin != method.rva:
            return result | {"bodyStatus": "interior_of_runtime_function"}
        if self.file_offset(begin, end, executable=True) is None:
            return result | {"bodyStatus": "body_not_in_file_backed_executable_section"}
        body = self.data[offset:offset + end - begin]
        return result | {"bodyStatus": "exact_runtime_function", "bodyBytes": len(body), "bodySha256": sha256(body)}


class Build:
    def __init__(self, dump_path, assembly_path):
        dump = dump_path.read_bytes()
        data = assembly_path.read_bytes()
        methods, skipped = read_methods(dump.decode("utf-8-sig"))
        self.image = CodeImage(data)
        self.signatures = defaultdict(list)
        self.entries = defaultdict(list)
        for method in methods:
            self.signatures[method.selector].append(method)
            self.entries[method.rva].append(method)
        self.inputs = {
            "dump": {"path": str(dump_path.resolve()), "sha256": sha256(dump),
                     "addressedDeclarations": len(methods), "unparsedAddressedDeclarations": skipped},
            "assembly": {"path": str(assembly_path.resolve()), "sha256": sha256(data)},
            "exceptionDirectory": self.image.exception_directory,
            "runtimeFunctions": len(self.image.functions),
        }

    def describe(self, method):
        details = self.image.evidence(method)
        details["aliases"] = [
            {"signature": item.signature, "dumpLine": item.line}
            for item in self.entries[method.rva] if item != method
        ]
        return details

    def occupants(self, rva):
        return sorted({item.signature for item in self.entries.get(rva, ())})


def body_comparison(old, new):
    if "bodySha256" not in old or "bodySha256" not in new:
        return "unavailable"
    if (old["bodyBytes"], old["bodySha256"]) == (new["bodyBytes"], new["bodySha256"]):
        return "same"
    return "changed"


def classify(old, new):
    if len(old) > 1 or len(new) > 1:
        return "ambiguous_signature"
    if not old:
        return "missing_old"
    if not new:
        return "missing_new"
    old, new = old[0], new[0]
    if old["static"] is not None and new["static"] is not None and old["static"] != new["static"]:
        return "changed_declaration"
    if old["aliases"] or new["aliases"]:
        return "ambiguous_shared_rva"
    body = body_comparison(old, new)
    if body == "unavailable":
        return "body_evidence_unavailable"
    if body == "changed":
        return "changed_body"
    return "same_rva_same_body" if old["rva"] == new["rva"] else "moved_same_body"


def compare(old, new, selectors):
    rows = []
    for selector in selectors:
        old_methods, new_methods = old.signatures[selector], new.signatures[selector]
        signatures = sorted({method.signature for method in old_methods + new_methods})
        if not signatures:
            rows.append({"method": selector, "status": "missing_both", "old": [], "new": []})
        for signature in signatures:
            old_rows = [old.describe(method) for method in old_methods if method.signature == signature]
            new_rows = [new.describe(method) for method in new_methods if method.signature == signature]
            row = {"method": selector, "signature": signature, "status": classify(old_rows, new_rows),
                   "old": old_rows, "new": new_rows}
            if len(old_rows) == 1 and len(new_rows) == 1:
                old_rva, new_rva = old_rows[0]["rva"], new_rows[0]["rva"]
                row["rvaComparison"] = "same" if old_rva == new_rva else "moved"
                row["bodyComparison"] = body_comparison(old_rows[0], new_rows[0])
            if len(old_rows) == 1:
                # Useful when comparing an old pinned entry to the new image.
                row["newDumpSignaturesAtOldRva"] = new.occupants(old_rows[0]["rva"])
            rows.append(row)
    return {
        "schemaVersion": 1,
        "kind": "offline-il2cpp-method-comparison",
        "productionAdmissionGranted": False,
        "old": old.inputs,
        "new": new.inputs,
        "statusCounts": dict(sorted(Counter(row["status"] for row in rows).items())),
        "methods": rows,
        "limitations": [
            "Use a dump generated from each corresponding file. No dump-to-image binding is inferred from RVA alone.",
            "Shared RVAs and duplicate declarations require review. The inline dump layout omits static modifiers.",
            "Hashes cover each exact on-disk runtime-function extent. Split regions and unwind contents are excluded.",
            "Matching bytes describe neither called functions, RIP-relative targets nor runtime compatibility.",
        ],
    }


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    for version in ("old", "new"):
        parser.add_argument(f"--{version}-dump", type=Path, required=True)
        parser.add_argument(f"--{version}-game-assembly", type=Path, required=True)
    parser.add_argument("--method", action="append", help="Fully qualified Type::Method; repeat to override defaults.")
    parser.add_argument("--output-json", type=Path, help="Create a fresh file. Defaults to stdout.")
    args = parser.parse_args()
    selectors = tuple(dict.fromkeys(args.method or DEFAULT_METHODS))
    if any(not re.fullmatch(r"[^\s:]+::[^\s:]+", item) for item in selectors):
        parser.error("--method must use the Type::Method form")
    try:
        old = Build(args.old_dump, args.old_game_assembly)
        new = Build(args.new_dump, args.new_game_assembly)
        result = json.dumps(compare(old, new, selectors), indent=2) + "\n"
        if args.output_json is None:
            print(result, end="")
        else:
            with args.output_json.open("x", encoding="utf-8", newline="\n") as output:
                output.write(result)
    except (OSError, ValueError, pefile.PEFormatError) as error:
        parser.exit(2, f"{parser.prog}: {error}\n")


if __name__ == "__main__":
    main()

"""Compare Steam 25977441 and 27110683 Tween spans using disk bytes only.

Pass operation-port.json from inspect_stock_operation_port.py as the bound
source of the new closed Single.Invoke entry. The output contains no code bytes.
"""

import argparse
from collections import Counter, defaultdict
import json
from pathlib import Path
import re
import runpy
import struct

import capstone
from capstone.x86_const import X86_OP_IMM, X86_OP_MEM, X86_OP_REG, X86_REG_RIP
import pefile

from compare_il2cpp_methods import CodeImage, sha256


SCRIPTS = Path(__file__).resolve().parents[1]
PROFILE_DIR = SCRIPTS.parent / "native/RizToolbox.JudgeContext"
SOURCE_OWNERS = (23,) * 19 + (20, 20, 22)
SINGLE_NAMES = ("Mid", "PreIndirect0", "Post0", "PreDirect", "Post1", "PreIndirect2", "Post2")


def require(condition, detail):
    if not condition:
        raise ValueError(detail)


def values(text):
    return tuple(int(value.strip(), 0) for value in text.split(",") if value.strip())


def read_source_table(path):
    text = path.read_text(encoding="utf-8-sig")
    arrays = re.findall(r"unsigned char\s+Site(\d+)Bytes\[\]\s*\{([^}]*)\}", text)
    data = {int(index): bytes(values(content)) for index, content in arrays}
    rows = re.findall(
        r"\{\s*(\d+),\s*(0x[0-9a-f]+),\s*(0x[0-9a-f]+),\s*(0x[0-9a-f]+),"
        r"\s*Site(\d+)Bytes,\s*sizeof\(Site(\d+)Bytes\)\s*\}", text,
    )
    require(len(arrays) == len(rows) == 22 and set(data) == set(range(22)), "Incomplete old source table")
    result = []
    for index, row in enumerate(rows):
        identity, begin, end, dead, bytes_index, size_index = (int(x, 0) for x in row)
        require(index == identity == bytes_index == size_index and end - begin == len(data[index]),
                f"Mismatched old source declaration {index}")
        result.append((begin, end, dead, data[index]))
    return result


def read_single_table(path):
    text = path.read_text(encoding="utf-8-sig")
    arrays = []
    for name, count in (("singleSpanRva", 7), ("singleSpanWidth", 7), ("singleReturnRva", 3)):
        match = re.search(rf"{name}\[{count}\]\s*\{{([^}}]+)\}}", text)
        require(match is not None, f"Missing {name}")
        table = values(match[1])
        require(len(table) == count, f"Mismatched {name} count")
        arrays.append(table)
    starts, widths, returns = arrays
    require(returns == tuple(starts[index] for index in (2, 4, 6)), "Single return sites omit a post entry")
    target = re.search(r"info\.directTarget=base\+(0x[0-9a-f]+);", text)
    mid_return = re.search(r"info\.midReturnPc=base\+(0x[0-9a-f]+);", text)
    require(target is not None and mid_return is not None, "Missing old Single direct target or mid return")
    return list(zip(starts, widths)), returns, int(target[1], 0), int(mid_return[1], 0)


class Image(CodeImage):
    def __init__(self, data):
        super().__init__(data)
        self.starts = {row[0]: row for row in self.functions}
        require(len(self.starts) == len(self.functions), "Duplicate runtime-function begin RVA")
        self.decoder = capstone.Cs(capstone.CS_ARCH_X86, capstone.CS_MODE_64)
        self.decoder.detail = True

    def read(self, begin, end, executable=False):
        offset = self.file_offset(begin, end, executable)
        require(offset is not None, f"Missing file-backed extent [{begin:#x},{end:#x})")
        return self.data[offset:offset + end - begin]

    def decode(self, begin, end):
        body = self.read(begin, end, executable=True)
        instructions = list(self.decoder.disasm(body, begin))
        require(sum(item.size for item in instructions) == len(body),
                f"Incomplete instruction decoding [{begin:#x},{end:#x})")
        return instructions

    def bound_function(self, evidence, chained_parent=None):
        begin, end, unwind = (evidence[key] for key in ("rva", "endRva", "unwindRva"))
        require(self.starts.get(begin) == (begin, end, unwind), f"Runtime function differs at {begin:#x}")
        require(sha256(self.read(begin, end, executable=True)) == evidence["bodySha256"],
                f"Bound body hash differs at {begin:#x}")
        if chained_parent:
            header = self.read(unwind, unwind + 4)
            require(header[0] == 0x21, f"Missing version-one CHAININFO at {unwind:#x}")
            tail = unwind + ((4 + header[2] * 2 + 3) & ~3)
            complete = self.read(unwind, tail + 12)
            require(struct.unpack("<III", complete[-12:]) == chained_parent
                    and sha256(complete) == evidence["unwindSha256"], f"CHAININFO differs at {unwind:#x}")
        return begin, end, unwind


def symbol_index(path, expected_sha):
    raw = path.read_bytes()
    require(sha256(raw) == expected_sha, f"Method dump does not match operation proof: {path}")
    index = defaultdict(set)
    for method in json.loads(raw)["ScriptMethod"]:
        if method["Address"]:
            index[method["Address"]].add((method["Name"], method["Signature"]))
    return index


def flow_kind(instruction):
    if instruction.group(capstone.CS_GRP_CALL):
        return "call"
    if instruction.group(capstone.CS_GRP_JUMP):
        return instruction.mnemonic
    return None


def direct_edge(instruction):
    kind = flow_kind(instruction)
    if kind and instruction.operands and instruction.operands[0].type == X86_OP_IMM:
        return instruction.address, instruction.operands[0].imm, kind
    return None


def instruction_shape(instruction):
    data = bytearray(instruction.bytes)
    if direct_edge(instruction):
        start, size = instruction.imm_offset, instruction.imm_size
        data[start:start + size] = b"\0" * size
    return bytes(data)


def switch_facts(image, decoded, table, size):
    # Bind the table to an actual indexed RVA load, base addition and jump.
    uses = []
    for move, add, jump in zip(decoded, decoded[1:], decoded[2:]):
        if (move.mnemonic, add.mnemonic, jump.mnemonic) != ("mov", "add", "jmp"):
            continue
        dst, src = move.operands
        if dst.type != X86_OP_REG or src.type != X86_OP_MEM or src.mem.disp != table:
            continue
        if (src.size, src.mem.scale) != (4, 4) or not src.mem.index or not src.mem.base:
            continue
        if [op.type for op in (*add.operands, *jump.operands)] != [X86_OP_REG] * 3:
            continue
        if not (move.reg_name(dst.reg)[-2:] == add.reg_name(add.operands[0].reg)[-2:]
                and add.operands[1].reg == src.mem.base and jump.operands[0].reg == add.operands[0].reg):
            continue
        uses.append(move.address)
    require(len(uses) == 1, f"Cannot bind switch RVA {table:#x} to a unique dispatch")
    body = image.read(table, table + size)
    targets = struct.unpack(f"<{size // 4}I", body)
    boundaries = {instruction.address for instruction in decoded}
    require(all(target in boundaries for target in targets), f"Switch table {table:#x} leaves code boundaries")
    return {"rva": table, "dispatchLoadRva": uses[0], "entryCount": len(targets),
            "sha256": sha256(body), "targets": targets}


def scope(image, operations, continuations, old_switches):
    functions = {}
    instructions = {}
    edges = []
    switches = []
    for owner in (20, 22, 23, 25):
        operation = operations[owner]
        primary = image.bound_function(operation)
        tables = old_switches.get(operation["oldRva"], ())
        delta = primary[0] - operation["oldRva"]
        code_end = tables[0]["tableRva"] + delta if tables else primary[1]
        decoded = image.decode(primary[0], code_end)
        functions[owner] = [primary]
        for table in tables:
            fact = switch_facts(image, decoded, table["tableRva"] + delta, 64)
            require(tuple(fact["targets"]) == tuple(target + delta for target in table["targets"]),
                    f"Switch targets moved relative to parent {owner}")
            switches.append(fact)
            edges.extend((fact["rva"] + index * 4, target, "switch") for index, target in enumerate(fact["targets"]))
        if owner == 25:
            for evidence in continuations:
                chain = image.bound_function(evidence, primary)
                require(chain[0] == functions[owner][-1][1], "Non-contiguous Single.Invoke CHAININFO extent")
                functions[owner].append(chain)
                decoded.extend(image.decode(chain[0], chain[1]))
        instructions[owner] = {ins.address: ins for ins in decoded}
        edges.extend(edge for ins in decoded if (edge := direct_edge(ins)))
    return functions, instructions, edges, switches


def span_instructions(instructions, begin, end):
    cursor = begin
    result = []
    while cursor < end:
        require(cursor in instructions, f"RVA {cursor:#x} is not a decoded instruction boundary")
        item = instructions[cursor]
        result.append(item)
        cursor += item.size
    require(cursor == end, f"Span end {end:#x} splits an instruction")
    return result


def external_evidence(images, symbols, old, new):
    ranges = []
    for image, target in zip(images, (old, new)):
        require(image.file_offset(target, target + 1, executable=True) is not None,
                f"Direct target {target:#x} is outside executable file-backed code")
        function = image.starts.get(target)
        ranges.append(None if function is None else {
            "runtimeFunction": function,
            "bodySha256": sha256(image.read(function[0], function[1], executable=True)),
        })
    old_names, new_names = symbols[0].get(old, set()), symbols[1].get(new, set())
    identity = "unverified"
    if old_names and old_names == new_names:
        identity = "unique" if len(old_names) == 1 else "shared_signatures"
    return {"oldRva": old, "newRva": new, "oldRuntimeFunction": ranges[0], "newRuntimeFunction": ranges[1],
            "methodSignatures": sorted(old_names & new_names), "metadataIdentity": identity}


def instruction_targets(old_ins, new_ins, map_internal, external):
    result = []
    for before, after in zip(old_ins, new_ins):
        prior, current = direct_edge(before), direct_edge(after)
        if prior:
            require(current and current[2] == prior[2], f"Direct edge differs at {after.address:#x}")
            old_target, new_target = prior[1], current[1]
            expected = map_internal(old_target)
            if expected is not None:
                require(new_target == expected, f"Direct in-scope edge moved unexpectedly at {after.address:#x}")
            else:
                external.add((old_target, new_target))
            result.append({"instructionRva": after.address, "kind": current[2], "oldTargetRva": old_target,
                           "newTargetRva": new_target, "scope": "decoded" if expected is not None else "external"})
        elif kind := flow_kind(after):
            op = after.operands[0]
            require(op.type == X86_OP_MEM and op.mem.base != X86_REG_RIP and not op.mem.index,
                    f"Unexpected indirect operand at {after.address:#x}")
            result.append({"instructionRva": after.address, "kind": kind, "scope": "runtime_indirect",
                           "register": after.reg_name(op.mem.base), "displacement": op.mem.disp,
                           "operandBytes": op.size})
    return result


def inspect(old_path, new_path, operation_path, old_method_path, new_method_path):
    profile = PROFILE_DIR / "FirstInstallProfile.h"
    source_path = PROFILE_DIR / "TweenSourceProfile.h"
    single_path = PROFILE_DIR / "TweenSingleEventPublication.inl"
    old_verifier = SCRIPTS / "verify-first-install-operation-profile.py"
    old_source_reader = SCRIPTS / "inspect-tween-source-profile.py"
    prior = runpy.run_path(str(old_verifier))["verify"](old_path, profile)
    old_static = runpy.run_path(str(old_source_reader))["inspect"](old_path)
    new_proof_data = operation_path.read_bytes()
    new = json.loads(new_proof_data)
    require(new["buildId"] == 27110683 and new["productionAdmissionVerified"] is False,
            "Expected operation evidence for Steam 27110683")
    images = tuple(Image(path.read_bytes()) for path in (old_path, new_path))
    image_hashes = tuple(sha256(image.data) for image in images)
    require(image_hashes == (prior["gameAssembly"]["sha256"], new["gameAssemblySha256"]),
            "Input images differ from the operation evidence")
    symbols = (symbol_index(old_method_path, new["oldMethodDumpSha256"]),
               symbol_index(new_method_path, new["newMethodDumpSha256"]))
    source_table = read_source_table(source_path)
    single_table, old_returns, old_single_target, old_mid_return = read_single_table(single_path)
    old_operations = [row | {"oldRva": row["rva"]} for row in prior["operations"]]
    new_operations = new["operations"]
    require([row["id"] for row in new_operations] == list(range(26))
            and all(old["rva"] == port["oldRva"] for old, port in zip(old_operations, new_operations)),
            "Operation evidence no longer maps the old fixed table")
    require(len(new["singleEventContinuations"]) == 3, "The new Single operation omits CHAININFO rows")
    switches = defaultdict(list)
    for table in old_static["switchTables"]:
        switches[table["parentBeginRva"]].append(table)
    old_scope = scope(images[0], old_operations, prior["operationContinuations"], switches)
    new_scope = scope(images[1], new_operations, new["singleEventContinuations"], switches)
    require([len(x) for x in old_scope[0].values()] == [len(x) for x in new_scope[0].values()],
            "Selected function partition differs between builds")
    mapping = {}
    for owner, instructions in old_scope[1].items():
        delta = new_scope[0][owner][0][0] - old_scope[0][owner][0][0]
        require([rva + delta for rva in instructions] == list(new_scope[1][owner]),
                f"Instruction boundaries moved relative to operation {owner}")
        mapping.update((rva, rva + delta) for rva in instructions)

    spans = []
    for index, ((begin, end, dead, data), facts) in enumerate(zip(source_table, old_static["sites"])):
        require((index, begin, end, dead, sha256(data)) ==
                (facts["id"], facts["beginRva"], facts["endRva"], facts["deadContinuationRva"], facts["sha256"]),
                f"Source table differs from old static verifier at {index}")
        spans.append(("source", index, facts["name"], SOURCE_OWNERS[index], begin, end, dead, sha256(data)))
    for index, ((begin, width), facts) in enumerate(zip(single_table, prior["singleEventSpans"])):
        require((index, begin, width) == (facts["index"], facts["rva"], facts["width"]),
                f"Single table differs from old profile verifier at {index}")
        spans.append(("single", index, SINGLE_NAMES[index], 25, begin, begin + width, 0, facts["bytesSha256"]))

    rows = []
    external = set()
    for family, index, name, owner, begin, end, dead, old_hash in spans:
        new_begin = mapping[begin]
        delta = new_begin - begin
        new_end = end + delta
        old_ins = span_instructions(old_scope[1][owner], begin, end)
        new_ins = span_instructions(new_scope[1][owner], new_begin, new_end)
        require([instruction_shape(x) for x in old_ins] == [instruction_shape(x) for x in new_ins],
                f"Instruction encoding other than direct relative displacement changed for {name}")
        if dead:
            require(mapping.get(dead) == dead + delta, f"Dead continuation is off a mapped boundary for {name}")
        targets = instruction_targets(old_ins, new_ins, mapping.get, external)
        incoming = [edge for edge in new_scope[2] if not new_begin <= edge[0] < new_end
                    and new_begin <= edge[1] < new_end]
        new_data = images[1].read(new_begin, new_end, executable=True)
        new_hash = sha256(new_data)
        rows.append(dict(family=family, id=index, name=name, operationId=owner, oldRva=begin, rva=new_begin,
                         endRva=new_end, width=end - begin, instructionWidths=[ins.size for ins in new_ins],
                         oldSha256=old_hash, sha256=new_hash, sameBytes=old_hash == new_hash,
                         deadContinuationRva=dead + delta if dead else None,
                         targets=targets, incomingEdges=incoming))
    new_single = [row for row in rows if row["family"] == "single"]
    new_returns = [mapping[rva] for rva in old_returns]
    require(new_returns == [new_single[index]["rva"] for index in (2, 4, 6)]
            and all(new_single[index]["endRva"] == new_returns[site] for site, index in enumerate((1, 3, 5))),
            "Single return PCs no longer identify adjacent post spans")
    single_call, = new_single[3]["targets"]
    loop_target = new_single[0]["endRva"]
    require(all(len(new_single[index]["targets"]) == 1
                and new_single[index]["targets"][0]["newTargetRva"] == loop_target for index in (2, 4, 6)),
            "Single post branches do not return to the instruction after the mid span")
    require(single_call["oldTargetRva"] == old_single_target,
            "Old Single direct operation differs from the publisher target")
    mid_offset = old_mid_return - single_table[0][0]
    require(0 < mid_offset < new_single[0]["width"], "Old Single mid return leaves the replay span")
    direct_targets = [external_evidence(images, symbols, *pair) for pair in sorted(external)]
    return {
        "schemaVersion": 1, "kind": "steam-27110683-tween-span-evidence", "buildId": 27110683,
        "oldGameAssemblySha256": image_hashes[0], "newGameAssemblySha256": image_hashes[1],
        "operationEvidenceSha256": sha256(new_proof_data),
        "sourceProfileSha256": sha256(source_path.read_bytes()),
        "singlePublicationSha256": sha256(single_path.read_bytes()),
        "oldVerifierSha256": sha256(old_verifier.read_bytes()),
        "oldSourceReaderSha256": sha256(old_source_reader.read_bytes()),
        "spanCounts": dict(Counter(row["family"] for row in rows)), "spans": rows,
        "singleReturnRvas": new_returns, "singleRuntimeFunctions": new_scope[0][25],
        "singleMidReturnRva": new_single[0]["rva"] + mid_offset,
        "singleLoopContinuationRva": loop_target, "singleDirectTargetRva": single_call["newTargetRva"],
        "switchTables": new_scope[3],
        "externalDirectTargets": direct_targets,
        "gameCodeExecuted": False, "productionAdmissionVerified": False,
        "limitations": [
            "Closes instruction boundaries and direct edges only in the scoped functions and five switch tables.",
            "Indirect operands establish register and slot only. Runtime callees and arbitrary incoming edges remain unproved.",
            "Static evidence for candidate generation. Native publication, replay behavior and OS unwind are untested here.",
        ],
    }


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    for key in ("old-assembly", "new-assembly", "operation-port", "old-script", "new-script"):
        parser.add_argument(f"--{key}", type=Path, required=True)
    parser.add_argument("--output-json", type=Path)
    args = parser.parse_args()
    try:
        output = json.dumps(inspect(args.old_assembly, args.new_assembly, args.operation_port,
                                    args.old_script, args.new_script), indent=2) + "\n"
        if args.output_json:
            with args.output_json.open("x", encoding="utf-8", newline="\n") as handle:
                handle.write(output)
        else:
            print(output, end="")
    except (KeyError, OSError, ValueError, pefile.PEFormatError) as error:
        parser.exit(2, f"{parser.prog}: {error}\n")


if __name__ == "__main__":
    main()

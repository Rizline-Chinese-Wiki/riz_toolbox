"""Exercise the method comparison against small file-backed AMD64 PEs."""

import hashlib
import json
from pathlib import Path
import struct
import subprocess
import sys
import tempfile
import unittest

from compare_il2cpp_methods import Build, compare


SCRIPT = Path(__file__).with_name("compare_il2cpp_methods.py")
BODY = b"\x48\x83\xec\x28\x48\x83\xc4\x28\xc3"
CHANGED = BODY.replace(b"\x28", b"\x38")


def amd64_pe(functions, extra_entries=()):
    # Each input has real PE headers, section data and an exception directory.
    image = bytearray(0x600)
    image[:2] = b"MZ"
    struct.pack_into("<I", image, 0x3C, 0x80)
    struct.pack_into("<4sHHIIIHH", image, 0x80, b"PE\0\0", 0x8664, 2, 0, 0, 0, 240, 0x2022)
    optional = 0x98
    struct.pack_into("<H", image, optional, 0x20B)
    struct.pack_into("<QII", image, optional + 24, 0x180000000, 0x1000, 0x200)
    struct.pack_into("<II", image, optional + 56, 0x3000, 0x200)
    struct.pack_into("<I", image, optional + 108, 16)
    entries = [(start, start + len(body), 0x2080) for start, body in functions] + list(extra_entries)
    struct.pack_into("<II", image, optional + 112 + 24, 0x2000, len(entries) * 12)
    first_section = optional + 240
    for index, (name, rva, offset, flags) in enumerate((
        (b".text", 0x1000, 0x200, 0x60000020),
        (b".pdata", 0x2000, 0x400, 0x40000040),
    )):
        struct.pack_into("<8sIIIIIIHHI", image, first_section + 40 * index,
                         name, 0x100, rva, 0x200, offset, 0, 0, 0, 0, flags)
    for start, body in functions:
        raw = start - 0x1000 + 0x200
        image[raw:raw + len(body)] = body
    for index, entry in enumerate(entries):
        struct.pack_into("<III", image, 0x400 + 12 * index, *entry)
    image[0x480:0x484] = b"\x01\0\0\0"
    return image


def dump_text(*methods):
    return "// Namespace: Example\npublic class Clock : MonoBehaviour\n{\n" + "\n".join(methods) + "\n}\n"


class Il2CppComparisonTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)

    def save(self, name, dump, functions, extra_entries=()):
        case = self.root / name
        case.mkdir()
        dump_path, dll_path = case / "dump.cs", case / "GameAssembly.dll"
        dump_path.write_text(dump, encoding="utf-8")
        dll_path.write_bytes(amd64_pe(functions, extra_entries))
        return dump_path, dll_path

    def rows(self, old, new):
        return compare(Build(*old), Build(*new), ["Example.Clock::Update"])["methods"]

    def test_same_moved_and_changed_body_use_the_exact_runtime_function_bytes(self):
        old = self.save("old", dump_text("System.Void Update(); // RVA: 0x1010"), [(0x1010, BODY)])
        moved = self.save("moved", dump_text("System.Void Update(); // RVA: 0x1040"), [(0x1040, BODY)])
        changed = self.save("changed", dump_text("System.Void Update(); // RVA: 0x1040"), [(0x1040, CHANGED)])
        for new, status, address, body in (
            (old, "same_rva_same_body", "same", "same"),
            (moved, "moved_same_body", "moved", "same"),
            (changed, "changed_body", "moved", "changed"),
        ):
            with self.subTest(status=status):
                row, = self.rows(old, new)
                self.assertEqual((status, address, body), (row["status"], row["rvaComparison"], row["bodyComparison"]))
                old_evidence, = row["old"]
                self.assertEqual(old_evidence["fileOffset"], 0x210)
                self.assertEqual(old_evidence["runtimeFunction"]["endRva"], 0x1010 + len(BODY))
                self.assertEqual(old_evidence["bodySha256"], hashlib.sha256(BODY).hexdigest())

    def test_signature_canonicalizes_primitives_and_ignores_parameter_names(self):
        old = self.save("old", dump_text(
            "System.Single Update(System.Collections.List<System.Int32, System.Boolean> <p0>, System.Single& pos); // RVA: 0x1010",
        ), [(0x1010, BODY)])
        new = self.save("new", dump_text(
            "    // RVA: 0x1040 Offset: 0x240 VA: 0x180001040",
            "    public float Update(System.Collections.List<int, bool> replacement, ref float point) { }",
            "    // RVA: 0x1070 Offset: 0x270 VA: 0x180001070",
            "    public float Update(float point) { }",
        ), [(0x1040, BODY), (0x1070, CHANGED)])
        rows = self.rows(old, new)
        self.assertCountEqual(["moved_same_body", "missing_old"], [row["status"] for row in rows])

    def test_duplicate_signatures_and_shared_addresses_have_distinct_ambiguities(self):
        old = self.save("old", dump_text("System.Void Update(); // RVA: 0x1010"), [(0x1010, BODY)])
        shared = self.save("shared", dump_text("System.Void Update(); // RVA: 0x1040",
                                               "System.Void Pause(); // RVA: 0x1040"), [(0x1040, BODY)])
        duplicate = self.save("duplicate", dump_text("System.Void Update(); // RVA: 0x1040",
                                                     "System.Void Update(); // RVA: 0x1070"),
                              [(0x1040, BODY), (0x1070, BODY)])
        shared_row, = self.rows(old, shared)
        duplicate_row, = self.rows(old, duplicate)
        self.assertEqual(shared_row["status"], "ambiguous_shared_rva")
        self.assertEqual(shared_row["bodyComparison"], "same")
        self.assertEqual(shared_row["new"][0]["aliases"][0]["signature"], "System.Void Example.Clock::Pause()")
        self.assertEqual(duplicate_row["status"], "ambiguous_signature")
        self.assertEqual([item["rva"] for item in duplicate_row["new"]], [0x1040, 0x1070])

    def test_without_an_exact_file_backed_body_the_tool_does_not_guess_extents(self):
        old = self.save("old", dump_text("System.Void Update(); // RVA: 0x1010"), [(0x1010, BODY)])
        cases = (
            (0x1040, None, (), "no_runtime_function"),
            (0x1011, None, (), "interior_of_runtime_function"),
            (0x1010, 0x280, (), "dump_file_offset_mismatch"),
            (0x1010, None, ((0x100F, 0x1011, 0x2080),), "overlapping_runtime_functions"),
            (0x10F0, None, ((0x10F0, 0x1108, 0x2080),), "body_not_in_file_backed_executable_section"),
            (0x2000, None, (), "entry_not_in_file_backed_executable_section"),
        )
        for rva, offset, extra_entries, status in cases:
            with self.subTest(status=status):
                address = f"RVA: {rva:#x}" + (f" Offset: {offset:#x}" if offset else "")
                new = self.save(status, dump_text(f"System.Void Update(); // {address}"),
                                [(0x1010, BODY)], extra_entries)
                row, = self.rows(old, new)
                self.assertEqual(row["status"], "body_evidence_unavailable")
                self.assertEqual(row["new"][0]["bodyStatus"], status)
                self.assertNotIn("bodySha256", row["new"][0])

    def test_old_address_occupants_and_fresh_cli_evidence(self):
        old = self.save("old", dump_text("System.Void Update(); // RVA: 0x1010"), [(0x1010, BODY)])
        new = self.save("new", dump_text("System.Void Update(); // RVA: 0x1040",
                                         "System.Void Pause(); // RVA: 0x1010"),
                        [(0x1010, CHANGED), (0x1040, BODY)])
        output = self.root / "result.json"
        command = [sys.executable, "-B", str(SCRIPT), "--old-dump", str(old[0]),
                   "--old-game-assembly", str(old[1]), "--new-dump", str(new[0]),
                   "--new-game-assembly", str(new[1]), "--method", "Example.Clock::Update",
                   "--output-json", str(output)]
        subprocess.run(command, capture_output=True, check=True)
        evidence = output.read_bytes()
        result = json.loads(evidence)
        self.assertFalse(result["productionAdmissionGranted"])
        self.assertEqual(result["methods"][0]["newDumpSignaturesAtOldRva"], ["System.Void Example.Clock::Pause()"])
        self.assertEqual(result["new"]["assembly"]["sha256"], hashlib.sha256(new[1].read_bytes()).hexdigest())
        self.assertEqual(result["new"]["exceptionDirectory"]["bytes"], 24)
        rerun = subprocess.run(command, capture_output=True, check=False)
        self.assertEqual(rerun.returncode, 2)
        self.assertEqual(output.read_bytes(), evidence)


if __name__ == "__main__":
    unittest.main()

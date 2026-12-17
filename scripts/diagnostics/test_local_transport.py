"""Exercise the Steam LOCAL package selection without a game, launcher or DLL."""
from __future__ import annotations

from copy import deepcopy
import importlib.util
import json
from pathlib import Path
import unittest


SCRIPTS = Path(__file__).resolve().parents[1]
SPEC = importlib.util.spec_from_file_location("transport", SCRIPTS / "verify-engine-transport-production-package.py")
transport = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(transport)


class LocalTransportTests(unittest.TestCase):
    def setUp(self):
        self.build = 27110683
        self.base = dict(schemaVersion=3, packageKind="Runtime", targetSteamBuildId=self.build)
        self.manifest = dict(targetSteamBuildId=self.build, targetGameAssemblySha256=transport.ASSEMBLIES[self.build])

    def test_steam_target_matches_adapter_and_declared_headers(self):
        build, path = transport.transport_target(self.base, self.manifest)
        self.assertEqual(path, "BepInEx/plugins/RizToolbox/profiles/steam-27110683.json")
        profile = SCRIPTS.parent / "src/RizToolbox.Adapter/profiles" / Path(path).name
        self.assertEqual(json.loads(profile.read_bytes())["gameAssemblySha256"], transport.ASSEMBLIES[build])
        layout = SCRIPTS.parent / "native/RizToolbox.JudgeContext/Steam27110683.layout.json"
        self.assertEqual(json.loads(layout.read_bytes())["headers"], transport.STEAM_HEADERS)

    def test_mixed_and_unknown_distributions_are_rejected(self):
        for target in (None, 0, "27110683", 25977441, True, 27110683.0):
            with self.subTest(build=target), self.assertRaises(ValueError):
                transport.transport_target(dict(self.base, targetSteamBuildId=target), self.manifest)
        for field in self.manifest:
            with self.subTest(field=field), self.assertRaises(ValueError):
                transport.transport_target(self.base, {k:v for k,v in self.manifest.items() if k != field})
        with self.assertRaises(ValueError):
            transport.transport_target(self.base, dict(self.manifest, targetGameAssemblySha256=transport.ASSEMBLIES[25977441]))
        with self.assertRaises(ValueError):
            transport.transport_target(dict(self.base, schemaVersion=2), self.manifest)

    def test_historical_roles_cannot_choose_the_current_adapter(self):
        self.assertEqual(transport.transport_target({"schemaVersion": 2}, {})[0], 25977441)
        with self.assertRaises(ValueError):
            transport.transport_target({"schemaVersion": 2}, self.manifest)

    def test_current_helper_requires_local_receipt_and_both_compiled_headers(self):
        root = "native/RizToolbox.JudgeContext/"
        sources = {root + name: (SCRIPTS.parent / root / name).read_bytes()
                   for name in ("FirstInstallProfile.h", "TweenSourceProfile.h", "Steam27110683.layout.json")}
        receipt = dict(self.manifest, profileSource="local-image", generatedProfile=[{}, {}])
        dummy = {"generatedHeaders": {name: "" for name in transport.STEAM_HEADERS}}
        for invalid in (dict(receipt, profileSource="declared"), dict(receipt, targetSteamBuildId=25977441)):
            with self.assertRaisesRegex(ValueError, "local Steam image"):
                transport.operation_profiles(self.build, invalid, sources, dummy)
        with self.assertRaisesRegex(ValueError, "incomplete"):
            transport.operation_profiles(self.build, receipt, sources, {"generatedHeaders": {}})
        with self.assertRaisesRegex(ValueError, "Generated header differs"):
            transport.operation_profiles(self.build, receipt, sources, dummy)

    def test_both_release_suites_bind_the_exact_packaged_dlls(self):
        child = dict(configuration="Release", transportProfileSha256="p", coordinatorChecks=1,
                     receiverChecks=1, audioChecks=1, transportChecks=1,
                     inputs=[dict(path=r"D:\checked\RizToolbox.JudgeContext.dll", sha256="h")], artifacts=[])
        runtime = dict(generatedSource=dict(sha256="p"), files=[])
        for i, stem in enumerate(("Sdk", "Core", "Runtime", "Adapter"), 1):
            name = f"RizToolbox.{stem}.dll"
            identity = dict(sha256=str(i), bytes=i)
            runtime["files"].append(dict(path="release/" + name, **identity))
            for project in ("Runtime", "AudioContent"):
                child["artifacts"].append(dict(path=rf"D:\checked\checks\{project}\bin\{name}", **identity))
        transport.validate_tested_release(child, runtime, "h")
        for key, value in (("configuration", "Debug"), ("transportProfileSha256", "old"), ("transportChecks", 0),
                           ("inputs", []), ("artifacts", child["artifacts"][:-1]),
                           ("artifacts", child["artifacts"] + child["artifacts"][:1])):
            with self.subTest(key=key), self.assertRaises(ValueError):
                transport.validate_tested_release(dict(child, **{key: value}), runtime, "h")
        for index in range(len(child["artifacts"])):
            other = deepcopy(child)
            other["artifacts"][index]["sha256"] = "another build"
            with self.subTest(index=index), self.assertRaises(ValueError):
                transport.validate_tested_release(other, runtime, "h")


if __name__ == "__main__":
    unittest.main()

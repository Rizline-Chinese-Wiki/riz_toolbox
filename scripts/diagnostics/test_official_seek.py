"""Exercise the official Seek sender and its offline verifier without a game."""

from datetime import datetime, timezone
import json
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import time
import unittest


HERE = Path(__file__).resolve().parent
EXAMPLE = HERE / "examples" / "synthetic-complete"
PROBE = "probe.r14.official-control"
RUN = "b" * 32
SESSION = "a" * 32
CHART = "chart.PastelLines.RekuMochizuki.0.EZ"
SAMPLE = f"[{PROBE}] N2StockPlayback SAMPLE "


class OfficialSeekProofTests(unittest.TestCase):
    def setUp(self):
        temporary = tempfile.TemporaryDirectory()
        self.addCleanup(temporary.cleanup)
        fixture = Path(temporary.name)
        shutil.copytree(EXAMPLE, fixture, dirs_exist_ok=True)
        self.host = fixture / "host"
        self.events = self.host / "events-000001.jsonl"
        self.before = fixture / "watch-output" / "3-before-seek.json"
        self.receipt = fixture / "watch-output" / "3-seek.log"

    def verify(self, code):
        result = subprocess.run([sys.executable, "-B", str(HERE / "verify_official_seek.py"),
                                 "--events", str(self.host), "--before", str(self.before), "--receipt", str(self.receipt),
                                 "--run", RUN, "--chart", CHART, "--game-seconds", "100"],
                                capture_output=True, text=True, timeout=12)
        self.assertEqual(result.returncode, code, result.stdout + result.stderr)
        return json.loads(result.stdout)

    def update_paused_sample(self, **fields):
        rows = [json.loads(line) for line in self.events.read_text(encoding="utf-8-sig").splitlines()]
        row = next(row for row in rows if row["sequence"] == 7 and row["message"].startswith(SAMPLE))
        sample = json.loads(row["message"][len(SAMPLE):])
        row["message"] = SAMPLE + json.dumps(sample | fields)
        self.events.write_text("".join(json.dumps(row) + "\n" for row in rows), encoding="utf-8")

    def test_requires_actual_paused_source_and_progress(self):
        result = self.verify(0)
        self.assertEqual(result["status"], "verified")
        sample, = result["pausedSeekReadbacks"]
        self.assertEqual((sample["progressSeconds"], sample["mediaSeconds"]), (99.999999, 99.957999))
        self.update_paused_sample(mediaSeconds=None)
        self.assertIn("No same-run paused Seek sample", self.verify(2)["missing"][0])

    def test_outdated_wrong_run_or_generation_is_not_a_readback(self):
        for changes in ({"clockGeneration": 3}, {"runId": "e" * 32}, {"progressSeconds": None}):
            with self.subTest(changes=changes):
                shutil.copyfile(EXAMPLE / "host" / self.events.name, self.events)
                self.update_paused_sample(**changes)
                self.assertFalse(self.verify(2)["pausedSeekReadbacks"])

    def test_wrong_media_cannot_be_replaced_by_receipt_confirmation(self):
        self.update_paused_sample(mediaSeconds=98.5)
        result = self.verify(2)
        self.assertTrue(result["step"]["sdkSuccess"])
        self.assertTrue(any("offset" in reason for reason in result["missing"]))

    def test_missing_receipt_leaves_control_outcome_unverified(self):
        self.receipt.unlink()
        self.assertTrue(self.verify(2)["missing"])


@unittest.skipUnless(shutil.which("pwsh"), "PowerShell is unavailable")
class OfficialSeekSenderTests(unittest.TestCase):
    def setUp(self):
        temporary = tempfile.TemporaryDirectory()
        self.addCleanup(temporary.cleanup)
        self.root = Path(temporary.name)
        self.storage = self.root / "BepInEx" / "RizToolbox" / "plugin-storage" / "storage"
        self.mailbox = self.storage / f"plugin-{PROBE}" / "data" / "runtime-module-proof"
        self.mailbox.mkdir(parents=True)
        self.status = json.loads((EXAMPLE / "watch-output" / "3-before-seek.json").read_text(encoding="utf-8-sig"))
        self.status["updatedUtc"] = datetime.now(timezone.utc).isoformat()
        (self.mailbox / "control-status.json").write_text(json.dumps(self.status), encoding="utf-8")
        self.request = self.mailbox / "control-request.json"

    def command(self, run=RUN, wait=5):
        return ["pwsh", "-NoProfile", "-File", str(HERE.parent / "Send-ProbeControl.ps1"),
                "-GameDirectory", str(self.root), "-ProbeId", PROBE, "-ExpectedProbeSessionId", SESSION,
                "-ExpectedRunId", run, "-ExpectedGeneration", "2", "-Action", "seek", "-Value", "100", "-WaitSeconds", str(wait)]

    def test_stock_sender_writes_one_bound_request_and_returns_its_receipt(self):
        before = self.root / "status-before.json"
        with subprocess.Popen(self.command() + ["-BeforeStatusPath", str(before)], stdout=subprocess.PIPE,
                              stderr=subprocess.PIPE, text=True) as process:
            try:
                deadline = time.monotonic() + 7
                while not self.request.exists() and process.poll() is None and time.monotonic() < deadline:
                    time.sleep(.025)
                self.assertTrue(self.request.exists(), process.poll())
                request = json.loads(self.request.read_text(encoding="utf-8"))
                self.assertEqual((request["sessionId"], request["expectedRunId"], request["expectedGeneration"], request["unit"]),
                                 (SESSION, RUN, 2, "game-seconds"))
                self.assertEqual(json.loads(before.read_text(encoding="utf-8")), self.status)
                receipt = {"schemaVersion": 1, "sessionId": SESSION, "nonce": request["nonce"], "completedUtc": self.status["updatedUtc"],
                           "action": "seek", "stage": "execute", "result": {"success": True}}
                temporary = self.mailbox / "reply.tmp"
                temporary.write_text(json.dumps(receipt), encoding="utf-8")
                temporary.replace(self.mailbox / "control-result.json")
                stdout, stderr = process.communicate(timeout=7)
                self.assertEqual(process.returncode, 0, stderr)
                self.assertEqual(json.loads(stdout), receipt)
                self.assertFalse((self.storage / "plugin-example.panel").exists())
            finally:
                if process.poll() is None:
                    process.kill()

    def test_wrong_run_does_not_publish(self):
        result = subprocess.run(self.command(run="e" * 32), capture_output=True, text=True, timeout=8)
        self.assertNotEqual(result.returncode, 0)
        self.assertIn("differs from the requested target", result.stderr)
        self.assertFalse(self.request.exists())

    def test_timeout_keeps_the_original_nonce_and_bounded_expiry(self):
        result = subprocess.run(self.command(wait=1), capture_output=True, text=True, timeout=8)
        self.assertNotEqual(result.returncode, 0)
        request = json.loads(self.request.read_text(encoding="utf-8"))
        self.assertIn(f"nonce={request['nonce']}", result.stderr)
        self.assertIn("Outcome unknown", result.stderr)
        self.assertLessEqual(datetime.fromisoformat(request["expiresUtc"]), datetime.now(timezone.utc))
        self.assertFalse(list(self.mailbox.glob("*.tmp")))


if __name__ == "__main__":
    unittest.main()

"""Exercise the official Seek sender and its offline verifier without a game."""

from datetime import datetime, timezone
import hashlib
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
MAILBOX = f"[{PROBE}] N2StockPlayback MAILBOX RESULT "
PUBLICATION = f"[{PROBE}] N2StockPlayback MAILBOX RECEIPT "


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
        self.request = fixture / "seek-wire.json"

    def verify(self, code, request=False):
        command = [sys.executable, "-B", str(HERE / "verify_official_seek.py"),
                   "--events", str(self.host), "--before", str(self.before), "--receipt", str(self.receipt),
                   "--run", RUN, "--chart", CHART, "--game-seconds", "100"]
        if request:
            command += ["--request", str(self.request)]
        result = subprocess.run(command, capture_output=True, text=True, timeout=12)
        self.assertEqual(result.returncode, code, result.stdout + result.stderr)
        return json.loads(result.stdout)

    def write_request(self, **changed):
        receipt = json.loads(self.receipt.read_text(encoding="utf-8-sig"))
        request = {"schemaVersion": 1, "sessionId": SESSION, "nonce": receipt["nonce"], "action": "seek",
                   "expectedRunId": RUN, "expectedGeneration": 2, "value": 100, "unit": "game-seconds",
                   "expiresUtc": "2026-01-01T00:01:05.600000+00:00"}
        self.request.write_text(json.dumps(request | changed), encoding="utf-8")

    def write_refusal(self, *, stage="execute", host_stage=None, message="Renderer ownership is contradictory.", code=28):
        receipt = json.loads(self.receipt.read_text(encoding="utf-8-sig"))
        error = {"code": code, "message": message, "capabilityId": "riz.gameplay.controls",
                 "targetId": "gameplay.controller/2/Seek", "retryable": False}
        receipt.update(stage=stage, result={"success": False, "error": error, "value": None})
        self.receipt.write_text(json.dumps(receipt), encoding="utf-8")
        rows = [json.loads(line) for line in self.events.read_text(encoding="utf-8-sig").splitlines()]
        row = next(row for row in rows if row["sequence"] == 6 and row["message"].startswith(MAILBOX))
        event = json.loads(row["message"][len(MAILBOX):])
        event.update(stage=host_stage or stage, result={"Success": False, "Value": None, "Error": {
            key[:1].upper() + key[1:]: value for key, value in error.items()
        }})
        row["message"] = MAILBOX + json.dumps(event)
        self.events.write_text("".join(json.dumps(item) + "\n" for item in rows), encoding="utf-8")

    def update_paused_sample(self, **fields):
        rows = [json.loads(line) for line in self.events.read_text(encoding="utf-8-sig").splitlines()]
        row = next(row for row in rows if row["sequence"] == 7 and row["message"].startswith(SAMPLE))
        sample = json.loads(row["message"][len(SAMPLE):])
        row["message"] = SAMPLE + json.dumps(sample | fields)
        self.events.write_text("".join(json.dumps(row) + "\n" for row in rows), encoding="utf-8")

    def cache_publication(self, *, companion=False, replay=False, **changes):
        rows = [json.loads(line) for line in self.events.read_text(encoding="utf-8-sig").splitlines()]
        index = next(i for i, row in enumerate(rows) if row["sequence"] == 6)
        full = rows[index]
        event = json.loads(full["message"][len(MAILBOX):])
        marker = {"schemaVersion": 1, "SessionId": SESSION, "nonce": event["nonce"], "includesFullResult": companion,
                  "requestSha256": hashlib.sha256(self.request.read_bytes()).hexdigest().upper(),
                  "receiptSha256": hashlib.sha256(self.receipt.read_bytes()).hexdigest().upper()}
        row = full | {"message": PUBLICATION + json.dumps(marker | changes)}
        rows[index:index + 1] = [row] + ([full] if companion else [])
        if replay:
            rows.append(row.copy())
        for sequence, item in enumerate(rows, 1):
            item["sequence"] = sequence
        self.events.write_text("".join(json.dumps(item) + "\n" for item in rows), encoding="utf-8")

    def test_requires_actual_paused_source_and_progress(self):
        result = self.verify(0)
        self.assertEqual(result["status"], "verified")
        sample, = result["pausedSeekReadbacks"]
        self.assertEqual((sample["progressSeconds"], sample["mediaSeconds"]), (99.999999, 99.957999))
        self.write_request()
        self.assertEqual(self.verify(0, request=True)["status"], "verified")
        self.update_paused_sample(mediaSeconds=None)
        self.assertIn("No same-run paused Seek sample", self.verify(2, request=True)["missing"][0])

    def test_bound_sdk_refusal_preserves_numeric_code_without_claiming_readback(self):
        self.write_refusal()
        self.assertEqual(self.verify(2)["status"], "partial")
        self.write_request()
        result = self.verify(2, request=True)
        self.assertEqual(result["status"], "refused")
        self.assertEqual(result["step"]["status"], "refused")
        self.assertEqual(result["refusal"], {"stage": "execute", "code": 28, "message": "Renderer ownership is contradictory."})
        self.assertFalse(result["step"]["sdkSuccess"])
        self.assertEqual((result["missing"], result["pausedSeekReadbacks"]), ([], []))

    def test_refusal_requires_exact_request_nonce_target_and_generation(self):
        self.write_refusal()
        for changed in ({"nonce": "0" * 32}, {"value": 101}, {"unit": "chart-coordinates"},
                        {"expectedRunId": "e" * 32}, {"expectedGeneration": 3}, {"sessionId": "d" * 32}):
            with self.subTest(changed=changed):
                self.write_request(**changed)
                self.assertEqual(self.verify(2, request=True)["status"], "partial")

    def test_refusal_requires_same_host_mailbox_stage_and_structured_sdk_error(self):
        self.write_request()
        for changed in ({"host_stage": "validation"}, {"stage": "exception"}, {"code": "28"},
                        {"message": "Control failed; partial side effects are unknown. fixture"}):
            with self.subTest(changed=changed):
                self.write_refusal(**changed)
                self.assertEqual(self.verify(2, request=True)["status"], "partial")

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

    def test_short_hash_and_full_result_are_one_command_with_independent_readback(self):
        self.write_request()
        self.cache_publication(companion=True)
        self.assertEqual(self.verify(2)["status"], "partial")
        result = self.verify(0, request=True)
        self.assertEqual(result["status"], "verified")
        self.assertEqual(len(result["pausedSeekReadbacks"]), 1)

    def test_long_refusal_can_use_only_the_receipt_marker(self):
        self.write_refusal(message="Long SDK refusal: " + "z" * 1780)
        self.write_request()
        self.cache_publication()
        result = self.verify(2, request=True)
        self.assertEqual((result["status"], result["refusal"]["code"]), ("refused", 28))
        self.assertEqual(result["pausedSeekReadbacks"], [])

    def test_equivalent_json_with_different_request_or_receipt_bytes_is_not_the_archive(self):
        self.write_request()
        self.cache_publication(companion=True)
        for path in (self.request, self.receipt):
            raw = path.read_bytes()
            with self.subTest(path=path):
                path.write_bytes(raw + b"\n")
                self.assertIn("archived request or receipt bytes", self.verify(2, request=True)["missing"][0])
                path.write_bytes(raw)

    def test_conflicting_full_result_cannot_be_ignored(self):
        self.write_refusal()
        self.write_request()
        self.cache_publication(companion=True)
        self.assertEqual(self.verify(2, request=True)["status"], "refused")
        rows = [json.loads(line) for line in self.events.read_text(encoding="utf-8").splitlines()]
        full = next(row for row in rows if row["sequence"] == 7)
        event = json.loads(full["message"][len(MAILBOX):])
        result = event["result"]
        changed_message = result | {"Error": result["Error"] | {"Message": "A conflicting host message."}}
        for changes in ({"stage": "validation"}, {"nonce": "e" * 32}, {"result": changed_message}):
            with self.subTest(changes=changes):
                full["message"] = MAILBOX + json.dumps(event | changes)
                self.events.write_text("".join(json.dumps(row) + "\n" for row in rows), encoding="utf-8")
                self.assertEqual(self.verify(2, request=True)["status"], "partial")

    def test_wrong_marker_identity_cannot_downgrade_to_a_companion_full_result(self):
        self.write_request()
        self.cache_publication(companion=True, nonce="e" * 32)
        self.assertIn("disagrees with the full result nonce", self.verify(2, request=True)["missing"][0])

    def test_marker_replay_cannot_verify_a_second_publication(self):
        self.write_request()
        self.cache_publication(replay=True)
        self.assertIn("Multiple host receipt markers", self.verify(2, request=True)["missing"][0])

    def test_truncated_legacy_result_or_marker_remains_partial(self):
        self.write_request()
        for marker in (False, True):
            with self.subTest(marker=marker):
                shutil.copyfile(EXAMPLE / "host" / self.events.name, self.events)
                if marker:
                    self.cache_publication()
                rows = [json.loads(line) for line in self.events.read_text(encoding="utf-8").splitlines()]
                rows[5]["message"] = rows[5]["message"][:-5]
                self.events.write_text("".join(json.dumps(row) + "\n" for row in rows), encoding="utf-8")
                self.assertIn("not complete JSON", self.verify(2, request=True)["missing"][0])


@unittest.skipUnless(shutil.which("pwsh"), "PowerShell is unavailable")
class OfficialControlSenderTests(unittest.TestCase):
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
                "-ExpectedRunId", run, "-ExpectedGeneration", "2", "-Action", "retry", "-WaitSeconds", str(wait)]

    def test_stock_sender_writes_one_bound_request_and_returns_its_receipt(self):
        before = self.root / "status-before.json"
        saved = self.root / "request-wire.json"
        receipt_archive = self.root / "receipt-wire.json"
        with subprocess.Popen(self.command() + ["-BeforeStatusPath", str(before), "-RequestPath", str(saved),
                                                "-ReceiptPath", str(receipt_archive)], stdout=subprocess.PIPE,
                              stderr=subprocess.PIPE, text=True) as process:
            try:
                deadline = time.monotonic() + 7
                while not self.request.exists() and process.poll() is None and time.monotonic() < deadline:
                    time.sleep(.025)
                self.assertTrue(self.request.exists(), process.poll())
                self.assertEqual(saved.read_bytes(), self.request.read_bytes())
                request = json.loads(self.request.read_text(encoding="utf-8"))
                self.assertEqual((request["sessionId"], request["expectedRunId"], request["expectedGeneration"], request["action"]),
                                 (SESSION, RUN, 2, "retry"))
                self.assertNotIn("unit", request)
                self.assertNotIn("value", request)
                self.assertEqual(json.loads(before.read_text(encoding="utf-8")), self.status)
                receipt = {"schemaVersion": 1, "sessionId": SESSION, "nonce": request["nonce"], "completedUtc": self.status["updatedUtc"],
                           "action": "retry", "stage": "execute", "result": {"success": True}}
                temporary = self.mailbox / "reply.tmp"
                raw = (json.dumps(receipt, indent=2).replace("\n", "\r\n") + "\r\n").encode("utf-8")
                temporary.write_bytes(raw)
                temporary.replace(self.mailbox / "control-result.json")
                stdout, stderr = process.communicate(timeout=7)
                self.assertEqual(process.returncode, 0, stderr)
                self.assertEqual(json.loads(stdout), receipt)
                self.assertEqual(receipt_archive.read_bytes(), raw)
                self.assertFalse((self.storage / "plugin-example.panel").exists())
            finally:
                if process.poll() is None:
                    process.kill()

    def test_position_requests_never_restart_the_chart(self):
        for action in ("seek", "retry"):
            with self.subTest(action=action):
                command = self.command(wait=1)
                command[command.index("-Action") + 1] = action
                result = subprocess.run(command + ["-Value", "0"], capture_output=True, text=True, timeout=8)
                self.assertNotEqual(result.returncode, 0)
                self.assertFalse(self.request.exists())

    def test_wrong_run_does_not_publish(self):
        result = subprocess.run(self.command(run="e" * 32), capture_output=True, text=True, timeout=8)
        self.assertNotEqual(result.returncode, 0)
        self.assertIn("differs from the requested target", result.stderr)
        self.assertFalse(self.request.exists())

    def test_request_archive_cannot_replace_existing_evidence_or_enter_mailbox(self):
        saved = self.root / "request-wire.json"
        saved.write_bytes(b"earlier evidence")
        for path in (saved, self.request):
            with self.subTest(path=path):
                result = subprocess.run(self.command() + ["-RequestPath", str(path)], capture_output=True, text=True, timeout=8)
                self.assertNotEqual(result.returncode, 0)
                self.assertFalse(self.request.exists())
                self.assertEqual(saved.read_bytes(), b"earlier evidence")

    def test_timeout_keeps_the_original_nonce_and_bounded_expiry(self):
        result = subprocess.run(self.command(wait=1), capture_output=True, text=True, timeout=8)
        self.assertNotEqual(result.returncode, 0)
        request = json.loads(self.request.read_text(encoding="utf-8"))
        self.assertIn(f"nonce={request['nonce']}", result.stderr)
        self.assertIn("Outcome unknown", result.stderr)
        self.assertLessEqual(datetime.fromisoformat(request["expiresUtc"]), datetime.now(timezone.utc))
        self.assertFalse(list(self.mailbox.glob("*.tmp")))

    def test_receipt_archive_collision_refuses_before_sending_any_request(self):
        existing = self.root / "previous.json"
        existing.write_bytes(b"previous receipt")
        for other in ([str(existing)], [str(self.request)], [str(self.root / "missing" / "receipt.json")]):
            with self.subTest(other=other):
                result = subprocess.run(self.command() + ["-ReceiptPath"] + other, capture_output=True, text=True, timeout=8)
                self.assertNotEqual(result.returncode, 0)
                self.assertFalse(self.request.exists())
                self.assertEqual(existing.read_bytes(), b"previous receipt")


if __name__ == "__main__":
    unittest.main()

import json
from datetime import datetime, timedelta, timezone
from pathlib import Path
import subprocess
import sys
import tempfile
import time
import unittest
from unittest import mock

import official_play


class OfficialPlayCliTests(unittest.TestCase):
    def setUp(self):
        self.root = tempfile.TemporaryDirectory()
        self.addCleanup(self.root.cleanup)
        self.folder = Path(self.root.name) / "config" / ("plugin-" + official_play.PROBE)
        self.folder.mkdir(parents=True)
        self.status = dict(Schema=1, Activation="probe-activation", Session="actual-session", Scene="MainMenu", Stage="idle")
        self.publish_status()

    def publish_status(self, **fields):
        self.status.update(fields, UpdatedAt=datetime.now(timezone.utc).isoformat())
        temp = self.folder / ".test-status-new"
        temp.write_text(json.dumps(self.status), encoding="utf-8")
        until = time.monotonic() + 1
        while True:
            try:
                temp.replace(self.folder / "config-status.json")
                return
            except OSError as error:
                if getattr(error, "winerror", None) != 32 or time.monotonic() >= until:
                    raise
                time.sleep(0.02)

    def test_one_publication_across_transient_windows_rename_denials(self):
        request = dict(Nonce="abc", ChartId="chart.Test.EZ")
        replace = official_play.os.replace
        failures = [5, 32]
        def rename(source, target):
            if failures:
                error = PermissionError("reader holds a handle")
                error.winerror = failures.pop()
                raise error
            return replace(source, target)
        with mock.patch.object(official_play.os, "replace", side_effect=rename) as call:
            official_play.write_request(self.folder, request)
        self.assertEqual(3, call.call_count)
        self.assertEqual(1, len({item.args for item in call.call_args_list}))
        self.assertEqual(request, json.loads((self.folder / "config-request.json").read_text()))
        self.assertFalse((self.folder / ".request-abc.tmp").exists())

    def test_cli_preserves_unowned_temp_and_stops_at_timeout(self):
        temporary = self.folder / ".request-abc.tmp"
        temporary.write_text("occupied")
        with self.assertRaises(FileExistsError):
            official_play.write_request(self.folder, dict(Nonce="abc"))
        self.assertEqual("occupied", temporary.read_text())
        error = PermissionError("blocked")
        error.winerror = 5
        with mock.patch.object(official_play.os, "replace", side_effect=error) as call, \
                mock.patch.object(official_play.time, "monotonic", side_effect=[2, 3.1]):
            with self.assertRaises(PermissionError):
                official_play.write_request(self.folder, dict(Nonce="xyz"))
        self.assertEqual(1, call.call_count)
        self.assertFalse((self.folder / ".request-xyz.tmp").exists())
        self.assertFalse((self.folder / "config-request.json").exists())

    def test_transient_host_status_sharing_violation(self):
        self.publish_controls()
        root = Path(self.root.name)
        with mock.patch.object(official_play, "require_control_heartbeat",
                               side_effect=[PermissionError(13, "being replaced"), None]) as read:
            self.assertEqual(self.status, official_play.wait_for_status(root, 2, True))
            self.assertEqual(read.call_count, 2)
        with mock.patch.object(official_play, "require_control_heartbeat", side_effect=PermissionError(13, "denied")):
            with self.assertRaises(PermissionError):
                official_play.wait_for_status(root, 0, True)
        self.assertFalse((self.folder / "config-request.json").exists())

    def publish_controls(self, *, enabled=True, active=True, started_seconds=-60, heartbeat_seconds=0):
        root = Path(self.root.name)
        now = datetime.now(timezone.utc)
        host = dict(stopped=False, plugins=[dict(Id=official_play.CONTROL_PROBE, State=2 if enabled else 0,
                                                DesiredEnabled=enabled)],
                    diagnostics=dict(StartedAt=(now + timedelta(seconds=started_seconds)).isoformat()))
        (root / "status.json").write_text(json.dumps(host), encoding="utf-8")
        folder = root / "plugin-storage" / "storage" / ("plugin-" + official_play.CONTROL_PROBE) / "data" / "runtime-module-proof"
        folder.mkdir(parents=True, exist_ok=True)
        control = dict(schemaVersion=1, active=active, sessionId="a" * 32,
                       updatedUtc=(now + timedelta(seconds=heartbeat_seconds)).isoformat())
        (folder / "control-status.json").write_text(json.dumps(control), encoding="utf-8")

    def test_cli_reports_only_its_own_observed_start(self):
        self.publish_status(Scene="GameStart", CurrentChartId=None)
        self.publish_controls()
        chart = "chart.PastelLines.RekuMochizuki.0.EZ"
        with subprocess.Popen([sys.executable, official_play.__file__, self.root.name, chart, "--require-controls", "--timeout", "4"],
                              stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True) as process:
            try:
                until = time.monotonic() + 3
                request = self.folder / "config-request.json"
                while not request.exists() and time.monotonic() < until:
                    time.sleep(0.02)
                body = json.loads(request.read_text(encoding="utf-8"))
                self.assertEqual((body["Activation"], body["Session"], body["ChartId"]), ("probe-activation", "actual-session", chart))
                self.publish_status(Nonce="not-its-command", Stage="started", ChartId=chart, RunId="foreign")
                time.sleep(0.25)
                self.assertIsNone(process.poll())
                self.publish_status(Nonce=body["Nonce"], Stage="started", ChartId=chart, RunId="real-run")
                output, errors = process.communicate(timeout=4)
                self.assertEqual(process.returncode, 0, errors)
                self.assertEqual(json.loads(output)["RunId"], "real-run")
            finally:
                if process.poll() is None:
                    process.kill()

    def test_wait_ready_skips_a_stale_status_without_submitting(self):
        self.publish_status()
        path = self.folder / "config-status.json"
        stale = dict(self.status, UpdatedAt="2020-01-01T00:00:00+00:00")
        path.write_text(json.dumps(stale), encoding="utf-8")
        with subprocess.Popen([sys.executable, official_play.__file__, self.root.name, "--wait-ready", "3"],
                              stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True) as process:
            try:
                time.sleep(.3)
                self.assertIsNone(process.poll())
                self.publish_status(Activation="fresh-activation")
                output, errors = process.communicate(timeout=4)
                self.assertEqual(process.returncode, 0, errors)
                self.assertEqual(json.loads(output)["Activation"], "fresh-activation")
                self.assertFalse((self.folder / "config-request.json").exists())
            finally:
                if process.poll() is None:
                    process.kill()

    def test_cli_read_status_does_not_submit(self):
        result = subprocess.run([sys.executable, official_play.__file__, self.root.name], capture_output=True, text=True, check=True)
        self.assertEqual(json.loads(result.stdout)["Activation"], "probe-activation")
        self.assertFalse((self.folder / "config-request.json").exists())

    def test_required_controls_prevent_play_with_missing_or_stale_probe(self):
        for fields in (None, dict(enabled=False), dict(active=False), dict(heartbeat_seconds=-25),
                       dict(started_seconds=-1, heartbeat_seconds=-3)):
            with self.subTest(fields=fields):
                if fields is not None:
                    self.publish_controls(**fields)
                self.publish_status()
                result = subprocess.run([sys.executable, official_play.__file__, self.root.name, "chart.Test.Artist.0.EZ",
                                         "--require-controls"], capture_output=True, text=True)
                self.assertEqual(result.returncode, 2, result.stderr)
                self.assertFalse((self.folder / "config-request.json").exists())

    def test_cli_reports_unknown_scene_and_does_not_submit(self):
        self.publish_status(Scene="AccountConsent", CurrentChartId=None)
        result = subprocess.run([sys.executable, official_play.__file__, self.root.name, "chart.Test.Artist.0.EZ"],
                                capture_output=True, text=True)
        self.assertEqual(result.returncode, 2)
        self.assertIn("Observed scene 'AccountConsent'", result.stderr)
        self.assertFalse((self.folder / "config-request.json").exists())


if __name__ == "__main__":
    unittest.main()

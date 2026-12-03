import json
from datetime import datetime, timezone
from pathlib import Path
import subprocess
import sys
import tempfile
import time
import unittest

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

    def test_cli_reports_only_its_own_observed_start(self):
        self.publish_status(Scene="GameStart", CurrentChartId=None)
        chart = "chart.PastelLines.RekuMochizuki.0.EZ"
        with subprocess.Popen([sys.executable, official_play.__file__, self.root.name, chart, "--timeout", "4"],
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

    def test_cli_reports_unknown_scene_and_does_not_submit(self):
        self.publish_status(Scene="AccountConsent", CurrentChartId=None)
        result = subprocess.run([sys.executable, official_play.__file__, self.root.name, "chart.Test.Artist.0.EZ"],
                                capture_output=True, text=True)
        self.assertEqual(result.returncode, 2)
        self.assertIn("Observed scene 'AccountConsent'", result.stderr)
        self.assertFalse((self.folder / "config-request.json").exists())


if __name__ == "__main__":
    unittest.main()

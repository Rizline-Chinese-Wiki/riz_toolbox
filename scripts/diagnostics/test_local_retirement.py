import io
import json
import tempfile
import unittest
from contextlib import redirect_stdout
from pathlib import Path

from check_local_retirement import PREFIX, check, main
from official_resume import MissingEvidence


def calls(generation, total):
    return dict(localSessionId="private-local", runGeneration=generation, stage="retired",
                trackerCalls=total, nodeCalls=total, execute=total - 4, release=1, detach=1,
                trackerOutstanding=0, nodeOutstanding=0, trackerUntracked=0, nodeUntracked=0,
                trackerUnknown=False, nodeUnknown=False)


class RetirementTests(unittest.TestCase):
    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.events = Path(folder.name)
        (self.events / "session.json").write_text('{"sessionId":"private-host"}', encoding="utf-8")
        results = [dict(localSessionId="private-local", RunGeneration=g, ChartId="private-chart", Score=123456)
                   for g in (4, 5)]
        self.catalog = dict(session="private-host", launched=True, retired=True, protection=True,
                            returnedTo="LevelList", originalResultCalls=0, officialScores={"unchanged": True},
                            resultAction="RetryAndReturn", attempts=[dict(result=r) for r in results], result=results[-1])
        self.first, self.last = calls(4, 2048), calls(5, 2049)

    def write(self, *receipts, **fields):
        rows = [dict(schemaVersion=1, sessionId="private-host", sequence=i, eventCode="log",
                     message=PREFIX + json.dumps(r)) for i, r in enumerate(receipts, 1)]
        if rows:
            rows[-1].update(fields)
        (self.events / "events-1.jsonl").write_text("".join(json.dumps(r) + "\n" for r in rows), encoding="utf-8")

    def test_specific_generation_and_private_output(self):
        self.write(self.first, self.last)
        path = self.events / "catalog.json"
        path.write_text(json.dumps(self.catalog), encoding="utf-8")
        for generation, code in (("5", 0), ("4", 1), ("6", 1)):
            out = io.StringIO()
            with redirect_stdout(out):
                self.assertEqual(main(["--catalog", str(path), "--events", str(self.events),
                                       "--over-generation", generation]), code)
            text = out.getvalue()
            self.assertEqual(len(text.splitlines()), 1)
            self.assertNotIn(self.events.name, text)
            self.assertNotRegex(text, "private-|123456|Score|sessionId")
            if not code:
                self.assertEqual([r["over2048"] for r in json.loads(text)["retired"]], [False, True])

    def test_one_return_and_no_summing(self):
        self.catalog.update(resultAction="Return", attempts=self.catalog["attempts"][1:])
        for n in (1025, 2048):
            self.write(calls(5, n))
            self.assertFalse(check(self.catalog, self.events)["retired"][0]["over2048"])
            with self.assertRaises(MissingEvidence):
                check(self.catalog, self.events, 5)

    def test_pause_retry_has_its_own_retirement(self):
        self.catalog["result"]["RunGeneration"] = 6
        self.catalog["pauseRetry"] = dict(handoff=dict(localSessionId="private-local", RunGeneration=5))
        self.write(self.first, self.last, calls(6, 700))
        result = check(self.catalog, self.events, 5)
        self.assertEqual([r["runGeneration"] for r in result["retired"]], [4, 5, 6])
        self.write(self.first, calls(6, 700))
        with self.assertRaises(MissingEvidence):
            check(self.catalog, self.events)

    def test_unverified_return_is_not_evidence(self):
        self.write(self.first, self.last)
        for change in (dict(retired=False), dict(originalResultCalls=1), dict(originalResultCalls=False),
                       dict(officialScores={"unchanged": False}), dict(returnedTo="Menu"), dict(protection=False)):
            with self.subTest(change=change), self.assertRaises(MissingEvidence):
                check(dict(self.catalog, **change), self.events)

    def test_missing_duplicate_wrong_attempt_or_order(self):
        for rows in ((), (self.first,), (self.first, self.last, self.last), (self.last, self.first),
                     (self.first, self.first), (self.first, dict(self.last, localSessionId="other"))):
            self.write(*rows)
            with self.assertRaises(MissingEvidence):
                check(self.catalog, self.events)

    def test_only_host_records_from_this_session(self):
        for fields in (dict(sessionId="foreign"), dict(context={"pluginId": "fixture"}),
                       dict(eventCode="other"), dict(message="echo " + PREFIX + json.dumps(self.last))):
            self.write(self.first, self.last, **fields)
            with self.assertRaises(MissingEvidence):
                check(self.catalog, self.events)
        self.write(self.first, self.last)
        (self.events / "session.json").write_text('{"sessionId":"other"}', encoding="utf-8")
        with self.assertRaises(MissingEvidence):
            check(self.catalog, self.events)

    def test_unconfirmed_retirement_and_bad_counts(self):
        for change in (dict(stage="unknown"), dict(trackerOutstanding=1), dict(nodeOutstanding=False),
                       dict(nodeUntracked=1), dict(trackerUntracked=None), dict(trackerUnknown=True),
                       dict(nodeUnknown=0), dict(trackerCalls=2050), dict(nodeCalls=2048),
                       dict(execute=0), dict(release=-1), dict(detach=2.0), dict(execute=2047)):
            with self.subTest(change=change), self.assertRaises(MissingEvidence):
                self.write(self.first, dict(self.last, **change))
                check(self.catalog, self.events, 5)


if __name__ == "__main__":
    unittest.main()

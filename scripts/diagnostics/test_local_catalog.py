"""Reject partial or unrelated evidence even if the last probe message says matched."""
import json
import unittest

from check_local_catalog import check, MissingEvidence, OWNER, SONG


def example():
    scores = "78/" + "A" * 64
    result = dict(Song=SONG, SongRevision=1, ChartId="easy", localSessionId="test", RunGeneration=2,
                  Score=0, RawCompletion=0.0, Perfect=0, MaxPerfect=0, Miss=3, Bad=0, Crashed=True,
                  Skipped=False, endReason="Failed")
    states = [dict(Boundary=i, Faults=0, WrongThreadClaims=0, NativeCalls=0,
                   OriginalCalls=0, Claimed=0, Skipped=0) for i in range(5)]
    final = states[:4] + [dict(states[4], NativeCalls=1, Claimed=1, Skipped=1)]
    prefix = f"[{OWNER}] sample "
    messages = [
        prefix + "selected",
        "LocalRunProtection " + json.dumps(dict(AllGatesInstalled=True, CleanupUnknown=False,
                                               HandlerWorkUnknown=False, Boundaries=states)),
        prefix + "dispatch before=" + scores,
        prefix + "accepted",
        'LocalRunComposition {"installed":true,"unknown":false}',
        "LocalResultDisplayed " + json.dumps(dict(result, windowId="framework.local-result/local-result-2")),
        prefix + "captured " + json.dumps(result),
        "LocalRunProtection " + json.dumps(dict(AllGatesInstalled=True, CleanupUnknown=False,
                                               HandlerWorkUnknown=False, Boundaries=final)),
        prefix + "finished matched after=" + scores,
    ]
    return [dict(sequence=i + 1, eventCode="log", message=msg,
                 context={"pluginId": OWNER} if msg.startswith(prefix) else {}) for i, msg in enumerate(messages)]


def with_return(retry=False):
    rows = example()
    finish = rows.pop()
    prefix = f"[{OWNER}] sample "

    def event(message):
        return dict(message=prefix + message, context={"pluginId": OWNER}, eventCode="log")

    rows.insert(5, event("running first"))
    if retry:
        rows.extend([event("retry test/2"), event("running second")])
        for i in (6, 7):
            msg = rows[i]["message"].replace("local-result-2", "local-result-3")
            rows.append(dict(rows[i], message=msg.replace('"RunGeneration": 2', '"RunGeneration": 3')))
    rows.append(event("return test/3" if retry else "return test/2"))
    retired = json.loads(rows[8]["message"].split(" ", 1)[1])
    if retry:
        retired["Boundaries"][4].update(NativeCalls=2, Claimed=2, Skipped=2)
    retired.update(UnretiredSessions=0, HandlerWorkPending=False)
    rows.extend([dict(rows[8], message="LocalRunProtection " + json.dumps(retired)), event("returned LevelList 7"), finish])
    return [dict(row, sequence=i) for i, row in enumerate(rows, start=1)]


class LocalCatalogTests(unittest.TestCase):
    def test_return_requires_retired_owner_and_song_list(self):
        rows = with_return()
        self.assertTrue(check(rows, "sample", action="Return")["retired"])
        with self.assertRaises(MissingEvidence):
            check(rows, "sample")
        for index, old, new in [(-4, "return test", "return other"), (-3, '"UnretiredSessions": 0', '"UnretiredSessions": 1'),
                                (-3, '"HandlerWorkPending": false', '"HandlerWorkPending": true'),
                                (-2, "LevelList", "MainMenu")]:
            bad = with_return()
            bad[index]["message"] = bad[index]["message"].replace(old, new)
            with self.subTest(old=old), self.assertRaises(MissingEvidence):
                check(bad, "sample", action="Return")

    def test_retry_separates_the_two_results(self):
        rows = with_return(True)
        report = check(rows, "sample", action="RetryAndReturn")
        self.assertEqual([r["result"]["RunGeneration"] for r in report["attempts"]], [2, 3])
        self.assertEqual(report["localLevelOverClaims"], 2)
        self.assertEqual(report["returnedTo"], "LevelList")
        for i in (5, 6, 7, 9, 10, 11, 12, 13, 14, 15):
            with self.subTest(index=i), self.assertRaises(MissingEvidence):
                check(rows[:i] + rows[i + 1:], "sample", action="RetryAndReturn")
        for old, new in [("running second", "running first"), ('"test"', '"other-host"'), ("return test/3", "return test/2"),
                         ('"SongRevision": 1', '"SongRevision": 2'), ("retry test", "retry other"),
                         ('"NativeCalls": 2', '"NativeCalls": 1')]:
            bad = with_return(True)
            for row in bad[9:]:
                row["message"] = row["message"].replace(old, new)
            with self.subTest(old=old), self.assertRaises(MissingEvidence):
                check(bad, "sample", action="RetryAndReturn")

    def test_folder_receipt_must_come_from_the_distinct_provider(self):
        rows = example()
        with self.assertRaises(MissingEvidence):
            check(rows, "sample", "sample.local-library")
        for i in (5, 6):
            rows[i]["message"] = rows[i]["message"].replace('"' + OWNER + '"', '"sample.local-library"')
        self.assertEqual(check(rows, "sample", "sample.local-library")["result"]["Song"]["Namespace"],
                         "sample.local-library")
        with self.assertRaises(MissingEvidence):
            check(rows, "sample")

    def test_exact_readback_with_zero_score(self):
        report = check(example(), "sample")
        self.assertEqual(report["officialScores"]["count"], 78)
        self.assertEqual(report["result"]["Miss"], 3)
        self.assertEqual(report["localLevelOverClaims"], 1)

    def test_requires_actual_terminal_claim_and_no_original_result(self):
        for index, key, value in [(1, "OriginalCalls", 1), (4, "OriginalCalls", 1),
                                  (4, "NativeCalls", 0), (4, "Skipped", 0), (4, "Claimed", 0)]:
            rows = example()
            state = json.loads(rows[7]["message"].split(" ", 1)[1])
            state["Boundaries"][index][key] = value
            rows[7]["message"] = "LocalRunProtection " + json.dumps(state)
            with self.subTest(key=key, index=index), self.assertRaises(MissingEvidence):
                check(rows, "sample")
        rows = example()
        rows[1]["message"] = rows[7]["message"]
        with self.assertRaises(MissingEvidence):
            check(rows, "sample")

    def test_timings_from_matching_host_events(self):
        rows = example()
        for row in rows:
            row["timestamp"] = f"2026-12-16T11:23:{row['sequence']:02}.137Z"
        self.assertEqual(check(rows, "sample")["observedLatencyMs"],
                         dict(requestToAccepted=1000, acceptedToWindow=2000))
        rows[3]["timestamp"] = "no wall clock"
        self.assertNotIn("observedLatencyMs", check(rows, "sample"))

    def test_incomplete_or_duplicate(self):
        for i in range(len(example())):
            rows = example()
            with self.subTest(i=i), self.assertRaises(MissingEvidence):
                check(rows[:i] + rows[i + 1:], "sample")
        with self.assertRaises(MissingEvidence):
            check(example() + [example()[5]], "sample")

    def test_wrong_song_generation_counters_and_official_hash(self):
        for i, old, new in [(5, "tide-signal", "other"), (5, "local-result-2", "local-result-3"),
                            (6, '"Miss": 3', '"Miss": 0'), (8, "78/", "79/"), (8, "AAA", "ABA"),
                            (1, '"Faults": 0', '"Faults": 1'), (1, '"Boundary": 4', '"Boundary": 3'),
                            (4, '"unknown":false', '"unknown":true')]:
            rows = example()
            rows[i]["message"] = rows[i]["message"].replace(old, new)
            with self.subTest(old=old), self.assertRaises(MissingEvidence):
                check(rows, "sample")

    def test_report_original_refusal(self):
        rows = example()[:3]
        rows.append(dict(sequence=4, eventCode="log", context={"pluginId": OWNER},
                         message=f"[{OWNER}] sample finished refused NotReady: wrong scene"))
        with self.assertRaisesRegex(MissingEvidence, "refused NotReady: wrong scene"):
            check(rows, "sample")

    def test_report_first_failure_belongs_to_host(self):
        rows = example()
        rows[-1]["message"] = f"[{OWNER}] sample finished unobserved"
        for i in (4, 5, 6):
            rows[i]["message"] = f"LOCAL composition responsibility retained due to fault {i}"
        rows[4]["context"] = {"pluginId": "unrelated"}
        with self.assertRaisesRegex(MissingEvidence, "First host failure: .*fault 5$"):
            check(rows, "sample")

    def test_host_fault_published_after_plugin_callback(self):
        for finished in ("finished unobserved", "finished matched after=78/" + "A" * 64):
            rows = example()
            rows[-1]["message"] = f"[{OWNER}] sample {finished}"
            rows.append(dict(sequence=10, eventCode="log", context={},
                             message="LOCAL composition responsibility retained: scheduler state lost"))
            with self.subTest(status=finished), self.assertRaisesRegex(MissingEvidence, "scheduler state lost"):
                check(rows, "sample")

    def test_other_plugin_or_run(self):
        rows = example()
        rows[5]["context"]["pluginId"] = OWNER
        with self.assertRaises(MissingEvidence):
            check(rows, "sample")
        with self.assertRaises(MissingEvidence):
            check(example(), "prior")

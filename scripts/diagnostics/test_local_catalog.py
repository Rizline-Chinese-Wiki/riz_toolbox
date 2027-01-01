"""Reject partial or unrelated evidence even if the last probe message says matched."""
import json
import shutil
import tempfile
import unittest
import wave
from pathlib import Path
from unittest.mock import patch

from check_local_catalog import check, check_song_cycles, check_folder_commands, check_observers, focus_samples, main, MissingEvidence, OWNER, SONG
from local_soak import extend, summarize, summarize_returns, validate_tail


def example():
    scores = "78/32/29/" + "A" * 64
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
        "LocalResultDisplayed " + json.dumps(dict(result, windowId="framework.local-result/local-result-2",
                                                      surface="WindowCanvasControl.PopupWindow")),
        prefix + "captured " + json.dumps(result),
        "LocalRunProtection " + json.dumps(dict(AllGatesInstalled=True, CleanupUnknown=False,
                                               HandlerWorkUnknown=False, Boundaries=final)),
        prefix + "finished matched after=" + scores,
    ]
    return [dict(sequence=i + 1, eventCode="log", message=msg,
                 context={"pluginId": OWNER} if msg.startswith(prefix) else {}) for i, msg in enumerate(messages)]


def scene(before, after, generation):
    return dict(eventCode="game.scene.changed", context={"sceneGeneration": generation},
                message=f"GameSceneChanged {{ PreviousScene = {before}, Scene = {after}, SceneGeneration = {generation} }}")


def with_return(retry=False):
    rows = example()
    finish = rows.pop()
    prefix = f"[{OWNER}] sample "

    def event(message):
        return dict(message=prefix + message, context={"pluginId": OWNER}, eventCode="log")

    rows.insert(5, event("running first"))
    if retry:
        rows.extend([event("retry test/2"), scene("Level", "RizToolbox.LocalRetry", 5),
                     scene("RizToolbox.LocalRetry", "Level", 6), event("running second")])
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


class OriginalResultPageEvidence(unittest.TestCase):
    @staticmethod
    def sample(retry=True):
        rows = []
        count = 2 if retry else 1
        for row in with_return(retry):
            message = row["message"]
            if message.startswith("LocalResultDisplayed "):
                view = json.loads(message.split(" ", 1)[1])
                gen = view["RunGeneration"]
                view.update(surface="LevelOverControl.SetDetails", windowId=f"LevelOver/{gen}/{40 + gen}")
                row["message"] = "LocalResultDisplayed " + json.dumps(view)
            elif message.startswith("LocalRunProtection "):
                record = json.loads(message.split(" ", 1)[1])
                if record.get("UnretiredSessions") == 0:
                    for boundary, n in ((1, count), (2, count - 1), (3, 1)):
                        record["Boundaries"][boundary].update(NativeCalls=n, Claimed=n, Skipped=n)
                    row["message"] = "LocalRunProtection " + json.dumps(record)
            rows.append(row)
            if "retry test/" in message or "return test/" in message:
                gen = int(message.rsplit("/", 1)[1])
                receipt = dict(localSessionId="test", RunGeneration=gen, scene=40 + gen)
                rows.append(dict(eventCode="log", context={}, message="LocalResultPageRetired " + json.dumps(receipt)))
        return [dict(row, sequence=i) for i, row in enumerate(rows, 1)]

    @classmethod
    def with_music(cls, retry=True):
        rows = []
        for row in cls.sample(retry):
            if row["message"].startswith("LocalResultPageRetired "):
                data = json.loads(row["message"].split(" ", 1)[1])
                data.update(dsp=51.0, start=51.2, loop=53.7, duration=2.5,
                            volume=0.4, volumeMatched=True, playing=True, stopped=True)
                rows.append(dict(eventCode="log", context={}, message="LocalResultMusic " + json.dumps(data)))
            rows.append(row)
        return [dict(row, sequence=i) for i, row in enumerate(rows, 1)]

    @classmethod
    def with_exit(cls, retry=True):
        rows = []
        actions = iter(["Retry", "Return"] if retry else ["Return"])
        for row in cls.with_music(retry):
            if row["message"].startswith("LocalResultMusic "):
                info = json.loads(row["message"].split(" ", 1)[1])
                rows.append(dict(row, message="LocalResultMusic " + json.dumps(dict(info, loopSeconds=3.4))))
                exit_info = {key: info[key] for key in ("localSessionId", "RunGeneration", "scene")}
                exit_info.update(action=next(actions), before=1, after=0, duration=0.3, elapsedMs=318)
                rows.append(dict(row, message="LocalResultOutro " + json.dumps(exit_info)))
            else:
                rows.append(row)
        return [dict(row, sequence=i) for i, row in enumerate(rows, 1)]

    def test_native_exit_is_between_music_stop_and_retirement(self):
        for retry, action in ((True, "RetryAndReturn"), (False, "Return")):
            report = check(self.with_exit(retry), "sample", action=action, result_exit=True)
            self.assertEqual(report["resultExit"], dict(pages=1 + retry, fadeMs=[318] * (1 + retry),
                                                        loopSeconds=[3.4] * (1 + retry)))
            with self.assertRaisesRegex(MissingEvidence, "native exit"):
                check(self.with_music(retry), "sample", action=action, result_exit=True)

    def test_rejects_wrong_exit_or_unstarted_loop(self):
        for edits in (dict(action="Return"), dict(scene=999), dict(RunGeneration=True), dict(after=0.6),
                      dict(before=0), dict(duration=0.8), dict(elapsedMs=False), dict(loopSeconds=0),
                      dict(loopSeconds=True), dict(loopSeconds=30)):
            with self.subTest(edits=edits):
                rows = self.with_exit()
                kind = "LocalResultMusic " if "loopSeconds" in edits else "LocalResultOutro "
                row = next(row for row in rows if row["message"].startswith(kind))
                data = json.loads(row["message"][len(kind):])
                row["message"] = kind + json.dumps(dict(data, **edits))
                with self.assertRaises(MissingEvidence):
                    check(rows, "sample", action="RetryAndReturn", result_exit=True)

    def test_exit_rejects_plugin_duplicate_and_wrong_order(self):
        for mutation in ("plugin", "duplicate", "late", "early"):
            rows = self.with_exit()
            at = next(i for i, row in enumerate(rows) if row["message"].startswith("LocalResultOutro "))
            if mutation == "plugin":
                rows[at]["context"] = {"pluginId": "other"}
            elif mutation == "duplicate":
                rows.insert(at, dict(rows[at]))
            else:
                other = at + (1 if mutation == "late" else -1)
                rows[at], rows[other] = rows[other], rows[at]
            rows = [dict(row, sequence=i) for i, row in enumerate(rows, 1)]
            with self.assertRaises(MissingEvidence):
                check(rows, "sample", action="RetryAndReturn", result_exit=True)

    def test_stock_music_belongs_to_each_page_through_retry_and_back(self):
        for retry, action in ((True, "RetryAndReturn"), (False, "Return")):
            report = check(self.with_music(retry), "sample", action=action, result_music=True)
            self.assertEqual(report["resultMusic"], dict(pages=1 + retry, introSeconds=[2.5] * (1 + retry)))
            with self.assertRaisesRegex(MissingEvidence, "music receipt"):
                check(self.sample(retry), "sample", action=action, result_music=True)

    def test_rejects_stale_or_unconfirmed_result_music(self):
        for key, value in (("RunGeneration", 3), ("localSessionId", "other"), ("scene", 43),
                           ("volume", 1.2), ("volumeMatched", False), ("playing", 1), ("stopped", False),
                           ("dsp", None), ("start", 51.3), ("duration", 0), ("loop", 54.0)):
            rows = self.with_music()
            row = next(row for row in rows if row["message"].startswith("LocalResultMusic "))
            data = json.loads(row["message"].split(" ", 1)[1])
            if key in ("RunGeneration", "scene"):
                self.assertNotEqual(data[key], value)
            data[key] = value
            row["message"] = "LocalResultMusic " + json.dumps(data)
            with self.subTest(key=key), self.assertRaises(MissingEvidence):
                check(rows, "sample", action="RetryAndReturn", result_music=True)

    def test_music_cannot_be_claimed_by_a_plugin_or_after_teardown(self):
        for change in ("plugin", "late", "duplicate", "early"):
            rows = self.with_music()
            i = next(i for i, row in enumerate(rows) if row["message"].startswith("LocalResultMusic "))
            if change == "plugin":
                rows[i]["context"] = {"pluginId": "sample"}
            elif change == "duplicate":
                rows.insert(i, rows[i])
            else:
                rows.insert(i + (1 if change == "late" else -1), rows.pop(i))
            rows = [dict(row, sequence=j) for j, row in enumerate(rows, 1)]
            with self.subTest(change=change), self.assertRaises(MissingEvidence):
                check(rows, "sample", action="RetryAndReturn", result_music=True)

    def test_each_page_closes_after_its_command_and_before_the_next_run(self):
        for retry, action in ((True, "RetryAndReturn"), (False, "Return")):
            report = check(self.sample(retry), "sample", action=action, result_page=True)
            self.assertEqual(report["resultPage"], dict(surface="LevelOverControl.SetDetails",
                             claims=1 + retry, retired=1 + retry, retries=int(retry), returns=1))
            with self.assertRaisesRegex(MissingEvidence, "original LevelOver controls"):
                check(with_return(retry), "sample", action=action, result_page=True)

    def test_receipts_cannot_replace_an_actual_retry_and_back_callback(self):
        for kind in (2, 3):
            for n in (0, 2):
                rows = self.sample()
                gate = next(row for row in rows if '"UnretiredSessions": 0' in row["message"])
                record = json.loads(gate["message"].split(" ", 1)[1])
                record["Boundaries"][kind].update(NativeCalls=n, Claimed=n, Skipped=n)
                gate["message"] = "LocalRunProtection " + json.dumps(record)
                with self.subTest(kind=kind, n=n), self.assertRaisesRegex(MissingEvidence, "protected LevelOver"):
                    check(rows, "sample", action="RetryAndReturn")

    def test_rejects_foreign_or_missing_original_scene_evidence(self):
        for problem in ("stale", "missing", "late", "counter", "plugin", "wrong-scene", "official", "wrong-command"):
            rows = self.sample()
            index = next(i for i, row in enumerate(rows) if row["message"].startswith("LocalResultPageRetired "))
            if problem == "stale":
                rows[index]["message"] = rows[index]["message"].replace('"RunGeneration": 2', '"RunGeneration": 3')
            elif problem == "missing":
                rows.pop(index)
            elif problem == "late":
                rows.insert(index + 3, rows.pop(index))
            elif problem == "plugin":
                rows[index]["context"]["pluginId"] = OWNER
            elif problem == "wrong-scene":
                rows[index]["message"] = rows[index]["message"].replace('"scene": 42', '"scene": 43')
            elif problem == "wrong-command":
                rows[index - 1]["message"] = rows[index - 1]["message"].replace("test/2", "test/3")
            else:
                gate = next(row for row in rows if '"UnretiredSessions": 0' in row["message"])
                record = json.loads(gate["message"].split(" ", 1)[1])
                if problem == "counter":
                    record["Boundaries"][1]["Claimed"] = 1
                else:
                    record["Boundaries"][2]["OriginalCalls"] = 1
                gate["message"] = "LocalRunProtection " + json.dumps(record)
            with self.subTest(problem=problem), self.assertRaises(MissingEvidence):
                check([dict(row, sequence=i) for i, row in enumerate(rows, 1)], "sample",
                      action="RetryAndReturn", result_page=True)


class DeferredMusicEvidence(unittest.TestCase):
    @staticmethod
    def sample(waited=720):
        rows = OriginalResultPageEvidence.with_exit(False)
        captured = next(r for r in rows if " captured " in r["message"])
        rows.remove(captured)
        display = next(r for r in rows if r["message"].startswith("LocalResultDisplayed "))
        music = next(r for r in rows if r["message"].startswith("LocalResultMusic "))
        stop = json.loads(music["message"].split(" ", 1)[1])
        page = {key: stop[key] for key in ("localSessionId", "RunGeneration", "scene")}
        start = dict(page, levelPlaying=False, waitedMs=waited, dsp=stop["dsp"])
        at = rows.index(display)
        rows[at:at + 1] = [captured, dict(music, message="LocalResultMusicWait " + json.dumps(page)),
                           display, dict(music, message="LocalResultMusicScheduled " + json.dumps(start))]
        return [dict(row, sessionId="host", sequence=i) for i, row in enumerate(rows, 1)]

    @staticmethod
    def verify(rows):
        return check(rows, "sample", action="Return", result_page=True, result_music=True,
                     result_exit=True, deferred_music=True)

    def test_wait_bounds_and_existing_proofs(self):
        for waited in (1, 20000):
            rows = self.sample(waited)
            report = self.verify(rows)
            self.assertEqual(report["deferredMusic"], {"waitedMs": waited})
            self.assertEqual(report["resultMusic"]["pages"], 1)
            self.assertGreater(report["resultExit"]["loopSeconds"][0], 0)
            self.assertNotIn("deferredMusic", check(rows, "sample", action="Return", result_exit=True))
        for prefix in ("LocalResultMusic ", "LocalResultOutro ", "LocalResultPageRetired "):
            with self.subTest(prefix=prefix), self.assertRaises(MissingEvidence):
                self.verify([r for r in rows if not r["message"].startswith(prefix)])

    def test_sdk_can_read_the_same_capture_after_the_host_displays_it(self):
        rows = self.sample()
        capture = next(row for row in rows if " captured " in row["message"])
        rows.remove(capture)
        at = next(i for i, row in enumerate(rows) if row["message"].startswith("LocalResultDisplayed "))
        rows.insert(at + 1, capture)
        report = self.verify([dict(row, sequence=i) for i, row in enumerate(rows, 1)])
        self.assertEqual(report["deferredMusic"]["waitedMs"], 720)

    def test_unique_host_events_in_order(self):
        for prefix in ("LocalResultMusicWait ", "LocalResultMusicScheduled "):
            for change in ("absent", "plugin", "host", "duplicate", "early", "late"):
                rows = self.sample()
                at = next(i for i, row in enumerate(rows) if row["message"].startswith(prefix))
                if change == "absent":
                    rows.pop(at)
                elif change == "plugin":
                    rows[at]["context"] = {"pluginId": OWNER}
                elif change == "host":
                    rows[at]["sessionId"] = "other"
                elif change == "duplicate":
                    rows.insert(at, rows[at])
                else:
                    boundary = next(i for i, r in enumerate(rows) if " return " in r["message"])
                    early = next(i for i, r in enumerate(rows) if " running " in r["message"]) \
                        if prefix == "LocalResultMusicWait " else at - 1
                    rows.insert(early if change == "early" else boundary, rows.pop(at))
                with self.subTest(prefix=prefix, change=change), self.assertRaises(MissingEvidence):
                    self.verify([dict(r, sequence=i) for i, r in enumerate(rows, 1)])

    def test_wrong_source_or_invalid_schedule(self):
        identity = [dict(localSessionId="other"), dict(RunGeneration=3), dict(scene=84), dict(scene=42.0)]
        invalid = [dict(waitedMs=n) for n in (0, 20001, True, 1.5)]
        invalid += [dict(dsp=52), dict(dsp=None), dict(levelPlaying=True), dict(levelPlaying=0)]
        for prefix, changes in (("LocalResultMusicWait ", identity), ("LocalResultMusicScheduled ", identity + invalid)):
            for edit in changes:
                rows = self.sample()
                row = next(r for r in rows if r["message"].startswith(prefix))
                data = json.loads(row["message"][len(prefix):])
                row["message"] = prefix + json.dumps(dict(data, **edit))
                with self.subTest(prefix=prefix, edit=edit), self.assertRaises(MissingEvidence):
                    self.verify(rows)

    def test_requires_failed_unskipped_attempt(self):
        for edit in (dict(Crashed=False), dict(endReason="Completed"), dict(Skipped=True)):
            rows = self.sample()
            for row in rows:
                if " captured " in row["message"] or row["message"].startswith("LocalResultDisplayed "):
                    prefix, data = row["message"].split("{", 1)
                    row["message"] = prefix + json.dumps(dict(json.loads("{" + data), **edit))
            with self.subTest(edit=edit), self.assertRaisesRegex(MissingEvidence, "failed, unskipped"):
                self.verify(rows)

    def test_cli_requires_all_long_chart_and_page_checks(self):
        args = ["check_local_catalog", "--events", ".", "--out", ".", "--session", "host", "--tag", "sample",
                "--pid", "1", "--test-deferred-result-music"]
        flags = ["--long-chart", "--dense-tail", "--test-result-page", "--test-result-music", "--test-result-exit"]
        for missing in flags + ["Return"]:
            action = "RetryAndReturn" if missing == "Return" else "Return"
            argv = args + ["--result-action", action] + [f for f in flags if f != missing]
            with self.subTest(missing=missing), patch("sys.argv", argv), self.assertRaisesRegex(SystemExit, "dense long"):
                main()


class TextSectionEvidence(unittest.TestCase):
    @staticmethod
    def sample():
        rows = []
        prefix = f"[{OWNER}] sample "

        def add(message):
            rows.append(dict(message=prefix + message, context={"pluginId": OWNER}, eventCode="log"))

        for row in with_return(retry=True):
            msg = row["message"].removeprefix(prefix)
            if msg.startswith("returned "):
                add("section status second list cleared")
            rows.append(row)
            if msg.startswith("running "):
                run = msg.split()[1]
                for phase, area in (("playing", "GameplayHud"), ("paused", "PauseMenu"), ("resumed", "GameplayHud")):
                    add(f"practice sample {run} {phase}")
                    add(f"section status {run} {phase} {area}")
                    if phase == "paused":
                        add(f"resume requested {run} 1")
            elif msg.startswith("captured "):
                add(f"section status {run} popup LocalResult")
        return [dict(row, sequence=i) for i, row in enumerate(rows, start=1)]

    def test_readback_for_each_phase(self):
        report = check(self.sample(), "sample", action="RetryAndReturn", check_text_sections=True)
        self.assertEqual([s["location"] for s in report["textSections"]],
                         ["GameplayHud", "PauseMenu", "GameplayHud", "LocalResult"] * 2 + [None])

    def test_reject_missing_stale_foreign_or_early_readback(self):
        for failure in ("missing", "duplicate", "late", "foreign", "early", "wrong run", "wrong area", "not cleared"):
            rows = self.sample()
            reads = [r for r in rows if "section status " in r["message"]]
            with self.subTest(failure=failure), self.assertRaises(MissingEvidence):
                if failure == "missing":
                    rows.remove(reads[2])
                elif failure == "duplicate":
                    rows.append(reads[1])
                elif failure == "foreign":
                    reads[4]["context"] = {"pluginId": "another"}
                elif failure == "late":
                    reads[1]["sequence"] += 2
                elif failure == "early":
                    reads[7]["sequence"] -= 1
                elif failure == "wrong run":
                    reads[4]["message"] = reads[0]["message"]
                elif failure == "wrong area":
                    reads[7]["message"] = reads[7]["message"].replace("LocalResult", "Result")
                else:
                    reads[-1]["message"] = reads[-1]["message"].replace("cleared", "attached")
                check(rows, "sample", action="RetryAndReturn", check_text_sections=True)


class ObserverEvidence(unittest.TestCase):
    @staticmethod
    def sample(shown):
        def observer(message):
            return dict(eventCode="log", context={}, message="[be.789] " + message)

        def boundary(code, run):
            return dict(eventCode=f"game.run.{code}", context={"runId": run}, message=code)

        report = dict(runIds=["first", "second"], attempts=[{"result": {"Score": score}} for score in (0, 400000)])
        rows = [observer(f"Settings loaded, ShowScore={shown}."),
                observer("Settings, Sessions and Summary loaded under the existing host."),
                scene("LevelList", "Level", 7), observer("Scene 7 Level")]
        for run, attempt in zip(report["runIds"], report["attempts"]):
            suffix = f" score={attempt['result']['Score']}" if shown else ""
            rows.extend([boundary("started", run), observer(f"Started {run}"),
                         boundary("finished", run), observer(f"Finished {run}{suffix}")])
        rows.extend([scene("Level", "LevelList", 8), observer("Scene 8 LevelList")])
        return rows, report

    def test_same_runs_scenes_and_dependent_configuration(self):
        for shown, mode in ((True, "shown"), (False, "hidden")):
            rows, report = self.sample(shown)
            self.assertEqual(check_observers(rows, report, mode), dict(plugins=3, scenes=2, runs=2, scoreMode=mode))
            with self.assertRaises(MissingEvidence):
                check_observers(rows, report, "hidden" if shown else "shown")

    def test_pause_retry_has_a_start_but_no_result(self):
        for shown, mode in ((True, "shown"), (False, "hidden")):
            rows, report = self.sample(shown)
            report["pauseRetry"] = dict(run="interrupted")
            start = [dict(rows[4], context={"runId": "interrupted"}),
                     dict(rows[5], message="[be.789] Started interrupted")]
            finish = [dict(rows[6], context={"runId": "interrupted"}),
                      dict(rows[7], message=rows[7]["message"].replace("first", "interrupted"))]
            events = rows[:8] + start + rows[8:]
            summary = check_observers(events, report, mode)
            self.assertEqual((summary["runs"], summary["interruptedRun"]), (2, "interrupted"))
            for extra in ([], start[:1], start[1:], start + start, start + finish, start + finish[1:]):
                with self.subTest(mode=mode, extra=extra), self.assertRaises(MissingEvidence):
                    check_observers(rows[:8] + extra + rows[8:], report, mode)
            for run in (None, "", "first", "second", "other"):
                with self.subTest(run=run), self.assertRaises(MissingEvidence):
                    check_observers(events, dict(report, pauseRetry=dict(run=run)), mode)
            with self.assertRaises(MissingEvidence):
                check_observers(start + rows, report, mode)

    def test_reject_unrelated_missing_duplicate_or_failed_callbacks(self):
        rows, report = self.sample(True)
        for i in range(len(rows)):
            with self.subTest(missing=i), self.assertRaises(MissingEvidence):
                check_observers(rows[:i] + rows[i + 1:], report, "shown")
            with self.subTest(duplicate=i), self.assertRaises(MissingEvidence):
                check_observers(rows[:i] + [rows[i]] + rows[i:], report, "shown")
        for index, change in ((5, {"context": {"pluginId": OWNER}}), (8, {"context": {"runId": "first"}}),
                              (11, {"message": "[be.789] Finished second score=0"})):
            with self.subTest(index=index), self.assertRaises(MissingEvidence):
                changed = list(rows)
                changed[index] = dict(rows[index], **change)
                check_observers(changed, report, "shown")
        with self.assertRaises(MissingEvidence):
            check_observers(rows + [dict(rows[1], message="BepInEx event callback failed.")], report, "shown")


class LocalCatalogTests(unittest.TestCase):
    @staticmethod
    def folder_browser(retry=False):
        rows = with_return(retry=retry)
        for row in rows:
            row["message"] = row["message"].replace('"' + OWNER + '"', '"sample.local-library"')

        def browser(label, **data):
            return dict(eventCode="log", context={"pluginId": "tools.local-catalog"},
                        message=f"[tools.local-catalog] LocalCatalogProbe {label} {json.dumps(data)}")

        def window(generation):
            return browser("WINDOW CREATED", _sceneGeneration=generation, scene="LevelList", mount="game.level-list.canvas",
                           surface="entry", Generation=1)

        rows[0:0] = [dict(rows[0], message=f"[{OWNER}] sample waiting for folder import"),
                     window(0), browser("CATALOG", count=1, indexed=1)]
        rows.insert(-2, window(7))
        return [dict(r, sequence=n) for n, r in enumerate(rows, 1)]

    def test_folder_activation_requires_the_real_browser_on_both_visits(self):
        report = check(self.folder_browser(), "sample", "sample.local-library", "Return", folder_activation=True)
        self.assertEqual(report["folderBrowser"], dict(initialSceneEvent=None, returnedScene=7, indexed=1))

    def test_folder_activation_rejects_missing_foreign_or_stale_windows(self):
        for index in (0, 1, 2, -3):
            with self.subTest(index=index), self.assertRaises(MissingEvidence):
                rows = self.folder_browser()
                rows[index]["context"] = dict(pluginId="other")
                check(rows, "sample", "sample.local-library", "Return", folder_activation=True)
        for index, old, new in ((1, "game.level-list.canvas", "framework.overlay"), (1, "entry", "songs"),
                                (1, '"Generation": 1', '"Generation": 0'), (2, "indexed", "displayed"),
                                (2, "1", "0"), (-3, "7", "4")):
            with self.subTest(old=old), self.assertRaises(MissingEvidence):
                rows = self.folder_browser()
                rows[index]["message"] = rows[index]["message"].replace(old, new)
                check(rows, "sample", "sample.local-library", "Return", folder_activation=True)

    def test_retry_uses_temporary_scene_without_returning_to_folder_window(self):
        rows = self.folder_browser(retry=True)
        report = check(rows, "sample", "sample.local-library", "RetryAndReturn", folder_activation=True)
        self.assertEqual(report["retryLevelGeneration"], 6)
        self.assertEqual(report["folderBrowser"]["returnedScene"], 7)
        index = next(i for i, r in enumerate(rows) if r["message"].endswith("running second"))
        rows.insert(index, rows[1])
        with self.assertRaises(MissingEvidence):
            check([dict(row, sequence=i) for i, row in enumerate(rows, 1)], "sample", "sample.local-library",
                  "RetryAndReturn", folder_activation=True)

    def test_requires_the_stock_result_window(self):
        rows = example()
        result = next(row for row in rows if row["message"].startswith("LocalResultDisplayed "))
        result["message"] = result["message"].replace("WindowCanvasControl.PopupWindow", "framework.overlay")
        with self.assertRaisesRegex(MissingEvidence, "original game popup"):
            check(rows, "sample")

    def test_retry_rejects_menu_and_mismatched_scene_generations(self):
        for replacement in (scene("Level", "LevelList", 5), scene("Level", "RizToolbox.LocalRetry", 4),
                            dict(scene("Level", "RizToolbox.LocalRetry", 5), context={"pluginId": OWNER})):
            rows = with_return(True)
            rows[10] = dict(replacement, sequence=11)
            with self.assertRaises(MissingEvidence):
                check(rows, "sample", action="RetryAndReturn")

    @staticmethod
    def menu_rows(queued=False):
        rows = with_return(True)
        run = "b" * 32
        interrupted = dict(rows[12], message=f"[{OWNER}] sample interrupted {run}")
        trace = [interrupted]
        for i, (action, phase) in enumerate(zip(("Pause", "Resume", "Pause", "Retry"),
                                                  ("Paused", "Resumed", "Paused", "RunEnded"))):
            payload = dict(step=i, action=action, run=run, prepareMs=3, dispatchMs=5, maxGapMs=17,
                           gapAtMs=365, windowMs=3610, ticks=220, gapsOver50Ms=0)
            if queued:
                payload.update(enqueueMs=payload.pop("dispatchMs"), request=f"{i + 10:032x}")
            trace.append(dict(interrupted, message=f"[{OWNER}] sample menu {json.dumps(payload)}"))
            reason = "LOCAL pause Retry stopped the retained controller" if i == 3 else "sample"
            trace.append(dict(eventCode="game.lifecycle", context={},
                              message=f"Observed lifecycle {phase}: sceneGeneration=6; run={run}; evidence={reason}"))
            if queued:
                receipt = dict(step=i, action=action, run=run, request=payload["request"], controller=7,
                               localSessionId="test", runGeneration=3, state="Succeeded", dispatched=True, observedMs=5 + i)
                # A frame receipt can precede or follow the independently sampled lifecycle event.
                trace.insert(len(trace) - i % 2, dict(interrupted, message=f"[{OWNER}] sample menu-receipt {json.dumps(receipt)}"))
        handoff = dict(localSessionId="test", RunGeneration=3, SongRevision=1, ChartId="easy",
                       entry="NormalModeInLevelController.Retry", stage="StartCoroutine_Auto")
        trace += [scene("Level", "ToLevel", 7),
                  dict(eventCode="log", context={}, message="LocalStockPauseRetry " + json.dumps(handoff)),
                  scene("ToLevel", "Level", 8)]
        for row in rows[12:]:
            row["message"] = row["message"].replace('"RunGeneration": 3', '"RunGeneration": 4').replace(
                "local-result-3", "local-result-4").replace("test/3", "test/4").replace("LevelList 7", "LevelList 9")
            if row["message"].startswith("LocalRunProtection "):
                state = json.loads(row["message"].split(" ", 1)[1])
                state["Boundaries"][0].update(NativeCalls=2, OriginalCalls=1, Claimed=1, Skipped=1)
                row["message"] = "LocalRunProtection " + json.dumps(state)
        rows[12:12] = trace
        return [dict(row, sequence=i) for i, row in enumerate(rows, 1)]

    def test_queued_retry_preserves_commands_and_requires_separate_native_evidence(self):
        options = dict(action="RetryAndReturn", pause_retry=True, queued_retry=True)
        rows = self.menu_rows(queued=True)
        menu = check(rows, "sample", **options)["pauseRetry"]
        self.assertEqual([r["observedMs"] for r in menu["receipts"]], [5, 6, 7, 8])
        self.assertEqual([r["request"] for r in menu["receipts"]], [c["request"] for c in menu["commands"]])
        self.assertNotIn("receipts", check(self.menu_rows(), "sample", action="RetryAndReturn", pause_retry=True)["pauseRetry"])
        with self.assertRaises(MissingEvidence):
            check(with_return(True), "sample", action="RetryAndReturn", queued_retry=True)
        with self.assertRaises(MissingEvidence):
            check(self.menu_rows(), "sample", **options)
        with self.assertRaises(MissingEvidence):
            check(rows, "sample", action="RetryAndReturn", pause_retry=True)
        for i in (14, 15, 17, 21, 23, 24, 26):  # Native pause, each receipt, verified abort, original handoff.
            with self.subTest(missing=i), self.assertRaises(MissingEvidence):
                check(rows[:i] + rows[i + 1:], "sample", **options)
        with self.assertRaises(MissingEvidence):
            check(rows[:16] + rows[15:], "sample", **options)
        for i, boundary in ((15, 13), (15, 16), (23, 28)):
            late = self.menu_rows(queued=True)
            late[i]["sequence"] = late[boundary]["sequence"]
            with self.subTest(boundary=boundary), self.assertRaises(MissingEvidence):
                check(late, "sample", **options)

    def test_queued_retry_rejects_mismatched_or_malformed_receipts(self):
        for field, value in (("run", "a"*32), ("action", "Retry"), ("request", "f"*32), ("controller", 8),
                             ("localSessionId", "other"), ("runGeneration", 4), ("step", True), ("state", "Rejected"),
                             ("dispatched", 1), ("observedMs", 4), ("observedMs", float("nan")), ("extra", 0)):
            rows = self.menu_rows(queued=True)
            prefix, raw = rows[17]["message"].split("menu-receipt ")
            rows[17]["message"] = prefix + "menu-receipt " + json.dumps(dict(json.loads(raw), **{field: value}))
            with self.subTest(field=field, value=value), self.assertRaises(MissingEvidence):
                check(rows, "sample", action="RetryAndReturn", pause_retry=True, queued_retry=True)
        for before, after in ((f"{11:032x}", "0"*32), (f"{11:032x}", "F"*32), (f"{11:032x}", f"{10:032x}"),
                              ('"controller": 7', '"controller": 0'), ('"enqueueMs": 5', '"enqueueMs": -1'),
                              ('"enqueueMs": 5', '"dispatchMs": 5, "enqueueMs": 5')):
            rows = self.menu_rows(queued=True)
            for row in rows:
                row["message"] = row["message"].replace(before, after)
            with self.subTest(after=after), self.assertRaises(MissingEvidence):
                check(rows, "sample", action="RetryAndReturn", pause_retry=True, queued_retry=True)

    def test_pause_retry_needs_exact_cancelled_attempt_and_two_real_results(self):
        rows = self.menu_rows()
        report = check(rows, "sample", action="RetryAndReturn", pause_retry=True)
        self.assertEqual(report["pauseRetry"]["levelGeneration"], 8)
        self.assertEqual(report["pauseRetry"]["commands"][1]["action"], "Resume")
        self.assertEqual([x["result"]["RunGeneration"] for x in report["attempts"]], [2, 4])
        for i in range(12, 24):
            with self.subTest(index=i), self.assertRaises(MissingEvidence):
                check(rows[:i] + rows[i + 1:], "sample", action="RetryAndReturn", pause_retry=True)
        for i, before, after in ((16, "b" * 32, "c" * 32), (20, "stopped", "unknown"), (-3, '"Claimed": 1', '"Claimed": 0')):
            bad = self.menu_rows()
            self.assertIn(before, bad[i]["message"])
            bad[i]["message"] = bad[i]["message"].replace(before, after)
            with self.subTest(index=i), self.assertRaises(MissingEvidence):
                check(bad, "sample", action="RetryAndReturn", pause_retry=True)

    def test_pause_retry_rejects_a_local_scene_or_unrelated_original(self):
        for key in ("synthetic", "alias", "revision", "generation", "duplicate", "plugin", "never", "twice"):
            rows = self.menu_rows()
            handoff = rows[22]
            if key == "synthetic":
                for row in rows:
                    row["message"] = row["message"].replace("ToLevel", "RizToolbox.LocalRetry")
            elif key == "plugin":
                handoff["context"] = {"pluginId": OWNER}
            elif key == "duplicate":
                rows.insert(22, dict(handoff))
            elif key in ("never", "twice"):
                tag, raw = rows[-3]["message"].split(" ", 1)
                state = json.loads(raw)
                n = 0 if key == "never" else 2
                state["Boundaries"][0].update(NativeCalls=n + 1, OriginalCalls=n)
                rows[-3]["message"] = tag + " " + json.dumps(state)
            else:
                tag, raw = handoff["message"].split(" ", 1)
                wrong = {"alias": dict(stage="MoveNext"), "revision": dict(SongRevision=2),
                         "generation": dict(RunGeneration=4)}[key]
                handoff["message"] = tag + " " + json.dumps(dict(json.loads(raw), **wrong))
            with self.subTest(key=key), self.assertRaises(MissingEvidence):
                check(rows, "sample", action="RetryAndReturn", pause_retry=True)

    def test_pause_retry_requires_quiet_interval_with_consistent_timing(self):
        for key, value in (("windowMs", 3599), ("ticks", 0), ("gapAtMs", 4000),
                           ("gapsOver50Ms", 1), ("prepareMs", -1), ("maxGapMs", 60)):
            rows = self.menu_rows()
            before, payload = rows[17]["message"].split("menu ")
            rows[17]["message"] = before + "menu " + json.dumps(dict(json.loads(payload), **{key: value}))
            with self.subTest(key=key), self.assertRaises(MissingEvidence):
                check(rows, "sample", action="RetryAndReturn", pause_retry=True)

    def test_folder_commands_must_match_live_plugins_receipts_and_session(self):
        ids = ["sample.local-library", "tools.local-catalog"]
        final = dict(plugins=[dict(Id=name, State=2, DesiredEnabled=True) for name in ids])
        batch = [dict(Id=str(i), SessionId="current", PluginId=name, Action="enable", Succeeded=True,
                      Outcome="succeeded", Receipt=dict(commandId=str(i), sessionId="current", pluginId=name,
                                                        action="enable", outcome="waiting" if i else "succeeded"))
                 for i, name in enumerate(ids)]
        check_folder_commands(batch, final, "current")
        for bad in (None, batch[:1], batch[::-1], [batch[0], dict(batch[1], Receipt=batch[0]["Receipt"])],
                    [batch[0], dict(batch[1], Succeeded=False)]):
            with self.subTest(bad=bad), self.assertRaises(MissingEvidence):
                check_folder_commands(bad, final, "current")
        with self.assertRaises(MissingEvidence):
            check_folder_commands(batch, final, "old")
        final["plugins"][1]["State"] = 0
        with self.assertRaises(MissingEvidence):
            check_folder_commands(batch, final, "current")

    def test_transition_stages_follow_command_receipts_and_preserve_repeated_stages(self):
        rows = with_return(retry=True)

        def sample(stage, plugin=None):
            return dict(eventCode="log", context={"pluginId": plugin} if plugin else {},
                        message=f"LOCAL transition stage={stage} elapsedMs=12.25 allocated=55 images=2 "
                                "publicationChecks=3 nativeVerifyMs=4.50")

        expanded = [sample("earlier")]
        for row in rows:
            expanded.append(row)
            msg = row["message"]
            if " dispatch before=" in msg:
                expanded.extend([sample("initial-bridges"), sample("spoof", OWNER)])
            elif msg.endswith("retry test/2"):
                expanded.extend([sample("retire-return"), sample("tween"), sample("tween")])
            elif msg.endswith("return test/3"):
                expanded.append(sample("retire-return"))
            elif msg.endswith("running first"):
                expanded.append(sample("during-song"))
        expanded.append(sample("later"))
        report = check([dict(row, sequence=i) for i, row in enumerate(expanded, 1)],
                       "sample", action="RetryAndReturn")
        stages = report["transitionStages"]
        self.assertEqual({key: [row["stage"] for row in group] for key, group in stages.items()},
                         {"requestToAccepted": ["initial-bridges"],
                          "retryToRunning": ["retire-return", "tween", "tween"],
                          "returnToVerifiedList": ["retire-return"]})
        first = stages["requestToAccepted"][0]
        self.assertEqual((first["elapsedMs"], first["allocatedBytes"], first["fullImageAudits"]), (12.25, 55, 2))
        self.assertEqual((first["publicationChecks"], first["nativeVerifyMs"]), (3, 4.5))
        self.assertLess(stages["retryToRunning"][1]["sequence"], stages["retryToRunning"][2]["sequence"])

    def test_transition_timing_rejects_incomplete_counters_and_keeps_measured_zero(self):
        rows = with_return()
        position = next(i for i, row in enumerate(rows) if " dispatch before=" in row["message"]) + 1
        prefix = "LOCAL transition stage=menu elapsedMs=10.00 allocated=0 images=0 publicationChecks=0"
        rows[position:position] = [
            dict(eventCode="log", context={}, message=prefix + suffix)
            for suffix in ("", " nativeVerifyMs=-1.00", " nativeVerifyMs=2.00 extra", " nativeVerifyMs=0.00")]
        report = check([dict(row, sequence=i) for i, row in enumerate(rows, 1)], "sample", action="Return")
        sample, = report["transitionStages"]["requestToAccepted"]
        self.assertEqual((sample["publicationChecks"], sample["nativeVerifyMs"]), (0, 0.0))

    def test_transition_timings_are_optional_and_cannot_prove_retirement(self):
        rows = with_return()
        self.assertNotIn("transitionStages", check(rows, "sample", action="Return"))
        # A truncated sample cannot substitute for the final host protection report.
        rows[-3]["message"] = "LOCAL transition stage=retire-return elapsedMs=12.00"
        with self.assertRaises(MissingEvidence):
            check(rows, "sample", action="Return")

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

    @staticmethod
    def pause_back():
        rows = with_return()
        fixture = f"[{OWNER}] sample "
        data = json.loads(rows[7]["message"].split("captured ", 1)[1])
        data.update(Skipped=True, Crashed=False, endReason="Skipped")

        def command(step, action):
            return dict(rows[5], message=fixture + "menu " + json.dumps(dict(step=step, run="first", action=action)))

        def actual(kind, evidence):
            return dict(eventCode="game.lifecycle", context={},
                        message=f"Observed lifecycle {kind}: session='test'; run=first; evidence={evidence}")

        rows[6:10] = [command(0, "Pause"), actual("Paused", "paused"), command(1, "Back"),
                      actual("RunEnded", "Accepted PauseUIControl.Back request followed by its matching original Update"),
                      dict(rows[6], message='LocalPauseBack {"localSessionId":"test","RunGeneration":2}'),
                      dict(rows[7], message=fixture + "captured " + json.dumps(data)), scene("Level", "LevelList", 7)]
        return [dict(row, sequence=i) for i, row in enumerate(rows, 1)]

    def test_back_uses_the_stock_cancel_without_a_window(self):
        rows = self.pause_back()
        report = check(rows, "sample", action="PauseBack")
        self.assertTrue(report["pauseBack"] and report["retired"])
        self.assertIsNone(report["windowId"])
        self.assertEqual("Skipped", report["result"]["endReason"])
        for i in range(5, 14):
            with self.subTest(removed=i), self.assertRaises(MissingEvidence):
                check(rows[:i] + rows[i + 1:], "sample", action="PauseBack")

    def test_title_menu_state_is_not_a_pause_command(self):
        rows = self.pause_back()
        rows[0:0] = [dict(rows[5], message=f"[{OWNER}] sample menu {opened}") for opened in (False, True)]
        rows = [dict(row, sequence=i) for i, row in enumerate(rows, 1)]
        self.assertTrue(check(rows, "sample", action="PauseBack")["pauseBack"])
        rows[0]["message"] = f"[{OWNER}] sample menu {{"
        with self.assertRaises(MissingEvidence):
            check(rows, "sample", action="PauseBack")

    def test_back_rejects_skip_another_attempt_and_result_actions(self):
        for i, old, new in ((8, '"Back"', '"Skip"'), (9, "run=first", "run=other"),
                            (9, "PauseUIControl.Back", "controller.Skip"), (10, '"test"', '"other"'),
                            (10, '"RunGeneration":2', '"RunGeneration":3'), (11, '"Skipped": true', '"Skipped": false'),
                            (12, "Scene = LevelList", "Scene = RizToolbox.LocalRetry")):
            rows = self.pause_back()
            self.assertIn(old, rows[i]["message"])
            rows[i]["message"] = rows[i]["message"].replace(old, new)
            with self.subTest(field=old), self.assertRaises(MissingEvidence):
                check(rows, "sample", action="PauseBack")
        for extra in (with_return()[6], with_return()[9]):
            rows = self.pause_back()
            rows.insert(11, extra)
            with self.assertRaises(MissingEvidence):
                check([dict(row, sequence=i) for i, row in enumerate(rows, 1)], "sample", action="PauseBack")
        with self.assertRaises(MissingEvidence):
            check(with_return(), "sample", action="PauseBack")

    def test_retry_separates_the_two_results(self):
        rows = with_return(True)
        report = check(rows, "sample", action="RetryAndReturn")
        self.assertEqual([r["result"]["RunGeneration"] for r in report["attempts"]], [2, 3])
        self.assertEqual(report["localLevelOverClaims"], 2)
        self.assertEqual(report["returnedTo"], "LevelList")
        for i in (5, 6, 7, 9, 10, 11, 12, 13, 14, 15, 16, 17):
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

    def test_return_scene_precedes_the_list_stability_check(self):
        for action, rows in (("PauseBack", self.pause_back()), ("Return", with_return())):
            if action == "Return":
                rows.insert(-3, scene("Level", "LevelList", 7))
            for i, row in enumerate(rows, 1):
                row.update(sequence=i, timestamp=f"2026-12-16T11:23:{i:02}.137Z")
            changed = next(row for row in rows if row["eventCode"] == "game.scene.changed")
            timing = check(rows, "sample", action=action)["observedLatencyMs"]
            self.assertGreater(timing["returnToListScene"], 0)
            self.assertLess(timing["returnToListScene"], timing["returnToVerifiedList"])
            for missing in ("invalid", "2026-12-16T11:23:50.137Z"):
                changed["timestamp"] = missing
                report = check(rows, "sample", action=action)["observedLatencyMs"]
                self.assertNotIn("returnToListScene", report)
                self.assertEqual(timing["returnToVerifiedList"], report["returnToVerifiedList"])

    def test_return_timing_ignores_unrelated_or_ambiguous_scenes(self):
        for extra in ([scene("Level", "LevelList", 6)], [scene("Level", "Title", 7)],
                      [scene("Level", "LevelList", 7)] * 2,
                      [dict(scene("Level", "LevelList", 7), context={"pluginId": OWNER, "sceneGeneration": 7})]):
            rows = with_return()
            rows[-3:-3] = extra
            rows = [dict(row, sequence=i, timestamp=f"2026-12-16T11:23:{i:02}.137Z") for i, row in enumerate(rows, 1)]
            timing = check(rows, "sample", action="Return")["observedLatencyMs"]
            self.assertNotIn("returnToListScene", timing)
            self.assertIn("returnToVerifiedList", timing)

    def test_command_timings_use_their_own_generations(self):
        rows = with_return(True)
        for row in rows:
            row["timestamp"] = f"2026-12-16T11:23:{row['sequence']:02}.137Z"
        first = next(row for row in rows if row["message"].endswith("running first"))
        first["timestamp"] = "2026-12-16T11:23:05.637Z"
        timing = check(rows, "sample", action="RetryAndReturn")["observedLatencyMs"]
        self.assertEqual(timing["requestToRunning"], 2500)
        self.assertEqual(timing["retryToRunning"], 3000)
        for invalid in ("missing", rows[0]["timestamp"], rows[-1]["timestamp"]):
            first["timestamp"] = invalid
            partial = check(rows, "sample", action="RetryAndReturn")["observedLatencyMs"]
            self.assertNotIn("requestToRunning", partial)
            self.assertEqual(partial["retryToRunning"], 3000)
            self.assertEqual(partial["returnToVerifiedList"], 2000)
        self.assertEqual(timing["returnToVerifiedList"], 2000)
        first["timestamp"] = "2026-12-16T11:23:05.637Z"
        rows[-2]["timestamp"] = "missing"
        report = check(rows, "sample", action="RetryAndReturn")
        self.assertTrue(report["retired"])
        self.assertNotIn("returnToVerifiedList", report["observedLatencyMs"])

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

    def test_packed_dual_difficulty_requires_exact_provider_song_and_chart(self):
        rows = with_return()
        provider = "sample.local-library"
        for row in rows:
            if "RunGeneration" in row["message"]:
                row["message"] = row["message"].replace('"' + OWNER + '"', '"' + provider + '"').replace(
                    '"tide-signal"', '"tide-signal-long"')
        report = check(rows, "sample", provider, "Return", packed=True)
        self.assertEqual(report["result"]["ChartId"], "easy")
        with self.assertRaises(MissingEvidence):
            check(rows, "sample", provider, "Return", packed=True, dense=True)
        for row in rows:
            row["message"] = row["message"].replace('"easy"', '"hard"')
        report = check(rows, "sample", provider, "Return", packed=True, dense=True)
        self.assertEqual(report["result"]["ChartId"], "hard")
        for name, packed, dense in [(OWNER, True, True), (provider, False, False), (provider, True, False)]:
            with self.subTest(name=name, packed=packed), self.assertRaises(MissingEvidence):
                check(rows, "sample", name, "Return", packed=packed, dense=dense)

    def test_exact_readback_with_zero_score(self):
        report = check(example(), "sample")
        self.assertEqual(report["officialScores"]["count"], 78)
        self.assertEqual(report["officialScores"]["recorded"], 32)
        self.assertEqual(report["officialScores"]["positive"], 29)
        self.assertEqual(report["officialScores"]["unplayed"], 46)
        self.assertEqual(report["result"]["Miss"], 3)
        self.assertEqual(report["localLevelOverClaims"], 1)

    def test_unplayed_catalog_still_compares_all_official_chart_slots(self):
        rows = example()
        for row in rows:
            row["message"] = row["message"].replace("78/32/29/", "78/0/0/")
        scores = check(rows, "sample")["officialScores"]
        self.assertEqual(scores["unplayed"], scores["count"])
        self.assertEqual(scores["recorded"], 0)

    @staticmethod
    def score_cards(rows=None, initial=None, restored=None):
        rows = with_return() if rows is None else rows
        initial = dict(charts=3, recorded=1, selected="zero", labels=4) | (initial or {})
        restored = dict(charts=5, recorded=2, selected="positive", labels=4) | (restored or {})
        for index, name, card in ((2, "official-card", initial), (-1, "restored-card", restored)):
            rows.insert(index, dict(rows[0], message=f"[{OWNER}] sample {name} " + json.dumps(card)))
        return [dict(row, sequence=i, sessionId="host") for i, row in enumerate(rows, 1)]

    def test_empty_song_is_valid_on_both_new_and_active_profiles(self):
        empty = dict(recorded=0, selected="unplayed")
        for prefix in ("78/0/0/", "78/32/29/"):
            rows = self.score_cards(initial=empty, restored=empty)
            for row in rows:
                row["message"] = row["message"].replace("78/32/29/", prefix)
            with self.subTest(prefix=prefix):
                result = check(rows, "sample", action="Return", score_card=True)
                for key in ("scoreCard", "restoredCard"):
                    self.assertEqual(result[key]["recorded"], 0)
                    self.assertEqual(result[key]["selected"], "unplayed")

    def test_bad_official_score_counts_even_with_matching_digests(self):
        for prefix in ("0/0/0/", "78/79/29/", "78/0/1/", "78/32/33/", "78/", "78/32/"):
            rows = example()
            for row in rows:
                row["message"] = row["message"].replace("78/32/29/", prefix)
            with self.subTest(prefix=prefix), self.assertRaises(MissingEvidence):
                check(rows, "sample")

    def test_score_cards_allow_a_different_song_after_each_return_path(self):
        for action, rows in (("Return", with_return()), ("RetryAndReturn", with_return(True)),
                             ("PauseBack", self.pause_back())):
            with self.subTest(action=action):
                report = check(self.score_cards(rows), "sample", action=action, score_card=True)
                self.assertEqual(report["scoreCard"], dict(charts=3, recorded=1, selected="zero", labels=4))
                self.assertEqual(report["restoredCard"], dict(charts=5, recorded=2, selected="positive", labels=4))
        with self.assertRaisesRegex(MissingEvidence, "requires a return"):
            check(self.score_cards(example()), "sample", action="Observe", score_card=True)

    def test_score_cards_are_unique_and_tied_to_their_selection(self):
        for index, name in ((2, "official-card"), (-2, "restored-card")):
            rows = self.score_cards()
            for copies in (0, 2):
                changed = rows.copy()
                changed[index:index + 1] = [rows[index]] * copies
                with self.subTest(name=name, copies=copies), self.assertRaisesRegex(MissingEvidence, name):
                    check([dict(row, sequence=i) for i, row in enumerate(changed, 1)], "sample", action="Return", score_card=True)
            for other in ((0, 3) if index == 2 else (-3, -1)):
                changed = self.score_cards()
                changed[index]["message"], changed[other]["message"] = changed[other]["message"], changed[index]["message"]
                with self.subTest(name=name, other=other), self.assertRaisesRegex(MissingEvidence, name):
                    check(changed, "sample", action="Return", score_card=True)

    def test_restored_card_must_come_from_the_same_plugin_activation_and_host(self):
        for change in (dict(context={"pluginId": "other"}), dict(sessionId="other"), dict(eventCode="game.lifecycle"),
                       dict(message=f"[{OWNER}] sample restored-card {{")):
            rows = self.score_cards()
            rows[-2].update(change)
            with self.subTest(change=change), self.assertRaises(MissingEvidence):
                check(rows, "sample", action="Return", score_card=True)
        rows = self.score_cards()
        rows[-2]["message"] = rows[-2]["message"].replace("sample ", "other ")
        with self.assertRaises(MissingEvidence):
            check(rows, "sample", action="Return", score_card=True)

    def test_each_score_card_must_agree_with_the_official_catalog(self):
        for which in ("initial", "restored"):
            for invalid in (dict(charts=0), dict(charts=33), dict(recorded=6), dict(recorded=True), dict(recorded=0),
                            dict(selected="unplayed", recorded=-1), dict(selected="unplayed", recorded=3, charts=3),
                            dict(selected="other"), dict(labels=3), dict(labels=4.0)):
                with self.subTest(which=which, invalid=invalid), self.assertRaises(MissingEvidence):
                    check(self.score_cards(**{which: invalid}), "sample", action="Return", score_card=True)
            for prefix, kind in (("78/32/32/", "zero"), ("78/32/0/", "positive"), ("78/78/29/", "unplayed")):
                valid = dict(charts=2, recorded=2, selected="zero" if kind == "positive" else "positive")
                cards = dict(initial=valid, restored=valid)
                cards[which] = dict(selected=kind)
                rows = self.score_cards(**cards)
                for row in rows:
                    row["message"] = row["message"].replace("78/32/29/", prefix)
                with self.subTest(which=which, kind=kind), self.assertRaises(MissingEvidence):
                    check(rows, "sample", action="Return", score_card=True)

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

    def test_focus_attribution_survives_failure_without_confirming_playback(self):
        rows = example()[:4]
        def add(message, plugin=None):
            rows.append(dict(sequence=len(rows) + 1, eventCode="log", context={"pluginId": plugin}, message=message))
        actual = 'LOCAL focus kind=Paused run=one revision=17 {"application.isFocused":"false","eventSystem.isFocused":"true"}'
        add(actual.replace("Paused", "RunStarted"))
        add(f"[{OWNER}] sample running one", OWNER)
        add(actual, "unrelated")
        add(actual.replace("run=one", "run=two"))
        add(actual)
        add(actual.replace("Paused", "Resumed").replace('"false"', '"unsupported"'))
        add("LOCAL focus kind=Paused run=one revision=18 unavailable")
        add(f"[{OWNER}] sample finished paused again after two stock resumes", OWNER)
        add(actual)
        samples = focus_samples(rows, "sample")
        self.assertEqual([row["kind"] for row in samples], ["RunStarted", "Paused", "Resumed"])
        self.assertIs(samples[1]["applicationFocused"], False)
        self.assertIs(samples[1]["uiFocused"], True)
        self.assertIsNone(samples[-1]["applicationFocused"])
        self.assertFalse(focus_samples(rows, "different"))
        with self.assertRaisesRegex(MissingEvidence, "paused again"):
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

    def test_host_fault_before_finish_preserves_first_native_error(self):
        rows = example()[:-1]
        rows.append(dict(sequence=9, eventCode="log", context={}, level="Error",
                         message="Coroutine capture failed", exception="Named Cutout outside window\n  at Native"))
        rows.append(dict(sequence=10, eventCode="log", context={},
                         message="LOCAL host transaction work is unconfirmed"))
        with self.assertRaisesRegex(MissingEvidence, "unconfirmed.*Named Cutout outside window"):
            check(rows, "sample", action="Return")

    def test_host_fault_published_after_plugin_callback(self):
        for finished in ("finished unobserved", "finished matched after=78/32/29/" + "A" * 64):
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


class SongCycleEvidence(unittest.TestCase):
    @staticmethod
    def visit(index, generation=None, deferred=False, **result_changes):
        if generation is None:
            generation = index + 2
        result = DeferredMusicEvidence.sample() if deferred else OriginalResultPageEvidence.with_exit(False)
        rows = LocalCatalogTests.score_cards(result)
        for row in rows:
            msg = row["message"].replace("returned LevelList 7", f"returned LevelList {7 + 3 * index}")
            msg = msg.replace("running first", f"running run-{index}")
            msg = msg.replace('"RunGeneration": 2', f'"RunGeneration": {generation}')
            msg = msg.replace("return test/2", f"return test/{generation}")
            msg = msg.replace("LevelOver/2/", f"LevelOver/{generation}/")
            if "captured " in msg or msg.startswith("LocalResultDisplayed "):
                header, payload = msg.split("{", 1)
                result = json.loads("{" + payload)
                song = "tide-signal" if index % 2 else "tide-signal-long"
                result.update(Song=dict(Namespace="sample.local-library", Id=song),
                              Miss=1 if index % 2 else 14, Crashed=False, endReason="Completed")
                result.update(result_changes)
                msg = header + json.dumps(result)
            row["message"] = msg
        return rows

    @classmethod
    def stream(cls, count, changes=None):
        changes = changes or {}
        rows = [row for i in range(count) for row in cls.visit(i, **changes.get(i, {}))]
        return [dict(row, sequence=i) for i, row in enumerate(rows, 1)]

    @staticmethod
    def observations(count):
        visits = [dict(listGeneration=7 + 3 * i, result=dict(Song=dict(Id="AB"[i % 2]), ChartId="easy"))
                  for i in range(count)]
        rows = [dict(session="s", processId=7, fingerprint="f" * 64, active=["mod"], mode="Standard",
                     stage=f"{stage}-{i+1}", scene=scene, tick=10*i + j+1, generation=5+3*i + 2*j,
                     process=dict(processId=7, managedBytes=i, workingSetBytes=8, privateBytes=9,
                                  handleCount=4, gen2Collections=0),
                     resources=[dict(PluginId="mod", Scopes=1, RetainedOwnedResources=i % 2, CachedServiceViews=0)])
                for i in range(count) for j, (stage, scene) in enumerate((("playing", "Level"), ("list", "LevelList")))]
        return rows, visits

    def test_resource_trends_compare_returns_to_the_same_song(self):
        rows, visits = self.observations(21)
        rows[-1]["resources"][0]["Scopes"] += 1
        groups = summarize_returns(rows, visits, 7, "s")["bySong"]
        self.assertEqual(groups["A"]["process"]["managedBytes"], list(range(0, 21, 2)))
        self.assertEqual(groups["A"]["ownershipDelta"], {"mod": {"Scopes": 1}})
        self.assertEqual(groups["B"]["ownershipDelta"], {})

    def test_mixed_difficulties_keep_separate_counts_and_resource_baselines(self):
        hard = dict(ChartId="hard", Miss=112)
        failed = dict(hard, Miss=19, Crashed=True, endReason="Failed")
        events = self.stream(7, {2: hard, 6: failed})
        visits = check_song_cycles(events, "sample", 7, cycle_difficulties=True)["visits"]
        self.assertEqual([v["result"]["ChartId"] for v in visits],
                         ["easy", "easy", "hard", "easy", "easy", "easy", "hard"])
        self.assertEqual([v["result"]["Miss"] for v in visits], [14, 1, 112, 1, 14, 1, 19])
        self.assertEqual([v["testChart"]["scheduledTaps"] for v in visits[::2]], [14, 112, 14, 112])
        self.assertEqual(visits[-1]["testChart"]["observedMisses"], 19)
        rows, _ = self.observations(7)
        rows[-1]["resources"][0]["Scopes"] += 1
        groups = summarize_returns(rows, visits, 7, "s")["bySong"]
        self.assertEqual({key: group["process"]["managedBytes"] for key, group in groups.items()},
                         {"tide-signal-long": [0, 4], "tide-signal": [1, 3, 5], "tide-signal-long/hard": [2, 6]})
        self.assertEqual(groups["tide-signal-long"]["ownershipDelta"], {})
        self.assertEqual(groups["tide-signal-long/hard"]["ownershipDelta"], {"mod": {"Scopes": 1}})
        del visits[2]["result"]["ChartId"]
        with self.assertRaises(MissingEvidence):
            summarize_returns(rows, visits, 7, "s")

    def test_failed_hard_revisit_requires_the_matching_deferred_schedule(self):
        failed = dict(ChartId="hard", Miss=19, Crashed=True, endReason="Failed", deferred=True)
        rows = self.stream(5, {2: failed})
        visits = check_song_cycles(rows, "sample", 5, cycle_difficulties=True)["visits"]
        self.assertEqual(visits[2]["deferredMusic"], {"waitedMs": 720})
        self.assertNotIn("deferredMusic", visits[4])
        for name in ("LocalResultMusicWait ", "LocalResultMusicScheduled "):
            with self.subTest(name=name), self.assertRaises(MissingEvidence):
                check_song_cycles([r for r in rows if not r["message"].startswith(name)], "sample", 5,
                                  cycle_difficulties=True)

    def test_cycle_plan_rejects_consistent_but_unexpected_results(self):
        hard = dict(ChartId="hard", Miss=112)
        with self.assertRaises(MissingEvidence):
            check_song_cycles(self.stream(3, {2: hard}), "sample", 3)
        for changes in ({}, {0: hard}, {2: dict(ChartId="easy", Miss=112)}, {2: dict(hard, Miss=14)},
                        {2: dict(hard, Miss=113, endReason="Failed", Crashed=True)},
                        {1: dict(ChartId="hard"), 2: hard}, {1: dict(Miss=2), 2: hard},
                        {1: dict(Bad=1), 2: hard}, {1: dict(endReason="Failed", Crashed=True), 2: hard},
                        {0: dict(Miss=112), 2: hard}):
            with self.subTest(changes=changes), self.assertRaises(MissingEvidence):
                check_song_cycles(self.stream(3, changes), "sample", 3, cycle_difficulties=True)

    def test_cycle_difficulties_requires_at_least_one_hard_visit(self):
        args = ["check", "--events", ".", "--out", ".", "--session", "host", "--tag", "sample",
                "--pid", "7", "--cycle-difficulties"]
        for count in (None, 1, 2, 41):
            argv = args if count is None else args + ["--song-cycles", str(count)]
            with self.subTest(count=count), patch("sys.argv", argv), self.assertRaisesRegex(SystemExit, "--cycle-difficulties"):
                main()
        with self.assertRaises(MissingEvidence):
            check_song_cycles(self.stream(2), "sample", 2, cycle_difficulties=True)

    def test_returns_reject_stale_partial_and_foreign_mod_samples(self):
        for edit in [dict(tick=2), dict(session="other"), dict(processId=8), dict(fingerprint="b"*64),
                     dict(generation=14), dict(stage="list-1"), dict(resources=[]),
                     dict(resources=[dict(PluginId="other")]), dict(active=["other"]), dict(process={})]:
            rows, visits = self.observations(3)
            rows[-1].update(edit)
            with self.subTest(edit=edit), self.assertRaises(MissingEvidence):
                summarize_returns(rows, visits, 7, "s")

    def test_later_songs_require_a_continuously_installed_host(self):
        rows = self.stream(3)
        reports = [row for row in rows if row["message"].startswith("LocalRunComposition ")]
        self.assertEqual(len(reports), 3)
        rows.remove(reports[-1])
        rows.remove(reports[1])
        self.assertEqual(check_song_cycles(rows, "sample", 3)["switches"], 2)
        with self.assertRaises(MissingEvidence):
            check_song_cycles([r for r in rows if r is not reports[0]], "sample", 3)
        for state in (dict(installed=False, unknown=False), dict(installed=True, unknown=True)):
            bad = dict(reports[1], message="LocalRunComposition " + json.dumps(state))
            changed = sorted([*rows, bad], key=lambda row: row["sequence"])
            with self.subTest(state=state), self.assertRaises(MissingEvidence):
                check_song_cycles(changed, "sample", 3)

    def test_twenty_changes_require_twenty_one_complete_visits(self):
        rows = self.stream(21)
        report = check_song_cycles(rows, "sample", 21)
        self.assertEqual((report["switches"], len(report["runIds"])), (20, 21))
        for count in (20, 22):
            with self.assertRaises(MissingEvidence):
                check_song_cycles(rows, "sample", count)

    def test_no_skipped_or_replayed_generation(self):
        for generation in (2, 4):
            pair = self.visit(0) + self.visit(1, generation)
            rows = [dict(row, sequence=i) for i, row in enumerate(pair, 1)]
            with self.subTest(generation=generation), self.assertRaisesRegex(MissingEvidence, "skipped or repeated"):
                check_song_cycles(rows, "sample", 2)

    def test_refuse_mixed_session_or_repeat_even_when_each_visit_passes(self):
        for old, new in (("run-1", "run-0"), ("test", "different"), ("LevelList 10", "LevelList 7"),
                         ("A" * 64, "B" * 64), ('"tide-signal"', '"tide-signal-long"')):
            rows = self.stream(2)
            for row in rows[len(rows) // 2:]:
                row["message"] = row["message"].replace(old, new)
            with self.subTest(old=old), self.assertRaises(MissingEvidence):
                check_song_cycles(rows, "sample", 2)
        rows = self.stream(2)
        rows[-1]["sessionId"] = "other"
        with self.assertRaises(MissingEvidence):
            check_song_cycles(rows, "sample", 2)

    def test_refuse_trailing_duplicate_or_gap_in_page_evidence(self):
        rows = self.stream(2)
        page = next(row for row in rows if row["message"].startswith("LocalResultDisplayed "))
        for extra in (rows + [dict(page, sequence=len(rows) + 1)], [r for r in rows if r is not page]):
            with self.assertRaises(MissingEvidence):
                check_song_cycles(extra, "sample", 2)


class LocalGameplayEvidence(unittest.TestCase):
    def test_dense_tail_uses_eight_taps_per_second(self):
        root = Path(__file__).resolve().parents[2] / "templates/riz-song"
        with tempfile.TemporaryDirectory() as directory:
            project = Path(directory) / "CatalogCheck"
            shutil.copytree(root / "assets", project / "assets")
            shutil.copyfile(root / "Plugin.cs", project / "Plugin.cs")
            extend(project, dense_tail=True)
            notes = json.loads((project / "assets/chart.json").read_text("utf-8"))["lines"][0]["notes"]
            self.assertIn("MaxHit: 112,", (project / "Plugin.cs").read_text("utf-8"))
            self.assertEqual([(n["time"], n["floorPosition"]) for n in notes],
                             [(210 + i / 4, 105 + i / 8) for i in range(112)])

    def test_tail_never_counts_unplayed_notes(self):
        result = dict(Score=0, Perfect=0, MaxPerfect=0, Miss=14, Bad=0, Crashed=False, Skipped=False, endReason="Completed")
        self.assertEqual(validate_tail(result, False)["observedMisses"], 14)
        self.assertEqual(validate_tail(dict(result, Miss=112), True)["observedMisses"], 112)
        partial = dict(result, Crashed=True, endReason="Failed", Miss=19)
        self.assertEqual(validate_tail(partial, True)["observedMisses"], 19)
        for bad in (result, dict(partial, Miss=0), dict(partial, Miss=113), dict(partial, Miss=True),
                    dict(partial, Perfect=1), dict(partial, Skipped=True), dict(partial, Crashed=False)):
            with self.subTest(bad=bad), self.assertRaises(MissingEvidence):
                validate_tail(bad, True)

    def test_generated_song_only(self):
        root = Path(__file__).resolve().parents[2] / "templates/riz-song"
        with tempfile.TemporaryDirectory() as directory:
            project = Path(directory) / "CatalogCheck"
            shutil.copytree(root / "assets", project / "assets")
            shutil.copyfile(root / "Plugin.cs", project / "Plugin.cs")
            extend(project)
            data = json.loads((project / "assets/chart.json").read_text("utf-8"))
            self.assertIn("MaxHit: 14,", (project / "Plugin.cs").read_text("utf-8"))
            self.assertEqual([n["time"] for n in data["lines"][0]["notes"]], list(range(210, 238, 2)))
            self.assertEqual(data["lines"][0]["linePoints"][-1]["floorPosition"], 120)
            with wave.open(str(project / "assets/song.wav"), "rb") as audio:
                self.assertEqual(audio.getnframes(), 120 * 24000 + 6000)
            with self.assertRaises(MissingEvidence):
                extend(project)

    @staticmethod
    def samples():
        return [dict(at=f"2026-01-01T00:00:{i:02d}+00:00", pid=20, session="local", run="one", scene="Level",
                     collector="unique", sceneId=4, dropped=0, capacity=2048, phase="Playing", paused=False,
                     chart="riztoolbox.local/fixture.local-catalog/tide-signal/chart/easy", frames=i * 64 + 1,
                     stalls=4, window=2048, p95=.4, p99=1.5, peak=5) for i in range(0, 60, 2)]

    def test_external_folder_chart_identity(self):
        root = Path(__file__).resolve().parents[2] / "templates/riz-song"
        with tempfile.TemporaryDirectory() as directory:
            project = Path(directory) / "CatalogCheck"
            shutil.copytree(root / "assets", project / "assets")
            shutil.copyfile(root / "Plugin.cs", project / "Plugin.cs")
            extend(project, both=True)
            for name, count in (("chart", 14), ("hard", 112)):
                data = json.loads((project / f"assets/{name}.json").read_text("utf-8"))
                self.assertEqual(len(data["lines"][0]["notes"]), count)
        for dense, difficulty in ((False, "easy"), (True, "hard")):
            chart = f"riztoolbox.local/sample.local-library/tide-signal-long/chart/{difficulty}"
            rows = [dict(row, chart=chart) for row in self.samples()]
            self.assertTrue(summarize(rows, 20, "local", "one", packed=True, dense=dense)["withinBudget"])
            with self.assertRaises(MissingEvidence):
                summarize(rows, 20, "local", "one", packed=True, dense=not dense)
            with self.assertRaises(MissingEvidence):
                summarize(rows, 20, "local", "one")

    def test_warmup_and_complete_windows(self):
        rows = self.samples()
        rows[0]["peak"] = 1000
        result = summarize(rows, 20, "local", "one")
        self.assertTrue(result["withinBudget"])
        self.assertEqual((result["seconds"], result["frames"], result["windows"]), (50, 3200, 10))
        rows[-1]["stalls"] = 5
        self.assertFalse(summarize(rows, 20, "local", "one")["withinBudget"])

    def test_opening_uses_observed_interval_and_separates_cumulative_counts(self):
        rows = self.samples()
        del rows[4]  # no sample at eight seconds, so the baseline is at ten
        rows[0]["peak"] = 13000  # menu/launch work still in the rolling window
        for row in rows[1:]:
            row["stalls"] += 3
        for row in rows[4:]:
            row["stalls"] += 2
        result = summarize(iter(rows), 20, "local", "one")
        self.assertEqual(result["opening"], {"seconds": 10, "frames": 640, "stallsAtLeast50Ms": 5})
        self.assertEqual(result["stallsAtLeast50Ms"], 0)
        self.assertTrue(result["withinBudget"])
        rows[-1]["stalls"] += 1
        late = summarize(rows, 20, "local", "one")
        self.assertEqual(late["opening"], result["opening"])
        self.assertEqual(late["stallsAtLeast50Ms"], 1)
        self.assertFalse(late["withinBudget"])

    def test_opening_rejects_impossible_stall_count(self):
        rows = self.samples()
        for row in rows[1:]:
            row["stalls"] += 129  # only 128 new frames
        with self.assertRaises(MissingEvidence):
            summarize(rows, 20, "local", "one")

    def test_no_cross_run_or_partial_performance(self):
        for field, value in (("run", "two"), ("collector", "other"), ("sceneId", 5), ("pid", 21), ("paused", True),
                             ("window", 2047), ("dropped", 1), ("frames", 1), ("p99", float("nan"))):
            rows = self.samples()
            rows[-1][field] = value
            with self.subTest(field=field), self.assertRaises(MissingEvidence):
                summarize(rows, 20, "local", "one")
        with self.assertRaises(MissingEvidence):
            summarize(self.samples()[:20], 20, "local", "one")

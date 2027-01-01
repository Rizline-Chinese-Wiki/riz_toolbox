"""Validate the SDK-only Tide Signal lifecycle in one isolated host session."""
import argparse
import json
from pathlib import Path
import re

from official_resume import MissingEvidence, finite_number, host_rows, integer, load, obj, record, require, timestamp

OWNER = "fixture.local-catalog"
SONG = {"Namespace": OWNER, "Id": "tide-signal"}


def focus_samples(rows, tag):
    """Keep the two sampled flags separate. Neither establishes a pause cause."""
    prefix = f"[{OWNER}] {tag} "
    events = [(row["sequence"], row["message"][len(prefix):]) for row in rows
              if row["eventCode"] == "log" and obj(row.get("context")).get("pluginId") == OWNER
              and row["message"].startswith(prefix)]
    dispatched = [seq for seq, message in events if message.startswith("dispatch ")]
    if len(dispatched) != 1:
        return []
    finished = next((seq for seq, msg in events if msg.startswith("finished ")), float("inf"))
    runs = {msg.split(" ", 1)[1] for seq, msg in events if dispatched[0] < seq < finished
            and msg.startswith(("running ", "interrupted "))}
    output = []
    for row in rows:
        if not dispatched[0] < row["sequence"] < finished or row["eventCode"] != "log" or obj(row.get("context")).get("pluginId"):
            continue
        marker = re.fullmatch(r"LOCAL focus kind=(RunStarted|Paused|Resumed) run=([^ ]+) revision=([0-9]{1,19}) (.+)",
                              row["message"])
        if not marker or marker[2] not in runs:
            continue
        try:
            sample = record(marker[4], "LOCAL focus")
        except MissingEvidence:
            continue
        def flag(name):
            value = sample.get(name)
            return value == "true" if value in ("true", "false") else None
        output.append(dict(sequence=row["sequence"], kind=marker[1], runId=marker[2], revision=int(marker[3]),
                           applicationFocused=flag("application.isFocused"), uiFocused=flag("eventSystem.isFocused")))
    return output


def transition_stages(rows, intervals):
    """Only host samples inside the matching command. No missing sample implies zero cost."""
    stages = {}
    for row in rows:
        if row["eventCode"] != "log" or obj(row.get("context")).get("pluginId"):
            continue
        sample = re.fullmatch(r"LOCAL transition stage=([a-z][a-z0-9-]{0,63}) "
                              r"elapsedMs=([0-9]{1,12}\.[0-9]{2}) allocated=([0-9]{1,19}) images=([0-9]{1,19}) "
                              r"publicationChecks=([0-9]{1,19}) nativeVerifyMs=([0-9]{1,12}\.[0-9]{2})",
                              row["message"])
        if not sample or float(sample[2]) < 10:
            continue
        for command, (begin, end) in intervals.items():
            if begin < row["sequence"] < end:
                stages.setdefault(command, []).append(dict(
                    sequence=row["sequence"], stage=sample[1], elapsedMs=float(sample[2]),
                    allocatedBytes=int(sample[3]), fullImageAudits=int(sample[4]),
                    publicationChecks=int(sample[5]), nativeVerifyMs=float(sample[6])))
                break
    return stages


def observed_latency_ms(rows, intervals, outcome, *, pause_back, list_generation):
    """Compare confirmed events only. Missing timestamps are not zero-duration operations."""
    times = {row["sequence"]: row.get("timestamp") for row in rows}

    def at(sequence):
        try:
            return timestamp(str(times.get(sequence)).replace("Z", "+00:00"))
        except MissingEvidence:
            return None

    def ms(start, end):
        return round((end - start).total_seconds() * 1000, 2)

    start, ack = map(at, intervals["requestToAccepted"])
    shown = at(outcome)
    if None in (start, ack, shown) or not start <= ack <= shown:
        return {}
    elapsed = {"requestToAccepted": ms(start, ack)}
    if not pause_back:
        # Includes the song itself and must not be presented as loading time.
        elapsed["acceptedToWindow"] = ms(ack, shown)
    if "returnToVerifiedList" not in intervals:
        return elapsed

    # The first matching Level/run snapshot does not prove the HUD is visible.
    entered = at(intervals["acceptedToRunning"][1])
    if entered is not None and ack <= entered <= shown:
        elapsed["requestToRunning"] = ms(start, entered)

    begin, end = intervals["returnToVerifiedList"]
    sent, verified = at(begin), at(end)
    if sent is None or verified is None:
        return elapsed
    if not (ack <= sent <= shown <= verified if pause_back else shown <= sent <= verified):
        return elapsed
    # Unlike the scene event, verification includes a four-second stay on the list.
    elapsed["returnToVerifiedList"] = ms(sent, verified)
    changes = [row for row in rows if begin < row["sequence"] < end
               and row["eventCode"] == "game.scene.changed" and not obj(row.get("context")).get("pluginId")]
    if len(changes) == 1 and list_scene(changes[0], list_generation):
        changed = at(changes[0]["sequence"])
        if changed is not None and sent <= changed <= verified:
            elapsed["returnToListScene"] = ms(sent, changed)
    for key in ("retryToRunning", "pauseRetryToRunning"):
        if key in intervals:
            again, running = map(at, intervals[key])
            if None not in (again, running) and shown <= again <= running <= sent:
                elapsed[key] = ms(again, running)
    return elapsed


def check_folder_commands(batch, last, session):
    """Validate both player plugins in the same session, even when one waited for a dependency."""
    expected = ("sample.local-library", "tools.local-catalog")
    require(isinstance(batch, list) and len(batch) == len(expected) and isinstance(last.get("plugins"), list),
            "Missing folder activation command results or final plugin state.")
    seen = set()
    for item, plugin in zip(batch, expected):
        result = obj(item)
        receipt = obj(result.get("Receipt"))
        command = result.get("Id")
        live = [p for p in last["plugins"] if obj(p).get("Id") == plugin]
        require(isinstance(command, str) and command and command not in seen and command == receipt.get("commandId")
                and plugin == result.get("PluginId") == receipt.get("pluginId")
                and session == result.get("SessionId") == receipt.get("sessionId")
                and result.get("Action") == receipt.get("action") == "enable"
                and result.get("Succeeded") is True and result.get("Outcome") == "succeeded"
                and receipt.get("outcome") in ("succeeded", "waiting")
                and len(live) == 1 and live[0].get("State") == 2 and live[0].get("DesiredEnabled") is True,
                f"No matching live folder activation for {plugin}.")
        seen.add(command)


def check_folder_browser(rows, after, before, *, reopening=False):
    """The browser reports catalog changes, so a remount alone need not log another revision."""
    windows, catalog = [], []
    source = "tools.local-catalog"
    prefix = f"[{source}] LocalCatalogProbe "
    for row in rows:
        seq = row["sequence"]
        if not after < seq < before or row["eventCode"] != "log" or obj(row.get("context")).get("pluginId") != source:
            continue
        message = row["message"]
        if message.startswith(prefix + "WINDOW CREATED "):
            window = record(message[len(prefix + "WINDOW CREATED "):], "browser window")
            require(window.get("scene") == "LevelList" and window.get("mount") == "game.level-list.canvas"
                    and window.get("surface") == "entry" and integer(window.get("Generation"), 1)
                    and integer(window.get("_sceneGeneration"), 1 if reopening else 0), "The browser mounted outside the original song list.")
            windows.append((seq, window["_sceneGeneration"]))
        elif message.startswith(prefix + "CATALOG "):
            state = record(message[len(prefix + "CATALOG "):], "browser listing")
            if integer(state.get("count")) and integer(state.get("indexed")) and state["indexed"] == state["count"] == 1:
                catalog.append(seq)
    require(len(windows) == 1, "Expected one folder browser window on this visit to the song list.")
    if not reopening:
        require(any(seq > windows[0][0] for seq in catalog), "The browser did not index the installed demo before launch.")
    return windows[0][1]


def direct_retry(rows, begin, end, *, paused=False):
    changes = []
    for row in rows:
        if not begin < row["sequence"] < end:
            continue
        require(not any(f"LocalCatalogProbe {kind}" in row["message"] for kind in ("WINDOW CREATED", "PAGE OPENED")),
                "Retry opened the LOCAL entry or song page.")
        if row["eventCode"] != "game.scene.changed" or obj(row.get("context")).get("pluginId"):
            continue
        match = re.search(r"PreviousScene = ([^,]+), Scene = ([^,]+), .*SceneGeneration = (\d+) \}", row["message"])
        require(match and int(match[3]) == obj(row.get("context")).get("sceneGeneration"),
                "A retry scene has no matching host generation.")
        changes.append((match[1], match[2], int(match[3])))
    # Only an active paused controller can run stock Retry. The confirmation
    # card has no such controller and still uses the LOCAL scene.
    via = "ToLevel" if paused else "RizToolbox.LocalRetry"
    require([(a, b) for a, b, _ in changes] == [("Level", via), (via, "Level")]
            and changes[0][2] > 0 and changes[1][2] == changes[0][2] + 1,
            "Expected the original Level to unload through the temporary scene, without a menu visit.")
    return changes[1][2]


def menu_commands(events):
    # The title screen also reports "menu True/False" while opening the list.
    return [(seq, record(msg[5:], "menu command")) for seq, msg in events
            if msg.startswith("menu ") and msg not in ("menu True", "menu False")]


def queued_menu_receipts(events, stages, fresh, first):
    # SDK command receipts are independent of both host lifecycle events and keyboard input.
    receipts = [(seq, record(msg.removeprefix("menu-receipt "), "menu receipt")) for seq, msg in events
                if msg.split(" ", 1)[0] == "menu-receipt"]
    require(len(receipts) == len(stages), "Expected one queued receipt per pause menu command.")
    controller = receipts[0][1].get("controller")
    requests = set()
    for i, ((sent, cmd), (received, receipt)) in enumerate(zip(stages, receipts)):
        request = cmd.get("request")
        require("dispatchMs" not in cmd and isinstance(request, str) and re.fullmatch(r"[0-9a-f]{32}", request)
                and request != "0" * 32 and request not in requests, f"Invalid or repeated queued command ID at step {i}.")
        requests.add(request)
        observed = receipt.get("observedMs")
        require(sent < received < (stages[i + 1][0] if i + 1 < len(stages) else fresh)
                and integer(receipt.get("step"), 0) and integer(receipt.get("controller"))
                and integer(receipt.get("runGeneration")) and receipt.get("dispatched") is True
                and finite_number(observed) and observed >= cmd["enqueueMs"]
                and receipt == dict(step=i, run=cmd["run"], action=cmd["action"], request=request, controller=controller,
                                    localSessionId=first["localSessionId"], runGeneration=first["RunGeneration"] + 1,
                                    state="Succeeded", dispatched=True, observedMs=observed),
                f"Missing, late or mismatched queued pause menu receipt at step {i}.")
    return [receipt for _, receipt in receipts]


def pause_sequence(rows, events, interrupted, run, fresh, *, queued_after=None):
    stages = menu_commands(events)
    timing = "enqueueMs" if queued_after is not None else "dispatchMs"
    require([cmd.get("action") for _, cmd in stages] == ["Pause", "Resume", "Pause", "Retry"]
            and all(interrupted < seq < fresh and cmd.get("run") == run and integer(cmd.get("step"), 0) and cmd["step"] == i
                    and all(finite_number(cmd.get(k)) and cmd[k] >= 0 for k in ("prepareMs", timing, "maxGapMs"))
                    for i, (seq, cmd) in enumerate(stages)), "Missing original pause, resume, second pause or retry.")
    sample = stages[2][1]
    require(all(finite_number(sample.get(k)) for k in ("gapAtMs", "windowMs"))
            and type(sample.get("ticks")) is int and type(sample.get("gapsOver50Ms")) is int
            and sample["ticks"] > 0 and 0 <= sample["gapsOver50Ms"] <= sample["ticks"]
            and 0 < sample["maxGapMs"] <= sample["gapAtMs"] <= sample["windowMs"]
            and sample["windowMs"] >= 3600 and (sample["maxGapMs"] >= 50) == (sample["gapsOver50Ms"] > 0),
            "Missing uninterrupted resume observation before the second pause.")
    facts = []
    for row in rows:
        if not interrupted < row["sequence"] < fresh or row["eventCode"] != "game.lifecycle" or obj(row.get("context")).get("pluginId"):
            continue
        match = re.match(r"Observed lifecycle (Paused|Resumed|RunEnded): .*; run=([^;]+); evidence=(.*)", row["message"])
        if match:
            require(match[2] == run, "Another run supplied the menu lifecycle events.")
            facts.append((row["sequence"], match[1], match[3]))
    require([kind for _, kind, _ in facts] == ["Paused", "Resumed", "Paused", "RunEnded"]
            and all(seq < facts[i][0] < (stages[i + 1][0] if i < 3 else fresh) for i, (seq, _) in enumerate(stages))
            and facts[-1][2].startswith("LOCAL pause Retry stopped the retained controller"),
            "Pause, resume or verified abort did not match the interrupted attempt.")
    menu = dict(run=run, commands=[value for _, value in stages],
                levelGeneration=direct_retry(rows, stages[-1][0], fresh, paused=True))
    if queued_after is not None:
        menu["receipts"] = queued_menu_receipts(events, stages, fresh, queued_after)
    return stages[-1][0], menu


def list_scene(row, generation):
    return (row["eventCode"] == "game.scene.changed" and not obj(row.get("context")).get("pluginId")
            and obj(row.get("context")).get("sceneGeneration") == generation
            and re.search(rf"PreviousScene = Level, Scene = LevelList, .*SceneGeneration = {generation} \}}",
                          row["message"]) is not None)


def pause_back_sequence(rows, events, started, run, queued, returned, generation):
    menu = menu_commands(events)
    require([cmd.get("action") for _, cmd in menu] == ["Pause", "Back"]
            and all(started < seq < queued and cmd.get("step") == i and cmd.get("run") == run
                    for i, (seq, cmd) in enumerate(menu)), "Expected Pause and Back on the same LOCAL run.")
    paused, back = (seq for seq, _ in menu)
    facts, scenes = [], []
    for row in rows:
        seq = row["sequence"]
        if not started < seq < returned or obj(row.get("context")).get("pluginId"):
            continue
        if row["eventCode"] == "game.lifecycle":
            match = re.match(r"Observed lifecycle (Paused|Resumed|RunEnded): .*; run=([^;]+); evidence=(.*)", row["message"])
            if match:
                require(match[2] == run, "Pause Back belongs to another run.")
                facts.append((seq, match[1], match[3]))
        if row["eventCode"] == "game.scene.changed":
            require(list_scene(row, generation),
                    "Pause Back did not return directly to the original song list.")
            scenes.append(seq)
    require([kind for _, kind, _ in facts] == ["Paused", "RunEnded"]
            and facts[-1][2].startswith("Accepted PauseUIControl.Back request followed by its matching original Update")
            and len(scenes) == 1 and paused < facts[0][0] < back < facts[1][0] < queued < scenes[0],
            "Expected a verified pause, native Back and direct return without a retry.")
    return back


def text_sections(events, starts, captures, displayed, retry, returning, returned):
    # Formatters run before the host mounts a label. Require a later SDK read,
    # tied to the same run, before accepting each phase as attached.
    reads = [(seq, msg) for seq, msg in events if msg.startswith("section status ")]
    require(len(reads) == 9, "Missing or repeated text section observations.")
    evidence = []
    for i, (start, message) in enumerate(starts):
        run = message.removeprefix("running ")
        def marker(expected):
            found = [seq for seq, msg in events if msg == expected]
            require(len(found) == 1, f"Expected one {expected}.")
            return found[0]

        playing, paused, resumed = (marker(f"practice sample {run} {phase}")
                                    for phase in ("playing", "paused", "resumed"))
        resume = marker(f"resume requested {run} 1")
        live, menu, back, result = reads[4*i:4*i+4]
        end = retry if i == 0 else returning
        require(start < playing < live[0] < paused < menu[0] < resume < resumed < back[0]
                < min(captures[i][0], displayed[i][0])
                and max(captures[i][0], displayed[i][0]) < result[0] < end,
                "Text readback did not follow its formatter, popup or lifecycle.")
        for (seq, actual), phase, area in ((live, "playing", "GameplayHud"), (menu, "paused", "PauseMenu"),
                                           (back, "resumed", "GameplayHud"), (result, "popup", "LocalResult")):
            require(actual == f"section status {run} {phase} {area}", "Stale or unrelated text readback.")
            evidence.append(dict(runId=run, sequence=seq, phase=phase, location=area))
    seq, message = reads[-1]
    require(returning < seq < returned and message == f"section status {run} list cleared",
            "The final text sections did not return to the waiting state on LevelList.")
    evidence.append(dict(runId=run, sequence=seq, phase="list", location=None))
    return evidence


def check_result_exit(records, music, closed):
    require(len(records) == len(music) == len(closed), "Expected one native exit per result page.")
    fades, positions = [], []
    for i, ((at, exit_info), (stop, track), (retired, page)) in enumerate(zip(records, music, closed)):
        expected = "Return" if i == len(closed) - 1 else "Retry"
        require(stop < at < retired and exit_info.get("action") == expected
                and integer(exit_info.get("RunGeneration")) and type(exit_info.get("scene")) is int
                and all(exit_info.get(k) == page[k] for k in ("localSessionId", "RunGeneration", "scene")),
                "The result exit does not match the selected action and page.")
        require(all(finite_number(exit_info.get(k)) for k in ("duration", "before", "after"))
                and abs(exit_info["duration"] - 0.3) < 1e-5
                and 0.001 < exit_info["before"] <= 1 and 0 <= exit_info["after"] <= 0.001
                and integer(exit_info.get("elapsedMs")) and exit_info["elapsedMs"] > 0,
                "The native shortcut fade did not visibly complete.")
        require(finite_number(track.get("loopSeconds")) and 0 < track["loopSeconds"] <= 25.601,
                "The scheduled LevelOver loop did not advance.")
        fades.append(exit_info["elapsedMs"])
        positions.append(track["loopSeconds"])
    return dict(pages=len(closed), fadeMs=fades, loopSeconds=positions)


def check_result_music(records, closed, action_times):
    require(len(records) == len(closed), "Expected one music receipt per LevelOver page.")
    durations = []
    for (seq, music), (retired, page), pressed in zip(records, closed, action_times):
        require(pressed < seq < retired and integer(music.get("RunGeneration"))
                and type(music.get("scene")) is int
                and all(music.get(key) == page[key] for key in ("localSessionId", "RunGeneration", "scene")),
                "The music receipt belongs to another page or arrived after scene retirement.")
        require(all(finite_number(music.get(key)) for key in ("dsp", "start", "loop", "duration", "volume"))
                and 0 <= music["volume"] <= 1 and music.get("volumeMatched") is True
                and music["dsp"] >= 0 and music["duration"] > 0
                and abs(music["start"] - music["dsp"] - 0.2) < 1e-6
                and abs(music["loop"] - music["start"] - music["duration"]) < 1e-5,
                "LevelOver music did not use the game volume and shared DSP schedule.")
        require(music.get("playing") is True and music.get("stopped") is True,
                "LevelOver music was not observed playing and then stopped on departure.")
        durations.append(music["duration"])
    return dict(pages=len(closed), introSeconds=durations)


def check_deferred_music(waits, schedules, running, displayed, returning, page, music):
    require(len(waits) == len(schedules) == 1, "Expected one music wait and one deferred schedule.")
    waiting, wait = waits[0]
    scheduled, start = schedules[0]
    # The SDK polls every 250 ms. Its independent capture can follow Show.
    # The host wait, display and schedule must stay inside this exact run.
    require(running < waiting < displayed < scheduled < returning,
            "Deferred music did not span the original result display before Return.")
    require(all(integer(row.get("RunGeneration")) and type(row.get("scene")) is int
                and all(row.get(key) == page[key] for key in ("localSessionId", "RunGeneration", "scene"))
                for row in (wait, start)), "Deferred music belongs to a different LOCAL page.")
    elapsed = start.get("waitedMs")
    require(integer(elapsed) and elapsed <= 20000 and start.get("levelPlaying") is False
            and finite_number(start.get("dsp")) and start["dsp"] == music["dsp"],
            "Missing a bounded wait, idle level audio or the exact deferred DSP schedule.")
    return dict(waitedMs=elapsed)


def check(rows, tag, provider=OWNER, action="Observe", *, packed=False, dense=False, folder_activation=False,
          pause_retry=False, queued_retry=False, check_text_sections=False, result_page=False, result_music=False,
          result_exit=False, score_card=False, deferred_music=False, continuing=False):
    if deferred_music:
        require(action == "Return" and result_page and result_music and result_exit,
                "Deferred music requires Return and explicit result page, music and exit checks.")
        require(rows and isinstance(rows[0].get("sessionId"), str) and rows[0]["sessionId"]
                and all(row.get("sessionId") == rows[0]["sessionId"] for row in rows),
                "Deferred music must come from one host session.")
    result_music = result_music or result_exit
    result_page = result_page or result_music
    require(not result_page or action in ("Return", "RetryAndReturn"),
            "Verify the original result page with an explicit return.")
    require(not packed or provider == "sample.local-library" and action == "Return",
            "A packed LOCAL run needs the external provider and an independent return.")
    require(not dense or packed, "The Hard chart belongs to the packed fixture.")
    expected_song = dict(SONG, Namespace=provider, Id="tide-signal-long" if packed else SONG["Id"])
    expected_chart = "hard" if dense else "easy"
    pause_back = action == "PauseBack"
    require(action in ("Observe", "Return", "RetryAndReturn", "PauseBack"), "Unknown LOCAL action.")
    require(not score_card or action in ("Return", "RetryAndReturn", "PauseBack"),
            "Score card verification requires a return to LevelList.")
    require(not queued_retry or pause_retry, "Queued retry requires --test-pause-retry.")
    require(not pause_retry or action == "RetryAndReturn", "Pause retry needs a preceding LOCAL result retry.")
    prefix = f"[{OWNER}] {tag} "
    events = [(row["sequence"], row["message"][len(prefix):]) for row in rows
              if row["eventCode"] == "log" and obj(row.get("context")).get("pluginId") == OWNER
              and row["message"].startswith(prefix)]

    def once(name):
        matches = [(seq, msg) for seq, msg in events if msg.split(" ", 1)[0] == name]
        require(len(matches) == 1, f"Expected one {name} for this activation, found {len(matches)}.")
        return matches[0]

    def native(name):
        return [(r["sequence"], record(r["message"][len(name) + 1:], name)) for r in rows
                if r["eventCode"] == "log" and not obj(r.get("context")).get("pluginId")
                and r["message"].startswith(name + " ")]

    require(events, "No events from this LOCAL activation.")
    # The host may publish the launch failure immediately after notifying the
    # plugin. Include that final tick, but only from this isolated run's host.
    host_fault = next((row for row in rows
                       if row["sequence"] >= events[0][0] and row["eventCode"] == "log"
                       and not obj(row.get("context")).get("pluginId")
                       and row["message"].startswith(("LOCAL scene handoff failed", "LOCAL composition responsibility retained",
                                                      "LOCAL host transaction work is unconfirmed", "LOCAL result button failed",
                                                      "LOCAL result page could not be verified", "LOCAL result page cleanup failed"))), None)
    if host_fault:
        # A failed return may leave the plugin waiting forever for a new run.
        # Keep the originating observation error even without a finish marker.
        cause = next((str(row["exception"]).splitlines()[0] for row in rows
                      if events[0][0] <= row["sequence"] < host_fault["sequence"]
                      and row.get("level") == "Error" and row.get("exception")
                      and not obj(row.get("context")).get("pluginId")), "")
        details = f" Earlier host error: {cause[:500]}" if cause else ""
        raise MissingEvidence(f"First host failure: {host_fault['message'][:900]}{details}")
    finished, after = once("finished")
    if not after.startswith("finished matched after="):
        raise MissingEvidence(f"LOCAL fixture reported: {after[:350]}")
    selected, selection = once("selected")
    requested, before = once("dispatch")
    accepted, receipt = once("accepted")
    require(selected < requested < accepted < finished and receipt == "accepted" and selection == "selected",
            "The LOCAL launch events are out of order.")
    digest = re.fullmatch(r"dispatch before=([1-9][0-9]{0,4})/([0-9]{1,5})/([0-9]{1,5})/([0-9A-F]{64})", before)
    require(digest and after == "finished matched after=" + before.split("=", 1)[1],
            "The before and after official score samples are missing or differ.")
    slots, recorded, positive = map(int, digest.groups()[:3])
    require(positive <= recorded <= slots <= 20000, "Invalid official score counts.")
    count = 2 if action == "RetryAndReturn" else 1
    captures = [(seq, msg) for seq, msg in events if msg.startswith("captured ")]
    displayed = native("LocalResultDisplayed")
    backs = native("LocalPauseBack")
    require(len(backs) == int(pause_back) and len(displayed) == count - int(pause_back) and len(captures) == count,
            "Expected one SDK result and exactly the requested presentation or direct Back.")
    outcomes = backs if pause_back else displayed
    result_page = result_page or any(view.get("surface") == "LevelOverControl.SetDetails" for _, view in displayed)
    attempts = []
    for (captured, result), (shown, view) in zip(captures, outcomes):
        sdk = record(result.removeprefix("captured "), "SDK result")
        window = view.copy()
        window_id = window.pop("windowId", None)
        generation = sdk.get("RunGeneration")
        require(accepted < captured < finished and accepted < shown < finished
                and integer(generation) and sdk.get("Song") == expected_song and sdk.get("ChartId") == expected_chart
                and integer(sdk.get("SongRevision")) and isinstance(sdk.get("localSessionId"), str)
                and sdk["localSessionId"]
                and all(integer(sdk.get(k), 0) for k in ("Score", "MaxPerfect", "Perfect", "Bad", "Miss"))
                and finite_number(sdk.get("RawCompletion")) and type(sdk.get("Skipped")) is bool
                and type(sdk.get("Crashed")) is bool and isinstance(sdk.get("endReason"), str) and sdk["endReason"],
                "The SDK result does not identify a complete Tide Signal run.")
        if pause_back:
            require(shown < captured and sdk["Skipped"] and not sdk["Crashed"] and sdk["endReason"] == "Skipped"
                    and view == dict(localSessionId=sdk["localSessionId"], RunGeneration=generation),
                    "Pause Back needs the same skipped capture and no result window.")
        elif result_page:
            require(window.pop("surface", None) == "LevelOverControl.SetDetails"
                    and isinstance(window_id, str)
                    and re.fullmatch(rf"LevelOver/{generation}/-?[1-9][0-9]*", window_id)
                    and integer(window.get("RunGeneration")) and window == sdk,
                    "Missing original LevelOver controls for this LOCAL result.")
        else:
            require(window.pop("surface", None) == "WindowCanvasControl.PopupWindow",
                    "Missing confirmation from the original game popup.")
            require(window_id == f"framework.local-result/local-result-{generation}" and window == sdk,
                    "The window and SDK result do not identify the same complete Tide Signal run.")
        attempts.append(dict(result=sdk, windowId=window_id))
    list_generation = None
    commands = [(seq, msg) for seq, msg in events if msg.split(" ", 1)[0] in ("retry", "return", "returned")]
    if action == "Observe":
        require(not commands, "Unexpected command in a read-only observation.")
    else:
        starts = [(seq, msg) for seq, msg in events if msg.startswith("running ")]
        require(len(starts) == count and len({msg for _, msg in starts}) == count
                and all(re.fullmatch(r"running \S+", msg) and accepted < seq < min(captures[i][0], outcomes[i][0])
                        for i, (seq, msg) in enumerate(starts)), "The LOCAL starts were missing, repeated or late.")
        if count == 2:
            first, second = (attempt["result"] for attempt in attempts)
            retry, message = once("retry")
            require(message == f"retry {first['localSessionId']}/{first['RunGeneration']}"
                    and max(captures[0][0], displayed[0][0]) < retry < starts[1][0]
                    and first["localSessionId"] == second["localSessionId"] and first["RunGeneration"] < second["RunGeneration"]
                    and first["SongRevision"] == second["SongRevision"], "Retry must use the same session and revision with a fresh generation.")
            next_start = starts[1][0]
            if pause_retry:
                next_start, interrupted = once("interrupted")
                run = interrupted.removeprefix("interrupted ")
                require(re.fullmatch(r"[0-9a-f]{32}", run) and all(s != "running " + run for _, s in starts)
                        and retry < next_start < starts[1][0] and first["RunGeneration"] + 2 == second["RunGeneration"],
                        "The interrupted attempt does not separate the completed attempts.")
                menu_retry, menu = pause_sequence(rows, events, next_start, run, starts[1][0],
                                                  queued_after=first if queued_retry else None)
                adopted = native("LocalStockPauseRetry")
                require(len(adopted) == 1 and menu_retry < adopted[0][0] < starts[1][0]
                        and adopted[0][1] == dict(localSessionId=first["localSessionId"], RunGeneration=first["RunGeneration"] + 1,
                                                  SongRevision=first["SongRevision"], ChartId=first["ChartId"],
                                                  entry="NormalModeInLevelController.Retry", stage="StartCoroutine_Auto"),
                        "Missing the original controller unload for this interrupted song and generation.")
                menu["handoff"] = adopted[0][1]
            retry_level = direct_retry(rows, retry, next_start)
        returned, at_list = once("returned")
        require(re.fullmatch(r"returned LevelList [1-9][0-9]*", at_list) and returned < finished,
                "Missing the verified final list.")
        list_generation = int(at_list.split()[-1])
        if pause_back:
            require(len(commands) == 1 and captured < returned, "Back must not dispatch a result action.")
            returning = pause_back_sequence(rows, events, starts[0][0], starts[0][1].split()[1],
                                           shown, returned, list_generation)
        else:
            returning, message = once("return")
            require(len(commands) == count + 1 and message == f"return {sdk['localSessionId']}/{sdk['RunGeneration']}"
                    and max(captures[-1][0], displayed[-1][0]) < returning < returned,
                    "The final result was not returned to the song list.")
    runtime = native("LocalRunComposition")
    if continuing:
        # LocalRunProtectionModule only logs a change. An uninterrupted later visit
        # must have a confirmed host state from before this request and no loss since.
        installed = (runtime and runtime[0][0] < requested
                     and all(state.get("installed") is True for _, state in runtime))
    else:
        installed = any(requested < seq < finished and state.get("installed") is True for seq, state in runtime)
    require(installed and all(state.get("unknown") is False for _, state in runtime),
            "LOCAL composition was never confirmed or entered an unknown state.")
    gates = native("LocalRunProtection")
    before_launch = [state for seq, state in gates if seq < requested]
    after_launch = [state for seq, state in gates if accepted < seq < finished]
    require(before_launch and before_launch[-1].get("AllGatesInstalled") is True,
            "The five LOCAL gates were not installed before dispatch.")
    for seq, state in gates:
        boundaries = state.get("Boundaries")
        require(state.get("CleanupUnknown") is False and state.get("HandlerWorkUnknown") is False
                and not state.get("Failure") and isinstance(boundaries, list)
                and all(isinstance(b, dict) and integer(b.get("Boundary"), 0) for b in boundaries)
                and sorted(b["Boundary"] for b in boundaries) == list(range(5))
                and all(b.get("Faults") == b.get("WrongThreadClaims") == 0 for b in boundaries)
                and all(integer(b.get(k), 0) for b in boundaries for k in
                        ("NativeCalls", "OriginalCalls", "Claimed", "Skipped")),
                f"Invalid LOCAL protection snapshot at sequence {seq}.")
    require(after_launch and all(s.get("AllGatesInstalled") is True for s in after_launch),
            "Missing LOCAL protection after acceptance.")
    # LocalBoundaryKind.ResultStart and ControllerLevelOver. Check the changes
    # for this request only. Installed hooks alone do not prove isolation.
    def counters(state, kind):
        return next(b for b in state["Boundaries"] if b["Boundary"] == kind)

    def delta(kind, key):
        return counters(after_launch[-1], kind)[key] - counters(before_launch[-1], kind)[key]

    terminal = delta(4, "NativeCalls")
    require(terminal >= count and terminal == delta(4, "Claimed") == delta(4, "Skipped")
            and delta(4, "OriginalCalls") == delta(1, "OriginalCalls") == 0,
            "No matching LOCAL LevelOver claim or an original result write path ran.")
    report = dict(launched=True, result=sdk, windowId=window_id, protection=True,
                  localLevelOverClaims=terminal, originalResultCalls=0,
                  officialScores=dict(count=slots, recorded=recorded, positive=positive, unplayed=slots - recorded,
                                      sha256=digest[4], unchanged=True))
    if score_card:
        require(all(row.get("sessionId") == rows[0].get("sessionId") for row in rows),
                "Score card verification spans different host sessions.")

        def card_summary(name, begin, end):
            at, msg = once(name)
            require(begin < at < end, f"{name} was outside its LevelList selection.")
            card = record(msg[len(name) + 1:], name)
            require(integer(card.get("charts")) and card["charts"] <= min(32, slots)
                    and integer(card.get("recorded"), 0) and card["recorded"] <= min(recorded, card["charts"])
                    and card["charts"] - card["recorded"] <= slots - recorded
                    and card.get("selected") in ("positive", "zero", "unplayed")
                    and integer(card.get("labels")) and card["labels"] == 4,
                    f"Invalid {name} counts or selected chart.")
            if card["selected"] == "unplayed":
                require(card["recorded"] < card["charts"], f"{name} counted an unplayed chart as a personal best.")
            else:
                require(card["recorded"] > 0 and (positive > 0 if card["selected"] == "positive" else recorded > positive),
                        f"The {name} best does not belong to the observed catalog.")
            return {k: card[k] for k in ("charts", "recorded", "selected", "labels")}

        # The game may select a different song when the list reopens.
        report["scoreCard"] = card_summary("official-card", selected, requested)
        report["restoredCard"] = card_summary("restored-card", returned, finished)
    if result_page:
        for kind, name, expected in ((1, "Start", count), (2, "Retry", count - 1), (3, "Back", int(action != "Observe"))):
            require(delta(kind, "NativeCalls") == delta(kind, "Skipped") == delta(kind, "Claimed") == expected
                    and delta(kind, "OriginalCalls") == 0,
                    f"Expected {expected} protected LevelOver.{name} callback(s) and no official write path.")
        report["resultPage"] = dict(surface="LevelOverControl.SetDetails", claims=count, retired=0,
                                    retries=count - 1, returns=int(action != "Observe"))
    if action != "Observe":
        report["runIds"] = [msg.split(" ", 1)[1] for _, msg in starts]
        retired = [(seq, state) for seq, state in gates if returning < seq < finished]
        require(retired and retired[-1][1].get("UnretiredSessions") == 0
                and retired[-1][1].get("HandlerWorkPending") is False,
                "Return did not retire the LOCAL session and its outstanding work.")
        report.update(resultAction=action, attempts=attempts, returnedTo="LevelList", retired=True)
        if result_page:
            closed = native("LocalResultPageRetired")
            require(len(closed) == count, "A LevelOver page is stale or was retired twice.")
            for index, ((seq, receipt), attempt) in enumerate(zip(closed, attempts)):
                source = attempt["result"]
                begin, end = (retry, next_start) if index == 0 and count == 2 else (returning, returned)
                require(begin < seq < end and integer(receipt.get("RunGeneration")) and type(receipt.get("scene")) is int
                        and receipt == dict(localSessionId=source["localSessionId"],
                        RunGeneration=source["RunGeneration"], scene=int(attempt["windowId"].split("/")[-1])),
                        "LevelOver or its shortcut canvas did not retire before the next run or song selection.")
            report["resultPage"]["retired"] = len(closed)
            if result_music:
                actions = (retry, returning) if count == 2 else (returning,)
                music = native("LocalResultMusic")
                report["resultMusic"] = check_result_music(music, closed, actions)
                if result_exit:
                    report["resultExit"] = check_result_exit(native("LocalResultOutro"), music, closed)
                # A Hard revisit may finish after the level audio or fail while it is still playing.
                # If the game deferred the intro, require both matching receipts for that visit.
                if deferred_music or (dense and continuing and (native("LocalResultMusicWait")
                                                               or native("LocalResultMusicScheduled"))):
                    require(sdk["endReason"] == "Failed" and sdk["Crashed"] is True and sdk["Skipped"] is False,
                            "Deferred music requires a failed, unskipped LOCAL attempt.")
                    report["deferredMusic"] = check_deferred_music(
                        native("LocalResultMusicWait"), native("LocalResultMusicScheduled"),
                        starts[0][0], displayed[0][0], returning, closed[0][1], music[0][1])
        if pause_back:
            require(terminal == 1 and all(delta(i, "NativeCalls") == 0 for i in range(4)),
                    "Unexpected retry, result scene or repeated terminal during pause Back.")
            report["pauseBack"] = True
        if count == 2:
            report["retryLevelGeneration"] = retry_level
            require(list_generation > retry_level, "The list generation predates the retried Level.")
        if pause_retry:
            # The input is first claimed. After the call drains, only the same
            # controller is allowed through once. Result write gates stay closed.
            require(delta(0, "NativeCalls") == 2 and delta(0, "Claimed") == delta(0, "Skipped") == 1
                    and delta(0, "OriginalCalls") == 1 and terminal == count
                    and retry_level < menu["levelGeneration"] < list_generation,
                    "No single isolated pause retry or an unexpected result for the interrupted run.")
            report["pauseRetry"] = menu
    if folder_activation:
        require(provider == "sample.local-library" and not packed and action != "Observe",
                "Browser activation requires a short folder song and a return to the original list.")
        waits = [seq for seq, msg in events if msg == "waiting for folder import"]
        require(len(waits) == 1 and waits[0] < selected,
                "The fixture must reach the empty song list before enabling the two folder plugins.")
        opened = check_folder_browser(rows, waits[0], requested)
        reopened = check_folder_browser(rows, returning, finished, reopening=True)
        require(opened < reopened == list_generation, "The folder browser did not reopen in the returned scene.")
        report["folderBrowser"] = dict(initialSceneEvent=opened or None, returnedScene=reopened, indexed=1)
    if check_text_sections:
        require(action == "RetryAndReturn" and not pause_retry, "Text checks require two completed attempts.")
        report["textSections"] = text_sections(events, starts, captures, displayed, retry, returning, returned)
    intervals = {"requestToAccepted": (requested, accepted)}
    if action != "Observe":
        intervals["acceptedToRunning"] = (accepted, starts[0][0])
        if count == 2:
            intervals["retryToRunning"] = (retry, next_start)
            if pause_retry:
                intervals["pauseRetryToRunning"] = (menu_retry, starts[1][0])
        intervals["returnToVerifiedList"] = (returning, returned)
    stages = transition_stages(rows, intervals)
    if stages:
        report["transitionStages"] = stages
    timings = observed_latency_ms(rows, intervals, outcomes[0][0], pause_back=pause_back,
                                  list_generation=list_generation)
    if timings:
        report["observedLatencyMs"] = timings
    return report


def check_song_cycles(rows, tag, count, *, cycle_difficulties=False):
    """Check every return as a complete launch, retaining its original host evidence."""
    from local_soak import validate_tail

    require((3 if cycle_difficulties else 2) <= count <= 40, "Unexpected LOCAL song cycle count.")
    require(rows and rows[0].get("sessionId")
            and all(r.get("sessionId") == rows[0]["sessionId"] for r in rows),
            "Missing or mixed LOCAL session for song cycles.")
    prefix = f"[{OWNER}] {tag} "
    def marker(row, name):
        return (row["eventCode"] == "log" and obj(row.get("context")).get("pluginId") == OWNER
                and row["message"].startswith(prefix + name + " "))

    ends = [i + 1 for i, row in enumerate(rows) if marker(row, "finished")]
    require(len(ends) == count, f"Expected {count} complete LOCAL visits, found {len(ends)}.")
    ends[-1] = len(rows)  # Include trailing faults or unexpected extra starts.
    start, list_scene = 0, 0
    baseline = {}
    visits, runs = [], set()
    for n, end in enumerate(ends):
        # Carry the last actual host reports, including their original sequence.
        part = sorted(baseline.values(), key=lambda row: row["sequence"]) + rows[start:end]
        # The third visit of each four is the long Hard chart, regardless of the reported result.
        packed = n % 2 == 0
        dense = cycle_difficulties and n % 4 == 2
        visit = check(part, tag, "sample.local-library", "Return", packed=packed, dense=dense, continuing=n > 0,
                      score_card=True, result_page=True, result_music=True, result_exit=True)
        scene = int(next(r["message"] for r in part if marker(r, "returned")).split()[-1])
        run, = visit["runIds"]
        result = visit["result"]
        require(scene > list_scene and run not in runs, "Song switch reused an earlier scene or run.")
        if visits:
            # The registry owns a single session ID. Each launch advances its generation.
            previous = visits[-1]["result"]
            require(result["localSessionId"] == previous["localSessionId"]
                    and result["RunGeneration"] == previous["RunGeneration"] + 1,
                    "LOCAL registry changed, or a song launch was skipped or repeated.")
        require(visit["localLevelOverClaims"] == 1 and visit["resultPage"]["retired"] == 1,
                "Expected one terminal callback and one closed result page per song.")
        require(not visits or visit["officialScores"] == visits[0]["officialScores"],
                "Official score digest changed between songs.")
        if packed:
            visit["testChart"] = validate_tail(result, dense)
        else:
            require(result["Miss"] == 1 and all(result[k] == 0 for k in ("Score", "Perfect", "MaxPerfect", "Bad"))
                    and result["endReason"] == "Completed"
                    and not result["Skipped"] and not result["Crashed"], "Expected the untouched one-note fixture.")
        runs.add(run)
        list_scene = scene
        visit["listGeneration"] = scene
        visits.append(visit)
        start = end
        for row in part:
            if row["eventCode"] == "log" and not obj(row.get("context")).get("pluginId"):
                key = row["message"].partition(" ")[0]
                if key in ("LocalRunProtection", "LocalRunComposition"):
                    baseline[key] = row
    return dict(songs=count, switches=count - 1, visits=visits,
                runIds=[v["runIds"][0] for v in visits], officialScores=visits[0]["officialScores"])


def check_observers(rows, report, score_mode):
    """Compare read-only be.789 callbacks with the host and the SDK fixture in this session."""
    expected_runs = report.get("runIds")
    attempts = report.get("attempts")
    require(score_mode in ("hidden", "shown") and expected_runs and attempts
            and len(attempts) == len(expected_runs) == len(set(expected_runs)),
            "Observer checks require distinct completed LOCAL attempts.")
    # RunFinished carries a result. A pause retry only has a RunStarted event
    # followed by the verified abort in pause_sequence, never a zero score.
    interrupted = obj(report.get("pauseRetry")).get("run")
    boundaries = [(start, run) for run in expected_runs for start in (True, False)]
    if "pauseRetry" in report:
        require(len(expected_runs) == 2 and isinstance(interrupted, str) and interrupted
                and interrupted not in expected_runs, "Missing or reused interrupted run ID.")
        boundaries.insert(2, (True, interrupted))
    host = [row for row in rows if not obj(row.get("context")).get("pluginId")]
    ready = "Settings, Sessions and Summary loaded under the existing host."
    expected = [f"Settings loaded, ShowScore={score_mode == 'shown'}.", ready]
    callbacks = []
    scenes = []
    runs = []
    for row in host:
        message = row["message"]
        code = row["eventCode"]
        if code == "log":
            require(not message.startswith(("BepInEx event callback failed.", "[be.789] Optional observers unavailable.")),
                    "The be.789 loader or a callback failed.")
            if message.startswith("[be.789] "):
                callbacks.append(message.removeprefix("[be.789] ").rstrip())
            continue
        if ready not in callbacks:
            continue
        context = obj(row.get("context"))
        if code == "game.scene.changed":
            match = re.search(r", Scene = ([^,]+), .*SceneGeneration = (\d+) \}", message)
            require(match and int(match[2]) == context.get("sceneGeneration"), "Invalid host scene for observers.")
            scenes.append(match[1])
            expected.append(f"Scene {match[2]} {match[1]}")
        elif code in ("game.run.started", "game.run.finished"):
            run = context.get("runId")
            start = code == "game.run.started"
            require(run in expected_runs or (start and interrupted and run == interrupted),
                    "The host run does not match the SDK result or verified pause retry.")
            runs.append((start, run))
            suffix = ""
            if not start and score_mode == "shown":
                suffix = f" score={attempts[expected_runs.index(run)]['result']['Score']}"
            expected.append(f"{'Started' if start else 'Finished'} {run}{suffix}")
    require("Level" in scenes and scenes[-1] == "LevelList", "Missing be.789 gameplay or return scene.")
    require(runs == boundaries, "Observer run boundaries differ from the SDK.")
    require(callbacks == expected, "Missing, repeated, misconfigured or out-of-order be.789 callbacks.")
    summary = dict(plugins=3, scenes=len(scenes), runs=len(expected_runs), scoreMode=score_mode)
    if interrupted:
        summary["interruptedRun"] = interrupted
    return summary


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--events", type=Path, required=True)
    parser.add_argument("--out", type=Path, required=True)
    parser.add_argument("--session", required=True)
    parser.add_argument("--tag", required=True)
    parser.add_argument("--pid", type=int, required=True)
    parser.add_argument("--provider", choices=(OWNER, "sample.local-library"), default=OWNER)
    parser.add_argument("--result-action", choices=("Observe", "Return", "RetryAndReturn", "PauseBack"), default="Observe")
    parser.add_argument("--long-chart", action="store_true")
    parser.add_argument("--dense-tail", action="store_true")
    parser.add_argument("--test-folder-activation", action="store_true")
    parser.add_argument("--test-pause-retry", action="store_true")
    parser.add_argument("--test-queued-retry", action="store_true",
                        help="Verify queued SDK receipts in addition to --test-pause-retry.")
    parser.add_argument("--check-text-sections", action="store_true")
    parser.add_argument("--test-result-page", action="store_true")
    parser.add_argument("--test-result-music", action="store_true")
    parser.add_argument("--test-result-exit", action="store_true")
    parser.add_argument("--test-deferred-result-music", action="store_true")
    parser.add_argument("--test-score-card", action="store_true")
    parser.add_argument("--observer-score", choices=("hidden", "shown"))
    parser.add_argument("--song-cycles", type=int, default=1)
    parser.add_argument("--cycle-difficulties", action="store_true",
                        help="Repeat long Easy, short Easy, long Hard, short Easy for 3 to 40 visits.")
    args = parser.parse_args()
    try:
        require(not args.cycle_difficulties or 3 <= args.song_cycles <= 40,
                "--cycle-difficulties requires --song-cycles 3..40.")
        require(not args.test_deferred_result_music or args.long_chart and args.dense_tail
                and args.result_action == "Return" and args.test_result_page and args.test_result_music and args.test_result_exit,
                "Deferred music requires a dense long chart, Return and explicit result page, music and exit checks.")
        closed = load(args.out / "closure.json", "game exit")
        last = load(args.out / "latest.json", "host status")
        require(closed.get("closed") is True and closed.get("exitCode") == 0
                and closed.get("processId") == args.pid == obj(last.get("processResources")).get("processId")
                and obj(last.get("diagnostics")).get("SessionId") == args.session, "Unconfirmed process closure or session.")
        require(load(args.events / "session.json", "diagnostic session").get("sessionId") == args.session,
                "The host session has no matching diagnostics directory.")
        packed = args.long_chart and args.provider == "sample.local-library"
        rows = host_rows(args.events, args.session)
        samples = focus_samples(rows, args.tag)
        if samples:
            # Retain observations on a failed playthrough without writing a success report.
            (args.out / "focus.json").write_text(json.dumps(samples, indent=2) + "\n", encoding="utf-8")
        if args.song_cycles != 1:
            require(args.provider == "sample.local-library" and args.result_action == "Return"
                    and args.test_result_page and args.test_result_music and args.test_result_exit and args.test_score_card
                    and not (args.observer_score or args.long_chart or args.dense_tail or args.test_folder_activation or args.test_pause_retry
                             or args.check_text_sections or args.test_queued_retry or args.test_deferred_result_music),
                    "Song cycles require independent stock result pages and direct returns.")
            from local_soak import summarize_returns
            report = check_song_cycles(rows, args.tag, args.song_cycles, cycle_difficulties=args.cycle_difficulties)
            path = args.out / "player-mods.ndjson"
            require(path.is_file(), "Missing LOCAL scene resource samples.")
            resource_rows = [record(line, "scene sample") for line in path.read_text("utf-8-sig").splitlines()]
            report["resources"] = summarize_returns(resource_rows, report["visits"], args.pid, args.session)
        else:
            report = check(rows, args.tag, args.provider, args.result_action,
                           packed=packed, dense=packed and args.dense_tail, folder_activation=args.test_folder_activation,
                           pause_retry=args.test_pause_retry, queued_retry=args.test_queued_retry,
                           check_text_sections=args.check_text_sections,
                           result_page=args.test_result_page, result_music=args.test_result_music, result_exit=args.test_result_exit,
                           score_card=args.test_score_card, deferred_music=args.test_deferred_result_music)
        if samples:
            report["focusSamples"] = samples
        if args.test_folder_activation:
            try:
                batch = json.loads((args.out / "folder-commands.json").read_bytes())
            except (OSError, ValueError):
                raise MissingEvidence("Missing or malformed folder activation receipts.") from None
            check_folder_commands(batch, last, args.session)
        report.update(session=args.session, pid=args.pid)
        if args.observer_score:
            report["be789"] = check_observers(rows, report, args.observer_score)
        require(not args.dense_tail or args.long_chart, "A dense tail requires the long chart.")
        if args.long_chart:
            from local_soak import summarize, validate_tail
            report["testChart"] = validate_tail(report["result"], args.dense_tail)
            require(args.result_action == "Return", "Unexpected long LOCAL fixture.")
            path = args.out / "gameplay.ndjson"
            require(path.is_file(), "No gameplay samples from the LOCAL probe.")
            samples = path.read_text("utf-8-sig").splitlines()
            report["gameplay"] = summarize((record(row, "gameplay sample") for row in samples),
                                           args.pid, args.session, report["runIds"][0],
                                           packed=packed, dense=packed and args.dense_tail)
        data = json.dumps(report, ensure_ascii=False, indent=2)
        (args.out / "catalog.json").write_text(data + "\n", encoding="utf-8")
        print(data)
    except MissingEvidence as error:
        raise SystemExit(str(error)) from None


if __name__ == "__main__":
    main()

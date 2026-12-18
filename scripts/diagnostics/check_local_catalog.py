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
    runs = {msg[8:] for seq, msg in events if dispatched[0] < seq < finished and msg.startswith("running ")}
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
                              r"elapsedMs=([0-9]{1,12}\.[0-9]{2}) allocated=([0-9]{1,19}) images=([0-9]{1,19})",
                              row["message"])
        if not sample or float(sample[2]) < 10:
            continue
        for command, (begin, end) in intervals.items():
            if begin < row["sequence"] < end:
                stages.setdefault(command, []).append(dict(
                    sequence=row["sequence"], stage=sample[1], elapsedMs=float(sample[2]),
                    allocatedBytes=int(sample[3]), fullImageAudits=int(sample[4])))
                break
    return stages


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
            require(window.get("scene") == "LevelList" and window.get("mount") == "framework.overlay"
                    and integer(window.get("_sceneGeneration"), 1 if reopening else 0), "The browser mounted outside the original song list.")
            windows.append((seq, window["_sceneGeneration"]))
        elif message.startswith(prefix + "CATALOG "):
            state = record(message[len(prefix + "CATALOG "):], "browser listing")
            if integer(state.get("count")) and integer(state.get("displayed")) and state["displayed"] == state["count"] == 1:
                catalog.append(seq)
    require(len(windows) == 1, "Expected one folder browser window on this visit to the song list.")
    if not reopening:
        require(any(seq > windows[0][0] for seq in catalog), "The browser did not list the installed demo before launch.")
    return windows[0][1]


def check(rows, tag, provider=OWNER, action="Observe", *, packed=False, dense=False, folder_activation=False):
    require(not packed or provider == "sample.local-library" and action == "Return",
            "A packed LOCAL run needs the external provider and an independent return.")
    require(not dense or packed, "The Hard chart belongs to the packed fixture.")
    expected_song = dict(SONG, Namespace=provider, Id="tide-signal-long" if packed else SONG["Id"])
    expected_chart = "hard" if dense else "easy"
    require(action in ("Observe", "Return", "RetryAndReturn"), "Unknown LOCAL action.")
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
                       and row["message"].startswith(("LOCAL composition responsibility retained",
                                                      "LOCAL host transaction work is unconfirmed"))), None)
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
    digest = re.fullmatch(r"dispatch before=(\d+)/([0-9A-F]{64})", before)
    require(digest and after == "finished matched after=" + before.split("=", 1)[1],
            "The before and after official score samples are missing or differ.")
    count = 2 if action == "RetryAndReturn" else 1
    captures = [(seq, msg) for seq, msg in events if msg.startswith("captured ")]
    displayed = native("LocalResultDisplayed")
    require(len(displayed) == len(captures) == count, "Each attempt needs one SDK result and one live LOCAL window.")
    attempts = []
    for (captured, result), (shown, view) in zip(captures, displayed):
        sdk = record(result.removeprefix("captured "), "SDK result")
        window = view.copy()
        window_id = window.pop("windowId", None)
        generation = sdk.get("RunGeneration")
        require(accepted < captured < finished and accepted < shown < finished
                and integer(generation) and sdk.get("Song") == expected_song and sdk.get("ChartId") == expected_chart
                and integer(sdk.get("SongRevision")) and isinstance(sdk.get("localSessionId"), str)
                and sdk["localSessionId"] and window_id == f"framework.local-result/local-result-{generation}"
                and all(integer(sdk.get(k), 0) for k in ("Score", "MaxPerfect", "Perfect", "Bad", "Miss"))
                and finite_number(sdk.get("RawCompletion")) and type(sdk.get("Skipped")) is bool
                and type(sdk.get("Crashed")) is bool and isinstance(sdk.get("endReason"), str) and sdk["endReason"]
                and window == sdk, "The window and SDK result do not identify the same complete Tide Signal run.")
        attempts.append(dict(result=sdk, windowId=window_id))
    commands = [(seq, msg) for seq, msg in events if msg.split(" ", 1)[0] in ("retry", "return", "returned")]
    if action == "Observe":
        require(not commands, "Unexpected command in a read-only observation.")
    else:
        starts = [(seq, msg) for seq, msg in events if msg.startswith("running ")]
        require(len(starts) == count and len({msg for _, msg in starts}) == count
                and all(re.fullmatch(r"running \S+", msg) and accepted < seq < min(captures[i][0], displayed[i][0])
                        for i, (seq, msg) in enumerate(starts)), "The LOCAL starts were missing, repeated or late.")
        if count == 2:
            first, second = (attempt["result"] for attempt in attempts)
            retry, message = once("retry")
            require(message == f"retry {first['localSessionId']}/{first['RunGeneration']}"
                    and max(captures[0][0], displayed[0][0]) < retry < starts[1][0]
                    and first["localSessionId"] == second["localSessionId"] and first["RunGeneration"] < second["RunGeneration"]
                    and first["SongRevision"] == second["SongRevision"], "Retry must use the same session and revision with a fresh generation.")
        returning, message = once("return")
        returned, at_list = once("returned")
        require(len(commands) == count + 1 and message == f"return {sdk['localSessionId']}/{sdk['RunGeneration']}"
                and re.fullmatch(r"returned LevelList [1-9][0-9]*", at_list)
                and max(captures[-1][0], displayed[-1][0]) < returning < returned < finished,
                "The final result was not returned to the song list.")
    runtime = native("LocalRunComposition")
    require(any(requested < seq < finished and state.get("installed") is True for seq, state in runtime)
            and all(state.get("unknown") is False for _, state in runtime),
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
                  officialScores=dict(count=int(digest[1]), sha256=digest[2], unchanged=True))
    if action != "Observe":
        report["runIds"] = [msg.split(" ", 1)[1] for _, msg in starts]
        retired = [(seq, state) for seq, state in gates if returning < seq < finished]
        require(retired and retired[-1][1].get("UnretiredSessions") == 0
                and retired[-1][1].get("HandlerWorkPending") is False,
                "Return did not retire the LOCAL session and its outstanding work.")
        report.update(resultAction=action, attempts=attempts, returnedTo="LevelList", retired=True)
    if folder_activation:
        require(provider == "sample.local-library" and not packed and action != "Observe",
                "Browser activation requires a short folder song and a return to the original list.")
        waits = [seq for seq, msg in events if msg == "waiting for folder import"]
        require(len(waits) == 1 and waits[0] < selected,
                "The fixture must reach the empty song list before enabling the two folder plugins.")
        opened = check_folder_browser(rows, waits[0], requested)
        reopened = check_folder_browser(rows, returning, finished, reopening=True)
        require(opened < reopened == int(at_list.split()[-1]), "The folder browser did not reopen in the returned scene.")
        report["folderBrowser"] = dict(initialSceneEvent=opened or None, returnedScene=reopened, displayed=1)
        if count == 2:
            interim = check_folder_browser(rows, retry, starts[1][0], reopening=True)
            require(opened < interim < reopened, "The retry did not have a distinct folder browser scene.")
            report["folderBrowser"]["retryScene"] = interim
    intervals = {"requestToAccepted": (requested, accepted)}
    if action != "Observe":
        if count == 2:
            intervals["retryToRunning"] = (retry, starts[1][0])
        intervals["returnToVerifiedList"] = (returning, returned)
    stages = transition_stages(rows, intervals)
    if stages:
        report["transitionStages"] = stages
    # These optional timings include the original game and the song itself.
    times = {r["sequence"]: r.get("timestamp") for r in rows}
    try:
        start, ack, shown = (timestamp(str(times[i]).replace("Z", "+00:00"))
                             for i in (requested, accepted, displayed[0][0]))
        if start <= ack <= shown:
            report["observedLatencyMs"] = dict(
                requestToAccepted=round((ack - start).total_seconds() * 1000, 2),
                acceptedToWindow=round((shown - ack).total_seconds() * 1000, 2))
            if action != "Observe":
                # Verification includes the probe's three-second stay in LevelList.
                sent, verified = (timestamp(str(times[i]).replace("Z", "+00:00"))
                                  for i in (returning, returned))
                if shown <= sent <= verified:
                    report["observedLatencyMs"]["returnToVerifiedList"] = round((verified - sent).total_seconds() * 1000, 2)
                if count == 2:
                    again, running = (timestamp(str(times[i]).replace("Z", "+00:00"))
                                      for i in (retry, starts[1][0]))
                    if shown <= again <= running <= sent:
                        report["observedLatencyMs"]["retryToRunning"] = round((running - again).total_seconds() * 1000, 2)
    except MissingEvidence:
        pass  # A missing timestamp does not substitute for any evidence above.
    return report


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--events", type=Path, required=True)
    parser.add_argument("--out", type=Path, required=True)
    parser.add_argument("--session", required=True)
    parser.add_argument("--tag", required=True)
    parser.add_argument("--pid", type=int, required=True)
    parser.add_argument("--provider", choices=(OWNER, "sample.local-library"), default=OWNER)
    parser.add_argument("--result-action", choices=("Observe", "Return", "RetryAndReturn"), default="Observe")
    parser.add_argument("--long-chart", action="store_true")
    parser.add_argument("--dense-tail", action="store_true")
    parser.add_argument("--test-folder-activation", action="store_true")
    args = parser.parse_args()
    try:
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
        report = check(rows, args.tag, args.provider, args.result_action,
                       packed=packed, dense=packed and args.dense_tail, folder_activation=args.test_folder_activation)
        if samples:
            report["focusSamples"] = samples
        if args.test_folder_activation:
            try:
                batch = json.loads((args.out / "folder-commands.json").read_bytes())
            except (OSError, ValueError):
                raise MissingEvidence("Missing or malformed folder activation receipts.") from None
            check_folder_commands(batch, last, args.session)
        report.update(session=args.session, pid=args.pid)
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

"""Validate a single SDK-only Tide Signal launch in the isolated host."""
import argparse
import json
from pathlib import Path
import re

from official_resume import MissingEvidence, finite_number, host_rows, integer, load, obj, record, require, timestamp

OWNER = "fixture.local-catalog"
SONG = {"Namespace": OWNER, "Id": "tide-signal"}


def check(rows, tag, provider=OWNER):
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

    finished, after = once("finished")
    # The host may publish the launch failure immediately after notifying the
    # plugin. Include that final tick, but only from this isolated run's host.
    host_fault = next((row["message"] for row in rows
                       if row["sequence"] >= events[0][0] and row["eventCode"] == "log"
                       and not obj(row.get("context")).get("pluginId")
                       and row["message"].startswith(("LOCAL composition responsibility retained",
                                                      "LOCAL host transaction work is unconfirmed"))), None)
    if not after.startswith("finished matched after=") or host_fault:
        reason = f"LOCAL fixture reported: {after[:350]}"
        if host_fault:
            reason += f" First host failure: {host_fault[:900]}"
        raise MissingEvidence(reason)
    selected, selection = once("selected")
    requested, before = once("dispatch")
    accepted, receipt = once("accepted")
    captured, result = once("captured")
    require(selected < requested < accepted < captured < finished and receipt == "accepted" and selection == "selected",
            "The LOCAL launch events are out of order.")
    digest = re.fullmatch(r"dispatch before=(\d+)/([0-9A-F]{64})", before)
    require(digest and after == "finished matched after=" + before.split("=", 1)[1],
            "The before and after official score samples are missing or differ.")
    sdk = record(result.removeprefix("captured "), "SDK result")
    displayed = native("LocalResultDisplayed")
    require(len(displayed) == 1 and accepted < displayed[0][0] < finished,
            "Expected one live, read-back LOCAL result window during the accepted run.")
    window = displayed[0][1].copy()
    window_id = window.pop("windowId", None)
    generation = sdk.get("RunGeneration")
    require(integer(generation) and sdk.get("Song") == dict(SONG, Namespace=provider) and sdk.get("ChartId") == "easy"
            and integer(sdk.get("SongRevision")) and isinstance(sdk.get("localSessionId"), str)
            and sdk["localSessionId"] and window_id == f"framework.local-result/local-result-{generation}"
            and all(integer(sdk.get(k), 0) for k in ("Score", "MaxPerfect", "Perfect", "Bad", "Miss"))
            and finite_number(sdk.get("RawCompletion")) and type(sdk.get("Skipped")) is bool
            and type(sdk.get("Crashed")) is bool and isinstance(sdk.get("endReason"), str) and sdk["endReason"]
            and window == sdk, "The window and SDK result do not identify the same complete Tide Signal run.")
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
    require(terminal > 0 and terminal == delta(4, "Claimed") == delta(4, "Skipped")
            and delta(4, "OriginalCalls") == delta(1, "OriginalCalls") == 0,
            "No matching LOCAL LevelOver claim or an original result write path ran.")
    report = dict(launched=True, result=sdk, windowId=window_id, protection=True,
                  localLevelOverClaims=terminal, originalResultCalls=0,
                  officialScores=dict(count=int(digest[1]), sha256=digest[2], unchanged=True))
    # These optional timings include the original game and the song itself.
    times = {r["sequence"]: r.get("timestamp") for r in rows}
    try:
        start, ack, shown = (timestamp(str(times[i]).replace("Z", "+00:00"))
                             for i in (requested, accepted, displayed[0][0]))
        if start <= ack <= shown:
            report["observedLatencyMs"] = dict(
                requestToAccepted=round((ack - start).total_seconds() * 1000, 2),
                acceptedToWindow=round((shown - ack).total_seconds() * 1000, 2))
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
    args = parser.parse_args()
    try:
        closed = load(args.out / "closure.json", "game exit")
        last = load(args.out / "latest.json", "host status")
        require(closed.get("closed") is True and closed.get("exitCode") == 0
                and closed.get("processId") == args.pid == obj(last.get("processResources")).get("processId")
                and obj(last.get("diagnostics")).get("SessionId") == args.session, "Unconfirmed process closure or session.")
        require(load(args.events / "session.json", "diagnostic session").get("sessionId") == args.session,
                "The host session has no matching diagnostics directory.")
        report = check(host_rows(args.events, args.session), args.tag, args.provider)
        report.update(session=args.session, pid=args.pid)
        data = json.dumps(report, ensure_ascii=False, indent=2)
        (args.out / "catalog.json").write_text(data + "\n", encoding="utf-8")
        print(data)
    except MissingEvidence as error:
        raise SystemExit(str(error)) from None


if __name__ == "__main__":
    main()

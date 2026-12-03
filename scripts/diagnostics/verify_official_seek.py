"""Verify one official game-seconds Seek using its SDK receipt and paused host samples."""

import argparse
import json
from pathlib import Path

import official_controls as controls
import official_resume as stock


def collect(args, step, report):
    args.probe = stock.load(args.before, "pre-Seek status").get("sessionId")
    host = stock.load(args.events / "session.json", "host diagnostic session.json").get("sessionId")
    stock.require(isinstance(host, str) and host, "The diagnostic export has no host session ID.")
    stock.require(isinstance(args.probe, str) and args.probe, "The pre-Seek status has no probe session ID.")
    report.update(host=host, probe=args.probe)
    controls.load_step_files(step, args, args.before, args.receipt)
    rows = stock.host_rows(args.events, host)
    starts = [row for row in rows if row["eventCode"] == "game.run.started" and stock.bound_event(row, stock.START, args.run)]
    stock.require(len(starts) == 1, "The host export does not identify one start for the requested run.")
    start = starts[0]
    identity = stock.bound_event(start, stock.START, args.run)
    stock.require(identity["chart"] == args.chart and stock.timestamp(start.get("timestamp")) <= step.before,
                  "The chart or pre-Seek status does not match the host's observed run start.")
    commands = [(row, stock.payload(row, controls.MAILBOX, "A probe mailbox result"))
                for row in rows if row["sequence"] > start["sequence"] and stock.plugin_event(row, "MAILBOX RESULT ")]
    controls.bind_dispatch(step, args.run, commands, args.probe)

    next_sequence = step.mailbox_sequence + 1
    for row in rows:
        sequence = row["sequence"]
        if sequence <= step.mailbox_sequence:
            continue
        stock.require(sequence == next_sequence, "The host timeline has a sequence gap before the paused Seek readback.")
        next_sequence += 1
        if stock.plugin_event(row, "MAILBOX RESULT ") or row["eventCode"] in ("game.scene.changed", "game.run.started", "game.run.finished"):
            break
        if row["eventCode"] == "game.lifecycle" and stock.bound_event(row, stock.RESUMED, args.run):
            break
        if not stock.plugin_event(row, "SAMPLE ") or stock.timestamp(row.get("timestamp")) < step.completed:
            continue
        sample = stock.payload(row, controls.SAMPLE, "A paused Seek sample")
        if controls.clock_tick(sample, identity, args, step.generation) is None:
            continue
        controls.check_seek_readback(sample, sequence, step, report)
        if report["pausedSeekReadbacks"] or step.missing:
            break
    controls.require_seek_readback(step, report)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--events", required=True, type=Path, help="exported host directory with session.json and events JSONL")
    parser.add_argument("--before", required=True, type=Path, help="status captured immediately before the request")
    parser.add_argument("--receipt", required=True, type=Path, help="raw SDK mailbox result JSON for this command")
    parser.add_argument("--run", required=True, help="observed run ID from official Play or the host start")
    parser.add_argument("--chart", required=True, help="exact observed official chart ID")
    parser.add_argument("--game-seconds", required=True, type=float, help="the original value sent in game-seconds")
    args = parser.parse_args()
    if not stock.finite_number(args.game_seconds):
        parser.error("--game-seconds must be finite")
    step = controls.Step(1, controls.Control("seek", 5, args.game_seconds, 2))
    report = {"status": "partial", "run": args.run, "chart": args.chart, "pausedSeekReadbacks": [], "missing": []}
    try:
        collect(args, step, report)
    except stock.MissingEvidence as issue:
        step.missing.append(str(issue))
    report["step"] = step.summary()
    report["missing"] = step.missing
    if not report["missing"]:
        report["status"] = "verified"
    print(json.dumps(report, indent=2))
    return 0 if report["status"] == "verified" else 2


if __name__ == "__main__":
    raise SystemExit(main())

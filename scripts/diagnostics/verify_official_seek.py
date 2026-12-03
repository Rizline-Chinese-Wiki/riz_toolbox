"""Verify one official game-seconds Seek using its SDK receipt and paused host samples."""

import argparse
from datetime import timedelta
import json
from pathlib import Path

import official_controls as controls
import official_resume as stock


def bind_request(path, args, step):
    def fields(pairs):
        value = dict(pairs)
        stock.require(len(value) == len(pairs), "The archived Seek request contains a duplicate field.")
        return value

    try:
        with path.open("rb") as source:
            raw = source.read(4097)
        stock.require(0 < len(raw) <= 4096, "The archived Seek request has an invalid length.")
        request = json.loads(raw.decode("utf-8"), object_pairs_hook=fields)
    except stock.MissingEvidence:
        raise
    except (OSError, ValueError) as issue:
        raise stock.MissingEvidence("Cannot read a complete archived Seek request.") from issue
    stock.require(isinstance(request, dict) and set(request) == {
        "schemaVersion", "sessionId", "nonce", "expectedRunId", "expectedGeneration", "action", "expiresUtc", "unit", "value"
    }, "The archived Seek request does not have the exact mailbox fields.")
    stock.require(
        controls.exact_integer(request["schemaVersion"], 1) and request["sessionId"] == args.probe
        and request["nonce"] == step.nonce and request["action"] == step.control.action
        and request["expectedRunId"] == args.run and controls.exact_integer(request["expectedGeneration"], step.generation)
        and request["unit"] == "game-seconds" and stock.finite_number(request["value"])
        and request["value"] == args.game_seconds,
        "The archived Seek request disagrees with the probe session, nonce, paused run, controller or requested target.",
    )
    expires = stock.timestamp(request["expiresUtc"])
    # A long, admitted command may complete after this pre-admission deadline.
    stock.require(expires.utcoffset() == timedelta(0) and timedelta(0) < expires - step.before <= timedelta(seconds=140),
                  "The archived Seek request has an invalid expiry for the pre-command status.")


def bind_refusal(args, step, rows, start):
    stock.require(args.request is not None, "An archived wire request is required to verify this Seek refusal.")
    error = stock.obj(step.result.get("error"))
    message = error.get("message")
    stock.require(
        step.stage == "execute" and "value" in step.result and step.result["value"] is None
        and stock.integer(error.get("code"), 0) and isinstance(message, str) and message.strip()
        and error.get("capabilityId") == "riz.gameplay.controls"
        and error.get("targetId") == f"gameplay.controller/{step.generation}/Seek",
        "The SDK result lacks a structured Seek execute refusal for the bound controller.",
    )
    stock.require(not message.startswith(("Control failed; partial side effects are unknown.", "Value transaction failed;", "Control returned after its exact run association ended;")),
                  "The SDK reported a failure after entering control, so a Seek refusal alone cannot be verified. " + message)
    interval = [row for row in rows if start["sequence"] < row["sequence"] < step.mailbox_sequence]
    stock.require(len(interval) == step.mailbox_sequence - start["sequence"] - 1,
                  "The host timeline has a sequence gap before the Seek refusal.")
    for row in interval:
        if stock.timestamp(row.get("timestamp")) < step.before:
            continue
        stock.require(row["eventCode"] not in ("game.scene.changed", "game.run.started", "game.run.finished")
                      and not (row["eventCode"] == "game.lifecycle" and stock.bound_event(row, stock.RESUMED, args.run)),
                      "The host observed a run, scene or pause transition before the Seek refusal.")
        stock.require(not stock.plugin_event(row, "MAILBOX RESULT "),
                      "Another probe command completed between the pre-Seek status and this refusal.")
    return {"stage": step.stage, "code": error["code"], "message": message}


def collect(args, step, report):
    args.probe = stock.load(args.before, "pre-Seek status").get("sessionId")
    host = stock.load(args.events / "session.json", "host diagnostic session.json").get("sessionId")
    stock.require(isinstance(host, str) and host, "The diagnostic export has no host session ID.")
    stock.require(isinstance(args.probe, str) and args.probe, "The pre-Seek status has no probe session ID.")
    report.update(host=host, probe=args.probe)
    controls.load_step_files(step, args, args.before, args.receipt)
    if args.request is not None:
        bind_request(args.request, args, step)
    rows = stock.host_rows(args.events, host)
    starts = [row for row in rows if row["eventCode"] == "game.run.started" and stock.bound_event(row, stock.START, args.run)]
    stock.require(len(starts) == 1, "The host export does not identify one start for the requested run.")
    start = starts[0]
    identity = stock.bound_event(start, stock.START, args.run)
    stock.require(identity["chart"] == args.chart and stock.timestamp(start.get("timestamp")) <= step.before,
                  "The chart or pre-Seek status does not match the host's observed run start.")
    commands = [(row, stock.payload(row, controls.MAILBOX, "A probe mailbox result"))
                for row in rows if row["sequence"] > start["sequence"] and stock.plugin_event(row, "MAILBOX RESULT ")]
    controls.bind_mailbox_result(step, commands, args.probe)
    if step.result["success"] is False:
        report["refusal"] = bind_refusal(args, step, rows, start)
        return
    controls.check_bound_dispatch(step, args.run)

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
    parser.add_argument("--request", type=Path, help="exact wire request saved by the sender, required to verify a refusal")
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
        report["status"] = "refused" if "refusal" in report else "verified"
        report["step"]["status"] = report["status"]
    print(json.dumps(report, indent=2))
    return 0 if report["status"] == "verified" else 2


if __name__ == "__main__":
    raise SystemExit(main())

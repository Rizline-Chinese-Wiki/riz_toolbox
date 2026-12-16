"""Submit one session-bound native official Play request and report the observed result."""

import argparse
from datetime import datetime, timedelta, timezone
import json
import os
from pathlib import Path
import re
import sys
import time
import uuid


PROBE = "probe.stock-official-play"
CONTROL_PROBE = "probe.r14.official-control"
CHART = re.compile(r"chart\.[A-Za-z0-9_.-]+\.EZ\Z")


class StaleStatus(ValueError):
    pass


def read_status(folder):
    with (folder / "config-status.json").open(encoding="utf-8") as stream:
        value = json.load(stream)
    if not isinstance(value, dict) or value.get("Schema") != 1:
        raise ValueError("Unsupported official Play probe status.")
    timestamp = datetime.fromisoformat(value["UpdatedAt"])
    age = datetime.now(timezone.utc) - timestamp
    if not timedelta(seconds=-2) <= age <= timedelta(seconds=5):
        raise StaleStatus("Official Play probe status is stale. Wait for the running probe.")
    return value


def require_control_heartbeat(data_root, play):
    with (data_root / "status.json").open(encoding="utf-8-sig") as stream:
        host = json.load(stream)
    if host.get("stopped") is not False or not any(
        plugin.get("Id") == CONTROL_PROBE and plugin.get("State") == 2 and plugin.get("DesiredEnabled") is True
        for plugin in host["plugins"]
    ):
        raise StaleStatus("The host has not enabled the official control probe.")
    folder = data_root / "plugin-storage" / "storage" / ("plugin-" + CONTROL_PROBE) / "data" / "runtime-module-proof"
    with (folder / "control-status.json").open(encoding="utf-8-sig") as stream:
        control = json.load(stream)
    if (control.get("schemaVersion") != 1 or control.get("active") is not True
            or not re.fullmatch(r"[0-9a-fA-F]{32}", str(control.get("sessionId", "")))):
        raise StaleStatus("The official control probe has no active mailbox.")
    started = datetime.fromisoformat(host["diagnostics"]["StartedAt"])
    updated = datetime.fromisoformat(control["updatedUtc"])
    if any(stamp.utcoffset() is None for stamp in (started, updated)):
        raise ValueError("Host and control timestamps must include a time zone.")
    age = datetime.now(timezone.utc) - updated
    if (min(updated, datetime.fromisoformat(play["UpdatedAt"])) < started
            or not timedelta(seconds=-5) <= age <= timedelta(seconds=15)):
        raise StaleStatus("Waiting for fresh Play and control heartbeats from this host startup.")


def wait_for_status(data_root, seconds, require_controls):
    deadline = time.monotonic() + seconds
    folder = data_root / "config" / ("plugin-" + PROBE)
    while True:
        try:
            play = read_status(folder)
            if require_controls:
                require_control_heartbeat(data_root, play)
            return play
        # On Windows File.Replace can briefly expose a path which exists
        # but denies a shared open. This loop only reads, before publication.
        except (FileNotFoundError, PermissionError, StaleStatus) as error:
            if seconds == 0:
                raise
            remaining = deadline - time.monotonic()
            if remaining <= 0:
                raise ValueError(f"No live probe status within {seconds}s. Check the host enable receipt. Last observation: {error}") from error
            time.sleep(min(0.25, remaining))


def write_request(folder, request):
    destination = folder / "config-request.json"
    temporary = folder / (".request-" + request["Nonce"] + ".tmp")
    # Only delete a temporary file created by this invocation.
    output = temporary.open("x", encoding="utf-8", newline="\n")
    try:
        with output as stream:
            json.dump(request, stream)
            stream.flush()
            os.fsync(stream.fileno())
        until = time.monotonic() + 1
        while True:
            try:
                os.replace(temporary, destination)
                return
            except OSError as error:
                # A concurrent reader on Windows can report ACCESS_DENIED or
                # SHARING_VIOLATION. Retry the same unpublished file only.
                if (getattr(error, "winerror", None) not in (5, 32)
                        or time.monotonic() >= until or not temporary.is_file()):
                    raise
                time.sleep(0.05)
    finally:
        temporary.unlink(missing_ok=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("data_root", type=Path, help="RizToolbox data directory containing config/")
    parser.add_argument("chart", nargs="?", help="Exact official chart ID ending in .EZ. Omit to read status only.")
    parser.add_argument("--timeout", type=int, choices=range(2, 301), metavar="SECONDS",
                        help="Overall request deadline (2–300 seconds). Defaults to 240 at the title and 60 in menus.")
    parser.add_argument("--wait-ready", type=int, default=0, choices=range(301), metavar="SECONDS",
                        help="Wait up to 300 seconds for the probe heartbeat before starting the command timeout.")
    parser.add_argument("--require-controls", action="store_true",
                        help="Require the host to have enabled the playback control probe and both probes to report fresh status.")
    args = parser.parse_args()
    folder = args.data_root / "config" / ("plugin-" + PROBE)
    try:
        status = wait_for_status(args.data_root, args.wait_ready, args.require_controls)
        if args.chart is None:
            print(json.dumps(status, ensure_ascii=False))
            return 0
        if len(args.chart) > 160 or not CHART.fullmatch(args.chart):
            raise ValueError("Supply one exact official chart ID ending in .EZ.")
        if status.get("Stage") not in ("idle", "started", "refused"):
            raise ValueError("The probe already has a pending request.")
        scene = status.get("Scene")
        if scene not in ("GameStart", "MainMenu", "FakeMainMenu", "LevelList", "LevelOver"):
            raise ValueError(f"Observed scene {scene!r}. This command starts from the stock title, main menu, official level list or finished result.")
        timeout = args.timeout or (240 if scene == "GameStart" else 60)
        activation, session = status["Activation"], status["Session"]
        nonce = uuid.uuid4().hex
        deadline = datetime.now(timezone.utc) + timedelta(seconds=timeout)
        write_request(folder, dict(Schema=1, Activation=activation, Session=session, Nonce=nonce,
                                   ChartId=args.chart, Deadline=deadline.isoformat()))
        until = time.monotonic() + timeout + 2
        last_progress = (None, None)
        while time.monotonic() < until:
            time.sleep(0.2)
            try:
                status = read_status(folder)
            except (OSError, ValueError):
                continue
            if (status.get("Activation"), status.get("Session")) != (activation, session):
                raise ValueError("The probe activation or host session changed after submission.")
            if status.get("Nonce") != nonce:
                continue
            stage, detail = status.get("Stage"), status.get("Error")
            if (stage, detail) != last_progress:
                print(f"{stage} {detail}" if detail else stage, file=sys.stderr)
                last_progress = (stage, detail)
            if stage in ("started", "refused"):
                print(json.dumps(status, ensure_ascii=False))
                return 0 if stage == "started" and bool(status.get("RunId")) and status.get("ChartId") == args.chart else 2
        last_detail = f" Last observed progress was {last_progress[0]} {last_progress[1] or ''}." if last_progress[0] else ""
        raise ValueError(f"No terminal receipt for {nonce}.{last_detail} Check probe status before issuing another request.")
    except (OSError, ValueError, KeyError) as error:
        print(error, file=sys.stderr)
        return 2


if __name__ == "__main__":
    sys.exit(main())

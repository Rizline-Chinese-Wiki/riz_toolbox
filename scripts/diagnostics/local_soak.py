"""Extend a generated SDK song and measure one uninterrupted LOCAL run."""
import argparse
import json
import wave
from pathlib import Path

from official_resume import finite_number, integer, require, timestamp


def extend(project, dense_tail=False, *, both=False):
    project = Path(project)
    chart, audio, plugin = project / "assets/chart.json", project / "assets/song.wav", project / "Plugin.cs"
    require(project.name == "CatalogCheck" and all(p.resolve().is_relative_to(project.resolve()) for p in (chart, audio, plugin)),
            "Only the generated catalog fixture may be extended.")
    require(not (dense_tail and both), "The packed fixture always includes both difficulties.")
    hard = project / "assets/hard.json"
    require(not both or not hard.exists(), "The packed chart already exists.")
    source = plugin.read_text("utf-8-sig")
    data = json.loads(chart.read_text("utf-8-sig"))
    require(len(data.get("lines", [])) == 1 and len(data["lines"][0].get("notes", [])) == 1,
            "Expected the single note in a fresh Tide Signal chart.")
    line = data["lines"][0]
    note = line["notes"][0]
    require(source.count("MaxHit: 1,") == 1 and data["bPM"] == 120 and line["linePoints"][-1]["time"] == 12
            and note["type"] == 0 and note["time"] == 4, "Unexpected LOCAL chart template.")
    with wave.open(str(audio), "rb") as original:
        params = original.getparams()
        require(params[:4] == (1, 2, 24000, 150000) and params.comptype == "NONE", "Unexpected LOCAL PCM template.")
        loop, tail = original.readframes(144000), original.readframes(6000)
    require(len(loop) == 288000 and len(tail) == 12000, "Truncated LOCAL waveform.")
    # Leave time for a full rolling window before misses can end the song.
    # All notes and game-over behavior are handled by the original controller.
    line["linePoints"][-1].update(time=240, floorPosition=120)
    # Quarter beats at 120 BPM give exactly eight taps per second. Keep the
    # same first note and audio in both variants. No synthetic hits are sent.
    def notes(dense):
        beats = (quarter / 4 for quarter in range(840, 952)) if dense else range(210, 238, 2)
        return [dict(note, time=beat, floorPosition=beat / 2) for beat in beats]

    if both:
        line["notes"] = notes(True)
        with hard.open("x", encoding="utf-8") as output:
            json.dump(data, output, ensure_ascii=False)
    line["notes"] = notes(dense_tail)
    with wave.open(str(audio), "wb") as extended:
        extended.setparams(params)
        extended.writeframes(loop * 20 + tail)
    chart.write_text(json.dumps(data, ensure_ascii=False), encoding="utf-8")
    plugin.write_text(source.replace("MaxHit: 1,", f"MaxHit: {len(line['notes'])},"), encoding="utf-8")


def validate_tail(result, dense_tail):
    total = 112 if dense_tail else 14
    misses = result.get("Miss")
    require(integer(misses, 1) and misses <= total and result.get("Skipped") is False
            and all(result.get(key) == 0 for key in ("Score", "Perfect", "MaxPerfect", "Bad")),
            "Expected an untouched LOCAL test chart with real timeout judgements.")
    # The controller may end a high-density run early. Report the observed
    # counts rather than treating the unplayed suffix as additional misses.
    failed = result.get("endReason") == "Failed" and result.get("Crashed") is True
    complete = result.get("endReason") == "Completed" and result.get("Crashed") is False and misses == total
    require(complete or failed, "Declared LOCAL note count and observed end state disagree.")
    return dict(scheduledTaps=total, tapsPerSecond=8 if dense_tail else 1, observedMisses=misses,
                endReason=result["endReason"])


def summarize(samples, pid, session, run, *, packed=False, dense=False):
    require(not dense or packed, "A standalone fixture has no Hard chart ID.")
    song = "sample.local-library/tide-signal-long" if packed else "fixture.local-catalog/tide-signal"
    chart = f"riztoolbox.local/{song}/chart/{'hard' if dense else 'easy'}"
    start = first = last = previous = None
    windows = 0
    peak95 = peak99 = peak = 0
    for row in samples:
        require(row.get("pid") == pid and row.get("session") == session and row.get("run") == run
                and row.get("dropped") == 0 and row.get("capacity") == 2048 and row.get("scene") == "Level"
                and row.get("phase") == "Playing" and row.get("paused") is False and row.get("collector")
                and integer(row.get("sceneId")) and row.get("chart") == chart,
                "Mixed, paused or incomplete LOCAL gameplay samples.")
        captured = timestamp(row.get("at"))
        require(captured and integer(row.get("frames")) and integer(row.get("stalls"), 0)
                and all(finite_number(row.get(k)) for k in ("p95", "p99", "peak"))
                and 0 <= row["p95"] <= row["p99"] <= row["peak"], "Malformed LOCAL counters.")
        if start is None:
            start = (captured, row)
        if previous is not None:
            require(captured > previous[0] and row["frames"] >= previous[1]["frames"]
                    and 0 <= row["stalls"] - previous[1]["stalls"] <= row["frames"] - previous[1]["frames"]
                    and row["sceneId"] == previous[1]["sceneId"]
                    and row["collector"] == previous[1]["collector"], "LOCAL counters or source changed during play.")
        previous = (captured, row)
        if (captured - start[0]).total_seconds() < 8:
            continue
        if first is None:
            first = (captured, row)
        if row["frames"] - first[1]["frames"] < row["capacity"]:
            continue
        require(row.get("window") == row["capacity"], "Incomplete LOCAL sliding window.")
        windows += 1
        peak95, peak99, peak = max(peak95, row["p95"]), max(peak99, row["p99"]), max(peak, row["peak"])
        last = (captured, row)
    require(first and last and (last[0] - first[0]).total_seconds() >= 45, "No full 2048-frame LOCAL window over 45 seconds.")
    stalls = last[1]["stalls"] - first[1]["stalls"]
    # The collector survives scene changes. Its first cumulative count and
    # rolling peak can include earlier menu work. Only report counter deltas
    # between Playing samples, with the actual (possibly irregular) interval.
    opening = dict(seconds=(first[0] - start[0]).total_seconds(), frames=first[1]["frames"] - start[1]["frames"],
                   stallsAtLeast50Ms=first[1]["stalls"] - start[1]["stalls"])
    return dict(opening=opening, seconds=(last[0] - first[0]).total_seconds(), windows=windows, frames=last[1]["frames"] - first[1]["frames"],
                peakWindowP95Ms=peak95, peakWindowP99Ms=peak99, peakWindowMaxMs=peak,
                stallsAtLeast50Ms=stalls, withinBudget=peak95 <= 1 and peak99 <= 2 and stalls == 0 and peak < 50)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("project", type=Path)
    variant = parser.add_mutually_exclusive_group()
    variant.add_argument("--dense-tail", action="store_true")
    variant.add_argument("--both", action="store_true")
    args = parser.parse_args()
    extend(args.project, args.dense_tail, both=args.both)

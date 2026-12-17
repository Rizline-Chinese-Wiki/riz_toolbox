"""Extend a generated SDK song and measure one uninterrupted LOCAL run."""
import json
import sys
import wave
from pathlib import Path

from official_resume import finite_number, integer, require, timestamp


def extend(project):
    project = Path(project)
    chart, audio, plugin = project / "assets/chart.json", project / "assets/song.wav", project / "Plugin.cs"
    require(project.name == "CatalogCheck" and all(p.resolve().is_relative_to(project.resolve()) for p in (chart, audio, plugin)),
            "Only the generated catalog fixture may be extended.")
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
    line["notes"] = [dict(note, time=beat, floorPosition=beat // 2) for beat in range(210, 238, 2)]
    with wave.open(str(audio), "wb") as extended:
        extended.setparams(params)
        extended.writeframes(loop * 20 + tail)
    chart.write_text(json.dumps(data, ensure_ascii=False), encoding="utf-8")
    plugin.write_text(source.replace("MaxHit: 1,", f"MaxHit: {len(line['notes'])},"), encoding="utf-8")


def summarize(samples, pid, session, run):
    start = first = last = previous = None
    windows = 0
    peak95 = peak99 = peak = 0
    for row in samples:
        require(row.get("pid") == pid and row.get("session") == session and row.get("run") == run
                and row.get("dropped") == 0 and row.get("capacity") == 2048 and row.get("scene") == "Level"
                and row.get("phase") == "Playing" and row.get("paused") is False and row.get("collector")
                and integer(row.get("sceneId")) and row.get("chart") == "riztoolbox.local/fixture.local-catalog/tide-signal/chart/easy",
                "Mixed, paused or incomplete LOCAL gameplay samples.")
        captured = timestamp(row.get("at"))
        require(captured and integer(row.get("frames")) and integer(row.get("stalls"), 0)
                and all(finite_number(row.get(k)) for k in ("p95", "p99", "peak"))
                and 0 <= row["p95"] <= row["p99"] <= row["peak"], "Malformed LOCAL counters.")
        if start is None:
            start = captured
        if previous is not None:
            require(captured > previous[0] and row["frames"] >= previous[1]["frames"]
                    and row["stalls"] >= previous[1]["stalls"] and row["sceneId"] == previous[1]["sceneId"]
                    and row["collector"] == previous[1]["collector"], "LOCAL counters or source changed during play.")
        previous = (captured, row)
        if (captured - start).total_seconds() < 8:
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
    return dict(seconds=(last[0] - first[0]).total_seconds(), windows=windows, frames=last[1]["frames"] - first[1]["frames"],
                peakWindowP95Ms=peak95, peakWindowP99Ms=peak99, peakWindowMaxMs=peak,
                stallsAtLeast50Ms=stalls, withinBudget=peak95 <= 1 and peak99 <= 2 and stalls == 0 and peak < 50)


if __name__ == "__main__":
    extend(sys.argv[1])

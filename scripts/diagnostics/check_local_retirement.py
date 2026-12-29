"""Check engine counters after check_local_catalog has accepted a LOCAL return."""
import argparse
import json
from pathlib import Path

from official_resume import MissingEvidence, host_rows, integer, load, obj, record, require


PREFIX = "LocalRunEngineCalls "
COUNTERS = ("trackerCalls", "nodeCalls", "execute", "release", "detach")


def check(catalog, events, over_generation=None):
    host = catalog.get("session")
    require(isinstance(host, str) and host and (events / "session.json").is_file(),
            "Missing host session evidence.")
    require(catalog.get("launched") is True and catalog.get("retired") is True
            and catalog.get("returnedTo") == "LevelList" and catalog.get("protection") is True
            and integer(catalog.get("originalResultCalls"), 0) and catalog["originalResultCalls"] == 0
            and obj(catalog.get("officialScores")).get("unchanged") is True,
            "Expected an accepted LOCAL return report.")
    attempts = catalog.get("attempts")
    count = {"Return": 1, "PauseBack": 1, "RetryAndReturn": 2}.get(catalog.get("resultAction"))
    require(isinstance(attempts, list) and len(attempts) == count, "Missing LOCAL attempts.")
    expected = [obj(obj(a).get("result")) for a in attempts]
    require(expected[-1] == catalog.get("result"), "Inconsistent final LOCAL result.")
    if "pauseRetry" in catalog:
        require(count == 2, "Unexpected pause retry.")
        expected.insert(1, obj(obj(catalog["pauseRetry"]).get("handoff")))
    local = expected[0].get("localSessionId")
    generations = [a.get("RunGeneration") for a in expected]
    require(isinstance(local, str) and local and all(a.get("localSessionId") == local for a in expected)
            and all(integer(g) for g in generations)
            and all(b == a + 1 for a, b in zip(generations, generations[1:])),
            "Missing, mixed or unordered LOCAL generations.")
    require(over_generation is None or integer(over_generation) and over_generation in generations,
            "The requested generation is absent.")

    receipts = [record(r["message"][len(PREFIX):], "Engine retirement")
                for r in host_rows(events, host) if r["eventCode"] == "log"
                and not obj(r.get("context")).get("pluginId") and r["message"].startswith(PREFIX)]
    require(len(receipts) == len(expected), "Expected one engine retirement per LOCAL attempt.")
    summary = []
    for generation, row in zip(generations, receipts):
        require(row.get("localSessionId") == local and integer(row.get("runGeneration"))
                and row["runGeneration"] == generation and row.get("stage") == "retired",
                "Engine retirement does not match the LOCAL attempt.")
        for layer in ("tracker", "node"):
            require(row.get(layer + "Unknown") is False and all(
                integer(row.get(layer + field), 0) and row[layer + field] == 0
                for field in ("Outstanding", "Untracked")), "Incomplete engine retirement.")
        # Both ledgers count the same calls. The three per-node categories omit Start.
        require(all(integer(row.get(k), 0) and row[k] < 2**63 for k in COUNTERS)
                and row["trackerCalls"] == row["nodeCalls"] and row["execute"] > 0
                and row["execute"] + row["release"] + row["detach"] < row["nodeCalls"],
                "Invalid or inconsistent engine counters.")
        crossed = row["trackerCalls"] > 2048 and row["nodeCalls"] > 2048
        require(generation != over_generation or crossed, "The requested generation did not exceed 2048 calls.")
        summary.append(dict(runGeneration=generation, over2048=crossed, **{k: row[k] for k in COUNTERS}))
    return {"retired": summary}


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__, exit_on_error=False)
    parser.add_argument("--catalog", type=Path, required=True)
    parser.add_argument("--events", type=Path, required=True)
    parser.add_argument("--over-generation", type=int, metavar="N",
                        help="Require both layers of LOCAL RunGeneration N to exceed 2048 calls on their own.")
    try:
        args = parser.parse_args(argv)
        result = check(load(args.catalog, "LOCAL catalog"), args.events, args.over_generation)
    except MissingEvidence as error:
        result = {"error": str(error)}
    except (argparse.ArgumentError, OSError, TypeError, RecursionError):
        result = {"error": "Invalid retirement evidence or arguments."}
    print(json.dumps(result, separators=(",", ":")))
    return int("error" in result)


if __name__ == "__main__":
    raise SystemExit(main())

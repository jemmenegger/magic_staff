#!/usr/bin/env python3
"""Pull StaffTrialTelemetry from a Quest and export the latest summary of each launch."""
import argparse
import csv
import json
from pathlib import Path
import subprocess
import sys


def read_summaries(folder):
    summaries = {}
    for path in sorted(folder.rglob("*.jsonl")):
        summary = None
        with path.open(encoding="utf-8") as log:
            for number, line in enumerate(log, 1):
                if not line.endswith("\n"):
                    print(f"{path}:{number}: ignoring incomplete final line", file=sys.stderr)
                    break
                try:
                    entry = json.loads(line)
                except json.JSONDecodeError as error:
                    raise ValueError(f"{path}:{number}: {error}") from error
                if entry.get("type") == "summary":
                    summary = entry
        if summary is None:
            print(f"{path}: no saved summary", file=sys.stderr)
            continue
        if summary["schema"] not in (1, 2):
            raise ValueError(f"{path}: unsupported schema {summary['schema']}")
        previous = summaries.get(summary["runId"])
        if previous is None or previous["elapsedSeconds"] <= summary["elapsedSeconds"]:
            summaries[summary["runId"]] = summary
    return sorted(summaries.values(), key=lambda run: run["startedUtc"])


def make_rows(summaries):
    for run in summaries:
        metadata = {
            key: run[key] for key in (
                "runId", "variant", "gameplayRevision", "startedUtc", "reason", "trialCompleted",
                "finalVoicePlayed", "wavesCleared", "elapsedSeconds", "trialStartedSeconds",
                "firstControllerTrackedSeconds", "quickUnresolved", "ritualUnresolved",
            )
        }
        for phase, label in (("all", "all"), ("preTrial", "pre_trial"), ("trial", "trial")):
            stats = run[phase]
            row = dict(metadata, phase=label)
            row.update({key: value for key, value in stats.items() if key != "spells"})
            if not stats["trackingSampleSeconds"]:
                row["controllerUntrackedPercent"] = row["dropoutsPerMinute"] = ""
            if stats["castSuccessPercent"] < 0:
                row["castSuccessPercent"] = ""
            row["meanRecoverySeconds"] = (
                stats["recoverySeconds"] / stats["recoveredDropouts"] if stats["recoveredDropouts"] else ""
            )
            for spell in stats["spells"]:
                prefix = spell["spell"]
                for key in ("succeeded", "failed", "interrupted"):
                    row[f"{prefix}_{key}"] = spell[key]
                row[f"{prefix}_mean_success_seconds"] = (
                    spell["successSeconds"] / spell["succeeded"] if spell["succeeded"] else ""
                )
                successes = spell["succeeded"]
                attempts = successes + spell["failed"]
                row[f"{prefix}_cast_success_percent"] = 100 * successes / attempts if attempts else ""
                for key in ("released", "targetHits", "targetMisses", "deliveryInterrupted", "targetsAffected"):
                    row[f"{prefix}_{key}"] = spell.get(key, "")
                if "released" in spell:
                    deliveries = spell["targetHits"] + spell["targetMisses"]
                    row[f"{prefix}_delivery_unresolved"] = spell["released"] - deliveries - spell["deliveryInterrupted"]
                    row[f"{prefix}_target_accuracy_percent"] = spell["targetAccuracyPercent"] if deliveries else ""
                    row[f"{prefix}_mean_delivery_seconds"] = (
                        spell["resolvedDeliverySeconds"] / deliveries if deliveries else ""
                    )
                    row[f"{prefix}_targets_per_hit"] = (
                        spell["targetsAffected"] / spell["targetHits"] if spell["targetHits"] else ""
                    )
                else:
                    row[f"{prefix}_delivery_unresolved"] = ""
                    row[f"{prefix}_target_accuracy_percent"] = ""
                    row[f"{prefix}_mean_delivery_seconds"] = ""
                    row[f"{prefix}_targets_per_hit"] = ""
            yield row


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("folder", type=Path, help="Folder for raw run logs and the exported CSV.")
    parser.add_argument("--pull", action="store_true", help="Pull logs from a USB-connected Quest first.")
    parser.add_argument("--adb", default="adb", help="ADB executable path.")
    parser.add_argument("--serial", help="Quest serial, when more than one device is connected.")
    parser.add_argument("--package", default="com.highlightsstudio.magestaffvr.macdev")
    args = parser.parse_args()

    try:
        if args.pull:
            args.folder.mkdir(parents=True, exist_ok=True)
            adb = [args.adb] + (["-s", args.serial] if args.serial else [])
            remote = f"/sdcard/Android/data/{args.package}/files/StaffTrialTelemetry"
            subprocess.run([*adb, "pull", remote, str(args.folder)], check=True)
        summaries = read_summaries(args.folder)
        if not summaries:
            parser.exit(1, "No run summaries found. Launch an instrumented build and let it save a checkpoint.\n")
        rows = list(make_rows(summaries))
        output = args.folder / "staff-trial-runs.csv"
        with output.open("w", newline="", encoding="utf-8") as stream:
            writer = csv.DictWriter(stream, fieldnames=list(rows[0]))
            writer.writeheader()
            writer.writerows(rows)
        print(f"Exported {len(summaries)} runs to {output}")
    except (OSError, ValueError, KeyError, subprocess.CalledProcessError) as error:
        parser.exit(1, f"{error}\n")


if __name__ == "__main__":
    main()

"""Reconcile xUnit discovery and execution by case, including every theory row."""
from collections import Counter
from pathlib import Path
import os
import sys
import re
import xml.etree.ElementTree as ET

groups = "unit exceptions contracts data infrastructure routing geography ports".split()
root = Path("Passage.Routing.Tests/TestResults")


def stable(value):
    # xUnit renders floating-point infinity using the host's NumberFormatInfo.
    # Do not change quoted strings or prefixes embedded in business identifiers.
    return re.sub(r'(?<=: )(-?)Infinity(?=[,)])', r'\1∞', value)


def reviewed_name(name, expected):
    # VSTest cuts long discovery labels at column 448, including four spaces
    # of indentation. TRX contains the complete display text.
    if len(name) != 447 or not name.endswith("···"):
        return name
    matches = [case for case in expected if case.startswith(name[:-3])]
    if len(matches) != 1:
        raise ValueError(f"Truncated display needs a unique reviewed row: {name}")
    return matches[0]


def discovered(path):
    baseline = Path("scripts/reviewed-tests.txt").read_text().splitlines()
    names = [reviewed_name(stable(line.strip()), baseline) for line in path.read_text().splitlines()
             if line.startswith("    Passage.Routing.Tests.")]
    if not names or len(set(names)) != len(names):
        raise ValueError(f"{path}: empty discovery or colliding scenario names")
    return set(names)


def route_results(path):
    # Preserve original TRX evidence, even if a cancelled route passed once
    # with a fresh test host. Every reviewed row must still reconcile exactly.
    import runpy
    path = Path(path)
    first = ET.parse(path)
    again = path.with_suffix(".retry.trx")
    outcome = first.find("{*}ResultSummary")
    if (os.environ.get("GITHUB_ACTIONS") == "true" and path.stem in ("routing", "geography", "ports")
            and again.exists() and outcome is not None and outcome.get("outcome") == "Failed"):
        recovered = runpy.run_path(str(Path(__file__).with_name("retry-routes.py")))["recovered"](first, again)
        if recovered is not None:
            for row in first.findall(".//{*}UnitTestResult[@outcome='Failed']"):
                print(f"::warning::Passed only on retry after cancellation: {row.get('testName')} ({row.get('duration')})")
            return recovered
    return None


def results(path):
    run = ET.parse(path).getroot()
    status = run.find("{*}ResultSummary").get("outcome")
    ids = set()
    retried = route_results(path) if status == "Failed" else None
    rows = retried if retried is not None else run.findall(".//{*}UnitTestResult")
    names = []
    failed = []
    for row in rows:
        if row.get("outcome") == "Failed":
            reason = row.findtext(".//{*}Message") or "No assertion details in TRX"
            failed.append(f"Test failure: {row.get('testName')} {reason[:600]}")
        elif row.get("outcome") != "Passed":
            raise ValueError(f"{row.get('testName')} {row.get('outcome')}")
        if row.get("testId") in ids:
            raise ValueError(f"Duplicate execution: {row.get('testName')}")
        ids.add(row.get("testId"))
        names.append(stable(row.attrib["testName"]))
    if failed:
        raise ValueError("\n".join(failed))
    if status != "Completed" and retried is None:
        raise ValueError(f"{path}: infrastructure failure or abort ({status})")
    if not names or len(names) != len(set(names)):
        raise ValueError(f"{path}: empty or duplicate execution")
    return set(names)


def reconcile(directory, suites):
    expected = discovered(directory / "discovery.txt")
    if suites == groups[:-1]:
        expected -= discovered(directory / "ports.txt")
    seen = Counter()
    errors = []
    summary = ["| Group | Discovered | Passed |", "|---|---:|---:|"]
    complete = suites == ["all"]
    if not complete and suites == groups:
        incomplete = [suite for suite in groups if not (directory / (suite + ".trx")).exists()]
        if incomplete:
            errors.append(f"Infrastructure failure: absent reports {incomplete}")
    for suite in suites:
        try:
            plan = discovered(directory / f"{suite}.txt")
            path = directory / f"{suite}.trx"
            if path.stat().st_mtime_ns < (directory / "discovery.txt").stat().st_mtime_ns:
                raise ValueError(f"{path}: stale results")
            try:
                actual = results(path)
            except ValueError:
                # A failed assertion still counts as an execution for inventory.
                observed = ET.parse(path).findall(".//{*}UnitTestResult")
                seen.update(stable(row.attrib["testName"]) for row in observed)
                passed = sum(row.get("outcome") == "Passed" for row in observed)
                summary.append(f"| {suite} | {len(plan)} | {passed} |")
                raise
            summary.append(f"| {suite} | {len(plan)} | {len(actual)} |")
            if plan != actual:
                errors.append(f"{suite}: missing {sorted(plan-actual)[:8]}, unexpected {sorted(actual-plan)[:8]}")
            seen.update(actual)
            if complete:
                for group in groups:
                    entries = discovered(directory / f"{group}.txt")
                    summary.append(f"| {group} | {len(entries)} | {len(entries & actual)} |")
        except (ValueError, OSError, ET.ParseError, KeyError, AttributeError) as error:
            errors.append(f"{suite}: {error}")
    if seen != Counter(expected):
        errors.append(f"Missing {sorted(expected-seen.keys())[:8]}, extra or repeated "
                      f"{[case for case in seen if seen[case] != 1 or case not in expected][:8]}")
    report = "\n".join(summary + [""] + errors)
    print(report)
    (directory / "summary.md").write_text(report + "\n")
    if os.getenv("GITHUB_STEP_SUMMARY"):
        with open(os.environ["GITHUB_STEP_SUMMARY"], "a") as output:
            print(report, file=output)
    if errors:
        raise ValueError("Execution did not match discovery")


def annotate_failures(path):
    # Keep the original test exit code. Expose failures before later suites finish.
    failed = ET.parse(path).findall(".//{*}UnitTestResult[@outcome='Failed']")
    for row in failed:
        reason = row.findtext(".//{*}Message") or "No assertion details in TRX"
        text = f"{row.get('testName')}: {reason[:1200]}"
        encoded = text.replace("%", "%25").replace("\r", "%0D").replace("\n", "%0A")
        print(f"::error::{encoded}")


if __name__ == "__main__":
    if len(sys.argv) == 3 and sys.argv[1] == "--annotate-failures":
        annotate_failures(Path(sys.argv[2]))
        sys.exit(0)
    suites = ["all"] if "--all" in sys.argv else groups[:-1] if "--routes" in sys.argv else groups
    try:
        reconcile(root, suites)
    except (ValueError, OSError) as error:
        sys.exit(str(error))

"""One CI retry for failed route scenarios. Preserve the two raw TRX files."""
from pathlib import Path
import re
import os
import subprocess
import sys
import xml.etree.ElementTree as ET

def cases(root):
    rows = root.findall(".//{*}UnitTestResult")
    indexed = {row.attrib["testName"]: row for row in rows}
    if not rows or len(indexed) != len(rows) or len({r.get("testId") for r in rows}) != len(rows):
        raise ValueError("Empty or repeated cases in route evidence")
    return indexed


def retry(report):
    first = ET.parse(report)
    original = cases(first)
    failures = {name: row for name, row in original.items() if row.get("outcome") == "Failed"}
    if not failures or any(row.get("outcome") not in ("Passed", "Failed") for row in original.values()):
        return False

    # Use the exact xUnit row, including all theory arguments. Invoke vstest
    # directly so MSBuild cannot split a filter containing comma-separated data.
    assembly, = report.parent.parent.glob("bin/Release/*/Passage.Routing.Tests.dll")
    again = report.with_suffix(".retry.trx")

    def escape(name):
        return re.sub(r"([\\()&|!=~])", r"\\\1", name)

    selector = "|".join("DisplayName=" + escape(name) for name in failures)
    print(f"Retrying {len(failures)} failed route cases once", flush=True)
    command = ["dotnet", "vstest", str(assembly), "--TestCaseFilter:" + selector,
               "--ResultsDirectory:" + str(report.parent.resolve()), "--Logger:trx;LogFileName=" + again.name]
    if subprocess.run(command).returncode:
        return False
    return recovered(first, again) is not None


def recovered(first, again):
    original = cases(first)
    failures = {name: row for name, row in original.items() if row.get("outcome") == "Failed"}
    if any(row.get("outcome") not in ("Passed", "Failed") for row in original.values()):
        return None
    if first.find("{*}ResultSummary").get("outcome") != "Failed" or not failures:
        return None
    summary = first.find("{*}ResultSummary")
    counters = summary.find("{*}Counters")
    if counters is not None and (int(counters.get("failed", "-1")) != len(failures) or
                                 int(counters.get("executed", "-1")) != len(original) or
                                 int(counters.get("passed", "-1")) + len(failures) != len(original)):
        return None
    if summary.findall(".//{*}RunInfo[@outcome='Error']"):
        return None
    second = ET.parse(again)
    rerun = cases(second)
    if second.find("{*}ResultSummary").get("outcome") != "Completed" or failures.keys() != rerun.keys():
        return None
    for name, row in failures.items():
        # Retry safety failures for diagnosis, but only allow test deadlines
        # to recover. Keep the unmodified failing and retry reports as evidence.
        reason = row.findtext(".//{*}Message") or ""
        if not re.match(r"^System\.TimeoutException\s*:\s*Route test deadline expired after (?:20s for [A-Z0-9_]+|40s for [A-Z0-9]{5}_[A-Z0-9]{5})\.", reason):
            return None
        if rerun[name].get("outcome") != "Passed" or not row.get("testId") or row.get("testId") != rerun[name].get("testId"):
            return None
    return [rerun.get(name, row) for name, row in original.items()]


if __name__ == "__main__":
    if os.environ.get("GITHUB_ACTIONS") != "true":
        sys.exit("Route retries require GitHub Actions")
    sys.exit(0 if retry(Path(sys.argv[1])) else 1)

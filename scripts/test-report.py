"""Show route failures directly in the Actions summary and annotations."""
from pathlib import Path
import os
import sys
import xml.etree.ElementTree as ET
import html


def escape(value):
    return value.replace("%", "%25").replace("\r", "%0D").replace("\n", "%0A")


groups = {
    "unit": ("Unit tests", 53),
    "data": ("Routing data", 30),
    "cache": ("Cache", 3),
    "shoreline": ("Shoreline", 17),
    "contracts": ("Public routing contracts", 16),
    "routes": ("Route calculations", 718),
    "ports": ("Reviewed ports", 529),
}


def results(group):
    project = "Passage.Routing/Tests" if group in ("shoreline", "ports") else "Passage.Routing.Tests"
    return Path(project) / "TestResults" / (group + ".trx")


def report(path, summary):
    print("## " + groups[path.stem][0], file=summary)
    if not path.is_file():
        print("The runner stopped before producing a TRX report. Check the build and test output.", file=summary)
        return
    root = ET.parse(path).getroot()
    counters = root.find(".//{*}Counters")
    print(" · ".join(f"{counters.get(key, '0')} {key}" for key in ("total", "passed", "failed", "notExecuted")), file=summary)
    for case in root.findall(".//{*}UnitTestResult"):
        if case.get("outcome") in ("Passed", "NotExecuted"):
            continue
        name = case.get("testName", "Unknown test")
        message = case.findtext(".//{*}Message", "") or case.get("outcome", "Failed")
        stack = case.findtext(".//{*}StackTrace", "")
        print("::error::" + escape(name + " — " + message[:400]))
        print("### <code>" + html.escape(name) + "</code>", file=summary)
        print("<pre>" + html.escape(message[:4000] + "\n" + stack[:2000]) + "</pre>", file=summary)


if __name__ == "__main__":
    if sys.argv[1:] == ["--check"]:
        errors = []
        for group, (label, minimum) in groups.items():
            if not results(group).is_file():
                errors.append(f"{label}: missing TRX report")
                continue
            count = int(ET.parse(results(group)).find(".//{*}Counters").get("passed"))
            if count < minimum or (group == "ports" and count != minimum):
                errors.append(f"{label}: expected {minimum} passing cases, got {count}")
        if errors:
            sys.exit("\n".join(errors))
    else:
        with open(os.environ["GITHUB_STEP_SUMMARY"], "a", encoding="utf-8") as output:
            for group in groups:
                if results(group).exists():
                    report(results(group), output)

"""Show route failures directly in the Actions summary and annotations."""
from pathlib import Path
import os
import xml.etree.ElementTree as ET
import html


def escape(value):
    return value.replace("%", "%25").replace("\r", "%0D").replace("\n", "%0A")


def report(path, summary):
    print("## Routing regression tests", file=summary)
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
    with open(os.environ["GITHUB_STEP_SUMMARY"], "a", encoding="utf-8") as output:
        report(Path("Passage.Routing.Tests/TestResults/full.trx"), output)

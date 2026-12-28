"""Test both complete TRX profiles using the reviewed identities and an isolated report root."""
import json
from pathlib import Path
import re
import subprocess
import sys
import tempfile
import unittest
from xml.etree import ElementTree as ET

repo = Path(__file__).resolve().parents[1]


class PortEvidenceTests(unittest.TestCase):
    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.work = Path(folder.name)
        (self.work / "scripts").symlink_to(repo / "scripts", target_is_directory=True)
        (self.work / "regression list.csv").symlink_to(repo / "regression list.csv")
        (self.work / "Passage.Routing").symlink_to(repo / "Passage.Routing", target_is_directory=True)
        project = self.work / "Passage.Routing.Tests"
        project.mkdir()
        for entry in ("Fixtures", "port-controls.csv"):
            (project / entry).symlink_to(repo / "Passage.Routing.Tests" / entry)
        (project / "TestResults").mkdir()
        self.root = ET.Element("TestRun")
        self.file = self.work / "rows.trx"
        for name in (repo / "scripts/reviewed-tests.txt").read_text().splitlines():
            if ".PortBuildsBothWays(" not in name and ".IndexedPortBuildsBothWays(" not in name:
                continue
            node = ET.SubElement(self.root, "UnitTestResult", testName=name, outcome="Passed")
            code, direction = re.findall(r'"([^"]+)"', name)
            record = dict(schema=1, code=code, direction=direction, returned=True, uncertain=False,
                          fallbackAttempted=False, status="IndexedClear",
                          profile="indexed" if ".IndexedPort" in name else "legacy")
            ET.SubElement(node, "StdOut").text = "PORT_RESULT " + json.dumps(record)
        self.assertEqual(len(self.root), 888)

    def verify(self, good):
        ET.ElementTree(self.root).write(self.file)
        result = subprocess.run([sys.executable, "-B", "scripts/port-catalogue.py", self.file.name],
                                cwd=self.work, capture_output=True, text=True)
        self.assertEqual(result.returncode == 0, good, result.stderr + result.stdout[:300])

    def test_clean_fallback_is_counted_once(self):
        event = self.root[0].find("StdOut")
        sample = json.loads(event.text.removeprefix("PORT_RESULT "))
        sample["fallbackAttempted"] = True
        event.text = "PORT_RESULT " + json.dumps(sample)
        self.verify(True)
        summary = json.loads((self.work / "Passage.Routing.Tests/TestResults/port-coverage.json").read_text())
        self.assertEqual(1, sum(group["fallbackCases"] for group in summary.values()))
        for group in summary.values():
            self.assertEqual(444, group["executed"])
            self.assertEqual([], group["missing"])

    def test_fail_closed(self):
        row = self.root[0]
        stdout = row.find("StdOut")
        original = stdout.text
        for text in ("", "PORT_RESULT {", original + "\n" + original, original.replace("IndexedClear", "LandConflict"),
                     original.replace("IndexedClear", "IncompleteCoverage"), original.replace("indexed", "legacy") if "indexed" in original else original.replace("legacy", "indexed"),
                     original.replace("false", "true"), original.replace("1,", "true,", 1)):
            with self.subTest(text=text[:60]):
                stdout.text = text
                self.verify(False)
        stdout.text = original
        for outcome in ("Failed", "NotExecuted"):
            row.set("outcome", outcome)
            self.verify(False)
        row.set("outcome", "Passed")
        self.root.remove(row)
        self.verify(False)
        self.root.extend([row, row])
        self.verify(False)


if __name__ == "__main__":
    unittest.main()

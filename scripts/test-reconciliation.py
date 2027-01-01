import importlib.util
import tempfile
from contextlib import redirect_stdout
from io import StringIO
import os
from unittest.mock import patch
import unittest
from pathlib import Path

spec = importlib.util.spec_from_file_location("report", Path(__file__).with_name("test-report.py"))
report = importlib.util.module_from_spec(spec)
spec.loader.exec_module(report)


class ReportTests(unittest.TestCase):
    @patch.dict(os.environ, {"GITHUB_STEP_SUMMARY": ""})
    def test_fail_closed(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            name = "Passage.Routing.Tests.Example.Case"
            for file in ["discovery", "unit"]:
                (root / (file + ".txt")).write_text("    " + name + "\n")
            path = root / "unit.trx"
            with self.assertRaises(ValueError):
                report.reconcile(root, ["unit"])
            row = f'<UnitTestResult testName="{name}" outcome="Passed"/>'
            for value in ["", row * 2, row.replace("Passed", "Failed"), row.replace("Passed", "NotExecuted"),
                          row.replace("Case", "Other"), row]:
                path.write_text(f'<TestRun><ResultSummary outcome="Completed"/><Results>{value}</Results></TestRun>')
                if value == row:
                    report.reconcile(root, ["unit"])
                else:
                    with self.assertRaises(ValueError):
                        report.reconcile(root, ["unit"])


    @patch.dict(os.environ, {"GITHUB_STEP_SUMMARY": ""})
    def test_stale_or_truncated_run(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            name = "Passage.Routing.Tests.Example.Case"
            for file in ["discovery", "unit"]:
                (root / (file + ".txt")).write_text("    " + name + "\n")
            trx = root / "unit.trx"
            trx.write_text("<TestRun>")
            with self.assertRaises(ValueError):
                report.reconcile(root, ["unit"])
            trx.write_text(f'<TestRun><ResultSummary outcome="Completed"/><Results><UnitTestResult testName="{name}" outcome="Passed"/></Results></TestRun>')
            os.utime(trx, (1, 1))
            with self.assertRaises(ValueError):
                report.reconcile(root, ["unit"])


    @patch.dict(os.environ, {"GITHUB_STEP_SUMMARY": ""})
    def test_two_groups_must_not_credit_the_same_row_twice(self):
        with tempfile.TemporaryDirectory() as temp:
            directory = Path(temp)
            cases = ["Passage.Routing.Tests.Fixture.First", "Passage.Routing.Tests.Fixture.Second"]
            (directory / "discovery.txt").write_text("".join("    " + name + "\n" for name in cases))
            for suite in ["unit", "exceptions"]:
                (directory / f"{suite}.txt").write_text("    " + cases[0] + "\n")
                (directory / f"{suite}.trx").write_text(
                    f'<TestRun><ResultSummary outcome="Completed"/><Results><UnitTestResult testName="{cases[0]}" outcome="Passed" testId="1"/></Results></TestRun>')
            with self.assertRaises(ValueError):
                report.reconcile(directory, ["unit", "exceptions"])

    def test_aborted_execution_even_with_a_passed_row(self):
        with tempfile.TemporaryDirectory() as temp:
            path = Path(temp) / "aborted.trx"
            path.write_text('<TestRun><ResultSummary outcome="Aborted"/><Results><UnitTestResult testName="A" outcome="Passed"/></Results></TestRun>')
            with self.assertRaises(ValueError):
                report.results(path)

    def test_truncated_preview_must_resolve_to_one_reviewed_full_row(self):
        prefix = "X" * 444
        preview = prefix + "···"
        full = prefix + "123)"
        self.assertEqual(full, report.reviewed_name(preview, [full]))
        for reference in ([], [full, prefix + "234)"]):
            with self.assertRaises(ValueError):
                report.reviewed_name(preview, reference)
        self.assertEqual("ShortLabel···", report.reviewed_name("ShortLabel···", []))

    def test_host_specific_infinity_leaves_quoted_data_alone(self):
        self.assertEqual("Case(lat: -∞, lon: ∞)", report.stable("Case(lat: -Infinity, lon: Infinity)"))
        self.assertEqual('Case(code: "Infinity")', report.stable('Case(code: "Infinity")'))

    def test_discovery_and_trx_agree_across_infinity_formats(self):
        with tempfile.TemporaryDirectory() as temp:
            folder = Path(temp)
            plan = folder / "exceptions.txt"
            result = folder / "exceptions.trx"
            method = "Passage.Routing.Tests.ExceptionContractTests.Invalid_middle_stop_is_rejected_by_both_entry_points"
            for sign in ("", "-"):
                canonical = f"{method}(latitude: {sign}∞, longitude: 0)"
                linux = canonical.replace("∞", "Infinity")
                for label in (linux, canonical):
                    plan.write_text(f"    {label}\n")
                    result.write_text(
                        '<TestRun><ResultSummary outcome="Completed"/><Results>'
                        f'<UnitTestResult testName="{label}" outcome="Passed" testId="1"/>'
                        '</Results></TestRun>')
                    self.assertEqual({canonical}, report.discovered(plan))
                    self.assertEqual({canonical}, report.results(result))
                plan.write_text(f"    {linux}\n    {canonical}\n")
                with self.assertRaisesRegex(ValueError, "colliding"):
                    report.discovered(plan)

    def test_ci_reports_every_failed_row_without_interpreting_workflow_commands(self):
        with tempfile.TemporaryDirectory() as temp:
            path = Path(temp) / "exceptions.trx"
            path.write_text(
                '<TestRun><Results><UnitTestResult testName="A" outcome="Passed"/>'
                '<UnitTestResult testName="B" outcome="Failed"><Output><ErrorInfo>'
                '<Message>50% complete\n::warning::input</Message></ErrorInfo></Output></UnitTestResult>'
                '<UnitTestResult testName="C" outcome="Failed"/></Results></TestRun>')
            output = StringIO()
            with redirect_stdout(output):
                report.annotate_failures(path)
            self.assertEqual(["::error::B: 50%25 complete%0A::warning::input",
                              "::error::C: No assertion details in TRX"], output.getvalue().splitlines())

    def test_reviewable_theory_ids_are_required(self):
        with tempfile.TemporaryDirectory() as temp:
            path = Path(temp) / "theories.txt"
            path.write_text("    Passage.Routing.Tests.Example.Method(data: 42)\n" * 2)
            with self.assertRaises(ValueError):
                report.discovered(path)


class RouteRetryTests(unittest.TestCase):
    def test_only_an_exact_success_after_deadline_cancellation_can_recover(self):
        with tempfile.TemporaryDirectory() as folder, patch.dict("os.environ", {"GITHUB_ACTIONS": "true"}):
            file = Path(folder) / "geography.trx"
            retry = file.with_suffix(".retry.trx")
            raw = ('<TestRun><ResultSummary outcome="Failed"/><Results>'
                   '<UnitTestResult testName="arrival" testId="1" outcome="Failed">'
                   '<Output><ErrorInfo><Message>System.TimeoutException : Route test deadline expired after 20s for ROSUL.</Message></ErrorInfo></Output>'
                   '</UnitTestResult><UnitTestResult testName="departure" testId="2" outcome="Passed"/>'
                   '</Results></TestRun>')
            success = ('<TestRun><ResultSummary outcome="Completed"/><Results>'
                       '<UnitTestResult testName="arrival" testId="1" outcome="Passed"/></Results></TestRun>')
            file.write_text(raw)
            retry.write_text(success)
            self.assertEqual({"arrival", "departure"}, report.results(file))
            self.assertEqual(raw, file.read_text())
            file.write_text(raw.replace("20s for ROSUL", "40s for USJNP_FIPAR"))
            self.assertEqual({"arrival", "departure"}, report.results(file))
            file.write_text(raw)
            for invalid in [success.replace("arrival", "departure"), success.replace('testId="1"', 'testId="3"'),
                            success.replace("Completed", "Aborted"), success.replace("Passed", "Failed")]:
                retry.write_text(invalid)
                with self.assertRaises(ValueError):
                    report.results(file)
            retry.write_text(success)
            for message in ["Assert.True() Failure", "System.OperationCanceledException", "System.Threading.Tasks.TaskCanceledException"]:
                file.write_text(raw.replace("System.TimeoutException", message))
                with self.assertRaises(ValueError):
                    report.results(file)
            for mixed in [
                raw.replace('outcome="Passed"', 'outcome="NotExecuted"'),
                raw.replace('testId="2"', 'testId="1"'),
                raw.replace('outcome="Failed"/>', 'outcome="Aborted"/>'),
                raw.replace('outcome="Failed"/>', 'outcome="Failed"><Counters failed="1" executed="3" passed="1"/></ResultSummary>'),
            ]:
                file.write_text(mixed)
                with self.assertRaises(ValueError):
                    report.results(file)
            file.write_text(raw)
            with patch.dict("os.environ", {"GITHUB_ACTIONS": "false"}), self.assertRaises(ValueError):
                report.results(file)


if __name__ == "__main__":
    unittest.main()

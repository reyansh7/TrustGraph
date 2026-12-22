"""check_fixtures.py must accept every graph fixture and name the fault in every invalid one."""

import contextlib
import io
import json
import pathlib
import sys
import tempfile
import unittest

ROOT = pathlib.Path(__file__).resolve().parents[3]
sys.path.insert(0, str(ROOT / "tools/contracts"))

GRAPH = ROOT / "contracts/fixtures/graph"
INVALID = ROOT / "contracts/fixtures/invalid"


def codes_for(path):
    from check_fixtures import check_file

    return {problem.code for problem in check_file(path)}


def run_cli(directory):
    from check_fixtures import main

    output = io.StringIO()
    with contextlib.redirect_stdout(output):
        status = main([str(directory)])
    return status, output.getvalue()


class InvalidFixtures(unittest.TestCase):
    def test_every_invalid_fixture_reports_its_code_and_no_other(self):
        files = sorted(INVALID.glob("*.json"))
        self.assertTrue(files, "no invalid fixtures")
        for path in files:
            with self.subTest(path.name):
                self.assertEqual(codes_for(path), {path.stem.split("__")[0]})

    def test_every_code_the_checker_can_report_has_a_fixture(self):
        from check_fixtures import CODES

        covered = {path.stem.split("__")[0] for path in INVALID.glob("*.json")}
        self.assertEqual(covered, set(CODES))


class GraphFixtures(unittest.TestCase):
    def test_all_graph_fixtures_pass(self):
        status, output = run_cli(GRAPH)
        self.assertEqual(status, 0, output)
        self.assertIn("13 fixtures, 0 errors", output)


class CommandLine(unittest.TestCase):
    def test_a_bad_file_is_reported_as_file_code_detail(self):
        with tempfile.TemporaryDirectory() as directory:
            path = pathlib.Path(directory) / "broken.json"
            path.write_text("{not json", encoding="utf-8")
            status, output = run_cli(directory)
        self.assertEqual(status, 1)
        self.assertRegex(output, r"broken\.json: SCHEMA: ")
        self.assertIn("1 fixtures, 1 errors", output)

    def test_a_directory_without_fixtures_is_an_error(self):
        with tempfile.TemporaryDirectory() as directory:
            status, output = run_cli(directory)
        self.assertEqual(status, 1, output)

    def test_a_duplicate_key_is_not_silently_dropped(self):
        with tempfile.TemporaryDirectory() as directory:
            path = pathlib.Path(directory) / "twice.json"
            path.write_text('{"name": "a", "name": "b", "events": [], "queries": []}', encoding="utf-8")
            status, output = run_cli(directory)
        self.assertEqual(status, 1)
        self.assertIn("duplicate key", output)


if __name__ == "__main__":
    unittest.main()

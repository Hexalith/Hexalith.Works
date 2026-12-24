"""Refusal controls for the offline Registry rehearsal."""

import contextlib
import importlib.util
import io
import json
import subprocess
import tempfile
import unittest
import xml.etree.ElementTree as ET
from pathlib import Path
from unittest import mock

SPEC = importlib.util.spec_from_file_location("registry_g5", Path(__file__).parents[1] / "verify-registry-g5.py")
g5 = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(g5)


def results(suite):
    rows = g5.SUITES[suite]
    total = str(sum(rows.values()))
    document = ET.Element("assemblies")
    assembly = ET.SubElement(document, "assembly", total=total, passed=total, failed="0", skipped="0", errors="0")
    assembly.set("not-run", "0")
    for method in rows:
        for arguments in g5.THEORIES.get(method, [{}]):
            name = g5.display_name(suite, method, arguments)
            ET.SubElement(assembly, "test", name=name, type=suite, result="Pass", method=method)
    return document


class RegistryG5Tests(unittest.TestCase):
    def test_explicit_revision_only(self):
        for candidate in ("HEAD", "a" * 39, "A" * 40, "a" * 40 + "\n"):
            with self.subTest(candidate=candidate), self.assertRaisesRegex(g5.Refused, "source.revision"):
                g5.clean(g5.ROOT, candidate)
        with mock.patch.object(g5, "revision", return_value=g5.OLD), self.assertRaisesRegex(g5.Refused, "revision"):
            g5.clean(g5.ROOT, g5.BASE)

    def test_refuses_untracked_and_hidden_inputs(self):
        for changes, files in [("?? private", ""), ("", "S hidden"), ("", "h hidden")]:
            with (mock.patch.object(g5, "git", side_effect=[g5.BASE, str(g5.ROOT), changes, files]),
                  self.assertRaisesRegex(g5.Refused, "source.dirty")):
                g5.clean(g5.ROOT, g5.BASE)

    def test_changed_historical_tree(self):
        with (mock.patch.object(g5, "clean", return_value=g5.BASE_TREE),
              mock.patch.object(g5, "revision", return_value=g5.BASE_TREE),
              self.assertRaisesRegex(g5.Refused, "source.tree")):
            g5.sources(g5.ROOT, g5.BASE)

    def test_missing_fixture_reports_baseline_name_only(self):
        path = str(g5.SCHEMA / "WorkTreeGolden/CreateWorkItem.v1.json")
        for changed, expected in [(path + "\0private-marker", "frozen.WorkTreeGolden.CreateWorkItem.v1.json"),
                                  ("private-marker", "frozen.inventory")]:
            with (mock.patch.object(g5, "git", side_effect=[changed + "\0", path + "\0"]),
                  self.assertRaises(g5.Refused) as refusal):
                g5.frozen(g5.ROOT)
            self.assertEqual(str(refusal.exception), expected)

    def test_mismatched_builds_tool_refuses_before_extraction(self):
        with tempfile.TemporaryDirectory() as job:
            root = Path(job)
            lock = g5.direct(root, "Platform") / "eng/builds-tool.lock.json"
            lock.parent.mkdir(parents=True)
            lock.write_text(json.dumps({"packages": [{"id": "tool", "version": "1", "contentHash": "changed"}]}))
            archive = root / "tool/1/tool.1.nupkg"
            archive.parent.mkdir(parents=True)
            archive.write_bytes(b"fixture")
            with mock.patch.dict(g5.os.environ, NUGET_PACKAGES=job), self.assertRaisesRegex(g5.Refused, "tool-lock"):
                g5.tool_root(root, root)

    def test_exact_discovery_including_refusal_theory(self):
        self.assertEqual([sum(rows.values()) for rows in g5.SUITES.values()], [15, 22, 4])
        for suite in g5.SUITES:
            g5.inventory(suite, results(suite))
            for attr, value in [("result", "Skip"), ("method", "replacement"), ("type", "other")]:
                document = results(suite)
                document.find(".//test").set(attr, value)
                with self.subTest(suite=suite, attr=attr), self.assertRaises(g5.Refused):
                    g5.inventory(suite, document)
            document = results(suite)
            document.find("assembly").set("skipped", "1")
            with self.assertRaises(g5.Refused):
                g5.inventory(suite, document)

    def test_equal_counts_cannot_replace_fence_or_occurrence(self):
        for method in (g5.MISSING, g5.OCCURRENCE):
            document = results(g5.GOLDEN)
            document.find(f".//test[@method='{method}']").set("name", "replacement")
            with self.subTest(method=method), self.assertRaisesRegex(g5.Refused, "vector"):
                g5.inventory(g5.GOLDEN, document)

    def test_same_count_theory_changes_are_rejected(self):
        for suite, methods in g5.SUITES.items():
            for method in methods.keys() & g5.THEORIES.keys():
                with self.subTest(method=method):
                    document = results(suite)
                    row = document.find(f".//test[@method='{method}']")
                    args = g5.THEORIES[method][0]
                    field = "messageId" if method == g5.OCCURRENCE else next(iter(args))
                    # An altered suffix on a long occurrence key must survive display-name formatting.
                    changed = dict(args, **{field: str(args[field]) + "private-marker"})
                    row.set("name", g5.display_name(suite, method, changed))
                    with self.assertRaises(g5.Refused) as failure:
                        g5.inventory(suite, document)
                    self.assertNotIn("private-marker", str(failure.exception))

    def test_failing_row_reports_only_its_known_identifier(self):
        for suite, method, check in [
            (g5.GOLDEN, g5.OCCURRENCE, "vector.AdmitChild"),
            (g5.GOLDEN, g5.MISSING, "vector.ReservationId"),
            (g5.REFUSAL, "RegistryCallerCannotUseTheFixtureIssuer", "tests.RegistryCallerCannotUseTheFixtureIssuer"),
        ]:
            document = results(suite)
            document.find("assembly").set("failed", "1")
            row = document.find(f".//test[@method='{method}']")
            row.set("result", "Fail")
            ET.SubElement(row, "failure").text = "private-marker"
            with self.assertRaises(g5.Refused) as failure:
                g5.inventory(suite, document)
            self.assertEqual(check, str(failure.exception))

    def test_probe_errors_only_identify_recognized_stages(self):
        for output, check in [(b"assembly\nCreateWorkItem", "CreateWorkItem"), (b"private", "inventory")]:
            failed = subprocess.CompletedProcess([], 1, output, b"private")
            with (mock.patch.object(g5.subprocess, "run", return_value=failed),
                  self.assertRaisesRegex(g5.Refused, "^historical.read." + check + "$")):
                g5.run(g5.ROOT, ["probe"], "historical.read", stages=["assembly", "CreateWorkItem", "complete"])

    def test_successful_process_must_finish_every_probe_stage(self):
        incomplete = subprocess.CompletedProcess([], 0, b"assembly\nCreateWorkItem\n", b"")
        with (mock.patch.object(g5.subprocess, "run", return_value=incomplete),
              self.assertRaisesRegex(g5.Refused, "^historical.read.inventory$")):
            g5.run(g5.ROOT, ["probe"], "historical.read", stages=["assembly", "CreateWorkItem", "complete"])

    def test_subprocess_failure_never_exports_diagnostics(self):
        secret = "private-fixture-marker"
        failed = subprocess.CompletedProcess([], 1, secret.encode(), secret.encode())
        with (mock.patch.object(g5.subprocess, "run", return_value=failed),
              self.assertRaisesRegex(g5.Refused, "^historical.read$")):
            g5.run(g5.ROOT, ["probe", secret], "historical.read")

    def test_public_failure_is_value_free_and_never_clobbers_evidence(self):
        secret = "private-fixture-marker"
        with tempfile.TemporaryDirectory() as job:
            path = Path(job) / "report"
            args = ["--offline", "--candidate", secret, "--output", str(path)]
            out = io.StringIO()
            with contextlib.redirect_stdout(out), contextlib.redirect_stderr(out):
                self.assertEqual(g5.main(args), 1)
                first = (path / "report.json").read_text()
                self.assertEqual(g5.main(args), 1)
                self.assertEqual(first, (path / "report.json").read_text())
                self.assertEqual(g5.main([*args, "--" + secret]), 1)
            self.assertNotIn(secret, first + out.getvalue())
            self.assertEqual(json.loads(first), {
                "result": "refused", "writerClearance": "withheld", "historical": g5.OLD, "check": "source.revision",
            })

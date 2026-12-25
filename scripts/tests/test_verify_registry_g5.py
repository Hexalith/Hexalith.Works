"""Refusal controls for the offline Registry rehearsal."""

import base64
import contextlib
import hashlib
import importlib.util
import io
import json
import subprocess
import tempfile
import unittest
import xml.etree.ElementTree as ET
import zipfile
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
    def test_extracts_only_the_verified_bytes(self):
        with tempfile.TemporaryDirectory() as job, mock.patch.dict(g5.os.environ, NUGET_PACKAGES=job):
            root = Path(job)
            lock = g5.direct(root, "Platform") / "eng/builds-tool.lock.json"
            lock.parent.mkdir(parents=True)
            archive = root / "tool/1/tool.1.nupkg"
            archive.parent.mkdir(parents=True)
            dll = "Hexalith.Builds.Tooling.dll"
            with zipfile.ZipFile(archive, "w") as fixture:
                fixture.writestr("tools/net11.0/any/" + dll, b"inert")
            package = {"id": "tool", "version": "1", "contentHash": "changed"}
            lock.write_text(json.dumps({"packages": [package]}))
            with self.assertRaisesRegex(g5.Refused, "tool-lock"):
                g5.tool_root(root, root)
            self.assertFalse((root / "tool/tools").exists())
            package["contentHash"] = base64.b64encode(hashlib.sha512(archive.read_bytes()).digest()).decode()
            lock.write_text(json.dumps({"packages": [package]}))
            original = zipfile.ZipFile

            def replace_before_open(stream):
                archive.write_bytes(b"replaced")
                return original(stream)

            with mock.patch.object(zipfile, "ZipFile", side_effect=replace_before_open):
                self.assertEqual((g5.tool_root(root, root) / dll).read_bytes(), b"inert")

    def test_prepared_successor_cannot_change_independently_of_the_original(self):
        with tempfile.TemporaryDirectory() as job:
            new = Path(job) / "successor"
            g5.clone(g5.ROOT, new, g5.BASE)
            (new / "README.md").write_text("scratch-only")
            old = Path(job) / "historical"
            clean = g5.clean

            def check(root, expected, *, historical=False):
                if root == old and historical:
                    return g5.OLD_TREE
                self.assertEqual(root, new)
                return clean(root, expected)

            with (mock.patch.object(g5, "clean", side_effect=check),
                  self.assertRaisesRegex(g5.Refused, "source.dirty")):
                g5.recheck(old, new, g5.BASE, g5.BASE_TREE)

    def test_ignores_remote_user_sources_and_requires_local_audit_data(self):
        with tempfile.TemporaryDirectory() as job:
            root = Path(job)
            user = root / "user"
            config = user / ".nuget/NuGet/NuGet.Config"
            config.parent.mkdir(parents=True)
            config.write_text('<configuration><auditSources><add key="remote" value="https://invalid.test/" />'
                              '</auditSources></configuration>')
            cache = user / "cache"
            source = cache / g5.cache_key("https://api.nuget.org/v3/index.json")
            source.mkdir(parents=True)
            sdk = user / ".dotnet/sdk-vulnerability-cache"
            sdk.mkdir(parents=True)
            (sdk / ".sentinel").touch()
            (sdk / "sdk-status-11.0.100.json").write_text('{"Cves":[]}')
            entries = [{"@name": name, "@id": "https://api.nuget.org/v3-vulnerabilities/" + name} for name in g5.PAGES]
            (source / "vuln_index.dat").write_text(json.dumps(entries))
            (source / "vuln_data_base.dat").write_text('{"sample":[]}')
            scratch = root / "job"
            with (mock.patch.dict(g5.os.environ, HOME=str(user), NUGET_PACKAGES=job, DOTNET_CLI_HOME=str(user),
                                  NUGET_HTTP_CACHE_PATH=str(cache)),
                  mock.patch.object(g5.subprocess, "run") as process):
                with self.assertRaisesRegex(g5.Refused, "offline.audit"):
                    g5.offline_restore(scratch)
                (source / "vuln_data_update.dat").write_text("{}")
                env, args = g5.offline_restore(scratch)
                self.assertNotEqual(env["HOME"], str(user))
                local = scratch / "NuGet.Config"
                self.assertIn(f"-p:RestoreConfigFile={local}", args)
                self.assertIn("-p:NuGetAudit=true", args)
                self.assertIn("-p:NuGetAuditMode=all", args)
                self.assertEqual([s.get("value") for s in ET.parse(local).iter("add")],
                                 [str(scratch / "feed"), g5.AUDIT + "index.json"])
                self.assertNotIn("invalid.test", local.read_text())
                process.assert_not_called()

    def test_requires_real_audit_cache_hits(self):
        with (mock.patch.object(g5, "offline_restore", return_value=({}, [])),
              mock.patch.object(g5, "run", return_value="Build succeeded."),
              self.assertRaisesRegex(g5.Refused, "offline.audit")):
            g5.build(g5.ROOT, Path("Probe.csproj"), Path("artifacts"), None)

    def test_reports_only_recognized_catalog_and_corpus_identifiers(self):
        for marker in ("catalog.RequestChild", "events.WorkItemCreated", "discriminator.AdmitChild",
                       "commands.AssignWorkItem", "exchange.SpawnChild", "catalog.private-marker"):
            failed = subprocess.CompletedProcess([], 1, marker.encode(), b"private-marker")
            with (mock.patch.object(g5.subprocess, "run", return_value=failed),
                  mock.patch.object(g5, "git", return_value="\n".join(f"type|{name}" for name in
                                    ["RequestChild", "WorkItemCreated", "AdmitChild", "AssignWorkItem", "SpawnChild"])),
                  self.assertRaises(g5.Refused) as failure):
                g5.run(g5.ROOT, ["probe"], "successor.read", probe_run=True)
            self.assertEqual(str(failure.exception), "successor.read." +
                             ("inventory" if "private" in marker else marker))

    def test_missing_known_vector_names_and_unknown_entries_stay_private(self):
        with tempfile.TemporaryDirectory() as job:
            folder = Path(job)
            for name in g5.VECTORS:
                (folder / name).write_bytes(b"vector")
            (folder / "private-marker").touch()
            with self.assertRaisesRegex(g5.Refused, "^historical.read.vectors$"):
                g5.vectors(folder, "historical.read")
            for name in g5.VECTORS:
                path = folder / name
                path.unlink()
                with self.assertRaisesRegex(g5.Refused, f"^historical.read.{name}$"):
                    g5.vectors(folder, "historical.read")
                path.write_bytes(b"vector")

    def test_each_reader_must_finish_after_successful_writes(self):
        for reader in ("historical", "successor"):
            for outcome in ("failed", "absent", "missing-result"):
                with tempfile.TemporaryDirectory() as job, self.subTest(reader=reader, outcome=outcome):
                    report, calls = self.rehearsal(Path(job), reader, outcome)
                    self.assertEqual(calls[:2], ["historical.write", "successor.write"])
                    self.assertEqual(report["result"], "refused")
                    self.assertTrue(report["check"].startswith(reader + ".read"))
                    self.assertNotIn("historicalToSuccessor", report)
                    self.assertNotIn("successorToHistorical", report)
                    self.assertEqual(report["writerClearance"], "withheld")

    def test_offline_success_does_not_attest_fleet_exclusion(self):
        with tempfile.TemporaryDirectory() as job:
            report, calls = self.rehearsal(Path(job))
            self.assertEqual(calls, ["historical.write", "successor.write", "historical.read", "successor.read"])
            self.assertEqual(report["result"], "offline-pass")
            self.assertEqual(report["oldReaders"], "incompatible")
            self.assertEqual(report["oldReaderExclusion"], "required")
            self.assertEqual(report["writerClearance"], "withheld")

    def rehearsal(self, job, reader=None, outcome=None):
        calls = []

        def child(root, args, check, env=None, *, probe_run=False):
            if check == "sdk":
                return "11.0.100"
            self.assertTrue(probe_run)
            calls.append(check)
            if args[2] == "write":
                for name in g5.VECTORS:
                    (args[-1] / name).write_bytes(b"vector")
            elif root.name == reader:
                if outcome == "failed":
                    raise g5.Refused(check + ".CreateWorkItem")
                if outcome == "absent":
                    return None
            return "\n".join(g5.MARKERS)

        compare = g5.compare

        def exercise(*args):
            reads = compare(*args)
            return {pair for pair in reads if outcome != "missing-result" or pair[1] != reader}

        with (mock.patch.object(g5, "prepare", return_value=(job / "historical", job / "successor")),
              mock.patch.object(g5, "offline_restore", return_value=({}, [])),
              mock.patch.object(g5, "sources", return_value=g5.BASE_TREE), mock.patch.object(g5, "probe"),
              mock.patch.object(g5, "revision"), mock.patch.object(g5, "run", side_effect=child),
              mock.patch.object(g5, "compare", side_effect=exercise), mock.patch.object(g5, "suites"),
              mock.patch.object(g5, "recheck"), contextlib.redirect_stdout(io.StringIO())):
            output = job / "result"
            code = g5.main(["--offline", "--candidate", g5.BASE, "--output", str(output)])
            self.assertEqual(code, int(reader is not None))
            return json.loads((output / "report.json").read_bytes()), calls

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

    def test_missing_fixture_reports_baseline_name_only(self):
        path = str(g5.SCHEMA / "WorkTreeGolden/CreateWorkItem.v1.json")
        for changed, expected in [(path + "\0private-marker", "frozen.WorkTreeGolden.CreateWorkItem.v1.json"),
                                  ("private-marker", "frozen.inventory")]:
            with (mock.patch.object(g5, "git", side_effect=[changed + "\0", path + "\0"]),
                  self.assertRaises(g5.Refused) as refusal):
                g5.frozen(g5.ROOT)
            self.assertEqual(str(refusal.exception), expected)

    def test_incomplete_probe_cannot_pass_even_with_zero_exit(self):
        for output in (b"private-fixture-marker", b"assembly\nCreateWorkItem", b"complete"):
            incomplete = subprocess.CompletedProcess([], 0, output, b"")
            with (mock.patch.object(g5.subprocess, "run", return_value=incomplete),
                  self.assertRaisesRegex(g5.Refused, r"^successor.read.(inventory|CreateWorkItem|complete)$")):
                g5.run(g5.ROOT, ["probe"], "successor.read", probe_run=True)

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
            self.assertEqual(json.loads(first), {"result": "refused", "writerClearance": "withheld",
                                                 "check": "source.revision", "historical": g5.OLD})

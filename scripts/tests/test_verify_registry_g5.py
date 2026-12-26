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
            lock.write_text(json.dumps({"schemaVersion": 1, "packages": [package]}))
            with mock.patch.object(g5, "TOOL", package), self.assertRaisesRegex(g5.Refused, "tool-lock"):
                g5.tool_root(root, root)
            self.assertFalse((root / "tool/tools").exists())
            package["contentHash"] = base64.b64encode(hashlib.sha512(archive.read_bytes()).digest()).decode()
            lock.write_text(json.dumps({"schemaVersion": 1, "packages": [package]}))
            # A matching local archive and lock do not replace the independently pinned CLI.
            with self.assertRaisesRegex(g5.Refused, "tool-lock"):
                g5.tool_root(root, root)
            original = zipfile.ZipFile

            def replace_before_open(stream):
                archive.write_bytes(b"replaced")
                return original(stream)

            with (mock.patch.object(zipfile, "ZipFile", side_effect=replace_before_open),
                  mock.patch.object(g5, "TOOL", package)):
                self.assertEqual((g5.tool_root(root, root) / dll).read_bytes(), b"inert")

    def test_prepared_successor_cannot_change_independently_of_the_original(self):
        with tempfile.TemporaryDirectory() as job:
            new = Path(job) / "successor"
            g5.clone(g5.ROOT, new, g5.PRODUCT)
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
            (sdk / "sdk-status-11.0.100.json").write_text('{"Cves":[{"Id":"CVE-test"}]}')
            entries = [{"@name": name, "@id": "https://api.nuget.org/v3-vulnerabilities/" + name} for name in g5.PAGES]
            (source / "vuln_index.dat").write_text(json.dumps(entries))
            page = source / "vuln_data_base.dat"
            page.write_text(json.dumps({"yamldotnet": [{"url": g5.ADVISORY, "severity": 2, "versions": "(, 18.1.2)"}]}))
            scratch = root / "job"
            hashes = {p.name: hashlib.sha256(p.read_bytes()).hexdigest()
                      for p in (sdk / "sdk-status-11.0.100.json", page, source / "vuln_index.dat")}
            hashes["vuln_data_update.dat"] = hashlib.sha256(b"{}").hexdigest()
            with (mock.patch.dict(g5.os.environ, HOME=str(user), NUGET_PACKAGES=job, DOTNET_CLI_HOME=str(user),
                                  NUGET_HTTP_CACHE_PATH=str(cache)),
                  mock.patch.dict(g5.AUDIT_HASHES, hashes),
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
                page.write_text(page.read_text() + "\n")
                with self.assertRaisesRegex(g5.Refused, "offline.audit"):
                    g5.offline_restore(scratch)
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
            for outcome in ("failed", "absent", "missing-result", "swapped"):
                with tempfile.TemporaryDirectory() as job, self.subTest(reader=reader, outcome=outcome):
                    report, calls = self.rehearsal(Path(job), reader, outcome)
                    self.assertEqual(calls[:2], ["historical.write", "successor.write"])
                    self.assertEqual(report["result"], "refused")
                    self.assertTrue(report["check"].startswith(reader + ".read"))
                    if outcome == "swapped":
                        self.assertEqual(report["check"], reader + ".read.assembly")
                    self.assertNotIn("historicalToSuccessor", report)
                    self.assertNotIn("successorToHistorical", report)
                    self.assertEqual(report["writerClearance"], "withheld")

    def test_offline_success_does_not_attest_fleet_exclusion(self):
        with tempfile.TemporaryDirectory() as job:
            report, calls = self.rehearsal(Path(job))
            self.assertEqual(calls, ["historical.write", "successor.write", "historical.read", "successor.read"])
            self.assertEqual(report["result"], "offline-pass")
            self.assertEqual(report["publication"], "withheld")
            self.assertEqual(report["allowedActions"], [])
            self.assertEqual(report["product"], "e509ba0644442ad62c91f2a83b6e92668e896c3f")
            self.assertEqual(report["loadedEventStore"], ["7.0.1", "7.6.0"])
            self.assertFalse(report["qualifying"])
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
                    (args[5] / name).write_bytes(b"vector")
            elif root.name == reader:
                if outcome == "failed":
                    raise g5.Refused(check + ".CreateWorkItem")
                if outcome == "absent":
                    return None
            return "\n".join(g5.MARKERS)

        def measured(path, probe, version):
            changed = outcome == "swapped" and path.name == f"{reader}.read.json"
            return {"safe": "replacement" if changed else "digest"}

        compare = g5.compare

        def exercise(*args):
            reads = compare(*args)
            return {pair for pair in reads if outcome != "missing-result" or pair[1] != reader}

        with (mock.patch.dict(g5.os.environ, TMPDIR=str(job)),
              mock.patch.object(g5, "prepare", return_value=(job / "historical", job / "successor")),
              mock.patch.object(g5, "offline_restore", return_value=({}, [])),
              mock.patch.object(g5, "sources", return_value=g5.BASE_TREE), mock.patch.object(g5, "probe"),
              mock.patch.object(g5, "revision"), mock.patch.object(g5, "run", side_effect=child),
              mock.patch.object(g5, "compare", side_effect=exercise), mock.patch.object(g5, "check_substitution"),
              mock.patch.object(g5, "measurements", side_effect=measured),
              mock.patch.object(g5, "suites", return_value={g5.POLICY: 15, g5.GOLDEN: 22, g5.REFUSAL: 4}),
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
                                                 "check": "source.revision", "historical": g5.OLD,
                                                 "qualifying": False, "publication": "withheld", "allowedActions": []})

    def test_sparse_checkout_is_not_a_complete_source(self):
        with (mock.patch.object(g5, "git", side_effect=[g5.BASE, str(g5.ROOT), "", "", "true"]),
              self.assertRaisesRegex(g5.Refused, "source.sparse")):
            g5.clean(g5.ROOT, g5.BASE)

    def test_committed_product_or_protected_test_changes_refuse_before_build(self):
        for path in ["src/changed.cs", str(g5.SCHEMA / "WorkTreeGoldenTests.cs"), "references/Hexalith.Builds"]:
            with (self.subTest(path=path), mock.patch.object(g5, "frozen"), mock.patch.object(g5, "clean"),
                  mock.patch.object(g5, "revision", side_effect=[
                      g5.OLD_TREE, g5.BASE_TREE, g5.PRODUCT_TREE]),
                  mock.patch.object(g5, "git", side_effect=["", g5.PRODUCT, "\n".join([*g5.VERIFIER_FILES, path])]),
                  self.assertRaisesRegex(g5.Refused, "source.delta")):
                g5.sources(g5.ROOT, "b" * 40)

    def test_audit_hit_must_match_each_exact_page_and_have_no_warnings(self):
        hits = ["CACHE " + g5.AUDIT + name for name in ("vulnerabilities", *g5.PAGES)]
        output = "\n".join(hits)
        g5.check_audit(output)
        for missing in hits:
            with self.assertRaisesRegex(g5.Refused, "offline.audit"):
                g5.check_audit(output.replace(missing, missing + "-other"))
        for code in ("NU1900", "NU1901", "NU1902", "NU1903", "NU1904", "NU1905"):
            with self.assertRaisesRegex(g5.Refused, "offline.audit"):
                g5.check_audit(output + "\nwarning " + code)
        with self.assertRaisesRegex(g5.Refused, "audit.reviewed-refusal"):
            g5.check_audit(output + "\nother.csproj : error NU1903: private", reviewed=True)

        message = f"NU1903: Package 'YamlDotNet' 18.1.1 {g5.ADVISORY}"
        error = f"{g5.COMPOSITION}.csproj : error {message}"
        warning = f"{g5.TESTS.name}.csproj : warning {message}"
        reviewed = "\n".join([output, error, warning])
        g5.check_audit(reviewed, reviewed=True)
        for extra in (warning.replace(g5.TESTS.name, "Other"), warning.replace("YamlDotNet", "Other"),
                      error.replace("18.1.1", "18.1.2"), warning.replace(g5.ADVISORY, "other")):
            with self.assertRaisesRegex(g5.Refused, "audit.reviewed-refusal"):
                g5.check_audit(reviewed + "\n" + extra, reviewed=True)

    def test_missing_audit_cache_never_exports_partial_evidence(self):
        with tempfile.TemporaryDirectory() as tmp:
            output = Path(tmp) / "report"
            with (mock.patch.dict(g5.os.environ, NUGET_HTTP_CACHE_PATH=tmp, DOTNET_CLI_HOME=tmp, TMPDIR=tmp),
                  mock.patch.object(g5, "sources"), mock.patch.object(g5, "prepare") as prepare,
                  contextlib.redirect_stdout(io.StringIO())):
                self.assertEqual(g5.main(["--offline", "--candidate", g5.BASE, "--output", str(output)]), 1)
            prepare.assert_not_called()
            self.assertEqual(json.loads((output / "report.json").read_bytes()),
                             {"result": "refused", "candidate": g5.BASE, "historical": g5.OLD,
                              "writerClearance": "withheld", "check": "offline.audit",
                              "qualifying": False, "publication": "withheld", "allowedActions": []})

    def test_reviewed_refusal_requires_the_real_restore_failure(self):
        for code in [0, 2]:
            process = subprocess.CompletedProcess([], code, b"private", b"private")
            with (mock.patch.object(g5.subprocess, "run", return_value=process),
                  self.assertRaisesRegex(g5.Refused, "^audit.reviewed-refusal$")):
                g5.run(g5.ROOT, ["restore"], "restore", reviewed_restore=True)

    def test_integration_assets_bind_yaml_sdk_audit_and_other_packages(self):
        job = Path("job")
        project = job / (g5.TESTS.name + ".csproj")
        dependency = {"target": "Package", "version": "[18.1.2, )", "versionCentrallyManaged": True}
        audit = {"enableAudit": "true", "auditLevel": "low", "auditMode": "all"}
        restore = {"projectPath": str(project), "configFilePaths": ["job/NuGet.Config"],
                   "sources": {"job/feed": {}}, "restoreAuditProperties": audit}
        yaml = "YamlDotNet/18.1.2"
        sdk = {name + "/7.6.0": {"type": "package", "sha512": "sample"} for name in g5.sdk_digests("7.6.0")}
        libraries = {**sdk, yaml: {"type": "package", "sha512": g5.YAML_HASHES["18.1.2"]}}
        target = {**sdk, yaml: {"type": "package", "compile": {"lib/net10.0/YamlDotNet.dll": {}},
                               "runtime": {"lib/net10.0/YamlDotNet.dll": {}}}}
        frameworks = {"net11.0": {"dependencies": {"YamlDotNet": dependency}}}
        data = {"project": {"restore": restore, "frameworks": frameworks},
                "libraries": libraries, "targets": {"net11.0": target}}
        graph = hashlib.sha256("\n".join(name + " sample" for name in sorted(sdk)).encode()).hexdigest()
        with mock.patch.dict(g5.PACKAGE_GRAPHS, {project.stem: graph}):
            g5.check_assets(data, project, job, "7.6.0")
            for obj, change, reason in [
                (audit, {"enableAudit": "false"}, "audit"), (audit, {"auditMode": "direct"}, "audit"),
                (restore, {"projectPath": "unrelated.csproj"}, "project"),
                (restore, {"warningProperties": {"noWarn": ["NU1903"]}}, "audit"),
                (dependency, {"versionCentrallyManaged": False}, "yaml"),
                (dependency, {"version": "[18.1.1, )"}, "yaml"),
                (libraries[yaml], {"sha512": "other"}, "yaml"),
                (target[yaml], {"runtime": {}}, "yaml"),
                (target, {"Hexalith.EventStore.Client/7.6.0": {"type": "project"}}, "sdk"),
                (libraries, {"Hexalith.EventStore.Client/7.6.0": {"type": "package", "sha512": "other"}}, "graph"),
                (data, {"logs": [{"code": "NU1903"}]}, "audit"),
            ]:
                with (self.subTest(change=change), mock.patch.dict(obj, change),
                      self.assertRaisesRegex(g5.Refused, "assets." + reason)):
                    g5.check_assets(data, project, job, "7.6.0")
            with self.assertRaisesRegex(g5.Refused, "assets.sdk"):
                g5.check_assets(data, project, job, "7.0.1")

        sdk = {name + "/7.4.0": {"type": "package", "sha512": "sample"} for name in g5.sdk_digests("7.4.0")}
        graph = hashlib.sha256("\n".join(name + " sample" for name in sorted(sdk)).encode()).hexdigest()
        dependency["version"] = "[18.1.1, )"
        data["libraries"] = {**sdk, "YamlDotNet/18.1.1": {"type": "package", "sha512": g5.YAML_HASHES["18.1.1"]}}
        data["targets"]["net11.0"] = {**sdk, "YamlDotNet/18.1.1": target[yaml]}
        for name, level in ((g5.TESTS.name, "Warning"), (g5.COMPOSITION, "Error")):
            project = job / (name + ".csproj")
            restore["projectPath"] = str(project)
            log = {"code": "NU1903", "level": level, "libraryId": "YamlDotNet", "message": "18.1.1 " + g5.ADVISORY}
            with self.subTest(name=name), mock.patch.dict(g5.REVIEWED_GRAPHS, {name: graph}):
                g5.check_assets(dict(data, logs=[log]), project, job, "7.4.0", reviewed=True)
                for logs in ([], [log, log], [dict(log, code="NU1904")], [dict(log, libraryId="Other")],
                             [dict(log, level="Warning" if level == "Error" else "Error")],
                             [dict(log, message="18.1.2 " + g5.ADVISORY)], [dict(log, message="18.1.1")]):
                    with self.assertRaisesRegex(g5.Refused, "audit.reviewed-refusal"):
                        g5.check_assets(dict(data, logs=logs), project, job, "7.4.0", reviewed=True)

    def test_same_label_control_requires_a_loaded_client_and_digest_refusal(self):
        steps = [*g5.MARKERS[:8], "client.digest"]
        for code, markers in [(0, steps), (1, steps[:-1]), (1, ["client.digest"]), (1, g5.MARKERS)]:
            proc = subprocess.CompletedProcess([], code, "\n".join(markers).encode(), b"private")
            with (mock.patch.object(g5.subprocess, "run", return_value=proc),
                  self.assertRaisesRegex(g5.Refused, "^substitution$")):
                g5.run(g5.ROOT, ["probe"], "substitution", substitute=True)

    def test_loaded_sdk_observations_cannot_drop_or_replace_a_client(self):
        with tempfile.TemporaryDirectory() as tmp:
            folder = Path(tmp)
            assemblies = {}
            for name in ["Hexalith.Works", "Hexalith.Works.Contracts", "Hexalith.Works.Server"]:
                (folder / (name + ".dll")).write_bytes(b"fixture")
                assemblies[name] = hashlib.sha256(b"fixture").hexdigest()
            result = folder / "observations"
            for version in g5.SDK_RELEASES:
                observed = assemblies | g5.sdk_digests(version) | g5.SERIALIZER
                result.write_text(json.dumps(observed))
                g5.measurements(result, folder / "probe", version)
                del observed["Hexalith.EventStore.Client"]
                for change in [{}, {"Hexalith.EventStore.Client": "same-version"}]:
                    result.write_text(json.dumps(observed | change))
                    with self.assertRaisesRegex(g5.Refused, "assembly.measurements"):
                        g5.measurements(result, folder / "probe", version)

    def test_missing_protected_row_fails_even_with_unchanged_totals(self):
        method = "OrdinarySequenceAndSeparateTrustedReplayAttachOnlyTheRequestedChild"
        document = results(g5.GOLDEN)
        row = document.find(f".//test[@method='{method}']")
        document.find("assembly").remove(row)
        with self.assertRaisesRegex(g5.Refused, "tests." + method):
            g5.inventory(g5.GOLDEN, document)

    def test_equal_path_inventory_cannot_hide_missing_or_replaced_verifier_inputs(self):
        with tempfile.TemporaryDirectory() as job:
            root = Path(job)
            for name in g5.VERIFIER_INPUTS:
                (root / name).parent.mkdir(parents=True, exist_ok=True)
                (root / name).write_bytes((g5.ROOT / name).read_bytes())
            for name, (check, _) in g5.VERIFIER_INPUTS.items():
                path = root / name
                path.unlink()
                for state in ("missing", "replaced"):
                    if state == "replaced":
                        path.write_bytes(b"private-marker")
                    with (self.subTest(name=name, state=state), mock.patch.object(g5, "frozen"),
                          mock.patch.object(g5, "clean"), mock.patch.object(g5, "revision", side_effect=[
                              g5.OLD_TREE, g5.BASE_TREE, g5.PRODUCT_TREE]),
                          mock.patch.object(g5, "git", side_effect=["", g5.PRODUCT, "\n".join(g5.VERIFIER_FILES)]),
                          self.assertRaisesRegex(g5.Refused, "^source." + check + "$")):
                        g5.sources(root, "b" * 40)
                path.write_bytes((g5.ROOT / name).read_bytes())

    def test_probe_and_policy_graphs_reject_changed_package_hashes_and_diagnostics(self):
        job = Path("job")
        for graph in ("Probe/7.0.1", "Probe/7.6.0", "Hexalith.Works.UnitTests"):
            name, _, version = graph.partition("/")
            version = version or "7.6.0"
            project = job / (name + ".csproj")
            restore = {"projectPath": str(project), "configFilePaths": ["job/NuGet.Config"],
                       "sources": {"job/feed": {}}, "restoreAuditProperties": {
                           "enableAudit": "true", "auditLevel": "low", "auditMode": "all"}}
            packages = {key + "/" + version: {"type": "package", "sha512": "sample"}
                        for key in g5.sdk_digests(version)}
            packages["Other/1.0.0"] = {"type": "package", "sha512": "sample"}
            data = {"project": {"restore": restore}, "libraries": packages, "targets": {"net11.0": packages}}
            digest = hashlib.sha256("\n".join(key + " sample" for key in sorted(packages)).encode()).hexdigest()
            with self.subTest(graph=graph), mock.patch.dict(g5.PACKAGE_GRAPHS, {graph: digest}):
                g5.check_assets(data, project, job, version)
                with (mock.patch.dict(packages["Other/1.0.0"], sha512="changed"),
                      self.assertRaisesRegex(g5.Refused, "assets.graph")):
                    g5.check_assets(data, project, job, version)
                data["logs"] = [{"code": "NU1903"}]
                with self.assertRaisesRegex(g5.Refused, "assets.audit"):
                    g5.check_assets(data, project, job, version)

    def test_reviewed_root_never_selects_sdk_or_failure_label(self):
        with (tempfile.TemporaryDirectory() as job, mock.patch.dict(g5.os.environ, TMPDIR=job),
              mock.patch.object(g5, "sources"), mock.patch.object(g5, "tool_root", return_value=Path(job)),
              mock.patch.object(g5, "offline_restore", return_value=({}, []))):
            sdk = subprocess.CompletedProcess([], 0, b"11.0.100", b"")
            out = io.StringIO()
            args = ["--offline", "--candidate", g5.REVIEWED, "--reviewed-root", str(Path(job) / "private-marker"),
                    "--output", str(Path(job) / "output")]
            with (mock.patch.object(g5.subprocess, "run", side_effect=[sdk, OSError("private-marker")]),
                  contextlib.redirect_stdout(out)):
                self.assertEqual(g5.main(args), 1)
            self.assertNotIn("private-marker", out.getvalue())
            self.assertEqual(json.loads(out.getvalue())["check"], "build.reviewed.Hexalith.Works.IntegrationTests")
            with (mock.patch.object(g5, "run", side_effect=[g5.SDK, "restore"]),
                  mock.patch.object(g5, "check_audit"), mock.patch.object(Path, "read_bytes", return_value=b"{}"),
                  mock.patch.object(g5, "check_assets") as assets,
                  self.assertRaisesRegex(g5.Refused, g5.PINNED_REFUSAL)):
                g5.check_reviewed(Path(job) / "historical", g5.REVIEWED)
            self.assertEqual([call.args[3] for call in assets.call_args_list], ["7.4.0", "7.4.0"])

    def test_props_markers_and_release_manifest_must_match_both_source_pins(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            files = ("Directory.Build.props", "Directory.Packages.props", "tools/source-debug-dependencies.json",
                     "docs/boundary-decision-record.md", "docs/eventstore-api-surface-constraints.md")
            for name in files:
                (root / name).parent.mkdir(exist_ok=True)
                (root / name).write_bytes(
                    subprocess.check_output(["git", "-C", str(g5.ROOT), "show", f"{g5.PRODUCT}:{name}"])
                )
            pins = {"HEAD:references/Hexalith.EventStore": "7642e92e54ded6f5337a0ab8f86929b34c1ce515",
                    "HEAD:references/Hexalith.PolymorphicSerializations": "ddf6878c4b028d14be099692340027299b2b03a4"}
            with mock.patch.object(g5, "revision", side_effect=lambda _, key: pins[key]):
                g5.selection(root)
                for key in pins:
                    with mock.patch.dict(pins, {key: "0" * 40}), self.assertRaisesRegex(g5.Refused, "source"):
                        g5.selection(root)
                for name, old, new in (
                    (files[0], "7.6.0", "7.5.1"), (files[1], "7.6.0", "7.6.0 "),
                    (files[2], "7.6.0", "7.5.1"), (files[2], "2.0.7", "2.0.8"),
                    (files[3], "7642e92e", "7642e92f"), (files[4], "7642e92e", "7642e92f"),
                ):
                    file = root / name
                    original = file.read_text()
                    file.write_text(original.replace(old, new))
                    with self.subTest(name=name), self.assertRaisesRegex(g5.Refused, "source"):
                        g5.selection(root)
                    file.write_text(original)

    def test_public_entry_rejects_environment_overrides_before_clone(self):
        for key, value in (("HexalithEventStoreVersion", "7.5.1"), ("WorksAllowLocalEventStoreCandidate", "true"),
                           ("nugetAudit", "false"), ("NoWarn", "NU1903"), ("TreatWarningsAsErrors", "false"),
                           ("HexalithPolymorphicSerializationsVersion", "2.0.7"), ("RestoreSources", "local")):
            with (self.subTest(key=key), tempfile.TemporaryDirectory() as job,
                  mock.patch.dict(g5.os.environ, {key: value}), mock.patch.object(g5, "prepare") as prepare,
                  contextlib.redirect_stdout(io.StringIO())):
                output = Path(job) / "report"
                self.assertEqual(g5.main(["--offline", "--candidate", g5.BASE, "--output", str(output)]), 1)
                prepare.assert_not_called()
                report = json.loads((output / "report.json").read_bytes())
                self.assertEqual(report["check"], "environment.override")
                self.assertFalse(report["qualifying"])
                self.assertEqual(report["allowedActions"], [])

    def test_product_and_advisory_control_cannot_pose_as_verifier(self):
        for candidate in (g5.PRODUCT, g5.REVIEWED):
            with mock.patch.object(g5, "sources") as sources, self.assertRaisesRegex(g5.Refused, "source.verifier"):
                g5.verify(candidate)
            sources.assert_not_called()

    def test_same_label_gateway_or_server_cannot_enter_integration(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            artifacts = root / "artifacts"
            project = g5.TESTS / (g5.TESTS.name + ".csproj")
            folder = artifacts / "bin" / g5.TESTS.name / "release"
            folder.mkdir(parents=True)
            for name in (g5.TESTS.name, g5.COMPOSITION):
                obj = artifacts / "obj" / name
                obj.mkdir(parents=True)
                (obj / "project.assets.json").write_text("{}")
            expected = {}
            for name in ("Hexalith.EventStore.Gateway", "Hexalith.EventStore.Server"):
                self.assertIn(name, g5.TEST_BINARIES)
                expected[name] = hashlib.sha256(name.encode()).hexdigest()
                (folder / (name + ".dll")).write_bytes(name.encode())
            with (mock.patch.object(g5, "offline_restore", side_effect=lambda job: ({}, [])),
                  mock.patch.object(g5, "run"), mock.patch.object(g5, "check_audit"),
                  mock.patch.object(g5, "check_assets"), mock.patch.object(g5, "sdk_digests", return_value={}),
                  mock.patch.object(g5, "SERIALIZER", {}), mock.patch.object(g5, "TEST_BINARIES", expected)):
                g5.build(root, project, artifacts, None)
                for name in expected:
                    path = folder / (name + ".dll")
                    path.write_bytes(b"other-producer")
                    with self.subTest(name=name), self.assertRaisesRegex(g5.Refused, "assets.binary." + name):
                        g5.build(root, project, artifacts, None)
                    path.write_bytes(name.encode())

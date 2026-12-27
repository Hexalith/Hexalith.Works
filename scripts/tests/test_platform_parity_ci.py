"""Bootstrap and fail-closed acceptance contracts for the Platform-owned parity gate."""

import copy
import hashlib
import importlib.util
import json
import os
import runpy
import shutil
import subprocess
import tempfile
import unittest
import zipfile
from pathlib import Path
from unittest.mock import Mock, patch

ROOT = Path(__file__).resolve().parents[2]
SPEC = importlib.util.spec_from_file_location("platform_parity_ci", ROOT / "scripts/verify-platform-parity-ci.py")
PARITY = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(PARITY)
RUNTIME = "e" * 64


def commit(root):
    subprocess.run(["git", "init", "-q", str(root)], check=True)
    subprocess.run(["git", "-C", str(root), "add", "."], check=True)
    subprocess.run(
        [
            "git",
            "-C",
            str(root),
            "-c",
            "user.name=Parity fixture",
            "-c",
            "user.email=parity@example.invalid",
            "commit",
            "-qm",
            "test: fixture",
        ],
        check=True,
    )


def modules(names):
    return "".join(
        f'[submodule "{name}"]\n path = references/{name}\n url = https://example.invalid/{name}\n' for name in names
    )


def bootstrap_fixture(directory):
    works = Path(directory) / "works"
    works.mkdir()
    (works / ".gitmodules").write_text(modules(PARITY.DEPENDENCIES))
    (works / "Directory.Packages.props").write_text(
        "<Project><PropertyGroup><HexalithEventStoreVersion>3.126.0</HexalithEventStoreVersion></PropertyGroup></Project>"
    )
    for name in PARITY.DEPENDENCIES:
        dependency = works / "references" / name
        dependency.mkdir(parents=True)
    catalog = works / "references/Hexalith.Builds/Props/Directory.Packages.props"
    catalog.parent.mkdir()
    catalog.write_text(
        "<Project><PropertyGroup><HexalithEventStoreVersion>3.126.0</HexalithEventStoreVersion></PropertyGroup></Project>"
    )
    sdk = works / "references/Hexalith.EventStore"
    (sdk / ".gitmodules").write_text(modules(["Hexalith.Builds", "Hexalith.Commons"]))
    (sdk / "global.json").write_bytes(b'{"sdk":{"version":"10.0.402"}}\r\n')
    commit(sdk)
    subprocess.run(["git", "-C", str(sdk), "tag", "v3.126.0"], check=True)
    platform = works / "references/Hexalith.Platform"
    (platform / ".gitmodules").write_text(
        modules([*PARITY.DEPENDENCIES, "Hexalith.Works", "Not.Root.Declared"])
    )
    (platform / "eng").mkdir()
    shutil.copyfile(
        ROOT / "references/Hexalith.Platform/eng/works_host_snapshot.py",
        platform / "eng/works_host_snapshot.py",
    )
    (platform / "eng/verify-works-host.sh").write_text(
        '#!/usr/bin/env bash\nset -euo pipefail\n[[ "$1" == "--help" ]]\n'
    )
    commit(platform)
    for dependency in (works / "references").iterdir():
        if dependency not in (platform, sdk):
            (dependency / "Directory.Build.props").write_text("<Project />")
            commit(dependency)
    return works, sdk, platform


class RegistryCallerTests(unittest.TestCase):
    job = {"GITHUB_ACTIONS": "true", "GITHUB_REPOSITORY": "Hexalith/Hexalith.Works",
           "HEXALITH_JOB_NAME": "platform-parity"}

    def test_private_marker_is_scoped_to_one_verifier_run(self):
        tenants = set()
        markers = []

        def verify(command, *, env, check):
            self.assertTrue(check)
            self.assertEqual(command[2:], ["--profile", "ci"])
            self.assertEqual(env["WORKS_REGISTRY_SYNTHETIC_CALLER"], "1")
            tenant = env["WORKS_REGISTRY_TENANT"]
            self.assertRegex(tenant, r"^sdk415-tree-[a-f0-9]{32}$")
            tenants.add(tenant)
            marker = Path(env["WORKS_REGISTRY_BEARER_FILE"])
            markers.append(marker)
            self.assertEqual(marker.parent.parent, Path(directory))
            self.assertEqual(marker.parent.stat().st_mode & 0o777, 0o700)
            self.assertEqual(marker.stat().st_mode & 0o777, 0o600)
            self.assertEqual(marker.read_bytes(), b"inert")
            if len(markers) == 2:
                raise subprocess.CalledProcessError(1, command)

        with tempfile.TemporaryDirectory() as directory, patch.object(PARITY.subprocess, "run", side_effect=verify):
            environment = self.job | {"RUNNER_TEMP": directory}
            PARITY.run_canonical_gate(ROOT, ["--profile", "ci"], environment)
            with self.assertRaises(subprocess.CalledProcessError):
                PARITY.run_canonical_gate(ROOT, ["--profile", "ci"], environment)
            self.assertEqual(len(tenants), 2)
            self.assertFalse(any(marker.parent.exists() for marker in markers))
            self.assertEqual(environment, self.job | {"RUNNER_TEMP": directory})

    def test_no_implicit_caller_outside_ci_job_or_with_explicit_inputs(self):
        for args, changes in [
            (["--help"], {}), (["--profile", "full"], {}),
            (["--profile", "ci"], {"GITHUB_ACTIONS": "false"}),
            (["--profile", "ci"], {"GITHUB_REPOSITORY": "another/repo"}),
            (["--profile", "ci"], {"HEXALITH_JOB_NAME": "other"}),
            (["--profile", "ci"], {"WORKS_REGISTRY_TENANT": "explicit"}),
        ]:
            with self.subTest(args=args, changes=changes), patch.object(PARITY.subprocess, "run") as run:
                PARITY.run_canonical_gate(ROOT, args, self.job | changes)
                self.assertEqual(run.call_args.kwargs["env"], self.job | changes)


class PlatformParityBootstrapTests(unittest.TestCase):
    def test_registry_requires_clean_coordinator_with_the_deployed_product(self):
        with tempfile.TemporaryDirectory() as directory:
            platform = Path(directory) / "platform"
            works = platform / "references/Hexalith.Works"
            (works / "src").mkdir(parents=True)
            product = works / "src/Owner.cs"
            product.write_text("// deployed")
            commit(works)
            commit(platform)
            deployed = PARITY.git(works, "rev-parse", "HEAD").decode().strip()
            (works / "coordinator.md").write_text("later coordinator")
            commit(works)
            self.assertEqual(PARITY.registry_revision(works, platform), deployed)
            link = platform / "linked"
            link.symlink_to(works)
            with self.assertRaisesRegex(ValueError, "physical Works"):
                PARITY.registry_revision(link, platform)
            (works / "untracked").touch()
            with self.assertRaisesRegex(ValueError, "clean physical"):
                PARITY.registry_revision(works, platform)
            product.write_text("// different")
            commit(works)
            with self.assertRaisesRegex(ValueError, "reviewed product"):
                PARITY.registry_revision(works, platform)

    def test_registry_does_not_accept_bootstrap_links_without_a_deployed_gitlink(self):
        with tempfile.TemporaryDirectory() as directory:
            works, _, _ = bootstrap_fixture(directory)
            with self.assertRaisesRegex(ValueError, "committed Works gitlink"):
                PARITY.bootstrap(works, Path(directory) / "attempt", registry=True)

    def test_real_snapshot_helper_and_local_git_bootstrap_use_only_root_sources(self):
        with tempfile.TemporaryDirectory() as directory:
            works, sdk, platform = bootstrap_fixture(directory)
            # Preserve an ordinary working overlay without changing any dependency's Git index.
            (platform / "apphost.cs").write_text("// synthetic source overlay\n")
            artifacts = Path(directory) / "attempt"
            leaked = {"Configuration": "Release", "HEXALITH_DAPR_INITIALIZATION_RECEIPT": "dapr-init"}
            with patch.dict(os.environ, leaked, clear=False):
                environment, record, snapshot = PARITY.bootstrap(works, artifacts)
            self.assertEqual(record["coordinatorSha256"], PARITY.coordinator_hashes())
            selected = Path(record["platformRoot"])
            self.assertTrue((selected / ".git").is_dir())
            self.assertNotIn("Configuration", environment)
            self.assertNotIn("HEXALITH_DAPR_INITIALIZATION_RECEIPT", environment)
            self.assertEqual((selected / "apphost.cs").read_text(), "// synthetic source overlay\n")
            self.assertEqual((selected / "references/Hexalith.Works").resolve(), works)
            self.assertEqual((selected.parent / "works").resolve(), works)
            for name in ("Hexalith.McpCli", "Hexalith.Memories"):
                with self.subTest(dependency=name):
                    self.assertEqual((selected / "references" / name).resolve(), works / "references" / name)
                    self.assertEqual(environment[name.replace("Hexalith.", "Hexalith") + "Root"],
                                     str(works / "references" / name))
            self.assertEqual(Path(environment["HexalithEventStoreRoot"]).resolve(), Path(record["sdkRoot"]))
            self.assertEqual((Path(record["sdkRoot"]) / "global.json").read_bytes(), (sdk / "global.json").read_bytes())
            self.assertFalse((selected / "references/Not.Root.Declared").exists())
            binding = snapshot.verify(Path(record["platformSourceBinding"]), selected)
            self.assertEqual(binding["upstreamOrigin"]["root"], str(platform))
            PARITY.run_canonical_gate(selected, ["--help"], environment)
            self.assertEqual(snapshot.origin_files(platform), record["platformSourceFiles"])
            self.assertFalse((artifacts / "gate").exists())
            with self.assertRaises(FileExistsError):
                PARITY.bootstrap(works, artifacts)

    def test_shell_entry_point_selects_its_works_checkout_from_another_directory(self):
        with tempfile.TemporaryDirectory(prefix="works parity ") as directory:
            works, _, _ = bootstrap_fixture(directory)
            scripts = works / "scripts"
            scripts.mkdir()
            for name in PARITY.COORDINATORS:
                shutil.copyfile(ROOT / "scripts" / name, scripts / name)
            for cwd, script in ((Path(directory), "works/scripts/verify-platform-parity-ci.sh"),
                                (scripts, "verify-platform-parity-ci.sh")):
                with self.subTest(cwd=cwd):
                    artifacts = works / (cwd.name + "-attempt")
                    subprocess.run(["bash", script, "--artifacts-path", str(artifacts), "--bootstrap-only"],
                                   cwd=cwd, check=True, capture_output=True)
                    record = json.loads((artifacts / "bootstrap.json").read_text())
                    self.assertEqual(record["worksRoot"], str(works.resolve()))
                    self.assertEqual(record["status"], "bootstrap-validated; parity-incomplete")
                    self.assertFalse((artifacts / "gate").exists())

    def test_registry_shell_accepts_parent_traversal_only_through_physical_directories(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory).resolve()
            works, _, _ = bootstrap_fixture(root)
            scripts = works / "scripts"
            scripts.mkdir()
            for name in PARITY.COORDINATORS:
                shutil.copyfile(ROOT / "scripts" / name, scripts / name)
            (root / "alias").symlink_to(scripts.parent)
            (root / "linked-scripts").symlink_to(scripts)
            for path in ("works/scripts", "alias/scripts", "linked-scripts"):
                with self.subTest(path=path):
                    command = ["bash", path + "/verify-platform-parity-ci.sh", "--artifacts-path", "attempt"]
                    result = subprocess.run(command, cwd=root, capture_output=True, text=True)
                    self.assertNotEqual(result.returncode, 0)
                    if path == "works/scripts":
                        self.assertNotIn("physical Works coordinator", result.stderr)
                        self.assertIn("committed Works gitlink", result.stderr)
                    else:
                        self.assertIn("physical Works coordinator", result.stderr)

    def test_explicit_sdk_export_needs_no_local_tag_and_retains_unqualified_origin(self):
        with tempfile.TemporaryDirectory() as directory:
            works, sdk, _ = bootstrap_fixture(directory)
            export = Path(directory) / "official-export"
            shutil.copytree(sdk, export, ignore=shutil.ignore_patterns(".git"))
            (export / "src").mkdir()
            (export / "src/producer.cs").write_text("// exact official bytes are qualified by the owning verifier\n")
            subprocess.run(["git", "-C", str(sdk), "tag", "-d", "v3.126.0"], check=True, capture_output=True)
            environment, record, _ = PARITY.bootstrap(works, Path(directory) / "attempt", export)
            self.assertIsNone(record["sdkCommit"])
            self.assertEqual(record["sdkOriginRoot"], str(export))
            selected = Path(record["sdkRoot"])
            self.assertEqual((selected / "src/producer.cs").read_bytes(), (export / "src/producer.cs").read_bytes())
            self.assertFalse((selected / ".git").exists())
            self.assertEqual((selected / "references/Hexalith.Builds").resolve(), works / "references/Hexalith.Builds")
            self.assertEqual(environment["HexalithEventStoreRoot"], str(selected))
            self.assertEqual(record["status"], "bootstrap-validated; parity-incomplete")
            self.assertFalse((export / "references").exists())

    def test_incomplete_explicit_sdk_export_refuses_before_creating_evidence(self):
        with tempfile.TemporaryDirectory() as directory:
            works, _, _ = bootstrap_fixture(directory)
            export = Path(directory) / "incomplete-export"
            export.mkdir()
            artifacts = Path(directory) / "attempt"
            with self.assertRaisesRegex(ValueError, "Explicit SDK export"):
                PARITY.bootstrap(works, artifacts, export)
            self.assertFalse(artifacts.exists())

    def test_explicit_export_preserves_nested_canonical_artifacts_and_owns_output_roots(self):
        with tempfile.TemporaryDirectory() as directory:
            works, sdk, _ = bootstrap_fixture(directory)
            export = Path(directory) / "official-export"
            shutil.copytree(sdk, export, ignore=shutil.ignore_patterns(".git"))
            canonical = "src/Hexalith.EventStore.Admin.UI/.artifacts/ui-test-obj/project.assets.json"
            source = export / canonical
            source.parent.mkdir(parents=True)
            source.write_bytes(b'{"producer":"exact tracked bytes"}\r\n')
            output_roots = (
                ".artifacts", "artifacts",
                "src/Hexalith.EventStore.Admin.UI/bin", "src/Hexalith.EventStore.Admin.UI/obj",
            )
            for name in output_roots:
                output = export / name / "old-output.txt"
                output.parent.mkdir(parents=True, exist_ok=True)
                output.write_text("foreign output must not enter this run\n")
            (export / "references/Hexalith.Builds").mkdir(parents=True)
            (export / "references/Hexalith.Builds/foreign.txt").write_text("preserve original dependency\n")

            _, record, _ = PARITY.bootstrap(works, Path(directory) / "attempt", export)

            selected = Path(record["sdkRoot"])
            self.assertEqual((selected / canonical).read_bytes(), source.read_bytes())
            self.assertFalse((selected / canonical).is_symlink())
            for name in output_roots:
                self.assertFalse((selected / name).exists(), name)
            self.assertEqual((selected / "references/Hexalith.Builds").resolve(), works / "references/Hexalith.Builds")
            self.assertEqual(
                (export / "references/Hexalith.Builds/foreign.txt").read_text(), "preserve original dependency\n",
            )
            (selected / canonical).write_text("run-owned copy\n")
            self.assertEqual(source.read_bytes(), b'{"producer":"exact tracked bytes"}\r\n')

    def test_missing_root_dependency_refuses_before_creating_evidence(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            (root / ".gitmodules").write_text(modules(PARITY.DEPENDENCIES))
            with self.assertRaisesRegex(ValueError, "root-declared dependency"):
                PARITY.bootstrap(root, root / "attempt")
            self.assertFalse((root / "attempt").exists())

    def test_nested_or_parent_dependency_declarations_refuse(self):
        for path in ("references/owner/nested", "references/../owner", "../references/owner"):
            with self.subTest(path=path), tempfile.TemporaryDirectory() as directory:
                root = Path(directory)
                (root / ".gitmodules").write_text('[submodule "bad"]\n path = ' + path + '\n')
                with self.assertRaisesRegex(ValueError, "directly under"):
                    PARITY.declared(root)

    def test_populated_link_target_is_preserved_and_refused(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            target = root / "references/Hexalith.Builds"
            target.mkdir(parents=True)
            marker = target / "owned.txt"
            marker.write_text("preserve")
            with self.assertRaises(OSError):
                PARITY.link_roots(root, {"Hexalith.Builds": root / "source"}, {"references/Hexalith.Builds"})
            self.assertEqual(marker.read_text(), "preserve")

    def test_nonstable_version_or_missing_public_tag_refuses_before_creating_evidence(self):
        for mutation in ("nonstable", "missing-tag"):
            with self.subTest(mutation=mutation), tempfile.TemporaryDirectory() as directory:
                works, sdk, _ = bootstrap_fixture(directory)
                if mutation == "nonstable":
                    (works / "Directory.Packages.props").write_text(
                        "<Project><PropertyGroup><HexalithEventStoreVersion>3.126.0-preview</HexalithEventStoreVersion></PropertyGroup></Project>")
                    exception = ValueError
                else:
                    subprocess.run(["git", "-C", str(sdk), "tag", "-d", "v3.126.0"], check=True, capture_output=True)
                    exception = subprocess.CalledProcessError
                artifacts = Path(directory) / "attempt"
                with self.assertRaises(exception):
                    PARITY.bootstrap(works, artifacts)
                self.assertFalse(artifacts.exists())

    def test_platform_drift_refuses_final_acceptance_and_preserves_bootstrap(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            artifacts = root / "attempt"
            artifacts.mkdir()
            bootstrap = artifacts / "bootstrap.json"
            bootstrap.write_text('{"status":"bootstrap-validated; parity-incomplete"}')
            original = bootstrap.read_bytes()
            record = {
                "platformOrigin": str(root),
                "platformRoot": str(root),
                "sdkRoot": str(root / "sdk"),
                "platformSourceBinding": str(artifacts / "platform-source-binding.json"),
                "platformSourceFiles": {"source.cs": "original"},
            }
            snapshot = Mock()
            snapshot.origin_files.return_value = {"source.cs": "changed"}
            with (
                patch("sys.argv", ["parity", "--artifacts-path", str(artifacts)]),
                patch.object(PARITY, "bootstrap", return_value=({}, record, snapshot)),
                patch.object(PARITY.subprocess, "run"),
                patch.object(PARITY, "toolchain_runtime_sha256", return_value=RUNTIME),
                patch.object(PARITY, "require_complete_gate"),
                self.assertRaisesRegex(ValueError, "Platform inputs changed"),
            ):
                PARITY.main()
            self.assertEqual(bootstrap.read_bytes(), original)

    def test_mutated_python_or_shell_coordinator_refuses_final_acceptance(self):
        for filename in PARITY.COORDINATORS:
            with self.subTest(coordinator=filename), tempfile.TemporaryDirectory() as directory:
                root = Path(directory)
                scripts = root / "scripts"
                scripts.mkdir()
                for name in PARITY.COORDINATORS:
                    (scripts / name).write_text("original coordinator")
                with patch.object(PARITY, "__file__", str(scripts / "verify-platform-parity-ci.py")):
                    expected = PARITY.coordinator_hashes()
                    PARITY.require_unchanged_coordinators(expected)
                    artifacts = root / "attempt"
                    artifacts.mkdir()
                    bootstrap = artifacts / "bootstrap.json"
                    bootstrap.write_text('{"status":"bootstrap-validated; parity-incomplete"}')
                    original = bootstrap.read_bytes()
                    record = {
                        "coordinatorSha256": expected,
                        "platformOrigin": str(root),
                        "platformRoot": str(root),
                        "sdkRoot": str(root / "sdk"),
                        "platformSourceBinding": str(artifacts / "platform-source-binding.json"),
                        "platformSourceFiles": {"source.cs": "original"},
                    }
                    snapshot = Mock()
                    snapshot.origin_files.return_value = {"source.cs": "original"}

                    def mutate(*_args, path=scripts / filename, **_kwargs):
                        path.write_text("mutated coordinator")

                    with (
                        patch("sys.argv", ["parity", "--artifacts-path", str(root / "attempt")]),
                        patch.object(PARITY, "bootstrap", return_value=({}, record, snapshot)),
                        patch.object(PARITY.subprocess, "run", side_effect=mutate),
                        patch.object(PARITY, "toolchain_runtime_sha256", return_value=RUNTIME),
                        patch.object(PARITY, "require_complete_gate"),
                        self.assertRaisesRegex(ValueError, "coordinator changed"),
                    ):
                        PARITY.main()
                    self.assertEqual(bootstrap.read_bytes(), original)


class PlatformParityAcceptanceTests(unittest.TestCase):
    def setUp(self):
        self.temporary = tempfile.TemporaryDirectory()
        self.addCleanup(self.temporary.cleanup)
        self.artifacts = Path(self.temporary.name)
        self.gate = self.artifacts / "gate"
        self.gate.mkdir()
        self.assertEqual(PARITY.REQUIRED_CHECKS["liveRecovery"], "platform-recovery.xml")
        self.assertEqual(PARITY.REQUIRED_CHECKS["liveRecoveryFixtures"], "platform-recovery-fixtures.xml")
        self.offline_rehearsal = bool(os.environ.get("STAGING_RESULTS"))
        if self.offline_rehearsal:
            # Offline Epic 13 rehearsals forbid recovery XML; keep ordinary CI on real XML parsing.
            self.enterContext(patch.dict(PARITY.REQUIRED_CHECKS, liveRecovery="records.json",
                                         liveRecoveryFixtures="fixtures.json"))
            self.enterContext(patch.object(PARITY, "ET", Mock(parse=self.fixture_records)))
        self.race_record = {"type": PARITY.REGISTRY_CLASS, "method": PARITY.REGISTRY_TEST, "result": "Pass"}
        checks = {}
        for name, filename in PARITY.REQUIRED_CHECKS.items():
            result = self.gate / filename
            if name in ("liveRecovery", "liveRecoveryFixtures") and self.offline_rehearsal:
                result.write_text(json.dumps([self.race_record] if name == "liveRecovery" else []))
            elif name == "liveRecovery":
                result.write_text(f'<assemblies><assembly><test type="{PARITY.REGISTRY_CLASS}" '
                                  f'method="{PARITY.REGISTRY_TEST}" result="Pass" /></assembly></assemblies>')
            else:
                result.write_text('<assemblies total="1" passed="1" failed="0" skipped="0" />')
            checks[name] = {
                "total": 1,
                "passed": 1,
                "skipped": 0,
                "sha256": hashlib.sha256(result.read_bytes()).hexdigest(),
            }
        barrier = {"tenant": "fixture", "child": "child", "parentAdmissionHeads": {"a": 4, "b": 4}, "registryHead": 2}
        admission = "1/WorkItemCreated,2/WorkItemAssigned,3/WorkItemClaimed,4/ChildAdmitted"
        settled = {"Tenant": "fixture", "Child": "child", "Winner": "a", "Loser": "b",
                   "ReservationId": "reservation", "FencingToken": 1,
                   "RegistryEvents": "1/ChildRequested,2/ChildRequested,3/EdgeReserved,4/EdgeRefused,"
                                     "5/ChildCreateAuthorized,6/EdgeAttached",
                   "ChildEvents": "1/WorkItemCreated", "LoserEvents": admission,
                   "WinnerEvents": admission + ",5/ChildSpawned,6/WorkItemSuspended",
                   "RegistryHead": 6, "ChildHead": 1, "WinnerHead": 6, "LoserHead": 4}
        phases = ["registry-before-restart", "registry-race-after-restart", "registry-exact-retries",
                  "registry-fresh-pair", "registry-consumed-authorization-denied", "registry-ordinary-denials"]
        self.observations = [{"phase": phase, "state": (settled.copy() if index else barrier)}
                             for index, phase in enumerate(phases)]
        self.observations.append({"phase": "child-conflict-replayed", "state": {
            "tenant": "fixture", "WinnerHead": 7, "RegistryHead": 7, "LoserHead": 4,
            "ChildHead": 1, "FencingToken": 1}})
        self.evidence = self.gate / "persisted-states.jsonl"
        self.evidence.write_text("".join(json.dumps(record) + "\n" for record in self.observations))
        callbacks = {"pid": 42, "tenant": "fixture", "topics": ["work.events", "work-tree.events"],
                     "routes": ["/work/events", "/work-tree/events"]}
        self.callback = self.gate / "registry-callbacks/42.json"
        self.callback.parent.mkdir()
        self.callback.write_text(json.dumps(callbacks))
        self.ledger = {
            "registryStarts": [{"hostingStartups": {"works": {"pid": pid, "tenant": "fixture"}}} for pid in (42, 43)],
            "registryDeployment": {"tenant": "fixture", "owner": {"commit": "deployed"}, "callbacks": [callbacks]},
            "profile": {"name": "ci", "consumerConfigurations": ["Release"], "agentsConfiguration": "Release"},
            "status": "passed-disposable-synthetic-parity-and-rollback",
            "rollback": {"complete": True, "evidenceSha256": hashlib.sha256(self.evidence.read_bytes()).hexdigest()},
            "checks": checks,
            "rows": {
                "R" + str(index): {
                    "status": "passed",
                    "requiredProofs": {
                        kind: {"passed": True, "evidence": [{"phase": "fixture"}]}
                        for kind in ("persisted", "negative", "restart", "rollback")
                    },
                }
                for index in range(1, 12)
            },
            "runtimeProducerQualification": {"matchesPublishedProducer": True, "repositoryCommit": "fixture"},
            "publishedProducers": {
                "SDK": {"source": "https://api.nuget.org/v3/index.json", "repositoryCommit": "fixture"}
            },
            "qualifiedToolchain": {"linuxAmd64DaprdSha256": RUNTIME, "runtimeSha256": RUNTIME},
            "isolatedRuntime": {"runtimeSha256": RUNTIME},
            "retainedPreflightRuntime": {"runtimeSha256": RUNTIME},
        }

    def require(self, ledger, pinned=RUNTIME):
        (self.gate / "ledger.json").write_text(json.dumps(ledger))
        return PARITY.require_complete_gate(self.artifacts, pinned)

    @staticmethod
    def fixture_records(path):
        from xml.etree import ElementTree

        if path.suffix != ".json":
            return ElementTree.parse(path)
        root = ElementTree.Element("assemblies")
        assembly = ElementTree.SubElement(root, "assembly")
        for record in json.loads(path.read_bytes()):
            ElementTree.SubElement(assembly, "test", record)
        return ElementTree.ElementTree(root)

    def _serialize_recovery(self, records):
        if self.offline_rehearsal:
            return json.dumps(records)
        tests = "".join(
            f'<test type="{item["type"]}" method="{item["method"]}" result="{item["result"]}" />'
            for item in records
        )
        return f"<assemblies><assembly>{tests}</assembly></assemblies>"

    def test_live_registry_race_is_required_once_in_the_bound_recovery_result(self):
        path = self.gate / PARITY.REQUIRED_CHECKS["liveRecovery"]
        race = self.race_record
        for record in ([], [race, race], [dict(race, result="Fail")], [dict(race, type="Other")]):
            with self.subTest(record=record), self.assertRaisesRegex(ValueError, "Registry race"):
                path.write_text(self._serialize_recovery(record))
                self.ledger["checks"]["liveRecovery"]["sha256"] = hashlib.sha256(path.read_bytes()).hexdigest()
                self.require(self.ledger)

    def test_registry_race_cannot_also_run_in_the_fixture_lane(self):
        path = self.gate / PARITY.REQUIRED_CHECKS["liveRecoveryFixtures"]
        path.write_bytes((self.gate / PARITY.REQUIRED_CHECKS["liveRecovery"]).read_bytes())
        self.ledger["checks"]["liveRecoveryFixtures"]["sha256"] = hashlib.sha256(path.read_bytes()).hexdigest()
        with self.assertRaisesRegex(ValueError, "Registry race"):
            self.require(self.ledger)

    def test_completed_registry_deliveries_must_share_a_deployed_writer(self):
        for mutation in ({"pid": 123}, {"tenant": "other"}, {"topics": ["work.events"]},
                         {"routes": ["/work-tree/events", "/work/events"]}):
            with self.subTest(mutation=mutation):
                ledger = copy.deepcopy(self.ledger)
                observation = ledger["registryDeployment"]["callbacks"][0]
                observation.update(mutation)
                self.callback.write_text(json.dumps(observation))
                with self.assertRaisesRegex(ValueError, "same deployed Works"):
                    self.require(ledger)

    def test_both_registry_callbacks_require_independent_physical_evidence(self):
        self.callback.unlink()
        with self.assertRaisesRegex(ValueError, "physical Registry callback"):
            self.require(self.ledger)
        self.callback.write_text("{}")
        with self.assertRaisesRegex(ValueError, "deployment ledger"):
            self.require(self.ledger)

    def test_deployment_tenant_must_match_the_observed_race(self):
        self.ledger["registryDeployment"]["tenant"] = "other"
        with self.assertRaisesRegex(ValueError, "deployed tenant"):
            self.require(self.ledger)

    def test_unknown_registry_phase_cannot_be_ignored(self):
        with self.evidence.open("a") as stream:
            stream.write(json.dumps({"phase": "registry-repeated-run"}) + "\n")
        self.ledger["rollback"]["evidenceSha256"] = hashlib.sha256(self.evidence.read_bytes()).hexdigest()
        with self.assertRaisesRegex(ValueError, "Missing or repeated"):
            self.require(self.ledger)

    def test_consistent_registry_evidence_must_match_the_same_run_ledger(self):
        self.evidence.write_bytes(self.evidence.read_bytes().replace(b"fixture", b"other"))
        with self.assertRaisesRegex(ValueError, "does not match the Platform ledger"):
            self.require(self.ledger)
        del self.ledger["rollback"]["evidenceSha256"]
        with self.assertRaisesRegex(ValueError, "does not match the Platform ledger"):
            self.require(self.ledger)

    def test_conflict_requires_one_later_record_and_only_two_single_appends(self):
        for field in ("duplicate", "order", *self.observations[-1]["state"]):
            with self.subTest(field=field):
                records = copy.deepcopy(self.observations)
                if field == "duplicate":
                    records.append(records[-1])
                elif field == "order":
                    records.insert(1, records.pop())
                else:
                    records[-1]["state"][field] = 0
                self.evidence.write_text("".join(json.dumps(record) + "\n" for record in records))
                self.ledger["rollback"]["evidenceSha256"] = hashlib.sha256(self.evidence.read_bytes()).hexdigest()
                with self.assertRaisesRegex(ValueError, "Registry race"):
                    self.require(self.ledger)

    def test_loser_may_be_refused_after_authorization_or_attachment(self):
        for tail in (["ChildCreateAuthorized", "EdgeRefused", "EdgeAttached"],
                     ["ChildCreateAuthorized", "EdgeAttached", "EdgeRefused"]):
            with self.subTest(tail=tail):
                records = copy.deepcopy(self.observations)
                for record in records[1:-1]:
                    history = record["state"]["RegistryEvents"].split(",")[:3]
                    history.extend(f"{i}/{event}" for i, event in enumerate(tail, 4))
                    record["state"]["RegistryEvents"] = ",".join(history)
                self.evidence.write_text("".join(json.dumps(record) + "\n" for record in records))
                self.ledger["rollback"]["evidenceSha256"] = hashlib.sha256(self.evidence.read_bytes()).hexdigest()
                self.require(self.ledger)

    def test_equal_heads_cannot_hide_missing_race_facts(self):
        for field, before, after in (
            ("RegistryEvents", "3/EdgeReserved,4/EdgeRefused", "3/EdgeRefused,4/EdgeReserved"),
            ("RegistryEvents", "EdgeRefused", "EdgeReserved"),
            ("RegistryEvents", "ChildCreateAuthorized", "EdgeAttached"),
            ("WinnerEvents", "WorkItemCreated", "WorkItemAssigned"),
            ("WinnerEvents", "WorkItemSuspended", "ChildSpawned"),
            ("LoserEvents", "WorkItemClaimed", "WorkItemSuspended"),
            ("ChildEvents", "1/", "2/"),
        ):
            with self.subTest(field=field, before=before):
                records = copy.deepcopy(self.observations)
                for record in records[1:-1]:
                    state = record["state"]
                    state[field] = state[field].replace(before, after)
                self.evidence.write_text("".join(json.dumps(record) + "\n" for record in records))
                self.ledger["rollback"]["evidenceSha256"] = hashlib.sha256(self.evidence.read_bytes()).hexdigest()
                with self.assertRaisesRegex(ValueError, "Registry race"):
                    self.require(self.ledger)

    def test_registry_evidence_cannot_be_missing_or_cross_runs(self):
        for index in range(len(self.observations)):
            with self.subTest(index=index):
                records = copy.deepcopy(self.observations)
                records[index]["state"]["Tenant" if index else "tenant"] = "other"
                self.evidence.write_text("".join(json.dumps(record) + "\n" for record in records))
                self.ledger["rollback"]["evidenceSha256"] = hashlib.sha256(self.evidence.read_bytes()).hexdigest()
                with self.assertRaisesRegex(ValueError, "four Registry race streams"):
                    self.require(self.ledger)
                del records[index]
                self.evidence.write_text("".join(json.dumps(record) + "\n" for record in records))
                self.ledger["rollback"]["evidenceSha256"] = hashlib.sha256(self.evidence.read_bytes()).hexdigest()
                with self.assertRaisesRegex(ValueError, "Missing or repeated"):
                    self.require(self.ledger)

    def test_runtime_other_than_the_platform_pin_refuses(self):
        other = "f" * 64
        mutations = {
            "qualified-runtime": lambda ledger: ledger["qualifiedToolchain"].update(runtimeSha256=other),
            "ledger-pin": lambda ledger: ledger["qualifiedToolchain"].update(linuxAmd64DaprdSha256=other),
            "isolated-runtime": lambda ledger: ledger["isolatedRuntime"].update(runtimeSha256=other),
            "retained-preflight-runtime": lambda ledger: ledger["retainedPreflightRuntime"].update(runtimeSha256=other),
            "missing-qualification": lambda ledger: ledger.pop("qualifiedToolchain"),
            "missing-isolated-runtime": lambda ledger: ledger.pop("isolatedRuntime"),
        }
        for name, mutation in mutations.items():
            with self.subTest(mutation=name):
                ledger = copy.deepcopy(self.ledger)
                mutation(ledger)
                with self.assertRaisesRegex(ValueError, "Platform-qualified Dapr runtime"):
                    self.require(ledger)
        with (
            self.subTest(mutation="platform-source-pin"),
            self.assertRaisesRegex(ValueError, "Platform-qualified Dapr runtime"),
        ):
            self.require(self.ledger, pinned=other)

    def test_platform_toolchain_pin_is_read_from_the_bootstrapped_owner(self):
        with tempfile.TemporaryDirectory() as directory:
            platform = Path(directory)
            (platform / "config").mkdir()
            pin = platform / "config/works-proof-toolchain.json"
            pin.write_text(json.dumps({"qualifiedDaprRuntime": "1.18.7", "linuxAmd64DaprdSha256": RUNTIME}))
            self.assertEqual(PARITY.toolchain_runtime_sha256(platform), RUNTIME)
            for value in ("E" * 64, "e" * 63, None, ["e" * 64]):
                with self.subTest(value=value):
                    pin.write_text(json.dumps({"linuxAmd64DaprdSha256": value}))
                    with self.assertRaisesRegex(ValueError, "qualified Linux runtime hash"):
                        PARITY.toolchain_runtime_sha256(platform)
            pin.write_text("[]")
            with self.assertRaisesRegex(ValueError, "qualified Linux runtime hash"):
                PARITY.toolchain_runtime_sha256(platform)

    def test_runtime_hash_is_bound_to_the_builds_catalog(self):
        with tempfile.TemporaryDirectory() as temp:
            platform = Path(temp)
            records = platform / "config/works-proof-toolchains"
            records.mkdir(parents=True)
            pin = {"qualifiedDaprRuntime": "1.19.2", "linuxAmd64DaprdSha256": RUNTIME}
            (records / "1.19.2.json").write_text(json.dumps(pin))
            default = records.parent / "works-proof-toolchain.json"
            default.write_text(json.dumps(dict(pin, qualifiedDaprRuntime="1.19.1", linuxAmd64DaprdSha256="e" * 64)))
            props = platform / "Props/Directory.Packages.props"
            props.parent.mkdir()
            for version, expected in (("1.19.1", "e" * 64), ("1.19.2", RUNTIME)):
                props.write_text(f"<Project><HexalithDaprRuntimeVersion>{version}</HexalithDaprRuntimeVersion></Project>")
                self.assertEqual(PARITY.toolchain_runtime_sha256(platform, platform), expected)
            (records / "1.19.2.json").write_text(default.read_text())
            with self.assertRaisesRegex(ValueError, "selected catalog runtime"):
                PARITY.toolchain_runtime_sha256(platform, platform)

    def test_accepts_the_complete_canonical_result(self):
        self.assertEqual(self.require(self.ledger), self.ledger)

    def main_fixture(self):
        origin = self.artifacts / "platform-origin"
        selected = self.artifacts / "platform-selected"
        for platform, digest in ((origin, "f" * 64), (selected, RUNTIME)):
            (platform / "config").mkdir(parents=True)
            (platform / "config/works-proof-toolchain.json").write_text(
                json.dumps({"linuxAmd64DaprdSha256": digest}))
        record = {
            "status": "bootstrap-validated; parity-incomplete",
            "coordinatorSha256": PARITY.coordinator_hashes(),
            "coordinatorCommit": "coordinator",
            "registryOwner": {"commit": "deployed"},
            "platformOrigin": str(origin),
            "platformRoot": str(selected),
            "sdkRoot": str(self.artifacts / "sdk"),
            "platformSourceBinding": str(self.artifacts / "platform-source-binding.json"),
            "platformSourceFiles": {"source.cs": "original"},
        }
        snapshot = Mock()
        snapshot.origin_files.return_value = record["platformSourceFiles"]
        snapshot.verify.return_value = {"registryOwner": record["registryOwner"]}
        bootstrap = self.artifacts / "bootstrap.json"
        bootstrap.write_text(json.dumps(record, indent=2) + "\n")
        return record, snapshot, bootstrap

    def test_main_refuses_incomplete_profile_or_runtime_ledgers_without_stamping_bootstrap(self):
        record, snapshot, bootstrap = self.main_fixture()
        original = bootstrap.read_bytes()
        for mutation, message in (
            (lambda ledger: ledger.update(status="preparation-passed; parity-incomplete"), "rollback did not pass"),
            (lambda ledger: ledger["profile"].update(name="full"), "Release/package CI profile"),
            (lambda ledger: ledger["qualifiedToolchain"].update(runtimeSha256="f" * 64),
             "Platform-qualified Dapr runtime"),
        ):
            with self.subTest(message=message):
                ledger = copy.deepcopy(self.ledger)
                mutation(ledger)
                (self.gate / "ledger.json").write_text(json.dumps(ledger))
                with (
                    patch("sys.argv", ["parity", "--artifacts-path", str(self.artifacts)]),
                    patch.object(PARITY, "bootstrap", return_value=({}, record, snapshot)),
                    patch.object(PARITY.subprocess, "run"),
                    self.assertRaisesRegex(ValueError, message),
                ):
                    PARITY.main()
                self.assertEqual(bootstrap.read_bytes(), original)

    def test_main_rejects_ledger_from_a_different_deployed_commit(self):
        record, snapshot, bootstrap = self.main_fixture()
        original = bootstrap.read_bytes()
        self.ledger["registryDeployment"]["owner"] = {"commit": "foreign"}
        (self.gate / "ledger.json").write_text(json.dumps(self.ledger))
        with (
            patch("sys.argv", ["parity", "--artifacts-path", str(self.artifacts)]),
            patch.object(PARITY, "bootstrap", return_value=({}, record, snapshot)),
            patch.object(PARITY.subprocess, "run"),
            self.assertRaisesRegex(ValueError, "Registry inputs changed"),
        ):
            PARITY.main()
        self.assertEqual(bootstrap.read_bytes(), original)

    def test_main_accepts_complete_gate_using_the_bootstrapped_platform_pin(self):
        record, snapshot, bootstrap = self.main_fixture()
        (self.gate / "ledger.json").write_text(json.dumps(self.ledger))
        with (
            patch("sys.argv", ["parity", "--works-root", str(ROOT / "scripts/.."),
                               "--artifacts-path", str(self.artifacts)]),
            patch.object(PARITY, "bootstrap", return_value=({}, record, snapshot)),
            patch.object(PARITY, "registry_revision", return_value="deployed"),
            patch.object(PARITY, "git", return_value=b"coordinator"),
            patch.object(PARITY.subprocess, "run") as run,
        ):
            PARITY.main()
        run.assert_called_once_with(
            ["bash", str(Path(record["platformRoot"]) / "eng/verify-works-host.sh"),
             "--profile", "ci", "--works-root", str(ROOT), "--runtime-sdk-root", record["sdkRoot"],
             "--platform-source-binding", record["platformSourceBinding"], "--artifacts-path", str(self.gate)],
            env={}, check=True,
        )
        self.assertEqual(json.loads(bootstrap.read_text())["status"],
                         "passed-disposable-synthetic-parity-and-rollback")
        snapshot.origin_files.assert_called_once_with(Path(record["platformOrigin"]))

    def test_missing_skipped_unexecuted_or_failed_required_lane_refuses(self):
        for lane in PARITY.REQUIRED_CHECKS:
            for mutation in ("missing", "skipped", "unexecuted", "failed"):
                with self.subTest(lane=lane, mutation=mutation):
                    ledger = copy.deepcopy(self.ledger)
                    if mutation == "missing":
                        del ledger["checks"][lane]
                    elif mutation == "skipped":
                        ledger["checks"][lane]["skipped"] = 1
                    elif mutation == "unexecuted":
                        ledger["checks"][lane]["total"] = 0
                    else:
                        ledger["checks"][lane]["passed"] = 0
                    with self.assertRaisesRegex(ValueError, "canonical lane"):
                        self.require(ledger)

    def test_preparation_only_missing_row_proof_rollback_or_public_qualification_refuses(self):
        mutations = [
            lambda ledger: ledger.update(status="preparation-passed; parity-incomplete"),
            lambda ledger: ledger["rows"].pop("R11"),
            lambda ledger: ledger["rows"]["R4"]["requiredProofs"].pop("restart"),
            lambda ledger: ledger["rollback"].update(complete=False),
            lambda ledger: ledger["runtimeProducerQualification"].update(matchesPublishedProducer=False),
            lambda ledger: ledger["publishedProducers"]["SDK"].update(source="local-feed"),
            lambda ledger: ledger["publishedProducers"].clear(),
            lambda ledger: ledger["publishedProducers"]["SDK"].update(repositoryCommit="different"),
        ]
        for mutation in mutations:
            ledger = copy.deepcopy(self.ledger)
            mutation(ledger)
            with self.assertRaises(ValueError):
                self.require(ledger)

    def test_each_failed_row_or_incomplete_proof_refuses(self):
        for row in self.ledger["rows"]:
            for mutation in ("failed", "false-proof", "empty-evidence"):
                with self.subTest(row=row, mutation=mutation):
                    ledger = copy.deepcopy(self.ledger)
                    if mutation == "failed":
                        ledger["rows"][row]["status"] = "failed"
                    elif mutation == "false-proof":
                        ledger["rows"][row]["requiredProofs"]["negative"]["passed"] = False
                    else:
                        ledger["rows"][row]["requiredProofs"]["negative"]["evidence"] = []
                    with self.assertRaisesRegex(ValueError, "every proof"):
                        self.require(ledger)

    def test_missing_or_changed_xml_refuses(self):
        result = self.gate / PARITY.REQUIRED_CHECKS["liveRecovery"]
        result.write_text("changed")
        with self.assertRaisesRegex(ValueError, "result changed"):
            self.require(self.ledger)
        result.unlink()
        with self.assertRaisesRegex(ValueError, "canonical lane"):
            self.require(self.ledger)

    def test_full_or_misreported_ci_profile_cannot_qualify_ci(self):
        for configuration in ("full", "debug-check", "debug-agents", "debug-consumers", "absent"):
            ledger = copy.deepcopy(self.ledger)
            if configuration == "full":
                ledger["profile"]["name"] = "full"
            elif configuration == "debug-check":
                ledger["checks"]["Debug"] = ledger["checks"]["Release"]
            elif configuration == "debug-agents":
                ledger["profile"]["agentsConfiguration"] = "Debug"
            elif configuration == "debug-consumers":
                ledger["profile"]["consumerConfigurations"] = ["Debug", "Release"]
            else:
                del ledger["profile"]
            with self.assertRaisesRegex(ValueError, "Release/package CI profile"):
                self.require(ledger)

    def test_package_input_report_cannot_satisfy_full_parity(self):
        report = {"scope": "works-package-inputs", "qualifying": False, "publication": "withheld",
                  "tests": {"passed": 919, "skipped": 0}, "archives": {}}
        with self.assertRaisesRegex(ValueError, "Release/package CI profile"):
            self.require(report)


class PackageInputTests(unittest.TestCase):
    def setUp(self):
        spec = importlib.util.spec_from_file_location("package_inputs", ROOT / "scripts/verify-package-inputs.py")
        self.inputs = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(self.inputs)

    def test_absent_skipped_or_substituted_test_refuses(self):
        rows = [{"name": str(i), "status": "passed"} for i in range(919)]
        expected = {
            "passed": 919,
            "skipped": 0,
            "sha256": hashlib.sha256("\n".join(sorted(row["name"] for row in rows)).encode()).hexdigest(),
        }
        self.inputs.inventory({"results": {"tests": rows}}, expected)
        for altered in (rows[1:], rows[:-1] + [rows[0]], rows[:-1] + [dict(rows[-1], status="skipped")]):
            with self.assertRaisesRegex(ValueError, "unit-inventory"):
                self.inputs.inventory({"results": {"tests": altered}}, expected)

    def test_unit_summary_and_case_identities_refuse_invalid_ctrf(self):
        rows = [{"name": f"t{i}", "status": "passed", "extra": {"id": f"{i:064x}"}} for i in range(3)]
        summary = {"tests": 3, "passed": 3, "failed": 0, "skipped": 0, "other": 0, "pending": 0}
        self.assertRegex(self.inputs.test_id_digest({"tests": rows, "summary": summary}), r"^[0-9a-f]{64}$")
        with self.assertRaisesRegex(ValueError, "unit-summary"):
            self.inputs.test_id_digest({"tests": rows, "summary": dict(summary, skipped=1)})
        for bad_rows in (
            [rows[0], dict(rows[1], extra={"id": rows[0]["extra"]["id"]}), rows[2]],
            [rows[0], dict(rows[1], extra={"id": "not-hex"}), rows[2]],
        ):
            with self.assertRaisesRegex(ValueError, "unit-identities"):
                self.inputs.test_id_digest({"tests": bad_rows, "summary": summary})

    def test_build_audit_coverage_and_active_advisory_refuse(self):
        with tempfile.TemporaryDirectory() as directory:
            restore = Path(directory)
            page = restore / "audit/page.dat"
            page.parent.mkdir()
            page.write_bytes(b"clean")
            manifest = {"restoreAudit": {"audit/page.dat": hashlib.sha256(b"clean").hexdigest()}}
            self.inputs.active_audit(restore, manifest)
            env = {"RestoreConfigFile": str(restore / "NuGet.Config")}
            ok = (
                "CACHE https://127.0.0.1:0/vulnerabilities\n"
                "CACHE https://127.0.0.1:0/base\n"
                "CACHE https://127.0.0.1:0/update\n"
            )
            for output in (
                "CACHE https://127.0.0.1:0/vulnerabilities\nCACHE https://127.0.0.1:0/base\n",
                ok + "warning NU1903: high severity vulnerability\n",
            ):
                completed = Mock(stdout=output, check_returncode=Mock())
                with patch.object(self.inputs.subprocess, "run", return_value=completed), \
                        self.assertRaisesRegex(ValueError, "audit-coverage"):
                    self.inputs.build(restore, "proj", env, manifest)
            page.write_bytes(b"tampered")
            with self.assertRaisesRegex(ValueError, "active-advisory"):
                self.inputs.active_audit(restore, manifest)

    def test_graphs_refuse_wrong_cache_archive_or_digest(self):
        with tempfile.TemporaryDirectory() as directory:
            output = Path(directory)
            pkg_id = "Hexalith.Works.Contracts"
            cache = output / f"consumers/{pkg_id}/cache"
            self_file = cache / f"{pkg_id.lower()}/99.0.1/{pkg_id.lower()}.99.0.1.nupkg"
            self_file.parent.mkdir(parents=True)
            dll = cache.parent / "bin/Release/net11.0" / f"{pkg_id}.dll"
            dll.parent.mkdir(parents=True)
            dll.write_bytes(b"self-pkg")
            with zipfile.ZipFile(self_file, "w") as archive:
                archive.writestr("lib/net11.0/" + dll.name, dll.read_bytes())
            self_hash = hashlib.sha256(self_file.read_bytes()).hexdigest()
            pkg_file = cache / "other/1.0.0/other.1.0.0.nupkg"
            pkg_file.parent.mkdir(parents=True)
            pkg_file.write_bytes(b"pkg")
            pkg_hash = hashlib.sha256(b"pkg").hexdigest()
            rel = f"consumers/{pkg_id}/obj/project.assets.json"
            assets_path = output / rel
            assets_path.parent.mkdir(parents=True)
            assets = {
                "packageFolders": {str(cache): {}},
                "libraries": {
                    f"{pkg_id}/99.0.1": {"type": "package", "sha512": "self"},
                    "Other/1.0.0": {"type": "package", "sha512": "abc"},
                },
            }
            assets_path.write_text(json.dumps(assets))
            expected_graph = hashlib.sha256(b"Other/1.0.0").hexdigest()
            manifest = {
                "fixtureVersion": "99.0.1",
                "graphs": {rel: expected_graph},
                "packages": {"Other/1.0.0": pkg_hash},
                "unitGraph": "0" * 64,
            }
            hashes = {f"{pkg_id}.99.0.1.nupkg": self_hash}
            self.inputs.graphs(output, manifest, hashes)
            assets_path.write_text(json.dumps(dict(assets, packageFolders={str(output): {}})))
            with self.assertRaisesRegex(ValueError, "package-cache"):
                self.inputs.graphs(output, manifest, hashes)
            project_assets = {
                "packageFolders": {str(cache): {}},
                "libraries": {
                    f"{pkg_id}/99.0.1": {"type": "project"},
                    "Other/1.0.0": {"type": "package", "sha512": "abc"},
                },
            }
            assets_path.write_text(json.dumps(project_assets))
            with self.assertRaisesRegex(ValueError, "package-graph"):
                self.inputs.graphs(output, manifest, hashes)
            assets_path.write_text(json.dumps(assets))
            wrong_graphs = dict(manifest, graphs={rel: "0" * 64})
            with self.assertRaisesRegex(ValueError, "package-graph"):
                self.inputs.graphs(output, wrong_graphs, hashes)
            pkg_file.write_bytes(b"changed")
            with self.assertRaisesRegex(ValueError, "restored-archive"):
                self.inputs.graphs(output, manifest, hashes)

    def test_runtime_rejects_same_label_dependency_swap(self):
        with tempfile.TemporaryDirectory() as directory:
            output = Path(directory)
            root = output / "consumers/Hexalith.Works.Server"
            binary = root / "bin/Release/net11.0"
            binary.mkdir(parents=True)
            assets = root / "obj/project.assets.json"
            assets.parent.mkdir()
            hashes, packages, libraries = {}, {}, {}
            for name, version, framework in (
                ("Hexalith.Works.Server", "99.0.1", "net11.0"),
                ("Hexalith.Works.Contracts", "99.0.1", "net11.0"),
                ("Hexalith.EventStore.Contracts", "7.6.0", "net11.0"),
                ("ByteAether.Ulid", "1.4.2", "net10.0"),
            ):
                dll = binary / f"{name}.dll"
                dll.write_bytes(name.encode())
                filename = f"{name}.{version}.nupkg"
                package = root / "cache" / name.lower() / version / filename.lower()
                package.parent.mkdir(parents=True)
                with zipfile.ZipFile(package, "w") as archive:
                    archive.writestr(f"lib/{framework}/{dll.name}", dll.read_bytes())
                checksum = hashlib.sha256(package.read_bytes()).hexdigest()
                key = f"{name}/{version}"
                libraries[key] = {"type": "package"}
                if name.startswith("Hexalith.Works."):
                    hashes[filename] = checksum
                else:
                    packages[key] = checksum
            graph = {"packageFolders": {str(root / "cache"): {}}, "libraries": libraries}
            assets.write_text(json.dumps(graph))
            expected = hashlib.sha256(b"ByteAether.Ulid/1.4.2\nHexalith.EventStore.Contracts/7.6.0").hexdigest()
            manifest = {
                "fixtureVersion": "99.0.1",
                "graphs": {str(assets.relative_to(output)): expected},
                "packages": packages,
            }
            self.inputs.graphs(output, manifest, hashes)
            for dll in sorted(binary.glob("*.dll")):
                with self.subTest(dll=dll.name):
                    reviewed = dll.read_bytes()
                    dll.write_bytes(b"other producer")
                    try:
                        with self.assertRaisesRegex(ValueError, "restored-archive"):
                            self.inputs.graphs(output, manifest, hashes)
                    finally:
                        dll.write_bytes(reviewed)
            del libraries["Hexalith.Works.Contracts/99.0.1"]
            assets.write_text(json.dumps(graph))
            with self.assertRaisesRegex(ValueError, "package-graph"):
                self.inputs.graphs(output, manifest, hashes)

    def test_nuspec_rejects_nested_entry_and_dtd(self):
        valid = (
            "<package><metadata><id>Hexalith.Works.Server</id><version>99.0.1</version>"
            '<repository url="https://github.com/Hexalith/Hexalith.Works" '
            f'commit="{"a" * 40}"/></metadata></package>'
        ).encode()
        self.inputs.check_nuspec({"Hexalith.Works.Server.nuspec": valid}, "Hexalith.Works.Server", "99.0.1", "a" * 40)
        for files in (
            {"nested/Hexalith.Works.Server.nuspec": valid},
            {"Hexalith.Works.Server.nuspec": b"<!DOCTYPE package>" + valid},
        ):
            with self.assertRaisesRegex(ValueError, "archive-provenance"):
                self.inputs.check_nuspec(files, "Hexalith.Works.Server", "99.0.1", "a" * 40)

    def test_coordinator_platform_gitlink_change_does_not_replace_product(self):
        with tempfile.TemporaryDirectory() as directory:
            platform = Path(directory) / "platform"
            coordinator = platform / "references/Hexalith.Works"
            dependency = coordinator / "references/Hexalith.Platform"
            dependency.mkdir(parents=True)
            (dependency / "input").write_text("first")
            commit(dependency)
            commit(coordinator)
            product = PARITY.git(coordinator, "rev-parse", "HEAD").decode().strip()
            commit(platform)
            (dependency / "input").write_text("second")
            commit(dependency)
            commit(coordinator)
            self.assertEqual(PARITY.registry_revision(coordinator, platform), product)
            later = PARITY.git(coordinator, "rev-parse", "HEAD").decode().strip()
            self.assertNotEqual(later, product)
            with patch.dict(os.environ, TMPDIR=directory), self.assertRaisesRegex(ValueError, "isolated-product"):
                self.inputs.verify(coordinator, later, platform / "output")
            (coordinator / "src").mkdir()
            (coordinator / "src/Changed.cs").touch()
            commit(coordinator)
            with self.assertRaisesRegex(ValueError, "reviewed product"):
                PARITY.registry_revision(coordinator, platform)

    def test_primary_and_symbol_archive_substitution_refuses(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            # Exercise the actual metadata reader and ledger independently of packing.
            output = root / "archives"
            output.mkdir()
            (root / "scripts").mkdir()
            (root / "tools").mkdir()
            shutil.copyfile(ROOT / "scripts/pack-release-packages.py", root / "scripts/pack-release-packages.py")
            shutil.copyfile(ROOT / "tools/release-packages.json", root / "tools/release-packages.json")
            for item in json.loads((root / "tools/release-packages.json").read_bytes())["packages"]:
                project = root / item["project"]
                project.parent.mkdir(parents=True)
                project.touch()
            reader = "references/Hexalith.Builds/Github/lib/package_archive.py"
            (root / reader).parent.mkdir(parents=True)
            shutil.copyfile(ROOT / reader, root / reader)
            pack = runpy.run_path(str(root / "scripts/pack-release-packages.py"))
            manifest = self.inputs.load_inputs()
            version = manifest["fixtureVersion"]
            source = manifest["request"]["target"]["product"]

            def write(name, extension, kind, revision, payload):
                path = output / f"{name}.{version}.{extension}"
                with zipfile.ZipFile(path, "w") as archive:
                    archive.writestr(f"{name}.nuspec", f"<package><metadata><id>{name}</id><version>{version}</version>"
                                     '<repository url="https://github.com/Hexalith/Hexalith.Works" '
                                     f'commit="{revision}" /></metadata></package>')
                    archive.writestr(f"lib/net11.0/{name}.{kind}", payload)

            def ledger():
                pack["write_checksum_ledger"](output, list(output.glob("*nupkg")))

            for project in pack["load_manifest"]():
                name = project.package_id
                binary = (root / project.project).parent / "bin/Release/net11.0"
                binary.mkdir(parents=True)
                for extension, kind in (("nupkg", "dll"), ("snupkg", "pdb")):
                    (binary / f"{name}.{kind}").write_bytes(kind.encode())
                    write(name, extension, kind, source, kind.encode())
            ledger()
            self.assertEqual(len(self.inputs.archives(root, output, source)), 10)
            (output / "release-artifacts.sha256").write_text("stale")
            with self.assertRaisesRegex(ValueError, "archive-hashes"):
                self.inputs.archives(root, output, source)
            for extension, kind in (("nupkg", "dll"), ("snupkg", "pdb")):
                for revision, body, reason in (("0" * 40, kind.encode(), "archive-provenance"),
                                               (source, b"wrong", "archive-body")):
                    write("Hexalith.Works.Server", extension, kind, revision, body)
                    ledger()
                    with self.assertRaisesRegex(ValueError, reason):
                        self.inputs.archives(root, output, source)
                write("Hexalith.Works.Server", extension, kind, source, kind.encode())


def load_tests(loader, tests, pattern):
    """The offline fixture supplies the additional repositories only in the isolated job."""
    if os.environ.get("STAGING_RESULTS"):
        from works_package_staging import PackageStagingTests

        tests.addTests(loader.loadTestsFromTestCase(PackageStagingTests))
    return tests

"""Exercise the actual Builds preparation and the Works composite in a private, offline job."""

import json
import os
import shutil
import subprocess
import tempfile
import unittest
from dataclasses import replace
from pathlib import Path
from unittest.mock import Mock, patch

ROOT = Path(__file__).resolve().parents[2]


class PackageStagingTests(unittest.TestCase):
    def setUp(self):
        import sys

        import yaml

        self.enterContext(patch.object(sys, "path", sys.path.copy()))
        sys.path.insert(0, str(Path(os.environ["STAGING_BUILDS"]) / "Github/prepare"))
        import prepare_linux
        import works_staging
        from tests.works_release_fixture import Register

        self.prepare = prepare_linux.prepare_works_package_inputs
        self.prepare_config = prepare_linux.prepare_config
        self.staging = works_staging
        self.attempts = works_staging.Attempts()
        self.inputs = (ROOT / "scripts/tests/works-package-inputs.json").read_bytes()
        self.reader = Register()
        self.reader.proposed.update(
            action="e7af2a3d01633f439f1f23b6b7caaab065e4a475614b57332632dbf95e168de5",
            dependencies="5807c24424483782285cdab7468ae0e3e383dea23952b712c3bd4d1e6166f192",
        )
        self.reader.request_digest = "e5bce136783ea7817d8fd55f6e3fd87136c23834c394414234108d35ad37b8d1"
        self.reader.inputs_digest = "02884350020746890fb106796e0ee47a4c9ce9e42b7b9b20c2d210edad5491ff"
        self.reader.verifier_digest = "3d544aa247da07ec02467f63592d8cf1eb85b4baa816c268393362b96fdd1148"
        self.arguments = dict(coordinator=ROOT, repos=Path(os.environ["STAGING_INPUTS"]), inputs=self.inputs,
                              scratch=Path(os.environ["TMPDIR"]), cache=Path.home(),
                              reader=self.reader, parse_action=yaml.safe_load, attempts=self.attempts)
        self.assertNotIn("WORKS_PRODUCT", os.environ)
        self.assertNotIn("WORKS_PRODUCT_REVISION", os.environ)

    def check_clean_inputs(self, product):
        inputs = json.loads(self.inputs)
        prepared = self.prepare_config(product, repository=inputs["request"]["target"]["repository"])
        for name, index, value, reason in (
            ("Builds", 0, "6.23.2", "workflow-pin"),
            ("publishedBuilds", 0, "6.23.4", "tool-pin"),
            ("EventStore", 0, "7.5.1", "source-pairs"),
            ("EventStore", 1, "0" * 40, "source-pairs"),
            ("PolymorphicSerializations", 0, "2.0.8", "source-pairs"),
            ("PolymorphicSerializations", 1, "0" * 40, "source-pairs"),
        ):
            with self.subTest(name=name, index=index), self.assertRaisesRegex(ValueError, reason):
                altered = json.loads(self.inputs)
                altered["dependencies"][name][index] = value
                self.staging.check_config(product, altered, prepared)
        with self.subTest(case="sdk-pin"), self.assertRaisesRegex(ValueError, "sdk-pin"):
            altered = json.loads(self.inputs)
            altered["sdk"] = "11.0.101"
            self.staging.check_config(product, altered, prepared)
        with self.subTest(case="tool-catalog"):
            original_binding = self.staging.published_builds.binding(prepared)
            tampered_binding = json.loads(json.dumps(original_binding))
            tampered_binding["producer"]["catalog"]["sha256"] = "0" * 64
            with patch.object(self.staging.published_builds, "binding", return_value=tampered_binding), \
                    self.assertRaisesRegex(ValueError, "tool-catalog"):
                self.staging.check_config(product, json.loads(self.inputs), prepared)
        self.assertFalse(self.staging.git(product, "status", "--porcelain"))

    def rebuild(self):
        original_execute = self.staging.execute

        def run(coordinator, step, env):
            job = Path(env["TMPDIR"])
            self.job = job
            self.assertEqual(job.parent, self.arguments["scratch"])
            self.assertEqual(job.stat().st_mode & 0o777, 0o700)
            self.assertEqual(env["WORKS_PRODUCT"], str(job / "product"))
            self.assertEqual(env["WORKS_PRODUCT_REVISION"], "e509ba0644442ad62c91f2a83b6e92668e896c3f")
            self.assertEqual(env["PYTHONSAFEPATH"], "1")
            self.assertEqual(env["PYTHONNOUSERSITE"], "1")
            self.assertNotIn("GITHUB_OUTPUT", env)
            self.check_clean_inputs(job / "product")
            checksum = original_execute(coordinator, step, env)
            # Exercise the independent Builds collector on real outputs before leaving the job.
            root = job / "works-packages"
            manifest = json.loads(self.inputs)
            ctrf = root / "tests.json"
            original = ctrf.read_bytes()
            try:
                for reason in ("test-identities", "test-summary", "test-inventory"):
                    document = json.loads(original)
                    results = document["results"]
                    if reason == "test-identities":
                        rows = results["tests"]
                        rows[1]["extra"]["id"] = rows[0]["extra"]["id"]
                    elif reason == "test-summary":
                        results["summary"]["skipped"] = 1
                    else:
                        results["tests"][0]["name"] = "tampered-test-name"
                    ctrf.write_bytes(self.staging.encode(document))
                    with self.subTest(reason=reason), self.assertRaisesRegex(ValueError, reason):
                        self.staging.collect(job, manifest, env["WORKS_ATTEMPT"], env["WORKS_COORDINATOR"], checksum)
            finally:
                ctrf.write_bytes(original)
            import io
            import zipfile

            first_audit = next(iter(manifest["restoreAudit"]))
            for name, reason in (
                ("restore/" + first_audit, "active-advisory"),
                ("report.json", "package-report"),
                ("consumers/Hexalith.Works.Server/bin/Release/net11.0/Hexalith.Works.Server.dll", "consumer-body"),
                ("consumers/Hexalith.Works.Server/cache/hexalith.works.server/99.0.1/"
                 "hexalith.works.server.99.0.1.nupkg", "consumer-package"),
                ("consumers/Hexalith.Works.Contracts/bin/Release/net11.0/PackageConsumer.dll", "package-report"),
                ("packages/release-artifacts.sha256", "package-report"),
            ):
                path = root / name
                saved = path.read_bytes()
                try:
                    path.write_bytes(saved + b"changed")
                    with self.subTest(name=name), self.assertRaisesRegex(ValueError, reason):
                        self.staging.collect(job, manifest, env["WORKS_ATTEMPT"], env["WORKS_COORDINATOR"], checksum)
                finally:
                    path.write_bytes(saved)
            assets_path = root / "consumers/Hexalith.Works.Contracts/obj/project.assets.json"
            saved_assets = assets_path.read_bytes()
            try:
                tampered_assets = json.loads(saved_assets)
                tampered_assets["packageFolders"] = {str(root): {}}
                assets_path.write_bytes(self.staging.encode(tampered_assets))
                with self.subTest(name="project.assets.json"), self.assertRaisesRegex(ValueError, "package-cache"):
                    self.staging.collect(job, manifest, env["WORKS_ATTEMPT"], env["WORKS_COORDINATOR"], checksum)
                project_ref_assets = json.loads(saved_assets)
                project_ref_assets["libraries"]["Hexalith.Works.Contracts/99.0.1"]["type"] = "project"
                assets_path.write_bytes(self.staging.encode(project_ref_assets))
                with self.subTest(name="consumer-project-ref"), self.assertRaisesRegex(ValueError, "package-graph"):
                    self.staging.collect(job, manifest, env["WORKS_ATTEMPT"], env["WORKS_COORDINATOR"], checksum)
            finally:
                assets_path.write_bytes(saved_assets)
            snupkg_path = root / "packages/Hexalith.Works.Server.99.0.1.snupkg"
            saved_snupkg = snupkg_path.read_bytes()
            try:
                buf = io.BytesIO()
                with zipfile.ZipFile(io.BytesIO(saved_snupkg)) as src, zipfile.ZipFile(buf, "w") as dst:
                    for info in src.infolist():
                        body = src.read(info.filename)
                        if info.filename == "lib/net11.0/Hexalith.Works.Server.pdb":
                            body = b"tampered-pdb"
                        dst.writestr(info, body)
                snupkg_path.write_bytes(buf.getvalue())
                with self.subTest(name="snupkg-pdb"), self.assertRaisesRegex(ValueError, "archive-body"):
                    self.staging.collect(job, manifest, env["WORKS_ATTEMPT"], env["WORKS_COORDINATOR"], checksum)
            finally:
                snupkg_path.write_bytes(saved_snupkg)
            extra_archive = root / "packages/extra.nupkg"
            extra_archive.write_bytes(b"extra")
            try:
                with self.assertRaisesRegex(ValueError, "archive-set"):
                    self.staging.collect(job, manifest, env["WORKS_ATTEMPT"], env["WORKS_COORDINATOR"], checksum)
            finally:
                extra_archive.unlink()
            return checksum

        with patch.object(self.staging, "execute", run):
            result = self.prepare(**self.arguments)
        self.assertFalse(self.job.exists())
        return result

    def test_prepare_package_inputs(self):
        self.assertFalse(self.reader.rows)
        self.assertFalse(self.reader.signed)
        self.assertFalse(hasattr(self.reader, "report_bytes"))
        first = self.rebuild()
        prior = self.attempts.receipt
        self.refused("reviewed-inputs", inputs=b"{}")
        with self.assertRaisesRegex(ValueError, "stale-evidence"):
            self.attempts.consume(first)
        # The second coordinator has a different HEAD. Only the reviewed action
        # and verifier overlay travel with it. Neither checkout has the product.
        with tempfile.TemporaryDirectory() as directory:
            other = Path(directory) / "other"
            self.staging.checkout(ROOT, other, self.staging.git(ROOT, "rev-parse", "HEAD^"), os.environ)
            for name in (".github/actions/package-inputs/action.yml", "scripts/verify-package-inputs.py",
                         "scripts/tests/works-package-inputs.json"):
                (other / name).parent.mkdir(exist_ok=True, parents=True)
                shutil.copyfile(ROOT / name, other / name)
            self.arguments["coordinator"] = other
            second = self.rebuild()

        latest = self.attempts.receipt
        self.assertNotEqual(prior.attempt, latest.attempt)
        self.assertNotEqual(prior.report, latest.report)
        self.assertIsNone(self.reader.receipt)
        bad_receive = [
            (first, "stale-evidence"),
            (replace(second, ledger=b"0" * 64 + b"  fake\n"), "stale-evidence"),
            (replace(second, report=first.report), "stale-evidence"),
            (replace(second, report=second.report + b" "), "stale-evidence"),
            (replace(second, archives={}), "archive-transport"),
            (replace(second, archives=dict(second.archives, extra=b"")), "archive-transport"),
            (replace(second, archives={k: v + b"x" for k, v in second.archives.items()}), "archive-transport"),
        ]
        if first.ledger != second.ledger:
            bad_receive.append((replace(second, ledger=first.ledger), "stale-evidence"))
        if first.archives != second.archives:
            bad_receive.append((replace(second, archives=first.archives), "archive-transport"))
        for value, reason in bad_receive:
            with self.assertRaisesRegex(ValueError, reason):
                self.staging.receive(latest, value)
        accepted = self.attempts.consume(second)
        for value in (first, second):
            with self.assertRaisesRegex(ValueError, "stale-evidence"):
                self.attempts.consume(value)
        earlier = json.loads(first.report)
        self.assertNotEqual(earlier["coordinator"], accepted["coordinator"])
        manifest = json.loads(self.inputs)
        # xUnit case IDs are local to the build. The reviewed name inventory spans attempts.
        for report in (earlier, accepted):
            self.assertRegex(report["testIds"], r"^[0-9a-f]{64}$")
            self.assertEqual(report["request"], self.reader.request_digest)
            self.assertEqual(report["inputs"], self.reader.inputs_digest)
            self.assertEqual(report["tree"], "068823f24e49c648a771da47c007c745aa5d5c83")
            self.assertEqual(report["product"], "e509ba0644442ad62c91f2a83b6e92668e896c3f")
            self.assertEqual(report["tests"], manifest["request"]["tests"])
            self.assertFalse(report["qualifying"])
            self.assertEqual(report["publication"], "withheld")
            self.assertEqual(len(report["consumerProofs"]), 5)
            self.assertEqual(len(report["archives"]), 10)
            self.assertEqual(report["dependencies"], manifest["dependencies"])
            self.assertEqual(report["restoreAudit"], manifest["restoreAudit"])
            self.assertEqual(report["serializerProducer"], "1aec95842214d0e165ae403033305478de10c336")
        for label, evidence in (("first", first), ("second", second)):
            destination = Path(os.environ["STAGING_RESULTS"]) / label
            destination.mkdir()
            (destination / "report.json").write_bytes(evidence.report)
            (destination / "release-artifacts.sha256").write_bytes(evidence.ledger)

    def refused(self, reason, **overrides):
        with patch.object(self.staging, "execute", Mock(side_effect=AssertionError("action launched"))) as launch, \
                self.assertRaisesRegex(ValueError, reason):
            self.prepare(**(self.arguments | overrides))
        launch.assert_not_called()
        self.assertIsNone(self.attempts.receipt)
        self.assertEqual(list(self.arguments["scratch"].glob("works-*")), [])

    def test_refuse_missing_mutable_or_substituted_request_before_launch(self):
        for product in (None, "", "main", "HEAD", "v2.2.1", "e509ba06", self.staging.git(ROOT, "rev-parse", "HEAD")):
            with self.subTest(product=product):
                altered = json.loads(self.inputs)
                target = altered["request"]["target"]
                if product is None:
                    del target["product"]
                else:
                    target["product"] = product
                self.refused("reviewed-inputs", inputs=self.staging.encode(altered))
        for key in ("request", "dependencies", "audit", "restoreAudit", "packages", "graphs", "serializerProducer"):
            with self.subTest(missing=key):
                altered = json.loads(self.inputs)
                del altered[key]
                self.refused("reviewed-inputs", inputs=self.staging.encode(altered))
        self.refused("invalid release JSON", inputs=b'{"request":{},' + self.inputs[1:])
        for name in ("WORKS_PRODUCT", "WORKS_PRODUCT_REVISION", "WORKS_DIRECTORIES", "WORKS_ATTEMPT"):
            with self.subTest(name=name), patch.dict(os.environ, {name: ""}):
                self.refused("prefilled")

    def test_refuse_old_action_changed_verifier_or_stale_request(self):
        prior_request = "ab9eea0ad86a880fb264b619376de4b9e3186d46d59d53653ad416be04a403d3"
        prior_action = "e64a4f8e1b0067973b0a5a7fec3650dcac98e8d32e15206e00897a04087d080c"
        with patch.object(self.reader, "request_digest", prior_request):
            self.refused("reviewed-request")
        with patch.dict(self.reader.proposed, action=prior_action):
            self.refused("reviewed-target")
        with tempfile.TemporaryDirectory() as directory:
            other = Path(directory) / "coordinator"
            self.staging.checkout(ROOT, other, self.staging.git(ROOT, "rev-parse", "HEAD"), os.environ)
            action = Path(".github/actions/package-inputs/action.yml")
            verifier = Path("scripts/verify-package-inputs.py")
            for name in (action, verifier, Path("scripts/tests/works-package-inputs.json")):
                (other / name).parent.mkdir(exist_ok=True, parents=True)
                shutil.copyfile(ROOT / name, other / name)
            prior = (ROOT / action).read_bytes().replace(b"python3 -IB ", b"python3 -B ")
            self.assertEqual(self.staging.digest(prior), prior_action)
            (other / action).write_bytes(prior)
            self.refused("coordinator", coordinator=other)
            shutil.copyfile(ROOT / action, other / action)
            (other / verifier).write_bytes((ROOT / verifier).read_bytes() + b"\n")
            self.refused("coordinator", coordinator=other)

    def test_refuse_selection_guards_with_coherent_digests_before_launch(self):
        with patch.object(self.reader, "operator", "other"):
            self.refused("reviewed-request")
        with patch.dict(self.reader.proposed, dependencies="0" * 64):
            self.refused("reviewed-target")
        # Exercise semantic guards inside works_staging.selection() past reader.inputs_digest.
        manifest = json.loads(self.inputs)
        for case, mutate, expected in (
            ("predecessor", lambda d: d["request"]["predecessor"].__setitem__("tag", "v2.2.0"), "reviewed-target"),
            ("manifest", lambda d: d["dependencies"].__setitem__("Platform", "0" * 40), "manifest"),
        ):
            with self.subTest(case=case):
                altered = json.loads(self.inputs)
                mutate(altered)
                encoded_inputs = self.staging.encode(altered)
                encoded_request = self.staging.encode(altered["request"])
                with patch.object(self.reader, "inputs_digest", self.staging.digest(encoded_inputs)), \
                        patch.object(self.reader, "request_digest", self.staging.digest(encoded_request)):
                    self.refused(expected, inputs=encoded_inputs)
        # Mutate Platform gitlink while keeping dependencies digest consistent to hit "gitlink".
        altered = json.loads(self.inputs)
        altered["dependencies"]["Platform"] = "0" * 40
        dep_hash = self.staging.digest(self.staging.encode(altered["dependencies"]))
        altered["request"]["target"]["proposal"]["dependencies"] = dep_hash
        encoded_inputs = self.staging.encode(altered)
        encoded_request = self.staging.encode(altered["request"])
        with patch.dict(self.reader.proposed, dependencies=dep_hash), \
                patch.object(self.reader, "inputs_digest", self.staging.digest(encoded_inputs)), \
                patch.object(self.reader, "request_digest", self.staging.digest(encoded_request)):
            self.refused("gitlink", inputs=encoded_inputs)
        # Exercise bare-repository and EventStore producer-tag checks on a scratch repo copy.
        with tempfile.TemporaryDirectory() as directory:
            repos = Path(directory) / "inputs"
            shutil.copytree(self.arguments["repos"], repos, symlinks=True)
            es_repo = repos / "EventStore"
            es_ver = manifest["dependencies"]["EventStore"][0]
            es_parent = self.staging.git(es_repo, "rev-parse", f"refs/tags/v{es_ver}^")
            subprocess.run(["git", "-C", es_repo, "update-ref", f"refs/tags/v{es_ver}", es_parent], check=True)
            self.refused("package-producer", repos=repos)
            non_bare = Path(directory) / "nonbare"
            self.staging.checkout(self.arguments["repos"] / "Works", non_bare,
                                  manifest["request"]["target"]["product"], os.environ)
            shutil.rmtree(repos / "Works")
            shutil.copytree(non_bare, repos / "Works", symlinks=True)
            self.refused("local-objects", repos=repos)

    def test_refuse_changed_serializer_producer_before_launch(self):
        with tempfile.TemporaryDirectory() as directory:
            inputs = Path(directory) / "inputs"
            shutil.copytree(self.arguments["repos"], inputs, symlinks=True)
            repo = inputs / "PolymorphicSerializations"
            version, source = json.loads(self.inputs)["dependencies"]["PolymorphicSerializations"]
            tag = "refs/tags/v" + version
            self.assertNotEqual(self.staging.git(repo, "rev-parse", tag), source)
            subprocess.run(["git", "-C", repo, "update-ref", tag, source], check=True)
            self.refused("package-producer", repos=inputs)

    def test_refuse_dirty_hidden_swapped_and_reused_stage_before_launch(self):
        check_sdk = self.staging.check_sdk

        def disturb(job, inputs, env):
            check_sdk(job, inputs, env)
            product = job / "product"
            if mode == "dirty":
                (product / "untracked").touch()
            elif mode in ("--assume-unchanged", "--skip-worktree"):
                subprocess.run(["git", "-C", product, "update-index", mode, "Directory.Build.props"],
                               env=env, check=True)
                (product / "Directory.Build.props").write_text("<Project />")
            elif mode == "reuse":
                (job / "works-packages").mkdir()
            else:
                prior = job / "old"
                product.rename(prior)
                if mode == "link":
                    product.symlink_to(prior)
                else:
                    shutil.copytree(prior, product, symlinks=True)

        for mode, reason in (
            ("dirty", "source-drift"),
            ("--assume-unchanged", "source-drift"),
            ("--skip-worktree", "source-drift"),
            ("reuse", "reused"),
            ("link", "physical-path"),
            ("swap", "stage-replaced"),
        ):
            with self.subTest(mode=mode), patch.object(self.staging, "check_sdk", disturb):
                self.refused(reason)

    def test_refuse_linked_directory_job_root_and_coordinator_substitution(self):
        with tempfile.TemporaryDirectory() as directory:
            temp = Path(directory).resolve()
            alias = temp / "link"
            alias.symlink_to(ROOT)
            self.refused("physical-path", coordinator=alias)
            alias.unlink()
            alias.symlink_to(self.arguments["repos"])
            self.refused("physical-path", repos=alias)
            alias.unlink()
            alias.symlink_to(self.arguments["scratch"])
            self.refused("physical-path", scratch=alias)
            self.refused("physical-path", repos=temp / "missing")
            # Non-0700 scratch root and scratch != TMPDIR.
            loose = temp / "loose"
            loose.mkdir()
            loose.chmod(0o755)
            with patch.dict(os.environ, {"TMPDIR": str(loose)}):
                self.refused("job-root", scratch=loose)
            self.refused("job-root", scratch=temp)
            # Coordinator at product revision and coordinator with injected shadowing script.
            product = temp / "product"
            self.staging.checkout(self.arguments["repos"] / "Works", product,
                                  json.loads(self.inputs)["request"]["target"]["product"], os.environ)
            for name in (".github/actions/package-inputs/action.yml", "scripts/verify-package-inputs.py",
                         "scripts/tests/works-package-inputs.json"):
                (product / name).parent.mkdir(exist_ok=True, parents=True)
                shutil.copyfile(ROOT / name, product / name)
            self.refused("coordinator", coordinator=product)
            shadow = temp / "shadow"
            self.staging.checkout(ROOT, shadow, self.staging.git(ROOT, "rev-parse", "HEAD"), os.environ)
            for name in (".github/actions/package-inputs/action.yml", "scripts/verify-package-inputs.py",
                         "scripts/tests/works-package-inputs.json"):
                (shadow / name).parent.mkdir(exist_ok=True, parents=True)
                shutil.copyfile(ROOT / name, shadow / name)
            (shadow / "scripts/subprocess.py").write_text("raise RuntimeError('shadow')\n")
            self.refused("coordinator", coordinator=shadow)

    def test_refuse_changed_gitlink_tool_version_or_source_pair(self):
        checkout = self.staging.checkout

        def change(source, path, sha, env):
            checkout(source, path, sha, env)
            if path.name != "product":
                return
            if mode == "link":
                subprocess.run(["git", "-C", path, "update-index", "--cacheinfo", "160000", sha,
                                "references/Hexalith.EventStore"], check=True)
            elif mode == "tool":
                tool = path / ".config/dotnet-tools.json"
                tool.write_text(tool.read_text().replace("6.23.2", "6.23.4"))
            else:
                pairs = path / "tools/source-debug-dependencies.json"
                manifest = json.loads(pairs.read_bytes())
                manifest["dependencies"]["references/Hexalith.EventStore"][mode] = "changed"
                pairs.write_text(json.dumps(manifest))

        for mode, reason in (("link", "source-drift"), ("tool", "source-drift"), ("releaseVersion", "source-drift"),
                             ("sourceRevision", "source-drift")):
            with self.subTest(mode=mode), patch.object(self.staging, "checkout", change):
                self.refused(reason)

    def test_refuse_missing_wrong_or_expired_audit_tool_and_package_without_fallback(self):
        read = self.staging.read

        def change(path):
            if path.name == filename:
                if missing:
                    raise ValueError("regular-file")
                return b"other"
            return read(path)

        for filename, reason in (
            ("hexalith.builds.module.cli.6.23.2.nupkg", "published-archive"),
            ("vuln_data_base.dat", "advisory"),
            ("vuln_index.dat", "advisory"),
            ("vuln_data_update.dat", "advisory"),
            ("sdk-status-11.0.100.json", "advisory"),
            ("hexalith.eventstore.contracts.7.6.0.nupkg", "cached-package"),
        ):
            for missing in (True, False):
                with self.subTest(filename=filename, missing=missing), patch.object(self.staging, "read", change):
                    self.refused("regular-file" if missing else reason)
        sentinel_mtime = (Path.home() / self.staging.SDK / ".sentinel").stat().st_mtime
        for now in (sentinel_mtime - 1, sentinel_mtime + 86400):
            with self.subTest(now=now), patch.object(self.staging.time, "time", return_value=now):
                self.refused("sdk-advisory")

    def test_refuse_staged_cache_drift_and_supersession_before_launch(self):
        check_sdk = self.staging.check_sdk

        def disturb(job, inputs, env):
            check_sdk(job, inputs, env)
            if mode == "feed":
                (job / "home/feed/extra.nupkg").write_bytes(b"extra")
            elif mode == "advisory":
                (job / "home" / self.staging.audit_path("vuln_index.dat")).write_bytes(b"{}")
            else:
                self.attempts.begin()

        for mode, reason in (
            ("feed", "staged-feed"),
            ("advisory", "staged-advisory"),
            ("supersede", "selection-drift"),
        ):
            with self.subTest(mode=mode), patch.object(self.staging, "check_sdk", disturb):
                self.refused(reason)

    def test_action_rechecks_physical_checkout_and_ambient_cache_at_entry(self):
        original_execute = self.staging.execute

        def swap(coordinator, step, env):
            product = Path(env["WORKS_PRODUCT"])
            prior = product.with_name("before")
            product.rename(prior)
            shutil.copytree(prior, product, symlinks=True)
            self.assertEqual(self.staging.git(product, "rev-parse", "HEAD"), env["WORKS_PRODUCT_REVISION"])
            self.assertFalse(self.staging.git(product, "status", "--porcelain"))
            return original_execute(coordinator, step, env)

        with patch.object(self.staging, "execute", swap), \
                self.assertRaisesRegex(ValueError, "action-refused stage-replaced"):
            self.prepare(**self.arguments)
        self.assertIsNone(self.attempts.receipt)
        self.assertFalse(list(self.arguments["scratch"].glob("works-*")))

        def inject_ambient(coordinator, step, env):
            return original_execute(coordinator, step, dict(env, NUGET_PACKAGES=str(Path(env["TMPDIR"]) / "other")))

        with patch.object(self.staging, "execute", inject_ambient), \
                self.assertRaisesRegex(ValueError, "action-refused ambient-cache"):
            self.prepare(**self.arguments)
        self.assertIsNone(self.attempts.receipt)
        self.assertFalse(list(self.arguments["scratch"].glob("works-*")))

    def test_interruption_after_checkout_and_inside_action_retires_owned_directories(self):
        seen = []

        def interrupt(coordinator, step, env):
            job = Path(env["TMPDIR"])
            seen.append(job)
            (job / "leftover").symlink_to(ROOT)
            ro = job / "readonly"
            ro.mkdir()
            (ro / "file").write_text("x")
            (ro / "file").chmod(0o400)
            ro.chmod(0o500)
            raise KeyboardInterrupt

        with patch.object(self.staging, "cache_inputs", side_effect=KeyboardInterrupt), \
                patch.object(self.staging, "execute", interrupt), \
                self.assertRaises(KeyboardInterrupt):
            self.prepare(**self.arguments)
        self.assertFalse(seen)
        with patch.object(self.staging, "execute", interrupt), self.assertRaises(KeyboardInterrupt):
            self.prepare(**self.arguments)
        self.assertEqual(len(seen), 1)
        self.assertFalse(seen[0].exists())
        self.assertTrue(ROOT.is_dir())
        self.assertFalse(list(self.arguments["scratch"].glob("works-*")))
        self.assertIsNone(self.attempts.receipt)

    def test_refuse_redirected_or_prefilled_cache_before_launch(self):
        check_sdk = self.staging.check_sdk

        def disturb(job, inputs, env):
            check_sdk(job, inputs, env)
            cache = job / "home/.nuget/packages"
            if mode == "link":
                cache.rmdir()
                cache.symlink_to(job / "home/feed")
            else:
                (cache / "stale").touch()

        for mode, reason in (("link", "physical-path"), ("stale", "reused-cache")):
            with self.subTest(mode=mode), patch.object(self.staging, "check_sdk", disturb):
                self.refused(reason)

    def test_refuse_moved_published_tool_tag_before_launch(self):
        check_sdk = self.staging.check_sdk

        def disturb(job, inputs, env):
            check_sdk(job, inputs, env)
            builds = job / "product/references/Hexalith.Builds"
            subprocess.run(["git", "-C", builds, "update-ref", "refs/tags/v6.23.2", "HEAD"], check=True)

        with patch.object(self.staging, "check_sdk", disturb):
            self.refused("tool-pin")

    def test_checkout_change_after_successful_action_withholds_evidence(self):
        original_execute = self.staging.execute

        def change(coordinator, step, env):
            checksum = original_execute(coordinator, step, env)
            product = Path(env["WORKS_PRODUCT"])
            self.assertTrue((product.parent / "works-packages/report.json").is_file())
            (product / "untracked").touch()
            return checksum

        with patch.object(self.staging, "execute", change), \
                self.assertRaisesRegex(ValueError, "source-drift"):
            self.prepare(**self.arguments)
        self.assertIsNone(self.attempts.receipt)
        self.assertFalse(list(self.arguments["scratch"].glob("works-*")))

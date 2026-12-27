#!/usr/bin/env python3
"""Isolate root dependencies for Platform's verifier; never implement its topology or proof lanes."""

import argparse
import configparser
import hashlib
import importlib.util
import io
import json
import os
import re
import shutil
import subprocess
import tarfile
import tempfile
import uuid
import xml.etree.ElementTree as ET
from pathlib import Path

DEPENDENCIES = (
    "Hexalith.AI.Tools",
    "Hexalith.Builds",
    "Hexalith.Commons",
    "Hexalith.McpCli",
    "Hexalith.Memories",
    "Hexalith.EventStore",
    "Hexalith.PolymorphicSerializations",
    "Hexalith.Tenants",
    "Hexalith.Parties",
    "Hexalith.Platform",
)
COORDINATORS = ("verify-platform-parity-ci.py", "verify-platform-parity-ci.sh")
REGISTRY_TEST = "TwoParentsRaceThroughRegistryAndPersistOneChildAndAttachedEdge"
REGISTRY_CLASS = "Hexalith.Works.IntegrationTests.WorksSdkRecoveryPipelineSmokeTests"
REQUIRED_CHECKS = {
    "Release": "platform-release.xml",
    "supportingConsumer": "works-consumer-supporting.xml",
    "retainedStartupPreflight": "retained-preflight.xml",
    "liveRecovery": "platform-recovery.xml",
    "liveRecoveryFixtures": "platform-recovery-fixtures.xml",
    "liveHistorical": "platform-historical.xml",
    "liveHa": "platform-ha.xml",
    "liveMtls": "platform-mtls.xml",
    "liveProjection": "platform-projection.xml",
}


def git(root, *arguments):
    return subprocess.check_output(["git", "-C", str(root), *arguments])


def coordinator_hashes():
    root = Path(__file__).resolve().parent
    return {name: hashlib.sha256((root / name).read_bytes()).hexdigest() for name in COORDINATORS}


def require_unchanged_coordinators(expected):
    if coordinator_hashes() != expected:
        raise ValueError("Works parity coordinator changed after bootstrap")


def declared(root):
    config = configparser.ConfigParser()
    config.read(root / ".gitmodules")
    paths = {config[section]["path"] for section in config.sections() if section.startswith('submodule "')}
    if any(
        len(Path(path).parts) != 2 or Path(path).parts[0] != "references" or ".." in Path(path).parts for path in paths
    ):
        raise ValueError("Dependencies must be declared directly under the workspace references directory")
    return paths


def load_snapshot(platform):
    specification = importlib.util.spec_from_file_location(
        "platform_works_snapshot", platform / "eng/works_host_snapshot.py"
    )
    module = importlib.util.module_from_spec(specification)
    specification.loader.exec_module(module)
    return module


def link_roots(destination, sources, declarations):
    """Link existing root sources only; never initialize a nested submodule."""
    for name, source in sources.items():
        relative = "references/" + name
        if relative not in declarations:
            continue
        target = destination / relative
        if target.exists():
            target.rmdir()  # Refuse any populated directory instead of changing its contents.
        target.parent.mkdir(parents=True, exist_ok=True)
        target.symlink_to(source, target_is_directory=True)


def registry_revision(works, platform):
    """The coordinator may select a later Platform pin but cannot change deployed product inputs."""
    link = git(platform, "ls-tree", "HEAD", "--", "references/Hexalith.Works").decode().split()
    if len(link) != 4 or link[:2] != ["160000", "commit"] or link[3] != "references/Hexalith.Works":
        raise ValueError("Platform requires a committed Works gitlink")
    if works.resolve() != works or git(
        works, "status", "--porcelain", "--untracked-files=all", "--ignore-submodules=none"
    ):
        raise ValueError("Registry requires a clean physical Works coordinator")
    deployed = link[2]
    if git(works, "diff", "--name-only", deployed, "HEAD", "--", "src", "tests", "Directory.*", "global.json",
           "tools/source-debug-dependencies.json", "eng/published-builds.json", ".config", "references",
           ":(exclude)references/Hexalith.Platform"):
        raise ValueError("Platform's Works gitlink differs from the reviewed product inputs")
    return deployed


def bootstrap(works, artifacts, runtime_sdk_root=None, *, registry=False):
    coordinators = coordinator_hashes()
    paths = declared(works)
    sources = {}
    for name in DEPENDENCIES:
        path = works / "references" / name
        if "references/" + name not in paths or not (path / ".git").exists():
            raise ValueError("Initialize the root-declared dependency before parity: references/" + name)
        sources[name] = path.resolve()
    platform = sources["Hexalith.Platform"]
    deployed = registry_revision(works, platform) if registry else None
    snapshot = load_snapshot(platform)
    original = snapshot.origin_files(platform)
    commit = snapshot.revision(platform)
    version = ET.parse(works / "Directory.Packages.props").findtext(".//HexalithEventStoreVersion")
    if not version or not all(part.isdecimal() for part in version.split(".")) or len(version.split(".")) != 3:
        raise ValueError("Parity requires a stable public EventStore version")
    sdk_origin = runtime_sdk_root.resolve() if runtime_sdk_root is not None else None
    if sdk_origin is not None and (not (sdk_origin / "src").is_dir() or not (sdk_origin / ".gitmodules").is_file()):
        raise ValueError("Explicit SDK export lacks its source and root dependency declarations")
    sdk_commit = None if sdk_origin is not None else git(
        sources["Hexalith.EventStore"], "rev-parse", "v" + version + "^{commit}"
    ).decode().strip()
    artifacts.mkdir(parents=True, exist_ok=False)
    workspace = artifacts / "workspace"
    workspace.mkdir()
    selected_platform = workspace / "platform-origin"
    # This local clone supplies an owning Git index for the canonical verifier. It neither fetches
    # remote refs nor changes the initialized dependency. Preserve exact working overlays as well.
    subprocess.run(["git", "clone", "--shared", "--no-checkout", str(platform), str(selected_platform)], check=True)
    subprocess.run(["git", "-C", str(selected_platform), "checkout", "--detach", commit], check=True)
    for name in snapshot.origin_files(selected_platform).keys() - original.keys():
        (selected_platform / name).unlink()
    for name, digest in original.items():
        target = selected_platform / name
        target.parent.mkdir(parents=True, exist_ok=True)
        shutil.copy2(platform / name, target)
        if hashlib.sha256(target.read_bytes()).hexdigest() != digest:
            raise ValueError("Platform source changed during bootstrap: " + name)
    sdk = workspace / "Hexalith.EventStore"
    if sdk_origin is not None:
        # Copy only the selected export; dependency links belong to this run. This is not producer
        # qualification: the owning verifier still requires exact official commit/tree/blob identities.
        def ignore_export(path, names):
            # The public producer can track src/**/.artifacts inputs. Preserve those exact bytes;
            # only root output trees are disposable, alongside bin/obj excluded by producer inventory.
            excluded = {"bin", "obj"}
            if Path(path) == sdk_origin:
                excluded |= {".git", "references", "artifacts", ".artifacts"}
            return set(names) & excluded

        shutil.copytree(sdk_origin, sdk, symlinks=True, ignore=ignore_export)
    else:
        sdk.mkdir()
        with tarfile.open(fileobj=io.BytesIO(git(sources["Hexalith.EventStore"], "archive", sdk_commit))) as archive:
            archive.extractall(sdk, filter="data")
        # git archive may apply export/eol attributes. Restore this known transformed file as its exact blob;
        # the canonical verifier independently qualifies every runtime/build input against the public producer.
        (sdk / "global.json").write_bytes(git(sources["Hexalith.EventStore"], "show", sdk_commit + ":global.json"))
    selected_sources = sources | {"Hexalith.EventStore": sdk, "Hexalith.Works": works}
    link_roots(sdk, selected_sources, declared(sdk))
    link_roots(selected_platform, selected_sources, declared(selected_platform))
    (workspace / "works").symlink_to(works, target_is_directory=True)
    execution_root = workspace / "platform"
    binding = artifacts / "platform-source-binding.json"
    options = {"registry_owner": works} if registry else {}
    snapshot.create(selected_platform, execution_root, binding, upstream_origin=platform, **options)
    # Schema 2 recorded_gitlink reads 160000 gitlinks from the Platform tree. The snapshot
    # export has no Git index; attach the origin clone's owning index without changing
    # snapshot bytes or dependency symlinks. The verifier still runs from this root so
    # platform-source-binding.verify sees the recorded execution path.
    git_dir = selected_platform / ".git"
    if not git_dir.is_dir():
        raise ValueError("Platform origin clone must own its Git directory")
    shutil.copytree(git_dir, execution_root / ".git", symlinks=True)
    record = {
        "status": "bootstrap-validated; parity-incomplete",
        "coordinatorRoot": str(Path(__file__).resolve().parent),
        "coordinatorSha256": coordinators,
        "worksRoot": str(works),
        "platformOrigin": str(platform),
        "platformCommit": commit,
        "platformSourceFiles": original,
        "sdkVersion": version,
        "sdkCommit": sdk_commit,
        "sdkOriginRoot": str(sdk_origin) if sdk_origin is not None else None,
        "sdkRoot": str(sdk),
        "platformRoot": str(execution_root),
        "platformSourceBinding": str(binding),
        "rootDependencies": {name: str(path) for name, path in sources.items()},
    }
    if registry:
        owner = snapshot.verify(binding, execution_root)["registryOwner"]
        if owner["commit"] != deployed or owner["root"] != str(execution_root / "references/Hexalith.Works"):
            raise ValueError("The Platform snapshot did not select the deployed Works checkout")
        record["registryOwner"] = owner
        record["coordinatorCommit"] = git(works, "rev-parse", "HEAD").decode().strip()
    (artifacts / "bootstrap.json").write_text(json.dumps(record, indent=2) + "\n")
    environment = os.environ.copy()
    # Shared prepare may export Configuration=Release and a Dapr init receipt into the
    # job. Schema 2 pin checks and the closed EXT-HOST-1 refusal must not inherit them.
    environment.pop("Configuration", None)
    environment.pop("HEXALITH_DAPR_INITIALIZATION_RECEIPT", None)
    environment.update({
        "HexalithBuildsRoot": str(sources["Hexalith.Builds"]),
        "HexalithEventStoreRoot": str(sdk),
        "HexalithCommonsRoot": str(sources["Hexalith.Commons"]),
        "HexalithMcpCliRoot": str(sources["Hexalith.McpCli"]),
        "HexalithMemoriesRoot": str(sources["Hexalith.Memories"]),
        "HexalithPartiesRoot": str(sources["Hexalith.Parties"]),
        "HexalithTenantsRoot": str(sources["Hexalith.Tenants"]),
        "HexalithPolymorphicSerializationsRoot": str(sources["Hexalith.PolymorphicSerializations"]),
        "DOTNET_USE_POLLING_FILE_WATCHER": "1",
    })
    return environment, record, snapshot


def run_canonical_gate(platform, arguments, environment):
    """Run the fixed verifier from the sealed Platform export."""
    command = ["bash", str(platform / "eng/verify-works-host.sh"), *arguments]
    if (arguments[:2] != ["--profile", "ci"]
            or environment.get("GITHUB_ACTIONS") != "true"
            or environment.get("GITHUB_REPOSITORY") != "Hexalith/Hexalith.Works"
            or environment.get("HEXALITH_JOB_NAME") != "platform-parity"
            or any(key.upper().startswith("WORKS_REGISTRY_") for key in environment)):
        subprocess.run(command, env=environment, check=True)
        return

    # Development parity obtains the ordinary caller's actual token through Keycloak.
    # Platform checks only the ownership and mode of this private marker.
    with tempfile.TemporaryDirectory(dir=environment["RUNNER_TEMP"]) as directory:
        marker = Path(directory) / "access"
        with os.fdopen(os.open(marker, os.O_CREAT | os.O_EXCL | os.O_WRONLY, 0o600), "wb") as stream:
            stream.write(b"inert")
        subprocess.run(command, env=environment | {
            "WORKS_REGISTRY_TENANT": "sdk415-tree-" + uuid.uuid4().hex,
            "WORKS_REGISTRY_SYNTHETIC_CALLER": "1",
            "WORKS_REGISTRY_BEARER_FILE": str(marker),
        }, check=True)


def toolchain_runtime_sha256(platform, builds=None):
    """Read the qualified Linux daprd hash from the bootstrapped Platform toolchain owner, not from the ledger."""
    config = Path(platform) / "config"
    path = config / "works-proof-toolchain.json"
    versioned = config / "works-proof-toolchains"
    runtime = None
    if versioned.is_dir():
        if builds is None:
            raise ValueError("The selected Builds catalog is required for versioned runtime hashes")
        props = ET.parse(Path(builds) / "Props/Directory.Packages.props")
        entries = props.findall(".//HexalithDaprRuntimeVersion")
        stable = r"(?:0|[1-9][0-9]*)(?:\.(?:0|[1-9][0-9]*)){2}"
        if len(entries) != 1 or entries[0].attrib or not re.fullmatch(stable, entries[0].text or ""):
            raise ValueError("The Builds catalog must select one exact stable runtime")
        runtime = entries[0].text
        candidate = versioned / (runtime + ".json")
        path = candidate if candidate.is_file() else path
    pins = json.loads(path.read_text())
    if runtime is not None and (not isinstance(pins, dict) or pins.get("qualifiedDaprRuntime") != runtime):
        raise ValueError("Platform lacks a qualified Linux runtime hash for the selected catalog runtime")
    digest = pins.get("linuxAmd64DaprdSha256") if isinstance(pins, dict) else None
    if (
        not isinstance(digest, str)
        or len(digest) != 64
        or any(character not in "0123456789abcdef" for character in digest)
    ):
        raise ValueError("Platform Works proof toolchain lacks a qualified Linux runtime hash")
    return digest


def require_qualified_runtime(ledger, pinned_sha256):
    """The executed daprd must be the Platform-pinned runtime for both the live fleet and the retained preflight."""
    qualified = ledger.get("qualifiedToolchain")
    observed = {
        "pin": pinned_sha256,
        "ledgerPin": qualified.get("linuxAmd64DaprdSha256") if isinstance(qualified, dict) else None,
        "qualified": qualified.get("runtimeSha256") if isinstance(qualified, dict) else None,
        "isolated": (ledger.get("isolatedRuntime") or {}).get("runtimeSha256"),
        "retainedPreflight": (ledger.get("retainedPreflightRuntime") or {}).get("runtimeSha256"),
    }
    if any(value != pinned_sha256 for value in observed.values()):
        raise ValueError(
            "Canonical gate did not execute the Platform-qualified Dapr runtime: "
            + json.dumps(observed, sort_keys=True)
        )


def require_registry_evidence(path, expected_digest):
    """Match the restart barrier and all settled observations from this gate's recovery process."""
    phases = [
        "registry-before-restart", "registry-race-after-restart", "registry-exact-retries",
        "registry-fresh-pair", "registry-consumed-authorization-denied", "registry-ordinary-denials",
        "child-conflict-replayed",
    ]
    evidence = path.read_bytes()
    if hashlib.sha256(evidence).hexdigest() != expected_digest:
        raise ValueError("Persisted Registry evidence does not match the Platform ledger")
    observations = [record for line in evidence.splitlines()
                    if line.strip() and ((record := json.loads(line)).get("phase", "").startswith("registry-")
                                         or record.get("phase") == "child-conflict-replayed")]
    if [record["phase"] for record in observations] != phases:
        raise ValueError("Missing or repeated Registry race observations")
    barrier, settled, *retries, conflict = [record["state"] for record in observations]

    def history(stream):
        events = settled.get(stream + "Events", "").split(",")
        if len(events) != settled[stream + "Head"] or any(
            not event.startswith(f"{position}/") for position, event in enumerate(events, 1)
        ):
            raise ValueError("Incomplete Registry race history for " + stream)
        return [event.split("/", 1)[1] for event in events]

    registry = history("Registry")
    admission = ["WorkItemCreated", "WorkItemAssigned", "WorkItemClaimed", "ChildAdmitted"]
    if (
        barrier["tenant"] != settled["Tenant"]
        or barrier["child"] != settled["Child"]
        or set(barrier["parentAdmissionHeads"]) != {settled["Winner"], settled["Loser"]}
        or len({settled["Winner"], settled["Loser"], settled["Child"]}) != 3
        or barrier["registryHead"] != 2
        or settled["RegistryHead"] != 6
        or settled["ChildHead"] != 1
        or settled["WinnerHead"] != barrier["parentAdmissionHeads"][settled["Winner"]] + 2
        or settled["LoserHead"] != barrier["parentAdmissionHeads"][settled["Loser"]]
        or not settled.get("ReservationId")
        or settled.get("FencingToken", 0) <= 0
        or registry[:3] != ["ChildRequested", "ChildRequested", "EdgeReserved"]
        or registry.count("EdgeRefused") != 1
        or [event for event in registry[3:] if event != "EdgeRefused"] != ["ChildCreateAuthorized", "EdgeAttached"]
        or history("Child") != ["WorkItemCreated"]
        or history("Winner") != [*admission, "ChildSpawned", "WorkItemSuspended"]
        or history("Loser") != admission
        or any(observation != settled for observation in retries)
        or conflict != {"tenant": settled["Tenant"], "WinnerHead": settled["WinnerHead"] + 1,
                        "RegistryHead": settled["RegistryHead"] + 1, "LoserHead": settled["LoserHead"],
                        "ChildHead": settled["ChildHead"], "FencingToken": settled["FencingToken"]}
    ):
        raise ValueError("The four Registry race streams do not agree across restart, retries and denials")
    return settled["Tenant"]


def require_registry_callbacks(gate, ledger, tenant):
    """Require both completed deliveries on one actual Works boot, independently of reconciliation."""
    starts = ledger.get("registryStarts", [])
    writers = [record["hostingStartups"]["works"] for record in starts]
    pids = {writer["pid"] for writer in writers if writer.get("tenant") == tenant}
    if (len(writers) != 2 or len(pids) != 2
            or any(type(pid) is not int or pid <= 0 for pid in pids)):
        raise ValueError("Registry requires two distinct Works starts for this tenant")
    directory = gate / "registry-callbacks"
    files = sorted(directory.glob("*.json"))
    if directory.is_symlink() or not files or any(path.is_symlink() for path in files):
        raise ValueError("Missing physical Registry callback observations")
    callbacks = [json.loads(path.read_bytes()) for path in files]
    if callbacks != ledger["registryDeployment"].get("callbacks"):
        raise ValueError("Registry callbacks differ from the deployment ledger")
    for path, observed in zip(files, callbacks, strict=True):
        pid = observed.get("pid")
        if (type(pid) is not int or pid not in pids or path.name != f"{pid}.json"
                or observed.get("tenant") != tenant
                or observed.get("topics") != ["work.events", "work-tree.events"]
                or observed.get("routes") != ["/work/events", "/work-tree/events"]):
            raise ValueError("Both SDK callbacks must complete in the same deployed Works process")


def require_complete_gate(artifacts, pinned_runtime_sha256):
    """Accept only the complete result emitted by the owning canonical verifier."""
    gate = artifacts / "gate"
    ledger = json.loads((gate / "ledger.json").read_text())
    profile = ledger.get("profile", {})
    if (
        profile.get("name") != "ci"
        or profile.get("consumerConfigurations") != ["Release"]
        or profile.get("agentsConfiguration") != "Release"
        or "Debug" in ledger.get("checks", {})
    ):
        raise ValueError("Canonical gate did not use the Release/package CI profile")
    if (
        ledger.get("status") != "passed-disposable-synthetic-parity-and-rollback"
        or ledger.get("rollback", {}).get("complete") is not True
    ):
        raise ValueError("Canonical Platform parity and complete-fleet rollback did not pass")
    rows = ledger.get("rows", {})
    if set(rows) != {"R" + str(index) for index in range(1, 12)}:
        raise ValueError("Canonical gate omitted a required R1–R11 row")
    for name, row in rows.items():
        proofs = row.get("requiredProofs", {})
        if (
            row.get("status") != "passed"
            or set(proofs) != {"persisted", "negative", "restart", "rollback"}
            or any(proof.get("passed") is not True or not proof.get("evidence") for proof in proofs.values())
        ):
            raise ValueError("Canonical gate did not complete every proof for " + name)
    for name, filename in REQUIRED_CHECKS.items():
        check = ledger.get("checks", {}).get(name, {})
        result = gate / filename
        if (
            not result.is_file()
            or check.get("total", 0) <= 0
            or check.get("passed") != check.get("total")
            or check.get("skipped") != 0
        ):
            raise ValueError("Missing, failed, skipped or unexecuted canonical lane: " + name)
        if hashlib.sha256(result.read_bytes()).hexdigest() != check.get("sha256"):
            raise ValueError("Canonical lane result changed: " + name)
    recovery = ET.parse(gate / REQUIRED_CHECKS["liveRecovery"])
    race = [test for test in recovery.iter("test")
            if test.get("type") == REGISTRY_CLASS and test.get("method") == REGISTRY_TEST]
    fixtures = ET.parse(gate / REQUIRED_CHECKS["liveRecoveryFixtures"])
    if (len(race) != 1 or race[0].get("result") != "Pass" or len(list(recovery.iter("test"))) != 1
            or ledger["checks"]["liveRecovery"]["total"] != 1
            or any(t.get("method") == REGISTRY_TEST for t in fixtures.iter("test"))):
        raise ValueError("The live Registry race must execute and pass exactly once")
    tenant = require_registry_evidence(gate / "persisted-states.jsonl", ledger["rollback"].get("evidenceSha256"))
    if not tenant or tenant != ledger.get("registryDeployment", {}).get("tenant"):
        raise ValueError("Registry evidence differs from the deployed tenant")
    require_registry_callbacks(gate, ledger, tenant)
    qualification = ledger.get("runtimeProducerQualification", {})
    producers = ledger.get("publishedProducers", {})
    if (
        qualification.get("matchesPublishedProducer") is not True
        or not producers
        or any(
            producer.get("source") != "https://api.nuget.org/v3/index.json"
            or producer.get("repositoryCommit") != qualification.get("repositoryCommit")
            for producer in producers.values()
        )
    ):
        raise ValueError("Canonical public producer qualification is missing")
    require_qualified_runtime(ledger, pinned_runtime_sha256)
    return ledger


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--works-root", type=Path, default=Path(__file__).resolve().parents[1])
    parser.add_argument(
        "--artifacts-path", type=Path, required=True, help="New directory; failed attempts remain preserved"
    )
    parser.add_argument(
        "--bootstrap-only",
        action="store_true",
        help="Validate isolated inputs and canonical CLI only; never qualifies parity",
    )
    parser.add_argument(
        "--runtime-sdk-root", type=Path,
        help="Exact SDK filesystem export; canonical public-producer qualification remains mandatory",
    )
    args = parser.parse_args()
    artifacts = args.artifacts_path.resolve()
    # Check the shell entry point’s scripts/.. path component by component before resolving
    # the parent traversal so a linked directory cannot disappear during normalization.
    supplied = args.works_root.absolute()
    if not args.bootstrap_only and any(part.is_symlink() for part in (supplied, *supplied.parents)):
        raise ValueError("Registry requires a clean physical Works coordinator")
    works = supplied.resolve()
    environment, record, snapshot = bootstrap(works, artifacts, args.runtime_sdk_root, registry=not args.bootstrap_only)
    platform = Path(record["platformRoot"])
    arguments = ["--help"] if args.bootstrap_only else [
        "--profile", "ci",
        "--works-root", str(works),
        "--runtime-sdk-root", record["sdkRoot"],
        "--platform-source-binding", record["platformSourceBinding"],
        "--artifacts-path", str(artifacts / "gate"),
    ]
    run_canonical_gate(platform, arguments, environment)
    if args.bootstrap_only:
        print("Bootstrap validated; parity remains incomplete.")
        return
    runtime_digest = toolchain_runtime_sha256(platform, environment.get("HexalithBuildsRoot"))
    ledger = require_complete_gate(artifacts, runtime_digest)
    if snapshot.origin_files(Path(record["platformOrigin"])) != record["platformSourceFiles"]:
        raise ValueError("Canonical Platform inputs changed after bootstrap")
    require_unchanged_coordinators(record["coordinatorSha256"])
    deployed = record["registryOwner"]
    if (ledger["registryDeployment"].get("owner") != deployed
            or snapshot.verify(Path(record["platformSourceBinding"]), platform)["registryOwner"] != deployed
            or git(works, "rev-parse", "HEAD").decode().strip() != record["coordinatorCommit"]
            or registry_revision(works, platform) != record["registryOwner"]["commit"]):
        raise ValueError("Registry inputs changed during parity")
    record["status"] = "passed-disposable-synthetic-parity-and-rollback"
    (artifacts / "bootstrap.json").write_text(json.dumps(record, indent=2) + "\n")


if __name__ == "__main__":
    main()

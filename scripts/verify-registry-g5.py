#!/usr/bin/env python3
"""Offline, two-binary Works Registry rehearsal. Never starts a host or grants writer clearance."""

import argparse
import base64
import hashlib
import json
import os
import re
import shutil
import subprocess
import sys
import tempfile
import xml.etree.ElementTree as ET
import zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
OLD = "7e7d622e746625ea7df54068b8acf1de0dd7a47a"
OLD_TREE = "c41b46eacf559ff591ef993316c224c1c6badb29"
BASE = "56ec483194a6efc7481c750fb8d1a88c7e24e5c7"
BASE_TREE = "c62691883b626344174f9bec94fe8536ea1ff193"
RECORDED = "3dd0b2970434a6a6735e341c42f008a3eb5db688"
REHEARSAL = "bfa7787108f7abf82c518681b70740e893147e99"
DIRECT = {
    "Builds": ("7077a301e6156e21f0f5fdf74d9cc3c6e8a2ac73", "f7aeeefe1017a02739c63aa3018425bc968d92b3"),
    "Platform": ("a186d5105f6035b52fed9cfbd3374525a5eb902e", "a1da72c89d1998e9901342940656e4648da78b2e"),
    "Parties": ("fbc5c0c231b844b1336c9ce89f08afccdd01fa59", "c2cde41b0a0c56b5f03e492b3e378c5665238256"),
}
TESTS = Path("tests/Hexalith.Works.IntegrationTests")
SCHEMA = TESTS / "SchemaEvolution"
SHAPES = ["CreateWorkItem", "SpawnChild", "WorkItemCreated", "ChildSpawned"]
COMMANDS = ["AdmitChild", "RequestChild", "ReserveWorkTreeEdge", "AuthorizeChildCreation", "AttachWorkTreeEdge"]
EVENTS = ["ChildAdmitted", "ChildRequested", "EdgeReserved", "ChildCreateAuthorized", "EdgeAttached", "EdgeRefused"]
FENCES = ["ReservationId", "FencingToken", "Admission", "Digest", "ResolvedUnit", "SuspendParentUntilChildCompletes"]
LEGS = [
    "AdmitChild", "ReserveWorkTreeEdge", "AuthorizeChildCreation", "CreateWorkItem", "AttachWorkTreeEdge", "SpawnChild",
]
MISSING = "MissingEvidenceIsNeverAuthorization"
OCCURRENCE = "VerifiedProcessesBindEveryLegToItsCommittedOccurrence"
POLICY = "Hexalith.Works.UnitTests.RegistryUiCommandPolicyTests"
GOLDEN = "Hexalith.Works.IntegrationTests.SchemaEvolution.WorkTreeGoldenTests"
REFUSAL = "Hexalith.Works.IntegrationTests.WorksAppHostSmokeHarnessTests"
SUITES = {
    POLICY: {
        "ChecksAddressBeforePayload": 7, "AllowsOnlyPublicShapesOnTheirExactTargets": 1,
        "RejectsAmbiguousOrUnknownMembers": 4, "StartsBindFreshMessagesToOneSubject": 1,
        "OnlyFourRoundTrippedIntentsReachDispatch": 2,
    },
    GOLDEN: {
        "RegistryReaderAcceptsAdditiveMetadataButRejectsUnknownState": 1,
        "OrdinaryDispatchCannotAcceptAnEmbeddedProofAndPrivilegedDispatchRequiresOne": 1,
        "FencedBytesRoundTripAndMatchTheOriginalRequest": 1,
        "OnlyCurrentCreatingEvidenceMatchesTheSixFieldCommand": 1,
        MISSING: 6, "TamperingCannotEnterEitherTheFoldOrTheDeliveryReader": 1, OCCURRENCE: 6,
        "FencedCorpusHasExactlyFourSourceAndCopiedFixtures": 1,
        "CallerCasesExerciseEveryDeclaredAdapter": 2,
        "OrdinarySequenceAndSeparateTrustedReplayAttachOnlyTheRequestedChild": 2,
    },
    REFUSAL: {
        "RegistryPrerequisiteRefusesBeforePreparingResources": 1,
        "RegistryCallsNeverFallBackToFixtureSigning": 1,
        "RegistryCallerCannotUseTheFixtureIssuer": 2,
    },
}


# xUnit XML escapes the display name a second time. Keep every argument, including
# trailing whitespace and the entire occurrence identity, distinct in the comparison.
STARTS = [{"start": 1}, {"start": 2}]
OCCURRENCES = [
    ("registry", 1, "work-001", "wrk-THCZ5XFV7ZYVYRYNN84WAZNZV44SG51T98PWB8E0GZNWCYMM7QTG"),
    ("work-001", 2, "registry", "wrk-7TMYTASN38A48NVK6AZVJ78ZFP623NVJZ9WGDK3KH647SC1T7PE0"),
    ("registry", 2, "registry", "wrk-FVPJZ0G6GMCMG6C1CBEFV240J22JS650NJM9P3N5Q0099SQRRJYG"),
    ("registry", 3, "child-001", "wrk-TY1EE02Z4DYP1SN03VEPTFERC02GFBKF2CPKYE57TCG48P4XJDC0"),
    ("child-001", 1, "registry", "wrk-TV8JSAN81QPET1GR5WHRN641DPTSS709ZQH2GJ6V52AM2VPH5RNG"),
    ("registry", 4, "work-001", "wrk-N1S8J8678M5Z45EVBKS8Y9XZDKCBAW93YCXRYTMA7CQPD5TQNCR0"),
]
THEORIES = {
    "ChecksAddressBeforePayload": [
        {"domain": domain, "aggregate": target, "type": command, "allowed": allowed}
        for domain, target, command, allowed in [
            ("work", "root", "CreateWorkItem", True), ("work-tree", "registry", "RequestChild", True),
            ("work-tree", "other", "RequestChild", False), ("work", "root", "RequestChild", False),
            ("work", "root", "SpawnChild", False), ("work", "invalid:target", "ClaimWorkItem", False),
            ("work", "root\n", "AssignWorkItem", False),
        ]
    ],
    "RejectsAmbiguousOrUnknownMembers": [
        {"extra": value} for value in ['"Parent":null', '"parent":null', '"$type":"other"', '"Authorization":{}']
    ],
    "OnlyFourRoundTrippedIntentsReachDispatch": STARTS,
    "CallerCasesExerciseEveryDeclaredAdapter": STARTS,
    "OrdinarySequenceAndSeparateTrustedReplayAttachOnlyTheRequestedChild": STARTS,
    "RegistryCallerCannotUseTheFixtureIssuer": [{"tenant": value}
                                              for value in ["sdk415-tree-selected", " SDK415-TREE-selected "]],
    MISSING: [{"field": field} for field in FENCES],
    OCCURRENCE: [
        {"source": source, "position": position, "target": target, "command": command, "messageId": message}
        for command, (source, position, target, message) in zip(LEGS, OCCURRENCES, strict=True)
    ],
}


def display_name(suite, method, arguments):
    name = f"{suite}.{method}"
    if arguments:
        values = [f"{key}: {json.dumps(value) if isinstance(value, str) else value}"
                  for key, value in arguments.items()]
        name += "(" + ", ".join(values) + ")"
    return json.dumps(name)[1:-1]


class Refused(Exception):
    """Only fixed check identifiers may leave the job."""


def require(ok, check):
    if not ok:
        raise Refused(check)


def run(cwd, args, check, env=None, *, stages=()):
    environ = {k: os.environ[k] for k in ("PATH", "HOME", "TMPDIR", "TMP", "TEMP", "DOTNET_ROOT", "NUGET_PACKAGES")
               if k in os.environ}
    environ.update(GIT_OPTIONAL_LOCKS="0", GIT_NO_REPLACE_OBJECTS="1", GIT_NO_LAZY_FETCH="1",
                   DOTNET_NOLOGO="1", DOTNET_CLI_TELEMETRY_OPTOUT="1", DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE="true",
                   MSBUILDDISABLENODEREUSE="1", UseSharedCompilation="false", **(env or {}))
    try:
        result = subprocess.run(args, cwd=cwd, env=environ, capture_output=True, check=False)
    except OSError as error:
        raise Refused(check) from error
    output = result.stdout.decode(errors="replace").strip()
    if stages:
        # Never forward a child's output, exception text or an unrecognized check name.
        lines = output.splitlines()
        if result.returncode and lines and lines[-1] in stages:
            raise Refused(check + "." + lines[-1])
        require(lines == stages, check + ".inventory")
    require(result.returncode == 0, check)
    return output


def git(root, *args):
    return run(root, ["git", "-c", "submodule.recurse=false", *args], "source.git")


def revision(root, ref):
    return git(root, "rev-parse", "--verify", ref)


def clean(root, expected):
    require(re.fullmatch("[0-9a-f]{40}", expected) and revision(root, "HEAD") == expected, "source.revision")
    require(Path(git(root, "rev-parse", "--show-toplevel")).resolve() == root.resolve(), "source.root")
    require(not git(root, "status", "--porcelain", "--untracked-files=all", "--ignore-submodules=none")
            and not re.search(r"^[a-zS] ", git(root, "ls-files", "-v"), re.M), "source.dirty")
    return revision(root, "HEAD^{tree}")


def direct(root, owner):
    return root / "references" / ("Hexalith." + owner)


def sources(root, candidate):
    require(re.fullmatch("[0-9a-f]{40}", candidate), "source.revision")
    require(revision(root, OLD + "^{tree}") == OLD_TREE, "source.tree.historical")
    require(revision(root, BASE + "^{tree}") == BASE_TREE, "source.tree.baseline")
    frozen(root)
    tree = clean(root, candidate)
    git(root, "merge-base", "--is-ancestor", BASE, candidate)
    for owner, (commit, expected) in DIRECT.items():
        require(revision(root, "HEAD:references/Hexalith." + owner) == commit
                and clean(direct(root, owner), commit) == expected, "source." + owner)
    builds = direct(root, "Builds")
    require(revision(root, OLD + ":references/Hexalith.Builds") == RECORDED, "historical.gitlink")
    for commit, expected, version in [
        (RECORDED, "4a942aafc541e02b91dc706153abdb5e01cafdb9", "7.1.0"),
        (REHEARSAL, "e8b13cd1bd5322f0e419ee5601507f0be63f45e5", "7.0.1"),
        (*DIRECT["Builds"], "7.5.1"),
    ]:
        require(revision(builds, commit + "^{tree}") == expected, "builds.tree")
        catalog = ET.fromstring(git(builds, "show", commit + ":Props/Directory.Packages.props"))
        require([v.text for v in catalog.findall("./PropertyGroup/HexalithEventStoreVersion")] == [version],
                "builds.catalog")
    return tree


def frozen(root):
    folders = [str(SCHEMA / name) for name in
               ["CommandGolden", "EventPersisterGolden", "Golden", "DiscriminatorGolden", "WorkTreeGolden"]]
    # Only paths from the pinned baseline may enter a diagnostic. Check committed and local drift.
    changed = git(root, "diff", "--no-renames", "--name-only", "-z", BASE, "--", *folders)
    if changed:
        known = git(root, "ls-tree", "-r", "--name-only", "-z", BASE, "--", *folders)
        changed_known = set(known.split("\0")).intersection(changed.split("\0")) - {""}
        if changed_known:
            path = Path(min(changed_known))
            raise Refused("frozen." + path.parent.name + "." + path.name)
        raise Refused("frozen.inventory")


def clone(source, target, commit):
    git(source, "clone", "--shared", "--no-checkout", "--quiet", "--", str(source), str(target))
    git(target, "checkout", "--detach", "--quiet", commit)
    clean(target, commit)


def prepare(root, job, candidate):
    old, new = job / "historical", job / "successor"
    clone(root, old, OLD)
    clone(root, new, candidate)
    for name, (commit, _) in DIRECT.items():
        clone(direct(root, name), direct(new, name), commit)
    # Only the historical rehearsal uses a different Builds export. Do not edit the recorded gitlink.
    clone(direct(root, "Builds"), direct(old, "Builds"), REHEARSAL)
    return old, new


def tool_root(root, job):
    lock = json.loads((direct(root, "Platform") / "eng/builds-tool.lock.json").read_bytes())["packages"]
    require(len(lock) == 1, "platform.tool-lock")
    package = lock[0]
    name, version = package["id"].lower(), package["version"]
    cache = Path(os.environ.get("NUGET_PACKAGES", Path.home() / ".nuget/packages"))
    archive = cache / name / version / f"{name}.{version}.nupkg"
    require(archive.is_file(), "platform.tool-lock")
    with archive.open("rb") as stream:
        digest = hashlib.file_digest(stream, "sha512").digest()
        require(base64.b64encode(digest).decode() == package["contentHash"], "platform.tool-lock")
        with zipfile.ZipFile(stream) as source:
            source.extractall(job / "tool")
    result = job / "tool/tools/net11.0/any"
    require((result / "Hexalith.Builds.Tooling.dll").is_file(), "platform.tool")
    return result


def build(root, project, artifacts, tool, *extra):
    env = {"HexalithBuildsRoot": str(direct(root, "Builds")), "RestoreSources": str(artifacts.parent / "feed")}
    if tool:
        env["HexalithBuildsPublishedToolRoot"] = str(tool)
    run(root, ["dotnet", "build", project, "-c", "Release", "-m:1", "--artifacts-path", artifacts, *extra],
        "build." + root.name + "." + project.stem, env)


def probe(job, root, new):
    source = new / "scripts/registry-g5"
    probe_dir = job / ("probe-" + root.name)
    probe_dir.mkdir()
    project = probe_dir / "Probe.csproj"
    shutil.copyfile(source / "Probe.csproj.in", project)
    shutil.copyfile(source / "Probe.cs", probe_dir / "Probe.cs")
    artifacts = job / ("build-" + root.name)
    build(root, project, artifacts, None, f"-p:Owner={root}", f"-p:Successor={str(root == new).lower()}")
    return artifacts / "bin/Probe/release/Hexalith.Works.IntegrationTests.dll"


def compare(job, old, new):
    probes = {root: probe(job, root, new) for root in (old, new)}
    for mode in ("write", "read"):
        for root, other in ((old, new), (new, old)):
            exchange = job / ("bytes-" + (root if mode == "write" else other).name)
            if mode == "write":
                exchange.mkdir()
            check = root.name + "." + mode
            stages = ["assembly"] * 6 + ["catalog", "discriminator", "events", "commands", *SHAPES, "complete"]
            run(root, ["dotnet", probes[root], mode, revision(root, "HEAD"), new / SCHEMA, exchange], check,
                stages=stages)
            require(sorted(f.name for f in exchange.iterdir()) == sorted([*SHAPES, "shared.json"]), check + ".vectors")


def inventory(suite, document):
    expected = SUITES[suite]
    require(len(document.findall("assembly")) == 1, "tests.assembly")
    assembly = document.find("assembly")
    rows = document.findall(".//test")
    for method, count in expected.items():
        vectors = THEORIES.get(method, [{}])
        require(len(vectors) == count, "tests." + method)
        for args in vectors:
            name = display_name(suite, method, args)
            found = [t for t in rows if t.get("name") == name and t.get("method") == method and t.get("type") == suite]
            # Derive refusal IDs solely from our allowlist, never from test names, errors or payloads.
            vector = args.get("field") or args.get("command")
            check = "vector." + vector if vector else "tests." + method
            require(len(found) == 1 and found[0].get("result") == "Pass", check)
    require(all(assembly.get(key) == "0" for key in ["errors", "failed", "skipped", "not-run"])
            and assembly.get("passed") == assembly.get("total") == str(sum(expected.values()))
            and len(rows) == sum(expected.values()), "tests.count")


def suites(job, root):
    artifacts = job / "tests"
    tool = tool_root(root, job)
    for suite in SUITES:
        name = "Hexalith.Works." + ("UnitTests" if suite == POLICY else "IntegrationTests")
        project = Path("tests") / name / (name + ".csproj")
        if suite != REFUSAL:
            build(root, project, artifacts, tool)
        xml = job / (suite + ".xml")
        selected = (["-class", suite] if suite != REFUSAL else
                    [part for method in SUITES[suite] for part in ("-method", suite + "." + method)])
        try:
            run(root, ["dotnet", artifacts / "bin" / name / "release" / (name + ".dll"), *selected,
                       "-printMaxStringLength", "128", "-result-xml", xml],
                "tests." + suite.rsplit(".", 1)[1], {"WORKS_GOLDEN_SOURCE_ROOT": str(root)})
        finally:
            if xml.is_file():
                inventory(suite, ET.parse(xml))
        require(xml.is_file(), "tests.xml")


def verify(candidate):
    tree = sources(ROOT, candidate)
    require(run(ROOT, ["dotnet", "--version"], "sdk") == "11.0.100", "sdk.version")
    with tempfile.TemporaryDirectory(dir=os.environ["TMPDIR"]) as temporary:
        job = Path(temporary)
        (job / "feed").mkdir()
        old, new = prepare(ROOT, job, candidate)
        compare(job, old, new)
        suites(job, new)
        require(sources(ROOT, candidate) == tree, "source.changed")
    return {
        "result": "offline-pass", "candidate": candidate, "tree": tree,
        "baseline": BASE, "baselineTree": BASE_TREE, "directSources": DIRECT,
        "historical": OLD, "historicalTree": OLD_TREE, "historicalGitlink": RECORDED,
        "gitlinkEventStore": "7.1.0", "rehearsalBuilds": REHEARSAL, "loadedEventStore": ["7.0.1", "7.5.1"],
        "historicalToSuccessor": {"exactBytesNoAuthorization": SHAPES, "registryEdge": False},
        "successorToHistorical": {"authorizationDropped": SHAPES, "missingCommands": COMMANDS, "missingEvents": EVENTS},
        "catalogs": [15, 20], "sharedIntents": 15, "newPublicIntent": "RequestChild",
        "newlyInternal": [leg for leg in LEGS if leg != "CreateWorkItem"],
        "validators": ["declarations", "operations", "descriptors", "adapters", "recovery"],
        "corpora": ["CommandGolden", "EventPersisterGolden", "Golden", "DiscriminatorGolden", "WorkTreeGolden"],
        "missingFenceRefusals": FENCES, "occurrences": LEGS, "protectedIngress": LEGS,
        "passed": {key: sum(value.values()) for key, value in SUITES.items()}, "skipped": 0,
        "oldReaders": "excluded",
    }


def main(argv):
    report = {"result": "refused", "writerClearance": "withheld", "historical": OLD}
    output = None
    try:
        parser = argparse.ArgumentParser(allow_abbrev=False, exit_on_error=False)
        parser.add_argument("--offline", action="store_true", required=True)
        parser.add_argument("--candidate", required=True)
        parser.add_argument("--output", required=True, type=Path)
        options = parser.parse_args(argv)
        options.output.mkdir(mode=0o700)
        output = options.output / "report.json"
        if re.fullmatch("[0-9a-f]{40}", options.candidate):
            report["candidate"] = options.candidate
        report.update(verify(options.candidate))
    except Refused as error:
        report["check"] = str(error)
    except Exception:
        report["check"] = "inputs.or.execution"
    try:
        if output:
            output.write_text(json.dumps(report, indent=2) + "\n")
    except OSError:
        report = {"result": "refused", "check": "output", "writerClearance": "withheld"}
    print(json.dumps(report))
    return int(report["result"] != "offline-pass")


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))

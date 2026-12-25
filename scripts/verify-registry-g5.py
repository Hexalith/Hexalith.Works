#!/usr/bin/env python3
"""Offline, two-binary Works Registry rehearsal. Never starts a host or grants writer clearance."""

import argparse
import base64
import hashlib
import io
import json
import os
import re
import shutil
import subprocess
import sys
import tempfile
import time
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
    "Platform": ("068262f9be09673440c01917004329a2f98aab35", "9000d77c9cc712dd3e23a27b92bba3252b0ad0fa"),
    "Parties": ("ad643f2fc5cba8a2d2f2ac075cbed8854f0c24fa", "8730a5d07757555af28e2535c5754008d71f289a"),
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
MARKERS = [
    "assembly", "assembly", "assembly", "assembly", "assembly", "assembly",
    "client", "catalog", "discriminator", "events", "commands", "exchange", *SHAPES, "complete",
]
VECTORS = ["catalog", *SHAPES]
AUDIT = "https://127.0.0.1:0/"
PAGES = ("base", "update")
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


def probe_identifier(line):
    if line in MARKERS:
        return line
    phase, _, name = line.partition(".")
    if phase in ("catalog", "commands", "events", "discriminator", "exchange") and name:
        # Never use the candidate's mutable declarations to generate public diagnostics.
        known = {"get-work-item", "whats-next", "works-runtime-v3"}
        for corpus in ("Works", "WorkTree"):
            data = git(ROOT, "show", f"{BASE}:{SCHEMA}/DiscriminatorGolden/{corpus}.v1.txt")
            known.update(row.partition("|")[2] for row in data.splitlines())
        if name in known:
            return phase + "." + name
    return "inventory"


def run(cwd, args, check, env=None, *, probe_run=False):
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
    if probe_run:
        steps = output.splitlines()
        if result.returncode or steps != MARKERS:
            raise Refused(check + "." + probe_identifier(steps[-1] if steps else ""))
    require(result.returncode == 0, check)
    return output


def git(root, *args):
    return run(root, ["git", "-c", "submodule.recurse=false", *args], "source.git")


def revision(root, ref):
    return git(root, "rev-parse", "--verify", ref)


def clean(root, expected, *, historical=False):
    require(re.fullmatch("[0-9a-f]{40}", expected) and revision(root, "HEAD") == expected, "source.revision")
    require(Path(git(root, "rev-parse", "--show-toplevel")).resolve() == root.resolve(), "source.root")
    scope = []
    if historical:
        # Only the historical Builds worktree may differ. The original index must still match.
        require(revision(root, ":references/Hexalith.Builds") == RECORDED, "historical.gitlink")
        clean(direct(root, "Builds"), REHEARSAL)
        scope = ["--", ".", ":(exclude)references/Hexalith.Builds"]
    require(not git(root, "status", "--porcelain", "--untracked-files=all", "--ignore-submodules=none", *scope)
            and not re.search(r"^[a-zS] ", git(root, "ls-files", "-v"), re.M), "source.dirty")
    return revision(root, "HEAD^{tree}")


def direct(root, owner):
    return root / "references" / ("Hexalith." + owner)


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


def sources(root, candidate):
    require(re.fullmatch("[0-9a-f]{40}", candidate), "source.revision")
    require(revision(root, OLD + "^{tree}") == OLD_TREE and revision(root, BASE + "^{tree}") == BASE_TREE,
            "source.tree")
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


def recheck(old, new, candidate, tree):
    require(clean(old, OLD, historical=True) == OLD_TREE, "historical.tree")
    require(sources(new, candidate) == tree and sources(ROOT, candidate) == tree, "source.changed")


def tool_root(root, job):
    lock = json.loads((direct(root, "Platform") / "eng/builds-tool.lock.json").read_bytes())["packages"]
    require(len(lock) == 1, "platform.tool-lock")
    package = lock[0]
    name, version = package["id"].lower(), package["version"]
    cache = Path(os.environ.get("NUGET_PACKAGES", Path.home() / ".nuget/packages"))
    archive = cache / name / version / f"{name}.{version}.nupkg"
    require(archive.is_file(), "platform.tool-lock")
    data = archive.read_bytes()
    require(base64.b64encode(hashlib.sha512(data).digest()).decode() == package["contentHash"],
            "platform.tool-lock")
    with zipfile.ZipFile(io.BytesIO(data)) as source:
        source.extractall(job / "tool")
    result = job / "tool/tools/net11.0/any"
    require((result / "Hexalith.Builds.Tooling.dll").is_file(), "platform.tool")
    return result


def cache_key(url):
    # SDK 11 NuGet.Protocol.CachingUtility.ComputeHash on Linux.
    return hashlib.sha256(url.encode()).hexdigest()[:40] + "$" + url[-32:].replace("/", "_").replace("__", "_")


def offline_restore(job):
    # NuGet only supports V3 HTTP audit sources. Use the actual cached pages with
    # inert, local cache keys. No listener or upstream URL is needed by restore.
    packages = Path(os.environ.get("NUGET_PACKAGES", Path.home() / ".nuget/packages"))
    cache = Path(os.environ.get("NUGET_HTTP_CACHE_PATH", Path.home() / ".local/share/NuGet/http-cache"))
    source = cache / cache_key("https://api.nuget.org/v3/index.json")
    feed, home, http = job / "feed", job / "home", job / "audit"
    local = http / cache_key(AUDIT + "index.json")
    for folder in (feed, home, local):
        folder.mkdir(parents=True, exist_ok=True)
    # Avoid the SDK's independent first-use metadata download. Keep its original
    # 24-hour refresh boundary and the cached advisories for the required SDK.
    sdk = Path(os.environ.get("DOTNET_CLI_HOME", Path.home())) / ".dotnet/sdk-vulnerability-cache"
    sdk_copy = home / ".dotnet/sdk-vulnerability-cache"
    sdk_copy.mkdir(parents=True, exist_ok=True)
    try:
        summary = "sdk-status-11.0.100.json"
        require(0 <= time.time() - (sdk / ".sentinel").stat().st_mtime < 24 * 3600, "offline.sdk-audit")
        require(isinstance(json.loads((sdk / summary).read_bytes()).get("Cves"), list), "offline.sdk-audit")
        for item in (".sentinel", summary):
            shutil.copy2(sdk / item, sdk_copy / item)
        entries = json.loads((source / "vuln_index.dat").read_bytes())
        require([entry["@name"] for entry in entries] == list(PAGES), "offline.audit")
        for entry in entries:
            name = entry["@name"]
            require(entry["@id"].startswith("https://api.nuget.org/v3-vulnerabilities/"), "offline.audit")
            entry["@id"] = AUDIT + name
            page = f"vuln_data_{name}.dat"
            data = (source / page).read_bytes()
            advisories = json.loads(data)
            require(isinstance(advisories, dict) and (advisories or name == "update"), "offline.audit")
            (local / page).write_bytes(data)
        (local / "vuln_index.dat").write_text(json.dumps(entries))
        (local / "service_index.dat").write_text(json.dumps({
            "version": "3.0.0", "resources": [{"@type": "VulnerabilityInfo/6.7.0", "@id": AUDIT + "vulnerabilities"}],
        }))
    except (OSError, KeyError, ValueError, TypeError, AttributeError) as error:
        raise Refused("offline.audit") from error
    require(packages.is_absolute() and packages.is_dir(), "offline.packages")
    config = job / "NuGet.Config"
    document = ET.Element("configuration")
    for section, value in (("packageSources", str(feed)), ("auditSources", AUDIT + "index.json")):
        sources = ET.SubElement(document, section)
        ET.SubElement(sources, "clear")
        ET.SubElement(sources, "add", key="offline", value=value)
    ET.ElementTree(document).write(config, encoding="utf-8")
    env = {"HOME": str(home), "DOTNET_CLI_HOME": str(home), "NUGET_PACKAGES": str(packages),
           "DOTNET_GENERATE_ASPNET_CERTIFICATE": "false",
           "NUGET_HTTP_CACHE_PATH": str(http), "NUGET_ENHANCED_MAX_NETWORK_TRY_COUNT": "1"}
    args = [f"-p:RestoreConfigFile={config}", f"-p:RestoreSources={feed}", "-p:RestoreAdditionalProjectSources=",
            "-p:NuGetAudit=true", "-p:NuGetAuditMode=all", "-p:RestoreIgnoreFailedSources=false"]
    return env, args


def build(root, project, artifacts, tool, *extra):
    env, restore = offline_restore(artifacts.parent)
    env["HexalithBuildsRoot"] = str(direct(root, "Builds"))
    if tool:
        env["HexalithBuildsPublishedToolRoot"] = str(tool)
    args = ["dotnet", "build", project, "-c", "Release", "-m:1", "-v:normal",
            "--artifacts-path", artifacts, *restore, *extra]
    output = run(root, args, "build." + root.name + "." + project.stem, env)
    require(all("CACHE " + AUDIT + page in output for page in ("vulnerabilities", *PAGES))
            and not re.search(r"NU190[05]", output), "offline.audit")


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


def vectors(exchange, check):
    for name in VECTORS:
        path = exchange / name
        require(path.is_file() and not path.is_symlink() and path.stat().st_size, check + "." + name)
    require(len(list(exchange.iterdir())) == len(VECTORS), check + ".vectors")


def compare(job, old, new):
    probes = {root: probe(job, root, new) for root in (old, new)}
    reads = set()
    for mode in ("write", "read"):
        for root, other in ((old, new), (new, old)):
            exchange = job / ("bytes-" + (root if mode == "write" else other).name)
            check = root.name + "." + mode
            if mode == "write":
                exchange.mkdir()
            else:
                vectors(exchange, check)
            output = run(root, ["dotnet", probes[root], mode, revision(root, "HEAD"), new / SCHEMA, exchange],
                         check, probe_run=True)
            require(output and output.splitlines() == MARKERS, check + ".inventory")
            vectors(exchange, check)
            if mode == "read":
                reads.add((other.name, root.name))
    return reads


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
            if xml.exists():
                inventory(suite, ET.parse(xml))
        require(xml.exists(), "tests.xml")


def verify(candidate):
    tree = sources(ROOT, candidate)
    with tempfile.TemporaryDirectory(dir=os.environ["TMPDIR"]) as temporary:
        job = Path(temporary)
        env, _ = offline_restore(job)
        require(run(ROOT, ["dotnet", "--version"], "sdk", env) == "11.0.100", "sdk.version")
        old, new = prepare(ROOT, job, candidate)
        reads = compare(job, old, new)
        for writer, reader in (("historical", "successor"), ("successor", "historical")):
            require(reads and (writer, reader) in reads, reader + ".read.missing")
        suites(job, new)
        recheck(old, new, candidate, tree)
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
        "oldReaders": "incompatible", "oldReaderExclusion": "required",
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

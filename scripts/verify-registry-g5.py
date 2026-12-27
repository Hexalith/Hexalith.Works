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
REVIEWED = "dd9e418155152473615bfa30c990529276ba56f0"
REVIEWED_TREE = "5b26cffe51ce5cbe212add033bb6662989817dec"
REVIEWED_BUILDS = ("27a6f6b1123fdc961388b149a0145ffa406a9f97", "044ea0ad7a65c57e99a31ce99e988c9dbfda15ab")
VERSION = "8.0.0"
SERIALIZER_PRODUCER = "1aec95842214d0e165ae403033305478de10c336"
SERIALIZER = {"Hexalith.PolymorphicSerializations": "6e4d4b5cf7796dd7b066ed358bc5e3d9c3fdc3210cf69f82b2cfb9f7e6b6d9d3"}
HISTORICAL_GITLINK_TREE = "4a942aafc541e02b91dc706153abdb5e01cafdb9"
REHEARSAL_TREE = "e8b13cd1bd5322f0e419ee5601507f0be63f45e5"
DIRECT_OWNERS = ("Builds", "Platform", "Parties")
REVIEWED_INPUTS = {
    "Builds": REVIEWED_BUILDS,
    "Platform": ("5c9e5cabe0d923a0bc2187c0567e0effe203d9d7", "7f274e660b917a3cb43f28dd28ce7331ae7c3689"),
    "Parties": ("48760d1d822e7b7d8fc817e9addb87adb7eea314", "f1d5c384614d829948aa5c563776f50f453ef36c"),
}
TESTS = Path("tests/Hexalith.Works.IntegrationTests")
COMPOSITION = "Hexalith.Platform.Composition"
SDK = "11.0.100"
REVIEWED_TOOL = {
    "id": "Hexalith.Builds.Module.Cli", "version": "6.22.0",
    "contentHash": "61HPvGkHPELkeUR4e2/rFh81moOn6WJcu3Vlvouiv28n0rwxhY4ktuhLMXE3iQfyLBlWih8enCrpdml5ZIh4/Q==",
}
# Independent measurements from lib/net11.0 in the published EventStore nupkgs.
SDK_RELEASES = {
    "7.0.1": ("d05f325e690e2a597da658d3c2d6955ee2e1b131", {
        "Contracts": "1949d88649be9692123fa5fcc7b1c114e039f81783d858f53d2d0cb4e9834957",
        "DomainService": "41fbebf087d001ed1d3f2f06f027344f5389a7afdc956c8de1b98d0d43d48746",
        "ServiceDefaults": "f5a3bf1b4f9e79d83baca3c3f6dc8b8e693a567b0881e763a2bfd0c1b8c27baa",
        "Client": "12c70c64f20f7c98abf2b64a0bcc3f18d1048208a554d2d86ad63873a0bcfeac",
    }),
    VERSION: ("2ecaf16cdea445be8310d0a1666528f8ddfd50a5", {
        "Contracts": "b3c5ca7785d57a0051fd42d9997bb02d35134bab21c775c8e62cfba3130b3792",
        "DomainService": "2f790e9bb07d0d742411cb43c425341f4bbaacdf6d17f791ef4104bf013a0e0f",
        "ServiceDefaults": "49db07ec0928694f080e3901158e5f6a080372639eaaa60655fbfff3b5d3a958",
        "Client": "609aa35b8e323b758eb59b2929fdaf647d971ac08e86f34f286e83aaede9bde0",
    }),
    "7.4.0": ("713f7c77071133f39b4246d3fc15b7ec63d9880f", {
        "Contracts": "9464a8c0731686c0245b6c22fd5c00a22d0ada02c6a6d0f180a1af09ed6aca18",
        "DomainService": "95658e4b44e7b4aaa71dde36d93aeb426d52d4ade495e7956b884fe83d474a0a",
        "ServiceDefaults": "2503f6ab07484f2b05d6ddef4af1ec3cac462e13feb78012abeed474b7164056",
        "Client": "4a60afaf1384407eaab664ad432afd744f22c3b8052d6bbf15f138e4b636f1b4",
    }),
}
YAML_HASHES = {
    "18.1.1": "K/mJp2XLo+4WXQqCIQmY1wBg5rUOq/sNcVUqF5jukMswYKVVzOPMVMDTBfTCOvyLIk9CXSVemJBaIMu2aDHQIg==",
    "18.1.2": "tICOyA2dfHxfaz1zYUQuos988sMUk/EMjmZ+BR97Y0I6vdjwSdAsIiZM5ev8abxYc+8Sbej1mYCYT2J3sjJ98w==",
}
PINNED_REFUSAL = "audit.IntegrationTests.YamlDotNet.18.1.1.NU1903"
ADVISORY = "https://github.com/advisories/GHSA-r5w3-c3gf-w53h"
REVIEWED_GRAPHS = {
    TESTS.name: "dce26142ba9b62bfd1e3c9adb495634702688e0bc3f5ab1ca80dc337f21703e5",
    COMPOSITION: "6f7a7823879cbb174aa59e7104bd4b122a7322976d95c989727373813a2a39ad",
}
TEST_BINARIES = {
    "Hexalith.EventStore.Admin.Abstractions": "b089e0aabb8f3874abdbc197c9c74612abe1bc132978c39398e942183f742584",
    "Hexalith.EventStore.Aspire": "6439c8e071d9a2dd7e723585c1af1770df1e4b0736d628a5595b737accb0b229",
    "Hexalith.EventStore.Gateway": "39be0bd56d4e2ae286c948bcc4b1ecd69408fe242de57a30e140583779c1ac08",
    "Hexalith.EventStore.Server": "de5e5c0cf0dca0d8551eeef69ceb3d46c2c3e21b40ac206d7e08feed43084b05",
    "Hexalith.EventStore.Testing": "75107578be09d2721258294a55d3be16de865546cccb13ab860eb1dfef678196",
    "YamlDotNet": "e8540564580cf8cf319dcfe6273a871e27a1a829067180a2495b9688d5863c18",
}
SCHEMA = TESTS / "SchemaEvolution"
SHAPES = ["CreateWorkItem", "SpawnChild", "WorkItemCreated", "ChildSpawned"]
COMMANDS = ["AdmitChild", "RequestChild", "ReserveWorkTreeEdge", "AuthorizeChildCreation",
            "AttachWorkTreeEdge", "RecordChildConflict"]
EVENTS = ["ChildAdmitted", "ChildRequested", "EdgeReserved", "ChildCreateAuthorized",
          "EdgeAttached", "EdgeRefused", "ChildRequestConflicted"]
FENCES = ["ReservationId", "FencingToken", "Admission", "Digest", "ResolvedUnit", "SuspendParentUntilChildCompletes"]
LEGS = ["AdmitChild", "ReserveWorkTreeEdge", "AuthorizeChildCreation",
        "CreateWorkItem", "AttachWorkTreeEdge", "SpawnChild", "RecordChildConflict"]
MARKERS = ["assembly"] * 7 + ["client", "catalog", "discriminator", "events", "commands", "exchange", *SHAPES,
                             "complete"]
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
        MISSING: 6, "TamperingCannotEnterEitherTheFoldOrTheDeliveryReader": 1, OCCURRENCE: 7,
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


# Keep every argument, including trailing whitespace and the entire occurrence identity,
# distinct in the comparison (xUnit v3 4.x emits un-double-escaped XML display names).
STARTS = [{"start": 1}, {"start": 2}]
OCCURRENCES = [
    ("registry", 1, "work-001", "wrk-THCZ5XFV7ZYVYRYNN84WAZNZV44SG51T98PWB8E0GZNWCYMM7QTG"),
    ("work-001", 2, "registry", "wrk-7TMYTASN38A48NVK6AZVJ78ZFP623NVJZ9WGDK3KH647SC1T7PE0"),
    ("registry", 2, "registry", "wrk-FVPJZ0G6GMCMG6C1CBEFV240J22JS650NJM9P3N5Q0099SQRRJYG"),
    ("registry", 3, "child-001", "wrk-TY1EE02Z4DYP1SN03VEPTFERC02GFBKF2CPKYE57TCG48P4XJDC0"),
    ("child-001", 1, "registry", "wrk-TV8JSAN81QPET1GR5WHRN641DPTSS709ZQH2GJ6V52AM2VPH5RNG"),
    ("registry", 4, "work-001", "wrk-N1S8J8678M5Z45EVBKS8Y9XZDKCBAW93YCXRYTMA7CQPD5TQNCR0"),
    ("registry", 5, "work-001", "wrk-NDGPGQQ9Z5W8AGXCVSH1JNYE6FJH537RYCWQRB7Y2NVDNGKJ6GC0"),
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
    return name


class Refused(Exception):
    """Only fixed check identifiers may leave the job."""


def require(ok, check):
    if not ok:
        raise Refused(check)


def probe_identifier(line):
    if line in MARKERS or line in ("client.digest", "assembly.digest"):
        return line
    phase, _, name = line.partition(".")
    if phase in ("catalog", "commands", "events", "discriminator", "exchange") and name:
        # Never use the candidate's mutable declarations to generate public diagnostics.
        known = {"get-work-item", "whats-next", "works-runtime-v3", "RecordChildConflict", "ChildRequestConflicted"}
        for corpus in ("Works", "WorkTree"):
            data = git(ROOT, "show", f"{BASE}:{SCHEMA}/DiscriminatorGolden/{corpus}.v1.txt")
            known.update(row.partition("|")[2] for row in data.splitlines())
        if name in known:
            return phase + "." + name
    return "inventory"


def run(cwd, args, check, env=None, *, probe_run=False, reviewed_restore=False, substitute=False):
    environ = {k: os.environ[k] for k in ("PATH", "HOME", "TMPDIR", "TMP", "TEMP", "DOTNET_ROOT", "NUGET_PACKAGES")
               if k in os.environ}
    environ.update(GIT_OPTIONAL_LOCKS="0", GIT_NO_REPLACE_OBJECTS="1", GIT_NO_LAZY_FETCH="1",
                   DOTNET_NOLOGO="1", DOTNET_CLI_TELEMETRY_OPTOUT="1", DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE="true",
                   MSBUILDDISABLENODEREUSE="1", UseSharedCompilation="false", DOTNET_PROCESSOR_COUNT="1",
                   DOTNET_EnableDiagnostics="0", GIT_ALLOW_PROTOCOL="file", GIT_CONFIG_GLOBAL=os.devnull,
                   GIT_CONFIG_NOSYSTEM="1", GIT_TERMINAL_PROMPT="0", **(env or {}))
    try:
        result = subprocess.run(args, cwd=cwd, env=environ, capture_output=True, check=False)
    except OSError as error:
        raise Refused(check) from error
    output = result.stdout.decode(errors="replace").strip()
    if reviewed_restore:
        require(result.returncode == 1, "audit.reviewed-refusal")
        return output
    if substitute:
        require(result.returncode == 1 and output.splitlines() == [*MARKERS[:8], "client.digest"], check)
        return "client.digest"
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
        require(clean(direct(root, "Builds"), REHEARSAL) == REHEARSAL_TREE, "historical.builds")
        scope = ["--", ".", ":(exclude)references/Hexalith.Builds"]
    require(not git(root, "status", "--porcelain", "--untracked-files=all", "--ignore-submodules=none", *scope)
            and not re.search(r"^[a-zS] ", git(root, "ls-files", "-v"), re.M), "source.dirty")
    require(git(root, "config", "--bool", "--default", "false", "--get", "core.sparseCheckout") == "false",
            "source.sparse")
    return revision(root, "HEAD^{tree}")


def direct(root, owner):
    return root / "references" / ("Hexalith." + owner)


CONFLICT_FIXTURES = {
    "CommandGolden/RecordChildConflict.v1.json": "3a85e979137458bbfd32a68f0fc156ded4885fd9a43bd79ff55c9f245bf61c1b",
    "DiscriminatorGolden/ChildConflict.v1.txt": "dcb30abb337f4b41b6fd98bdc1b033c060ca005beebedd5bf6ef063dc982d0ec",
    "EventPersisterGolden/ChildRequestConflicted.v1.json":
        "d674adef34db9e319e2ea5d24b8edb2881af42b848455c77667013729cd3acbe",
    "Golden/ChildRequestConflicted.v1.json": "50739daf43ba8c372bf6d3ccce84667d9e90d91c414875c826be330827ca0e3d",
}


def frozen(root, *, historical=False):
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
    additions = {} if historical else CONFLICT_FIXTURES
    require(set(changed.split("\0")) - {""} == {str(SCHEMA / name) for name in additions}, "frozen.inventory")
    for name, digest in additions.items():
        path = root / SCHEMA / name
        require(not path.is_symlink() and path.is_file() and hashlib.sha256(path.read_bytes()).hexdigest() == digest,
                "frozen." + name.replace("/", "."))


def selection(root):
    for name in ("Directory.Build.props", "Directory.Packages.props"):
        props = ET.parse(root / name)
        require([v.text for v in props.findall("./PropertyGroup/HexalithEventStoreVersion")] == [VERSION],
                "source.props")
    manifest = json.loads((root / "tools/source-debug-dependencies.json").read_bytes())
    dependencies = {}
    measured = {}
    for owner, release in (("EventStore", VERSION), ("PolymorphicSerializations", "2.0.7")):
        path = "references/Hexalith." + owner
        source = revision(root, "HEAD:" + path)
        require(re.fullmatch("[0-9a-f]{40}", source), "source." + owner)
        measured[owner] = source
        dependencies[path] = {"sourceRevision": source, "releaseProperty": "Hexalith" + owner + "Version",
                              "releaseVersion": release}
    require(manifest == {"schemaVersion": 1, "dependencies": dependencies}, "source.pairs")
    marker = "<!-- EventStore-current-source: " + measured["EventStore"] + " -->"
    for name in ("boundary-decision-record.md", "eventstore-api-surface-constraints.md"):
        lines = (root / "docs" / name).read_text().splitlines()
        require([line for line in lines if "EventStore-current-source:" in line] == [marker], "source.marker")
    return measured


def sources(root, candidate):
    require(re.fullmatch("[0-9a-f]{40}", candidate), "source.revision")
    require(revision(root, OLD + "^{tree}") == OLD_TREE and revision(root, BASE + "^{tree}") == BASE_TREE,
            "source.tree")
    frozen(root, historical=candidate in (BASE, REVIEWED))
    tree = clean(root, candidate)
    git(root, "merge-base", "--is-ancestor", BASE, candidate)
    direct_map = {}
    if candidate == REVIEWED:
        require(tree == REVIEWED_TREE, "source.reviewed")
        for owner, (commit, expected) in REVIEWED_INPUTS.items():
            require(revision(root, "HEAD:references/Hexalith." + owner) == commit
                    and clean(direct(root, owner), commit) == expected, "source." + owner)
            direct_map[owner] = (commit, expected)
        selected = {}
    else:
        selected = selection(root)
        for owner in DIRECT_OWNERS:
            commit = revision(root, "HEAD:references/Hexalith." + owner)
            owner_tree = clean(direct(root, owner), commit)
            direct_map[owner] = (commit, owner_tree)
    builds = direct(root, "Builds")
    require(revision(root, OLD + ":references/Hexalith.Builds") == RECORDED, "historical.gitlink")
    for commit, expected, version in [
        (RECORDED, HISTORICAL_GITLINK_TREE, "7.1.0"),
        (REHEARSAL, REHEARSAL_TREE, "7.0.1"),
        (*direct_map["Builds"], "7.4.0" if candidate == REVIEWED else VERSION),
    ]:
        require(revision(builds, commit + "^{tree}") == expected, "builds.tree")
        catalog = ET.fromstring(git(builds, "show", commit + ":Props/Directory.Packages.props"))
        require([v.text for v in catalog.findall("./PropertyGroup/HexalithEventStoreVersion")] == [version],
                "builds.catalog")
        if version in ("7.4.0", VERSION):
            yaml = catalog.findall("./ItemGroup/PackageVersion[@Include='YamlDotNet']")
            expected_yaml = "18.1.1" if commit == REVIEWED_BUILDS[0] else "18.1.2"
            require([v.get("Version") for v in yaml] == [expected_yaml], "builds.yaml")
    return {"tree": tree, "direct": direct_map, "selected": selected}


def clone(source, target, commit):
    git(source, "clone", "--shared", "--no-checkout", "--quiet", "--", str(source), str(target))
    git(target, "checkout", "--detach", "--quiet", commit)
    clean(target, commit)


def prepare(root, job, candidate, direct_map):
    old, new = job / "historical", job / "successor"
    clone(root, old, OLD)
    clone(root, new, candidate)
    for name, (commit, _) in direct_map.items():
        clone(direct(root, name), direct(new, name), commit)
    # Only the historical rehearsal uses a different Builds export. Do not edit the recorded gitlink.
    clone(direct(root, "Builds"), direct(old, "Builds"), REHEARSAL)
    return old, new


def recheck(old, new, candidate, expected):
    require(clean(old, OLD, historical=True) == OLD_TREE, "historical.tree")
    require(sources(new, candidate) == expected and sources(ROOT, candidate) == expected, "source.changed")


def tool_root(root, job, *, reviewed=False):
    lock = json.loads((direct(root, "Platform") / "eng/builds-tool.lock.json").read_bytes())
    require(isinstance(lock, dict) and lock.get("schemaVersion") == 1
            and isinstance(lock.get("packages"), list) and len(lock["packages"]) == 1, "platform.tool-lock")
    tool = lock["packages"][0]
    if reviewed:
        require(tool == REVIEWED_TOOL, "platform.tool-lock")
    else:
        require(isinstance(tool, dict) and tool.get("id") == "Hexalith.Builds.Module.Cli"
                and isinstance(tool.get("version"), str) and re.fullmatch(r"\d+\.\d+\.\d+", tool["version"])
                and isinstance(tool.get("contentHash"), str) and len(tool["contentHash"]) > 0,
                "platform.tool-lock")
    name, version = tool["id"].lower(), tool["version"]
    cache = Path(os.environ.get("NUGET_PACKAGES", Path.home() / ".nuget/packages"))
    archive = cache / name / version / f"{name}.{version}.nupkg"
    require(archive.is_file(), "platform.tool-lock")
    data = archive.read_bytes()
    require(base64.b64encode(hashlib.sha512(data).digest()).decode() == tool["contentHash"],
            "platform.tool-lock")
    with zipfile.ZipFile(io.BytesIO(data)) as source:
        source.extractall(job / "tool")
    result = job / "tool/tools/net11.0/any"
    tooling = result / "Hexalith.Builds.Tooling.dll"
    require(tooling.is_file(), "platform.tool")
    return result, tool, hashlib.sha256(tooling.read_bytes()).hexdigest()


def cache_key(url):
    # SDK 11 NuGet.Protocol.CachingUtility.ComputeHash on Linux.
    return hashlib.sha256(url.encode()).hexdigest()[:40] + "$" + url[-32:].replace("/", "_").replace("__", "_")


def read_audit_file(path, measured_audit=None):
    data = path.read_bytes()
    require(len(data) > 0, "offline.audit")
    if measured_audit is not None:
        measured_audit[path.name] = hashlib.sha256(data).hexdigest()
    return data


def offline_restore(job, sdk=SDK, measured_audit=None):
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
    sdk_dir = Path(os.environ.get("DOTNET_CLI_HOME", Path.home())) / ".dotnet/sdk-vulnerability-cache"
    sdk_copy = home / ".dotnet/sdk-vulnerability-cache"
    sdk_copy.mkdir(parents=True, exist_ok=True)
    try:
        summary = f"sdk-status-{sdk}.json"
        require(0 <= time.time() - (sdk_dir / ".sentinel").stat().st_mtime < 24 * 3600, "offline.sdk-audit")
        summary_data = read_audit_file(sdk_dir / summary, measured_audit)
        require(isinstance(json.loads(summary_data), dict), "offline.audit")
        (sdk_copy / summary).write_bytes(summary_data)
        shutil.copy2(sdk_dir / ".sentinel", sdk_copy / ".sentinel")
        entries = json.loads(read_audit_file(source / "vuln_index.dat", measured_audit))
        require([entry["@name"] for entry in entries] == list(PAGES), "offline.audit")
        for entry in entries:
            name = entry["@name"]
            require(entry["@id"].startswith("https://api.nuget.org/v3-vulnerabilities/"), "offline.audit")
            entry["@id"] = AUDIT + name
            page = f"vuln_data_{name}.dat"
            data = read_audit_file(source / page, measured_audit)
            advisories = json.loads(data)
            require(isinstance(advisories, dict), "offline.audit")
            if name == "base":
                require({"url": ADVISORY, "severity": 2, "versions": "(, 18.1.2)"} in advisories.get("yamldotnet", []),
                        "offline.audit")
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
            "-p:NuGetAudit=true", "-p:NuGetAuditMode=all", "-p:NuGetAuditLevel=low",
            "-p:RestoreIgnoreFailedSources=false"]
    return env, args


def check_audit(output, reviewed=False):
    lines = {line.strip() for line in output.splitlines()}
    require(all("CACHE " + AUDIT + page in lines for page in ("vulnerabilities", *PAGES)), "offline.audit")
    # Normal verbosity includes the compiler's /warnaserror- list for Works.
    # Count actual NuGet diagnostics, including warnings that MSBuild permits.
    codes = set(re.findall(r"\b(?:warning|error) (NU19\d\d)\b", output))
    require(codes == ({"NU1903"} if reviewed else set()), "offline.audit")
    if reviewed:
        # Repeated MSBuild summaries are fine, unrelated NU1903s are not.
        for level, project in (("error", COMPOSITION), ("warning", TESTS.name)):
            diagnostics = [line for line in lines if f"{level} NU1903" in line]
            require(diagnostics and all(
                re.search(rf"(?:^|[/\\]){re.escape(project)}\.csproj : {level} NU1903:", line)
                and "YamlDotNet" in line and "18.1.1" in line and ADVISORY in line for line in diagnostics
            ), "audit.reviewed-refusal")
        require(all(" : error " not in line or " : error NU1903:" in line for line in lines),
                "audit.reviewed-refusal")


def check_assets(data, project, job, version, *, reviewed=False, measured_graphs=None):
    restore = data["project"]["restore"]
    require(restore["projectPath"] == str(project) and list(data["targets"]) == ["net11.0"], "assets.project")
    require(restore["configFilePaths"] == [str(job / "NuGet.Config")] and restore["sources"] == {str(job / "feed"): {}}
            and restore["restoreAuditProperties"] == {"enableAudit": "true", "auditLevel": "low", "auditMode": "all"}
            and not any(code.startswith("NU19") for code in restore.get("warningProperties", {}).get("noWarn", [])),
            "assets.audit")
    libraries = data["libraries"]
    target = data["targets"]["net11.0"]
    require(libraries.keys() == target.keys(), "assets.inventory")
    names = ["Contracts"] if project.stem == "Hexalith.Works.UnitTests" else SDK_RELEASES[version][1]
    expected = {"Hexalith.EventStore." + name + "/" + version for name in names}
    selected = {name for name in libraries if name.lower().startswith("hexalith.eventstore.")}
    require(expected <= selected and all(name.endswith("/" + version)
            and libraries[name]["type"] == target[name]["type"] == "package" for name in selected), "assets.sdk")
    key = None
    if project.stem in (TESTS.name, COMPOSITION):
        yaml = "18.1.1" if reviewed else "18.1.2"
        key = "YamlDotNet/" + yaml
        dependency = data["project"]["frameworks"]["net11.0"]["dependencies"]["YamlDotNet"]
        require(dependency == {"target": "Package", "version": f"[{yaml}, )", "versionCentrallyManaged": True}
                and [name for name in libraries if name.lower().startswith("yamldotnet/")] == [key]
                and libraries[key]["type"] == target[key]["type"] == "package"
                and libraries[key]["sha512"] == YAML_HASHES[yaml]
                and all(list(target[key][use]) == ["lib/net10.0/YamlDotNet.dll"] for use in ("compile", "runtime")),
                "assets.yaml")
    entries = sorted(f"{name} {lib['sha512']}" for name, lib in libraries.items()
                     if lib["type"] == "package" and name != key)
    graph = "Probe/" + version if project.stem == "Probe" else project.stem
    graph_digest = hashlib.sha256("\n".join(entries).encode()).hexdigest()
    if reviewed:
        require(graph_digest == REVIEWED_GRAPHS.get(graph), "assets.graph")
    elif measured_graphs is not None:
        measured_graphs[graph] = graph_digest
    logs = data.get("logs", [])
    if reviewed:
        level = "Error" if project.stem == COMPOSITION else "Warning"
        require(len(logs) == 1 and logs[0]["code"] == "NU1903" and logs[0]["level"] == level
                and logs[0]["libraryId"] == "YamlDotNet" and ADVISORY in logs[0]["message"]
                and "18.1.1" in logs[0]["message"], "audit.reviewed-refusal")
    else:
        require(not logs, "assets.audit")
    return graph_digest


def sdk_digests(version):
    return {"Hexalith.EventStore." + name: digest for name, digest in SDK_RELEASES[version][1].items()}


def check_binaries(folder, expected):
    for name, digest in expected.items():
        path = folder / (name + ".dll")
        require(path.is_file() and not path.is_symlink() and hashlib.sha256(path.read_bytes()).hexdigest() == digest,
                "assets.binary." + name)


def build(root, project, artifacts, tool, *extra, role="successor", sdk=SDK, tooling_sha256=None, measured_graphs=None):
    require(role in ("historical", "successor", "reviewed"), "build.role")
    reviewed = role == "reviewed"
    env, restore = offline_restore(artifacts.parent, sdk=sdk)
    env["HexalithBuildsRoot"] = str(direct(root, "Builds"))
    if tool:
        env["HexalithBuildsPublishedToolRoot"] = str(tool)
    if not reviewed:
        restore.append("-p:TreatWarningsAsErrors=true")
    args = ["dotnet", "restore" if reviewed else "build", project, "-p:Configuration=Release", "-m:1", "-v:normal",
            "--artifacts-path", artifacts, *restore, *extra]
    output = run(root, args, "build." + role + "." + project.stem, env, reviewed_restore=reviewed)
    check_audit(output, reviewed)
    projects = [root / project]
    if project.stem == TESTS.name:
        projects.append(direct(root, "Platform") / "src" / COMPOSITION / (COMPOSITION + ".csproj"))
    for path in projects:
        data = json.loads((artifacts / "obj" / path.stem / "project.assets.json").read_bytes())
        version = {"historical": "7.0.1", "reviewed": "7.4.0", "successor": VERSION}[role]
        check_assets(data, path, artifacts.parent, version, reviewed=reviewed, measured_graphs=measured_graphs)
    if project.stem == TESTS.name and not reviewed:
        binaries = dict(TEST_BINARIES)
        if tooling_sha256:
            binaries["Hexalith.Builds.Tooling"] = tooling_sha256
        check_binaries(artifacts / "bin" / TESTS.name / "release", binaries | sdk_digests(VERSION) | SERIALIZER)
    elif project.stem == "Hexalith.Works.UnitTests":
        contracts = {"Hexalith.EventStore.Contracts": SDK_RELEASES[VERSION][1]["Contracts"]}
        check_binaries(artifacts / "bin" / project.stem / "release", contracts | SERIALIZER)


def probe(job, root, new, *, sdk=SDK, measured_graphs=None):
    source = ROOT / "scripts/registry-g5"
    probe_dir = job / ("probe-" + root.name)
    probe_dir.mkdir()
    project = probe_dir / "Probe.csproj"
    shutil.copyfile(source / "Probe.csproj.in", project)
    shutil.copyfile(source / "Probe.cs", probe_dir / "Probe.cs")
    artifacts = job / ("build-" + root.name)
    build(root, project, artifacts, None, f"-p:Owner={root}", f"-p:Successor={str(root == new).lower()}",
          role="successor" if root == new else "historical", sdk=sdk, measured_graphs=measured_graphs)
    return artifacts / "bin/Probe/release/Hexalith.Works.IntegrationTests.dll"


def vectors(exchange, check):
    for name in VECTORS:
        path = exchange / name
        require(path.is_file() and not path.is_symlink() and path.stat().st_size, check + "." + name)
    require(len(list(exchange.iterdir())) == len(VECTORS), check + ".vectors")


def check_substitution(job, root, args):
    # Copy the whole probe output. A trailing byte changes the file digest while preserving
    # the assembly identity, load path relative to the probe and discovery implementation.
    folder = job / ("substitute-" + root.name)
    shutil.copytree(args[1].parent, folder)
    with (folder / "Hexalith.EventStore.Client.dll").open("ab") as stream:
        stream.write(b"\0")
    control = [args[0], folder / args[1].name, *args[2:5], folder, args[6], folder / "observed.json"]
    check = root.name + ".substitution"
    require(run(root, control, check, substitute=True) == "client.digest", check)


def measurements(path, probe_path, version):
    observed = json.loads(path.read_bytes())
    expected = sdk_digests(version) | SERIALIZER
    for name in ("Hexalith.Works", "Hexalith.Works.Contracts", "Hexalith.Works.Server"):
        expected[name] = hashlib.sha256((probe_path.parent / (name + ".dll")).read_bytes()).hexdigest()
    require(observed == expected, "assembly.measurements")
    return observed


def compare(job, old, new, measured, *, sdk=SDK, measured_graphs=None):
    probes = {root: probe(job, root, new, sdk=sdk, measured_graphs=measured_graphs) for root in (old, new)}
    reads = set()
    for mode in ("write", "read"):
        for root, other in ((old, new), (new, old)):
            exchange = job / ("bytes-" + (root if mode == "write" else other).name)
            check = root.name + "." + mode
            if mode == "write":
                exchange.mkdir()
            else:
                vectors(exchange, check)
            version = "7.0.1" if root == old else VERSION
            path = job / (check + ".json")
            args = ["dotnet", probes[root], mode, revision(root, "HEAD"), new / SCHEMA, exchange,
                    json.dumps(sdk_digests(version) | SERIALIZER), path]
            output = run(root, args, check, probe_run=True)
            require(output and output.splitlines() == MARKERS, check + ".inventory")
            observed = measurements(path, probes[root], version)
            vectors(exchange, check)
            if mode == "write":
                check_substitution(job, root, args)
                measured[root.name] = {"eventStore": version, "release": SDK_RELEASES[version][0],
                                       "sha256": observed, "sameLabelClient": "refused"}
            else:
                require(observed == measured[root.name]["sha256"], check + ".assembly")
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


def suites(job, root, *, sdk=SDK, measured_graphs=None):
    artifacts = job / "tests"
    tool, tool_info, tooling_sha256 = tool_root(root, job)
    passed = {}
    for suite in SUITES:
        name = "Hexalith.Works." + ("UnitTests" if suite == POLICY else "IntegrationTests")
        project = Path("tests") / name / (name + ".csproj")
        if suite != REFUSAL:
            build(root, project, artifacts, tool, sdk=sdk, tooling_sha256=tooling_sha256,
                  measured_graphs=measured_graphs)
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
        passed[suite] = sum(SUITES[suite].values())
    return passed, tool_info, tooling_sha256


def check_reviewed(root, candidate):
    require(candidate == REVIEWED, "source.reviewed")
    sources(root, candidate)
    with tempfile.TemporaryDirectory(dir=os.environ["TMPDIR"]) as temporary:
        job = Path(temporary)
        env, _ = offline_restore(job)
        require(run(root, ["dotnet", "--version"], "sdk", env) == SDK, "sdk.version")
        tool, _, _ = tool_root(root, job, reviewed=True)
        build(root, TESTS / (TESTS.name + ".csproj"), job / "tests", tool, role="reviewed")
        sources(root, candidate)
    # This lane can report the precise restore refusal only. It never grants compatibility credit.
    raise Refused(PINNED_REFUSAL)


def verify(candidate):
    require(candidate != REVIEWED, "source.verifier")
    source_info = sources(ROOT, candidate)
    with tempfile.TemporaryDirectory(dir=os.environ["TMPDIR"]) as temporary:
        job = Path(temporary)
        sdk_version = run(ROOT, ["dotnet", "--version"], "sdk")
        require(re.fullmatch(r"11\.0\.1\d\d", sdk_version), "sdk.version")
        measured_audit = {}
        offline_restore(job, sdk=sdk_version, measured_audit=measured_audit)
        old, new = prepare(ROOT, job, candidate, source_info["direct"])
        measured = {}
        measured_graphs = {}
        reads = compare(job, old, new, measured, sdk=sdk_version, measured_graphs=measured_graphs)
        for writer, reader in (("historical", "successor"), ("successor", "historical")):
            require(reads and (writer, reader) in reads, reader + ".read.missing")
        passed, tool_info, tooling_sha256 = suites(job, new, sdk=sdk_version, measured_graphs=measured_graphs)
        require(passed == {POLICY: 15, GOLDEN: 23, REFUSAL: 4}, "tests.inventory")
        recheck(old, new, candidate, source_info)
    return {
        "result": "offline-pass", "qualifying": False, "candidate": candidate, "tree": source_info["tree"],
        "baseline": BASE, "baselineTree": BASE_TREE, "directSources": source_info["direct"],
        "sdk": sdk_version, "publishedTool": tool_info,
        "eventStoreSource": source_info["selected"].get("EventStore"),
        "serializer": {"source": source_info["selected"].get("PolymorphicSerializations"),
                       "producer": SERIALIZER_PRODUCER, "version": "2.0.7"},
        "loadedAssemblies": measured,
        "integrationBinaries": TEST_BINARIES | {"Hexalith.Builds.Tooling": tooling_sha256},
        "audit": {"cache": ["vulnerabilities", *PAGES], "mode": "all", "level": "low",
                  "cacheSha256": measured_audit, "YamlDotNet": "18.1.2", "packageGraphs": measured_graphs},
        "historical": OLD, "historicalTree": OLD_TREE, "historicalGitlink": RECORDED,
        "historicalGitlinkTree": HISTORICAL_GITLINK_TREE, "rehearsalBuildsTree": REHEARSAL_TREE,
        "gitlinkEventStore": "7.1.0", "rehearsalBuilds": REHEARSAL, "loadedEventStore": ["7.0.1", VERSION],
        "historicalToSuccessor": {"exactBytesNoAuthorization": SHAPES, "registryEdge": False},
        "successorToHistorical": {"authorizationDropped": SHAPES, "missingCommands": COMMANDS, "missingEvents": EVENTS},
        "catalogs": [15, 21], "sharedIntents": 15, "newPublicIntent": "RequestChild",
        "newlyInternal": [leg for leg in LEGS if leg != "CreateWorkItem"],
        "validators": ["declarations", "operations", "descriptors", "adapters", "recovery"],
        "corpora": ["CommandGolden", "EventPersisterGolden", "Golden", "DiscriminatorGolden", "WorkTreeGolden"],
        "missingFenceRefusals": FENCES, "occurrences": LEGS, "protectedIngress": LEGS,
        "passed": passed, "skipped": 0,
        "oldReaders": "incompatible", "oldReaderExclusion": "required",
    }


def main(argv):
    report = {"result": "refused", "writerClearance": "withheld", "historical": OLD, "qualifying": False,
              "publication": "withheld", "allowedActions": []}
    output = None
    try:
        parser = argparse.ArgumentParser(allow_abbrev=False, exit_on_error=False)
        parser.add_argument("--offline", action="store_true", required=True)
        parser.add_argument("--candidate", required=True)
        parser.add_argument("--reviewed-root", type=Path)
        parser.add_argument("--output", required=True, type=Path)
        options = parser.parse_args(argv)
        options.output.mkdir(mode=0o700)
        output = options.output / "report.json"
        if re.fullmatch("[0-9a-f]{40}", options.candidate):
            report["candidate"] = options.candidate
        overrides = {"HexalithEventStoreVersion", "HexalithPolymorphicSerializationsVersion",
                     "WorksAllowLocalEventStoreCandidate", "UseHexalithProjectReferences", "UseNuGetDeps",
                     "HexalithEventStoreFromSource", "HexalithPolymorphicSerializationsFromSource",
                     "NoWarn", "TreatWarningsAsErrors", "WarningsNotAsErrors", "RestoreIgnoreFailedSources",
                     "NuGetAudit", "NuGetAuditLevel", "NuGetAuditMode", "NuGetAuditSuppress", "RestoreSources",
                     "RestoreAdditionalProjectSources", "RestoreConfigFile", "RestorePackagesPath"}
        require({name.lower() for name in overrides}.isdisjoint(key.lower() for key in os.environ),
                "environment.override")
        if options.reviewed_root:
            check_reviewed(options.reviewed_root.resolve(), options.candidate)
        report.update(verify(options.candidate))
    except Refused as error:
        report["check"] = str(error)
    except Exception:
        report["check"] = "inputs.or.execution"
    try:
        if output:
            output.write_text(json.dumps(report, indent=2) + "\n")
    except OSError:
        report = {"result": "refused", "check": "output", "writerClearance": "withheld", "qualifying": False,
                  "publication": "withheld", "allowedActions": []}
    print(json.dumps(report))
    return int(report["result"] != "offline-pass")


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))

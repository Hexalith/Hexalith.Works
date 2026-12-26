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
# A disposable verifier snapshot sits above this product. Build the unchanged product itself.
PRODUCT = "e509ba0644442ad62c91f2a83b6e92668e896c3f"
PRODUCT_TREE = "068823f24e49c648a771da47c007c745aa5d5c83"
VERSION = "7.6.0"
SERIALIZER_SOURCE = "ddf6878c4b028d14be099692340027299b2b03a4"
SERIALIZER_PRODUCER = "1aec95842214d0e165ae403033305478de10c336"
SERIALIZER = {"Hexalith.PolymorphicSerializations": "6e4d4b5cf7796dd7b066ed358bc5e3d9c3fdc3210cf69f82b2cfb9f7e6b6d9d3"}
VERIFIER_INPUTS = {
    "scripts/registry-g5/Probe.cs": ("probe", "c2199891218aa70b5765e2520de95e74f47c55b77f9ad9b6ea693a994bd550e9"),
    "scripts/tests/test_verify_registry_g5.py": (
        "tests", "4ee01f13ce97676c15acaa3db415ff9a9acf101a96f8cfdf37ff082a2bf6db7b"),
    "docs/work-tree-shape-guard.md": ("guide", "f9c6d06975f002411c4a18be239f8990dbeadddc9558474f9e817f623ac9ac47"),
}
VERIFIER_FILES = {*VERIFIER_INPUTS, "scripts/verify-registry-g5.py"}
HISTORICAL_GITLINK_TREE = "4a942aafc541e02b91dc706153abdb5e01cafdb9"
REHEARSAL_TREE = "e8b13cd1bd5322f0e419ee5601507f0be63f45e5"
REVIEWED_INPUTS = {
    "Builds": REVIEWED_BUILDS,
    "Platform": ("5c9e5cabe0d923a0bc2187c0567e0effe203d9d7", "7f274e660b917a3cb43f28dd28ce7331ae7c3689"),
    "Parties": ("48760d1d822e7b7d8fc817e9addb87adb7eea314", "f1d5c384614d829948aa5c563776f50f453ef36c"),
}
DIRECT = {
    "Builds": ("82ffd84987ea2acc46319bb44edcc413bae9404c", "739612595e3d2158ce0cfbecb26785d8a0162b89"),
    "Platform": ("068262f9be09673440c01917004329a2f98aab35", "9000d77c9cc712dd3e23a27b92bba3252b0ad0fa"),
    "Parties": ("ad643f2fc5cba8a2d2f2ac075cbed8854f0c24fa", "8730a5d07757555af28e2535c5754008d71f289a"),
}
TESTS = Path("tests/Hexalith.Works.IntegrationTests")
COMPOSITION = "Hexalith.Platform.Composition"
SDK = "11.0.100"
TOOL = {
    "id": "Hexalith.Builds.Module.Cli", "version": "6.23.2",
    "contentHash": "th+ti2Zb6lhOJkkULGrD1fBYhQNz5de0qUcK4KFRg1j9Ya2RwLjNek0SB6MwgJgi+8WKOu/jt8Ulpy9ILba8Wg==",
}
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
    VERSION: ("7642e92e54ded6f5337a0ab8f86929b34c1ce515", {
        "Contracts": "ef4bf7af6aeedd30962c842bec384e6b67d5d1a147a6a8c008aed89138cc0713",
        "DomainService": "64f1b77be86c5c5ca0a657d004c1b2a737dd21370dad26f9a935b67a926d0656",
        "ServiceDefaults": "4a192e06c972b9de51a97ba831e74a8b03203b628aec21d32a70a3de53bb6016",
        "Client": "a43f6b9a5190f2bfeecd123192ec4dc7d12f494dbb3538a0c7311be7eb965558",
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
# This rehearsal compares both restores against the same independently captured advisory snapshot.
AUDIT_HASHES = {
    "vuln_index.dat": "8da7e3a71f4b3ccb3ce44002f9d7cb4c2cfe4bb4111d6f4dcf01af5571f8d0a8",
    "vuln_data_base.dat": "82ebcd4ab6f40dfb37cf2fb08066a46c773ca834042dbb452b515b5fb712ee28",
    "vuln_data_update.dat": "44136fa355b3678a1146ad16f7e8649e94fb4fc21fe77e8310c060f61caaff8a",
    "sdk-status-11.0.100.json": "7fb689903301d932cf91ac08a1691b379e19cba74a1e66cb4f4df4e0c94c6ed6",
}
# Reviewed and historical restores. Only IntegrationTests and Composition have a separate YamlDotNet pin.
PACKAGE_GRAPHS = {
    "Probe/7.0.1": "e6e54e289929bb5f1c585484c19cd01453a5f25ffb6a8d4132519c203814cd8b",
    "Probe/7.6.0": "c6c5e606355f489cbd36b1b78ef56c4ab5f3803d8f92be57d23dac31a5ed3072",
    "Hexalith.Works.UnitTests": "c33a2e262f5093c90899f72efe6e589a570df9e8261deaee7c1a6745ef1f938d",
    TESTS.name: "c9d55a415c2047f5276e4c7134228e5e73a9f99338bc6464d4f4c5cd1d4e5666",
    COMPOSITION: "90148c8a4b8016ccd4cb11cc414f08ab0e6363709d6c58e349b9bbee0f7805fe",
}
REVIEWED_GRAPHS = {
    TESTS.name: "dce26142ba9b62bfd1e3c9adb495634702688e0bc3f5ab1ca80dc337f21703e5",
    COMPOSITION: "6f7a7823879cbb174aa59e7104bd4b122a7322976d95c989727373813a2a39ad",
}
TEST_BINARIES = {
    "Hexalith.EventStore.Admin.Abstractions": "2bee71b1a37d179b9781c06920bcae7bf10d401b5a135d1e0f8834d37cbe874e",
    "Hexalith.EventStore.Aspire": "a39e84e8177fef53b2ef17f9425b94057a95e9b9ab255e0c19d066afe46d54e6",
    "Hexalith.EventStore.Gateway": "b8b7abe2b61aeb7095142141303244f20c29aa2be1f18470a04f1147d4229a56",
    "Hexalith.EventStore.Server": "368aee91889d227ea27757c60fe59f1d2804a281f5696605032d2ef82af76d6a",
    "Hexalith.EventStore.Testing": "18a23f46140a074e28c033c7c4b35be0d752e110823e17b6875d5f8654abd2a4",
    "Hexalith.Builds.Tooling": "95f18ec4b3dc6b7d9c801a3cff9e7a54392a4a27e77cefb17bd043113abe635b",
    "YamlDotNet": "e8540564580cf8cf319dcfe6273a871e27a1a829067180a2495b9688d5863c18",
}
SCHEMA = TESTS / "SchemaEvolution"
SHAPES = ["CreateWorkItem", "SpawnChild", "WorkItemCreated", "ChildSpawned"]
COMMANDS = ["AdmitChild", "RequestChild", "ReserveWorkTreeEdge", "AuthorizeChildCreation", "AttachWorkTreeEdge"]
EVENTS = ["ChildAdmitted", "ChildRequested", "EdgeReserved", "ChildCreateAuthorized", "EdgeAttached", "EdgeRefused"]
FENCES = ["ReservationId", "FencingToken", "Admission", "Digest", "ResolvedUnit", "SuspendParentUntilChildCompletes"]
LEGS = ["AdmitChild", "ReserveWorkTreeEdge", "AuthorizeChildCreation",
        "CreateWorkItem", "AttachWorkTreeEdge", "SpawnChild"]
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
    if line in MARKERS or line in ("client.digest", "assembly.digest"):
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


def selection(root):
    for name in ("Directory.Build.props", "Directory.Packages.props"):
        props = ET.parse(root / name)
        require([v.text for v in props.findall("./PropertyGroup/HexalithEventStoreVersion")] == [VERSION],
                "source.props")
    manifest = json.loads((root / "tools/source-debug-dependencies.json").read_bytes())
    dependencies = {}
    for owner, source, release in (("EventStore", SDK_RELEASES[VERSION][0], VERSION),
                                   ("PolymorphicSerializations", SERIALIZER_SOURCE, "2.0.7")):
        path = "references/Hexalith." + owner
        require(revision(root, "HEAD:" + path) == source, "source." + owner)
        dependencies[path] = {"sourceRevision": source, "releaseProperty": "Hexalith" + owner + "Version",
                              "releaseVersion": release}
    require(manifest == {"schemaVersion": 1, "dependencies": dependencies}, "source.pairs")
    marker = "<!-- EventStore-current-source: " + SDK_RELEASES[VERSION][0] + " -->"
    for name in ("boundary-decision-record.md", "eventstore-api-surface-constraints.md"):
        lines = (root / "docs" / name).read_text().splitlines()
        require([line for line in lines if "EventStore-current-source:" in line] == [marker], "source.marker")


def inputs(candidate):
    return REVIEWED_INPUTS if candidate == REVIEWED else DIRECT


def sources(root, candidate):
    require(re.fullmatch("[0-9a-f]{40}", candidate), "source.revision")
    require(revision(root, OLD + "^{tree}") == OLD_TREE and revision(root, BASE + "^{tree}") == BASE_TREE,
            "source.tree")
    frozen(root)
    tree = clean(root, candidate)
    git(root, "merge-base", "--is-ancestor", BASE, candidate)
    if candidate == REVIEWED:
        require(tree == REVIEWED_TREE, "source.reviewed")
    elif candidate == PRODUCT:
        require(tree == PRODUCT_TREE, "source.product")
        selection(root)
    else:
        require(revision(root, PRODUCT + "^{tree}") == PRODUCT_TREE
                and git(root, "show", "-s", "--format=%P", candidate) == PRODUCT, "source.product")
        changes = git(root, "diff", "--no-renames", "--name-only", PRODUCT, candidate).splitlines()
        require(set(changes) == VERIFIER_FILES, "source.delta")
        for name, (check, digest) in VERIFIER_INPUTS.items():
            path = root / name
            require(path.is_file() and not path.is_symlink()
                    and hashlib.sha256(path.read_bytes()).hexdigest() == digest, "source." + check)
        selection(root)
    for owner, (commit, expected) in inputs(candidate).items():
        require(revision(root, "HEAD:references/Hexalith." + owner) == commit
                and clean(direct(root, owner), commit) == expected, "source." + owner)
    builds = direct(root, "Builds")
    require(revision(root, OLD + ":references/Hexalith.Builds") == RECORDED, "historical.gitlink")
    for commit, expected, version in [
        (RECORDED, HISTORICAL_GITLINK_TREE, "7.1.0"),
        (REHEARSAL, REHEARSAL_TREE, "7.0.1"),
        (*inputs(candidate)["Builds"], "7.4.0" if candidate == REVIEWED else VERSION),
    ]:
        require(revision(builds, commit + "^{tree}") == expected, "builds.tree")
        catalog = ET.fromstring(git(builds, "show", commit + ":Props/Directory.Packages.props"))
        require([v.text for v in catalog.findall("./PropertyGroup/HexalithEventStoreVersion")] == [version],
                "builds.catalog")
        if version in ("7.4.0", VERSION):
            yaml = catalog.findall("./ItemGroup/PackageVersion[@Include='YamlDotNet']")
            expected_yaml = "18.1.1" if commit == REVIEWED_BUILDS[0] else "18.1.2"
            require([v.get("Version") for v in yaml] == [expected_yaml], "builds.yaml")
    return tree


def clone(source, target, commit):
    git(source, "clone", "--shared", "--no-checkout", "--quiet", "--", str(source), str(target))
    git(target, "checkout", "--detach", "--quiet", commit)
    clean(target, commit)


def prepare(root, job, candidate):
    old, new = job / "historical", job / "successor"
    clone(root, old, OLD)
    clone(root, new, PRODUCT)
    for name, (commit, _) in inputs(candidate).items():
        clone(direct(root, name), direct(new, name), commit)
    # Only the historical rehearsal uses a different Builds export. Do not edit the recorded gitlink.
    clone(direct(root, "Builds"), direct(old, "Builds"), REHEARSAL)
    return old, new


def recheck(old, new, candidate, tree):
    require(clean(old, OLD, historical=True) == OLD_TREE, "historical.tree")
    require(sources(new, PRODUCT) == PRODUCT_TREE and sources(ROOT, candidate) == tree, "source.changed")


def tool_root(root, job, *, reviewed=False):
    tool = REVIEWED_TOOL if reviewed else TOOL
    lock = json.loads((direct(root, "Platform") / "eng/builds-tool.lock.json").read_bytes())
    require(lock == {"schemaVersion": 1, "packages": [tool]}, "platform.tool-lock")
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
    require((result / "Hexalith.Builds.Tooling.dll").is_file(), "platform.tool")
    return result


def cache_key(url):
    # SDK 11 NuGet.Protocol.CachingUtility.ComputeHash on Linux.
    return hashlib.sha256(url.encode()).hexdigest()[:40] + "$" + url[-32:].replace("/", "_").replace("__", "_")


def audit_bytes(path):
    data = path.read_bytes()
    require(hashlib.sha256(data).hexdigest() == AUDIT_HASHES[path.name], "offline.audit")
    return data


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
        (sdk_copy / summary).write_bytes(audit_bytes(sdk / summary))
        shutil.copy2(sdk / ".sentinel", sdk_copy / ".sentinel")
        entries = json.loads(audit_bytes(source / "vuln_index.dat"))
        require([entry["@name"] for entry in entries] == list(PAGES), "offline.audit")
        for entry in entries:
            name = entry["@name"]
            require(entry["@id"].startswith("https://api.nuget.org/v3-vulnerabilities/"), "offline.audit")
            entry["@id"] = AUDIT + name
            page = f"vuln_data_{name}.dat"
            data = audit_bytes(source / page)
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


def check_assets(data, project, job, version, *, reviewed=False):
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
    graphs = REVIEWED_GRAPHS if reviewed else PACKAGE_GRAPHS
    require(hashlib.sha256("\n".join(entries).encode()).hexdigest() == graphs.get(graph), "assets.graph")
    logs = data.get("logs", [])
    if reviewed:
        level = "Error" if project.stem == COMPOSITION else "Warning"
        require(len(logs) == 1 and logs[0]["code"] == "NU1903" and logs[0]["level"] == level
                and logs[0]["libraryId"] == "YamlDotNet" and ADVISORY in logs[0]["message"]
                and "18.1.1" in logs[0]["message"], "audit.reviewed-refusal")
    else:
        require(not logs, "assets.audit")


def sdk_digests(version):
    return {"Hexalith.EventStore." + name: digest for name, digest in SDK_RELEASES[version][1].items()}


def check_binaries(folder, expected):
    for name, digest in expected.items():
        path = folder / (name + ".dll")
        require(path.is_file() and not path.is_symlink() and hashlib.sha256(path.read_bytes()).hexdigest() == digest,
                "assets.binary." + name)


def build(root, project, artifacts, tool, *extra, role="successor"):
    require(role in ("historical", "successor", "reviewed"), "build.role")
    reviewed = role == "reviewed"
    env, restore = offline_restore(artifacts.parent)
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
        check_assets(data, path, artifacts.parent, version, reviewed=reviewed)
    if project.stem == TESTS.name and not reviewed:
        check_binaries(artifacts / "bin" / TESTS.name / "release", TEST_BINARIES | sdk_digests(VERSION) | SERIALIZER)
    elif project.stem == "Hexalith.Works.UnitTests":
        contracts = {"Hexalith.EventStore.Contracts": SDK_RELEASES[VERSION][1]["Contracts"]}
        check_binaries(artifacts / "bin" / project.stem / "release", contracts | SERIALIZER)


def probe(job, root, new):
    source = ROOT / "scripts/registry-g5"
    probe_dir = job / ("probe-" + root.name)
    probe_dir.mkdir()
    project = probe_dir / "Probe.csproj"
    shutil.copyfile(source / "Probe.csproj.in", project)
    shutil.copyfile(source / "Probe.cs", probe_dir / "Probe.cs")
    artifacts = job / ("build-" + root.name)
    build(root, project, artifacts, None, f"-p:Owner={root}", f"-p:Successor={str(root == new).lower()}",
          role="successor" if root == new else "historical")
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


def compare(job, old, new, measured):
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


def suites(job, root):
    artifacts = job / "tests"
    tool = tool_root(root, job)
    passed = {}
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
        passed[suite] = sum(SUITES[suite].values())
    return passed


def check_reviewed(root, candidate):
    require(candidate == REVIEWED, "source.reviewed")
    sources(root, candidate)
    with tempfile.TemporaryDirectory(dir=os.environ["TMPDIR"]) as temporary:
        job = Path(temporary)
        env, _ = offline_restore(job)
        require(run(root, ["dotnet", "--version"], "sdk", env) == SDK, "sdk.version")
        tool = tool_root(root, job, reviewed=True)
        build(root, TESTS / (TESTS.name + ".csproj"), job / "tests", tool, role="reviewed")
        sources(root, candidate)
    # This lane can report the precise restore refusal only. It never grants compatibility credit.
    raise Refused(PINNED_REFUSAL)


def verify(candidate):
    require(candidate not in (PRODUCT, REVIEWED), "source.verifier")
    tree = sources(ROOT, candidate)
    with tempfile.TemporaryDirectory(dir=os.environ["TMPDIR"]) as temporary:
        job = Path(temporary)
        env, _ = offline_restore(job)
        require(run(ROOT, ["dotnet", "--version"], "sdk", env) == SDK, "sdk.version")
        old, new = prepare(ROOT, job, candidate)
        measured = {}
        reads = compare(job, old, new, measured)
        for writer, reader in (("historical", "successor"), ("successor", "historical")):
            require(reads and (writer, reader) in reads, reader + ".read.missing")
        passed = suites(job, new)
        require(passed == {POLICY: 15, GOLDEN: 22, REFUSAL: 4}, "tests.inventory")
        recheck(old, new, candidate, tree)
    return {
        "result": "offline-pass", "qualifying": False, "candidate": candidate, "tree": tree,
        "baseline": BASE, "baselineTree": BASE_TREE, "directSources": DIRECT,
        "product": PRODUCT, "productTree": PRODUCT_TREE, "sdk": SDK, "publishedTool": TOOL,
        "serializer": {"source": SERIALIZER_SOURCE, "producer": SERIALIZER_PRODUCER, "version": "2.0.7"},
        "loadedAssemblies": measured, "integrationBinaries": TEST_BINARIES,
        "audit": {"cache": ["vulnerabilities", *PAGES], "mode": "all", "level": "low",
                  "cacheSha256": AUDIT_HASHES, "YamlDotNet": "18.1.2", "otherPackageGraphs": PACKAGE_GRAPHS},
        "historical": OLD, "historicalTree": OLD_TREE, "historicalGitlink": RECORDED,
        "historicalGitlinkTree": HISTORICAL_GITLINK_TREE, "rehearsalBuildsTree": REHEARSAL_TREE,
        "gitlinkEventStore": "7.1.0", "rehearsalBuilds": REHEARSAL, "loadedEventStore": ["7.0.1", VERSION],
        "historicalToSuccessor": {"exactBytesNoAuthorization": SHAPES, "registryEdge": False},
        "successorToHistorical": {"authorizationDropped": SHAPES, "missingCommands": COMMANDS, "missingEvents": EVENTS},
        "catalogs": [15, 20], "sharedIntents": 15, "newPublicIntent": "RequestChild",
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

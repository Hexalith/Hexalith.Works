"""Rehearse the reviewed Works package input on Linux with cached dependencies only."""
import argparse
import hashlib
import json
import os
import re
import runpy
import subprocess
import sys
import xml.etree.ElementTree as ET
from pathlib import Path
from uuid import UUID
from zipfile import ZipFile

# Only the independently reviewed offline manifest can supply package inputs.
FIXTURE = Path(__file__).parent / "tests/works-package-inputs.json"
INPUTS_SHA256 = "02884350020746890fb106796e0ee47a4c9ce9e42b7b9b20c2d210edad5491ff"
UNIT = "Hexalith.Works.UnitTests"
AMBIENT_CACHE_ENV = ("NUGET_PACKAGES", "NUGET_HTTP_CACHE_PATH", "DOTNET_CLI_HOME")
GIT_SAFE = ("-c", "submodule.recurse=false", "-c", "core.hooksPath=/dev/null", "-c", "core.fsmonitor=false",
            "-c", "filter.lfs.smudge=", "-c", "filter.lfs.process=", "-c", "filter.lfs.required=false")


class NoDeclarations(ET.TreeBuilder):
    """Reject XML DTD declarations before entity expansion."""

    def doctype(self, name, pubid, system):
        raise ValueError("archive-provenance")


def require(condition, check):
    if not condition:
        raise ValueError(check)


def digest(data):
    return hashlib.sha256(data).hexdigest()


def encode(document):
    return json.dumps(document, sort_keys=True, separators=(",", ":"), allow_nan=False).encode()


def strict_json(raw):
    def unique(pairs):
        result = {}
        for key, value in pairs:
            require(key not in result, "invalid-json")
            result[key] = value
        return result

    return json.loads(raw, object_pairs_hook=unique)


def load_inputs():
    document = strict_json(FIXTURE.read_bytes())
    require(digest(encode(document)) == INPUTS_SHA256, "reviewed-inputs")
    return document


def inventory(document, expected=None):
    expected = load_inputs()["request"]["tests"] if expected is None else expected
    tests = document["results"]["tests"]
    names = sorted(test["name"] for test in tests)
    require(len(names) == expected["passed"] and all(row["status"] == "passed" for row in tests)
            and digest("\n".join(names).encode()) == expected["sha256"], "unit-inventory")
    return {"passed": len(names), "skipped": 0, "sha256": expected["sha256"]}


def test_id_digest(results):
    rows = results["tests"]
    counts = {"tests": len(rows), "passed": len(rows), "failed": 0, "skipped": 0, "other": 0, "pending": 0}
    require(encode({key: results["summary"][key] for key in counts}) == encode(counts), "unit-summary")
    ids = sorted(row["extra"]["id"] for row in rows)
    require(len(set(ids)) == len(rows) and all(re.fullmatch("[0-9a-f]{64}", item) for item in ids),
            "unit-identities")
    return digest(encode(ids))


def check_nuspec(files, name, version, revision):
    specs = [body for key, body in files.items() if "/" not in key and key.endswith(".nuspec")]
    require(len(specs) == 1, "archive-provenance")
    try:
        root = ET.fromstring(specs[0], parser=ET.XMLParser(target=NoDeclarations()))
    except ET.ParseError:
        raise ValueError("archive-provenance") from None
    metas = root.findall("{*}metadata")
    require(len(metas) == 1, "archive-provenance")
    metadata = metas[0]
    ids = metadata.findall("{*}id")
    versions = metadata.findall("{*}version")
    repos = metadata.findall("{*}repository")
    require(len(ids) == 1 and len(versions) == 1 and len(repos) == 1, "archive-provenance")
    repo = repos[0]
    require(ids[0].text == name and versions[0].text == version
            and repo.get("commit") == revision
            and repo.get("url", "").removesuffix(".git") == "https://github.com/Hexalith/Hexalith.Works",
            "archive-provenance")


def archives(root, output, revision, version=None):
    version = load_inputs()["fixtureVersion"] if version is None else version
    pack = runpy.run_path(str(root / "scripts/pack-release-packages.py"))
    manifest = pack["load_manifest"]()
    primary, symbols = pack["validate_output_inventory"](output, manifest, version)
    raw_archives = {path.name: path.read_bytes() for path in primary + symbols}
    hashes = {name: digest(body) for name, body in raw_archives.items()}
    ledger = "".join(f"{hashes[name]}  {name}\n" for name in sorted(hashes))
    require((output / "release-artifacts.sha256").read_text() == ledger, "archive-hashes")
    members = runpy.run_path(str(root / "references/Hexalith.Builds/Github/lib/package_archive.py"))["members"]
    for project in manifest:
        name = project.package_id
        binary = (root / project.project).parent / "bin/Release/net11.0"
        for extension, kind in (("nupkg", "dll"), ("snupkg", "pdb")):
            filename = f"{name}.{version}.{extension}"
            files = members(raw_archives[filename])
            check_nuspec(files, name, version, revision)
            require(files[f"lib/net11.0/{name}.{kind}"] == (binary / f"{name}.{kind}").read_bytes(),
                    "archive-body")
    return hashes


def active_audit(restore, inputs):
    """Verify the rewritten active NuGet and SDK audit pages before and after build."""
    for relative, expected in inputs["restoreAudit"].items():
        path = restore / relative
        require(path.resolve(strict=True) == path and path.is_file() and path.stat().st_nlink == 1
                and digest(path.read_bytes()) == expected, "active-advisory")


def build(directory, project, env, inputs):
    restore = Path(env["RestoreConfigFile"]).parent
    active_audit(restore, inputs)
    result = subprocess.run(["dotnet", "build", project, "-c", "Release", "-m:1", "-warnaserror", "-v:normal"],
                            cwd=directory, env=env, text=True, stdout=subprocess.PIPE,
                            stderr=subprocess.STDOUT, timeout=600)
    result.check_returncode()
    active_audit(restore, inputs)
    lines = {line.strip() for line in result.stdout.splitlines()}
    require(all("CACHE https://127.0.0.1:0/" + item in lines for item in ("vulnerabilities", "base", "update"))
            and not re.search(r"\b(?:warning|error) NU19[0-9]{2}\b", result.stdout), "audit-coverage")


def consumers(root, packages, env, hashes, inputs):
    """Build each owner probe in its own empty cache against the reviewed feed."""
    version = inputs["fixtureVersion"]
    product = inputs["request"]["target"]["product"]
    probes = runpy.run_path(str(root / "scripts/validate-consumer-package-references.py"))
    types = probes["manifest_package_probes"]()
    versions = probes["package_versions"](packages, types)
    folder = packages.parent / "consumers"
    folder.mkdir()
    probes["write_isolation_boundaries"](folder)
    proofs = {}
    for name, probe in types.items():
        require(versions[name] == version, "consumer-version")
        directory = folder / name
        directory.mkdir()
        cache = directory / "cache"
        cache.mkdir()
        isolated = dict(env, RestoreSources=str(packages) + ";" + env["RestoreSources"],
                        RestorePackagesPath=str(cache), NUGET_PACKAGES=str(cache))
        project = probes["write_consumer"](directory, name, version, probe)
        require(cache.resolve(strict=True) == cache and not any(cache.iterdir()), "consumer-cache")
        build(directory, project, isolated, inputs)
        probes["assert_package_only"](project, name, version)
        filename = f"{name}.{version}.nupkg"
        require(digest((cache / name.lower() / version / filename.lower()).read_bytes()) == hashes[filename],
                "consumer-archive")
        binary = directory / "bin/Release/net11.0"
        output = subprocess.check_output(["dotnet", binary / "PackageConsumer.dll"],
                                         cwd=directory, env=isolated, text=True, timeout=120)
        require(output.strip() == f"{name}|{version}+{product}", "consumer-identity")
        proofs[name] = dict(identity=output.strip(), dll=digest((binary / f"{name}.dll").read_bytes()),
                            probe=digest((binary / "PackageConsumer.dll").read_bytes()),
                            assets=digest((directory / "obj/project.assets.json").read_bytes()))
    return proofs


def runtime_body(package, dll):
    """Check what the executable resolves, including a DLL swapped under the same name."""
    framework = "net10.0" if dll.name == "ByteAether.Ulid.dll" else "net11.0"
    with ZipFile(package) as archive:
        require(dll.resolve(strict=True) == dll and dll.read_bytes() == archive.read(f"lib/{framework}/{dll.name}"),
                "restored-archive")


def graphs(output, inputs, hashes):
    fixture_version = inputs["fixtureVersion"]
    for relative, expected in inputs["graphs"].items():
        assets = strict_json((output / relative).read_bytes())
        libraries = assets["libraries"]
        packages = {key: value for key, value in libraries.items() if value["type"] == "package"}
        consumer = relative.startswith("consumers/")
        if consumer:
            # All four other Works packages depend on Contracts, which has no Works dependencies.
            names = {Path(relative).parts[1], "Hexalith.Works.Contracts"}
            works = {key for key in packages if key.startswith("Hexalith.Works.")}
            require(len(packages) == len(libraries) and works == {f"{name}/{fixture_version}" for name in names},
                    "package-graph")
        else:
            require(all(value["type"] == "project" and key.startswith("Hexalith.Works.")
                        for key, value in libraries.items() if key not in packages), "package-graph")
        external = []
        cache = (output / relative).parents[1] / "cache" if consumer else (
            Path.home() / ".nuget/packages")
        require(cache.resolve(strict=True) == cache and list(map(Path, assets["packageFolders"])) == [cache],
                "package-cache")
        for key in packages:
            name, version = key.split("/")
            filename = f"{name}.{version}.nupkg"
            path = cache / name.lower() / version / filename.lower()
            if key.startswith("Hexalith.Works."):
                checksum = hashes[filename]
            else:
                checksum = inputs["packages"][key]
                external.append(key)
            require(path.resolve(strict=True) == path and path.is_file() and path.stat().st_nlink == 1
                    and digest(path.read_bytes()) == checksum, "restored-archive")
            external_runtime = name in {
                "Hexalith.EventStore.Contracts", "Hexalith.PolymorphicSerializations", "Hexalith.Commons.UniqueIds",
                "ByteAether.Ulid",
            }
            if (consumer and key in works) or ((consumer or UNIT in relative) and external_runtime):
                runtime_body(path, (output / relative).parents[1] / "bin/Release/net11.0" / f"{name}.dll")
        require(digest("\n".join(sorted(external)).encode()) == expected, "package-graph")
        if UNIT in relative:
            graph = sorted(f"{key} {row['sha512']}" for key, row in packages.items())
            require(digest("\n".join(graph).encode()) == inputs["unitGraph"], "unit-graph")


def verify(product, revision, output):
    inputs = load_inputs()
    target = inputs["request"]["target"]
    expected_product = target["product"]
    version = inputs["fixtureVersion"]
    scratch = Path(os.environ["TMPDIR"])
    scratch_info = scratch.stat()
    require(revision == expected_product and scratch.is_absolute() and scratch == scratch.resolve(strict=True)
            and product == scratch / "product" and output == scratch / "works-packages"
            and Path.cwd() != product and scratch_info.st_uid == os.geteuid()
            and scratch_info.st_mode & 0o077 == 0, "isolated-product")
    require(not any(key in os.environ for key in AMBIENT_CACHE_ENV), "ambient-cache")
    coordinator = os.environ["WORKS_COORDINATOR"]
    attempt = os.environ["WORKS_ATTEMPT"]
    selection = digest(encode(inputs))
    require(selection == os.environ["WORKS_INPUTS"] == INPUTS_SHA256 and str(UUID(attempt)) == attempt
            and UUID(attempt).version == 4 and Path.home() == scratch / "home", "reviewed-inputs")
    env = {key: os.environ[key] for key in ("PATH", "DOTNET_ROOT", "TMP", "TEMP", "TMPDIR")}
    env.update(GIT_OPTIONAL_LOCKS="0", GIT_NO_REPLACE_OBJECTS="1", GIT_NO_LAZY_FETCH="1",
               GIT_ALLOW_PROTOCOL="file", GIT_CONFIG_GLOBAL=os.devnull, GIT_CONFIG_NOSYSTEM="1",
               DOTNET_CLI_TELEMETRY_OPTOUT="1", DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE="true",
               DOTNET_EnableDiagnostics="0", DOTNET_PROCESSOR_COUNT="1",
               MSBUILDDISABLENODEREUSE="1", UseSharedCompilation="false", DOTNET_NOLOGO="1",
               NUGET_CERT_REVOCATION_MODE="offline", NuGetAuditLevel="low")

    def git(directory, *args):
        return subprocess.check_output(["git", *GIT_SAFE, *args],
                                       cwd=directory, env=env, text=True, timeout=120).strip()

    def clean(directory, expected, *, built=False):
        status = ["status", "--porcelain", "--untracked-files=all", "--ignore-submodules=none"]
        if not built:
            status.append("--ignored")
        require(directory.resolve(strict=True) == directory and (directory / ".git").is_dir()
                and git(directory, "rev-parse", "--show-toplevel") == str(directory)
                and git(directory, "rev-parse", "HEAD") == expected
                and git(directory, "rev-parse", "--abbrev-ref", "HEAD") == "HEAD"
                and not re.search(r"^[a-zS] ", git(directory, "ls-files", "-v"), re.M)
                and not git(directory, *status), "source-drift")

    owners = ("Builds", "EventStore", "PolymorphicSerializations")
    cache = Path.home() / ".nuget/packages"

    def staged(*, empty):
        require(git(Path.cwd(), "rev-parse", "HEAD") == coordinator and coordinator != revision,
                "coordinator-product")
        directories = strict_json(os.environ["WORKS_DIRECTORIES"])
        paths = ["product", *("product/references/Hexalith." + name for name in owners)]
        require(set(directories) == {".", "home/.nuget/packages", *paths, *(path + "/.git" for path in paths)},
                "stage-inventory")
        for name, expected in directories.items():
            path = scratch / name
            info = path.stat()
            require(path.resolve(strict=True) == path and [info.st_dev, info.st_ino] == expected, "stage-replaced")
        require(not empty or not any(cache.iterdir()), "reused-cache")
        clean(product, revision)
        require(git(product, "rev-parse", "HEAD^{tree}") == target["tree"], "product-tree")
        for owner in owners:
            clean(product / ("references/Hexalith." + owner), inputs["dependencies"][owner][1])

    staged(empty=True)
    output.mkdir()
    root = output / "product"
    git(product, "clone", "--template=", "--local", "--no-hardlinks", "-qn", "--", str(product), str(root))
    git(root, "checkout", "-q", "--detach", revision)
    dependencies = {}
    for owner in owners:
        path = "references/Hexalith." + owner
        selected = git(root, "rev-parse", "HEAD:" + path)
        dependencies[owner] = selected
        clean(product / path, selected)
        git(root, "clone", "--template=", "--local", "--no-hardlinks", "-qn", "--", str(product / path), path)
        git(root / path, "checkout", "-q", "--detach", selected)
        clean(root / path, selected)
    clean(root, revision)
    require(dependencies["Builds"] == inputs["dependencies"]["Builds"][1], "builds-pin")
    offline, args = runpy.run_path(str(root / "scripts/verify-registry-g5.py"))["offline_restore"](output / "restore")
    require(Path(offline["NUGET_PACKAGES"]) == cache, "ambient-cache")
    env.update(offline, **dict(arg[3:].split("=", 1) for arg in args))
    env.update(RestoreSources=str(Path.home() / "feed"))
    env.update(Configuration="Release", UseHexalithProjectReferences="false", ContinuousIntegrationBuild="true",
               HexalithBuildsRoot=str(root / "references/Hexalith.Builds"), RestorePackagesPath=env["NUGET_PACKAGES"],
               Version=version, PackageVersion=version, SourceRevisionId=revision, RepositoryCommit=revision)

    def run(*command, timeout=600):
        subprocess.run(command, cwd=root, env=env, check=True, timeout=timeout)

    require(subprocess.check_output(["dotnet", "--version"], env=env, cwd=root, text=True, timeout=60).strip()
            == inputs["sdk"], "sdk")
    run(sys.executable, "-IB", "scripts/verify-source-debug.py", "--check-only", "--artifacts-path", output / "pairs")
    pairs = strict_json((output / "pairs/result.json").read_bytes())
    require(pairs["status"] == "passed" and dependencies ==
            {name: inputs["dependencies"][name][1] for name in dependencies}, "source-pairs")
    for owner in ("EventStore", "PolymorphicSerializations"):
        pair = pairs["dependencies"]["references/Hexalith." + owner]
        require([pair["releaseVersion"], pair["sourceRevision"]] == inputs["dependencies"][owner], "source-pairs")
    staged(empty=True)
    build(root, f"tests/{UNIT}", env, inputs)
    run("dotnet", f"tests/{UNIT}/bin/Release/net11.0/{UNIT}.dll", "-failSkips", "-result-ctrf", output / "tests.json")
    document = strict_json((output / "tests.json").read_bytes())
    tests = inventory(document, inputs["request"]["tests"])
    test_ids = test_id_digest(document["results"])
    packages = output / "packages"
    run(sys.executable, "-IB", "scripts/pack-release-packages.py", packages, version)
    run(sys.executable, "-IB", "scripts/validate-nuget-packages.py", packages)
    hashes = archives(root, packages, revision, version)
    proofs = consumers(root, packages, env, hashes, inputs)
    graphs(output, inputs, hashes)
    require(archives(root, packages, revision, version) == hashes, "archive-drift")
    staged(empty=False)
    clean(root, revision, built=True)
    for name in owners:
        clean(root / ("references/Hexalith." + name), dependencies[name])
    report = dict(scope="works-package-inputs", qualifying=False, publication="withheld", product=revision,
                  inputs=selection, request=digest(encode(inputs["request"])), attempt=attempt, coordinator=coordinator,
                  testIds=test_ids, serializerProducer=inputs["serializerProducer"], sdk=inputs["sdk"],
                  graphs=inputs["graphs"], audit=inputs["audit"], restoreAudit=inputs["restoreAudit"],
                  tree=git(root, "rev-parse", "HEAD^{tree}"), dependencies=inputs["dependencies"],
                  consumers=sorted(proofs), consumerProofs=proofs, sourcePairs=pairs["dependencies"],
                  version=version, tests=tests, archives=hashes,
                  ledger=digest((packages / "release-artifacts.sha256").read_bytes()))
    body = encode(report)
    with (output / "report.json").open("xb") as destination:
        destination.write(body)
    print("works-package-report", digest(body))


if __name__ == "__main__":
    require(sys.flags.isolated and sys.flags.dont_write_bytecode, "reviewed-inputs")
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--product", required=True, type=Path)
    parser.add_argument("--revision", required=True)
    parser.add_argument("--output", required=True, type=Path)
    args = parser.parse_args()
    verify(args.product, args.revision, args.output)

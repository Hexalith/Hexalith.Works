#!/usr/bin/env bash
# From the Works successor, with an empty external EVIDENCE directory:
# TMPDIR=/dev/shm run-with-temp unshare -Urnpf --mount-proc bash -eu scripts/tests/rehearse-package-inputs.sh
set -euo pipefail
umask 077
# The composite and SDK tools start separate sessions. A job-group signal
# must also retire those descendants when the wrapper is cancelled.
if (( BASHPID != 1 )); then
    exec unshare --pid --fork --mount-proc --kill-child=KILL bash -eu "$0" "$@"
fi
: "${TMPDIR:?use run-with-temp}" "${EVIDENCE:?fresh external results required}"
[[ "$TMPDIR" == /* && "$TMPDIR" == */hexalith-job.* && -d "$TMPDIR" && ! -L "$TMPDIR" ]]
[[ "$(realpath "$TMPDIR")" == "$TMPDIR" && "$(stat -c '%a' "$TMPDIR")" == "700" ]]
[[ -d "$EVIDENCE" && "$EVIDENCE" == /* && ! -L "$EVIDENCE" ]]
[[ "$(realpath "$EVIDENCE")" == "$EVIDENCE" && "$EVIDENCE/" != "$TMPDIR/"* ]]
if git -C "$EVIDENCE" rev-parse --git-dir >/dev/null 2>&1; then exit 1; fi
test -z "$(find "$EVIDENCE" -mindepth 1 -print -quit)"
awk 'NR > 2 && $1 != "lo:" {exit 1}' /proc/net/dev
[[ ! -v WORKS_PRODUCT && ! -v WORKS_PRODUCT_REVISION ]]
# Update refs only in disposable clones.
# A caller's Git environment and GitHub tokens must never enter the offline job.
for variable in "${!GIT_@}"; do unset "$variable"; done
unset GH_TOKEN GITHUB_TOKEN PYTHONPATH PYTHONHOME
export DOTNET_EnableDiagnostics=0 DOTNET_PROCESSOR_COUNT=1 UseSharedCompilation=false MSBUILDDISABLENODEREUSE=1
export GIT_ALLOW_PROTOCOL=file GIT_CONFIG_GLOBAL=/dev/null GIT_CONFIG_NOSYSTEM=1 GIT_TERMINAL_PROMPT=0
export GIT_NO_LAZY_FETCH=1 GIT_NO_REPLACE_OBJECTS=1 GIT_OPTIONAL_LOCKS=0
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE=true
installed="$(dirname "$(realpath "$(command -v dotnet)")")"
export DOTNET_ROOT="$TMPDIR/sdkroot"
mkdir -p "$DOTNET_ROOT/sdk"
cp "$installed/dotnet" "$DOTNET_ROOT/"
ln -s "$installed"/{host,shared,packs,sdk-manifests,templates} "$DOTNET_ROOT/"
ln -s "$installed/sdk/11.0.100" "$DOTNET_ROOT/sdk/"
export PATH="$DOTNET_ROOT:/usr/bin:/bin"
owners=$(realpath ..)
builds_repo="${BUILDS_REPO:-$owners/builds-registry-13-24-final}"
builds_owner_repo="${BUILDS_OWNER_REPO:-$owners/builds}"
eventstore_owner_repo="${EVENTSTORE_OWNER_REPO:-$owners/eventstore}"
serializer_owner_repo="${SERIALIZER_OWNER_REPO:-$owners/polymorphicserializations}"
platform_repo="${PLATFORM_REPO:-$owners/platform}"
cicd_repo="${CICD_REPO:-$owners/cicd}"
product=e509ba0644442ad62c91f2a83b6e92668e896c3f
test "$(git rev-parse "$product^{tree}")" = 068823f24e49c648a771da47c007c745aa5d5c83
# Only self-contained local object stores cross the boundary.
export STAGING_INPUTS="$TMPDIR/inputs"
mkdir "$STAGING_INPUTS"
for entry in "Works:$PWD" "Builds:$builds_owner_repo" "EventStore:$eventstore_owner_repo" \
             "PolymorphicSerializations:$serializer_owner_repo" "CiCd:$cicd_repo"; do
    owner="${entry%%:*}"
    source_repo="${entry#*:}"
    git clone -q --template= --bare --no-local -- "$source_repo" "$STAGING_INPUTS/$owner"
    test ! -e "$STAGING_INPUTS/$owner/objects/info/alternates"
done
git -C "$STAGING_INPUTS/Works" update-ref refs/heads/main "$product"
git -C "$STAGING_INPUTS/Works" symbolic-ref HEAD refs/heads/main
git -C "$STAGING_INPUTS/Works" commit-graph write --reachable
# The accepted perimeter is distinct from the product's CiCd source gitlink.
delivery=9c83133d8d4f6bec1876c7965251518ff514e713
git -C "$STAGING_INPUTS/CiCd" update-ref refs/heads/delivered/Hexalith.Works "$delivery"
git -C "$STAGING_INPUTS/CiCd" symbolic-ref HEAD refs/heads/delivered/Hexalith.Works
checkout() {
    git clone --template= --no-checkout --quiet --shared -- "$1" "$2"
    git -C "$2" -c submodule.recurse=false checkout -q --detach "$3"
}
# The reviewed preparation code is separate from the released catalog used to build the product.
base=456508ed108cca32a0ddbae7db6504897e6b1447
export STAGING_BUILDS="$TMPDIR/preparation"
checkout "$builds_repo" "$STAGING_BUILDS" "$base"
files=(Github/prepare/prepare_linux.py Github/lib/{works_staging,works_release,release_state,release_build,release_complete,release_draft,release_outcome,release_publish,package_archive,tests/works_release_fixture,tests/works_create}.py)
for f in "${files[@]}"; do
    install -m 644 "$builds_repo/$f" "$STAGING_BUILDS/$f"
done
(cd "$STAGING_BUILDS"; sha256sum "${files[@]}" | sha256sum |
    grep -x '7e701729d18dff3d7658b4383bf62cf82a93762f7b16e8ad7a443eb9d97d2387  -' >/dev/null)
coordinator="$TMPDIR/coordinator"
checkout "$PWD" "$coordinator" 7a67fca5c272e42ad7f328f51ccf1c94e219cfa5
checkout "$platform_repo" "$coordinator/references/Hexalith.Platform" 068262f9be09673440c01917004329a2f98aab35
checkout "$builds_owner_repo" "$coordinator/references/Hexalith.Builds" 82ffd84987ea2acc46319bb44edcc413bae9404c
for f in .github/actions/package-inputs/action.yml scripts/verify-package-inputs.py scripts/lint-scripts.sh scripts/tests/{test_platform_parity_ci.py,works_package_staging.py,works-package-inputs.json}; do
    install -D -m 644 "$f" "$coordinator/$f"
done
export STAGING_RESULTS="$TMPDIR/results"
mkdir "$STAGING_RESULTS"
unset BUILDS_REPO BUILDS_OWNER_REPO EVENTSTORE_OWNER_REPO SERIALIZER_OWNER_REPO PLATFORM_REPO CICD_REPO
cd "$coordinator"
python3 -B -m unittest discover -s scripts/tests -p 'test_platform_parity_ci.py' -v 2>&1 | tee "$TMPDIR/suite.log"
stage="$TMPDIR/evidence-stage"
mkdir "$stage"
python3 -B - "$TMPDIR/suite.log" "$stage/suite.txt" <<'CHECK'
import hashlib
from pathlib import Path
import re
import sys

log = Path(sys.argv[1]).read_text()
if not log.rstrip().endswith("\nOK") or not re.search(r"^Ran 60 tests in ", log, re.M):
    raise SystemExit("incomplete or skipped tests")
inventory = []
for module, expected in (
    ("test_platform_parity_ci", "576815992491438c8662a34030f64933f21cde8cbbc5c6b92cda32ef7561ccef"),
    ("works_package_staging", "801ab39bdc438ce60ce3d8fd4451f64147bee29f6ead650f3afbced3a0d43609"),
):
    names = sorted(re.findall(r"^test_\w+ \(" + module + r"\.(\w+\.test_\w+)\) \.\.\. ", log, re.M))
    if hashlib.sha256("\n".join(names).encode()).hexdigest() != expected:
        raise SystemExit("test discovery changed")
    inventory.extend(names)
Path(sys.argv[2]).write_text("\n".join(inventory) + "\n")
CHECK
for attempt in first second; do
    mkdir "$stage/$attempt"
    for file in report.json release-artifacts.sha256; do
        install -m 600 "$STAGING_RESULTS/$attempt/$file" "$stage/$attempt/$file"
    done
done
(cd "$stage"; sha256sum {first,second}/{report.json,release-artifacts.sha256} > results.sha256)
mv "$stage"/* "$EVIDENCE/"

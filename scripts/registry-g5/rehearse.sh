#!/usr/bin/env bash
# From the isolated Works root with a fresh external EVIDENCE directory.
set -euo pipefail
umask 077
: "${TMPDIR:?use run-with-temp}" "${EVIDENCE:?fresh external evidence directory}"
for variable in "${!GIT_@}"; do unset "$variable"; done
unset GH_TOKEN GITHUB_TOKEN PYTHONPATH PYTHONHOME
[[ "${TMPDIR##*/}" == hexalith-job.* && "$EVIDENCE" == "$HOME"/.local/state/* ]]
[[ "$EVIDENCE/" != "$TMPDIR/"* && "$TMPDIR/" != "$EVIDENCE/"* && ! "$TMPDIR" -ef "$EVIDENCE" ]]
for root in "$TMPDIR" "$EVIDENCE"; do
    [[ "$root" == /* && -d "$root" && -O "$root" && ! -L "$root" ]]
    [[ "$(realpath -e -- "$root")" == "$root" && "$(stat -c %a -- "$root")" == 700 ]]
done
evidence_id=$(stat -c %d:%i -- "$EVIDENCE")
entries=$(find "$EVIDENCE" -mindepth 1 -printf x -quit)
[[ -z "$entries" ]]
phase=inputs
exec 3>&2 2>"$TMPDIR/diagnostics"
trap 'printf "G5 refused at %s. Writer clearance withheld.\n" "$phase" >&3' ERR
awk 'NR > 2 && $1 != "lo:" {exit 1}' /proc/net/dev
export GIT_ALLOW_PROTOCOL=file GIT_TERMINAL_PROMPT=0 GIT_CONFIG_GLOBAL=/dev/null GIT_CONFIG_NOSYSTEM=1
export GIT_NO_LAZY_FETCH=1 GIT_NO_REPLACE_OBJECTS=1 GIT_OPTIONAL_LOCKS=0
if git -C "$EVIDENCE" rev-parse --git-dir >/dev/null 2>&1; then exit 1; fi
export GIT_AUTHOR_NAME='Offline rehearsal' GIT_AUTHOR_EMAIL='offline@example.invalid' GIT_AUTHOR_DATE='2026-12-25T00:00:00Z'
export GIT_COMMITTER_NAME="$GIT_AUTHOR_NAME" GIT_COMMITTER_EMAIL="$GIT_AUTHOR_EMAIL" GIT_COMMITTER_DATE="$GIT_AUTHOR_DATE"
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE=true
export DOTNET_EnableDiagnostics=0 DOTNET_PROCESSOR_COUNT=1 UseSharedCompilation=false MSBUILDDISABLENODEREUSE=1
installed="$(dirname "$(realpath "$(command -v dotnet)")")"
export DOTNET_ROOT="$TMPDIR/sdkroot"
mkdir -p "$DOTNET_ROOT/sdk"
cp "$installed/dotnet" "$DOTNET_ROOT/"
ln -s "$installed"/{host,shared,packs,sdk-manifests,templates} "$DOTNET_ROOT/"
ln -s "$installed/sdk/11.0.100" "$DOTNET_ROOT/sdk/"
export PATH="$DOTNET_ROOT:/usr/bin:/bin"
checkout_input() {
    git -c submodule.recurse=false clone -q --no-checkout --shared -- "$1" "$2"
    git -C "$2" -c submodule.recurse=false checkout -q --detach "$3"
}
product=e509ba0644442ad62c91f2a83b6e92668e896c3f
test "$(git rev-parse HEAD)" = "$product"
driver="$TMPDIR/driver"
checkout_input . "$driver" "$product"
phase=verifier
files=(scripts/verify-registry-g5.py scripts/tests/test_verify_registry_g5.py
       scripts/registry-g5/Probe.cs docs/work-tree-shape-guard.md)
for file in "${files[@]}"; do
    test -f "$file" && test ! -L "$file"
    cp "$file" "$driver/$file"
done
# Snapshot only verifier inputs in the disposable object store. No source index or ref is touched.
(
    cd "$driver"
    sha256sum "${files[@]}" > "$TMPDIR/inputs.sha256"
    test "$(sha256sum < "$TMPDIR/inputs.sha256")" = 'c8c26c681b7f26a3116724163e8286fd99000b1e6fa4aa599518b41dcdbb293a  -'
    git add -- "${files[@]}"
    revision=$(git commit-tree "$(git write-tree)" -p "$product" -m 'Offline Works verifier fixture')
    git -c submodule.recurse=false checkout -q --detach "$revision"
)
phase=python
(
    cd "$driver"
    python3 -B -m unittest discover -s scripts/tests -p 'test_verify_registry_g5.py' -v >"$TMPDIR/python.log" 2>&1
    grep -qx 'Ran 35 tests in .*s' "$TMPDIR/python.log"
    grep -qx 'OK' "$TMPDIR/python.log"
)
echo "35 Python controls passed."
phase=references
for owner in Builds Platform Parties; do
    path="references/Hexalith.$owner"
    checkout_input "../${owner,,}" "$driver/$path" "$(git -C "$driver" rev-parse HEAD:"$path")"
done
phase=offline
cd "$driver"
export HexalithBuildsRoot="$PWD/references/Hexalith.Builds"
status=0
python3 -B scripts/verify-registry-g5.py --offline --candidate "$(git rev-parse HEAD)" --output "$TMPDIR/g5" \
    > "$TMPDIR/g5.log" || status=$?
phase=evidence
report="$TMPDIR/g5/report.json"
[[ -f "$report" && ! -L "$report" ]]
if (( status == 0 )); then
    sha256sum --quiet -c "$TMPDIR/inputs.sha256"
    jq -e '.result == "offline-pass"' "$report" >/dev/null
else
    jq -e '.result == "refused"' "$report" >/dev/null
fi
# Pin the checked directory and publish complete files without replacing another attempt.
cd -P -- "$EVIDENCE"
[[ "$PWD" == "$EVIDENCE" && -O . && "$(stat -c %d:%i:%a .)" == "$evidence_id:700" ]]
entries=$(find . -mindepth 1 -printf x -quit)
[[ -z "$entries" ]]
publish_file() (
    staged=$(mktemp ./.g5.XXXXXXXX)
    trap 'rm -f -- "$staged"' EXIT
    cat -- "$1" > "$staged"
    ln -T -- "$staged" "${1##*/}"
)
if (( status == 0 )); then publish_file "$TMPDIR/inputs.sha256"; fi
publish_file "$report"
test "$status" = 0
echo "Both readers passed the offline checks. Writer clearance withheld."

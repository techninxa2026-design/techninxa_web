#!/usr/bin/env bash
# Copy a tested Windows EXE into the existing persistent Cytech web uploads volume.
# Unsigned builds require explicit --allow-unsigned acknowledgment.
set -Eeuo pipefail
umask 077
repo=techninxa2026-design/CytechManpowerDesktopApp
container=techninxa_web-app-1
dest=/app/wwwroot/uploads/cytech-manpower-desktop.exe
url=https://cytechbd.com/download-desktop
asset=CytechManpower-Setup-win-x64.exe
die() { printf 'ERROR: %s\n' "$*" >&2; exit 1; }
docker_system() {
  sudo env -u DOCKER_CONTEXT -u CONTAINER_HOST DOCKER_HOST=unix:///var/run/docker.sock docker "$@"
}
[[ $# == 1 || $# == 2 ]] || die "Usage: $0 <desktop-commit-tag|production-commit-tag> [--allow-unsigned]"
tag="$1"
allow_unsigned=false
if [[ $# == 2 ]]; then
  [[ "$2" == --allow-unsigned ]] || die "Unrecognized option"
  allow_unsigned=true
fi
[[ "$tag" =~ ^(desktop|production)-[0-9a-f]{12}$ ]] || die "Invalid release tag"
if [[ "$tag" == desktop-* ]]; then
  [[ "$allow_unsigned" == true ]] || die "This installer is unsigned; explicitly add --allow-unsigned only if appropriate for your distribution."
  echo "NOTICE: Windows may display an unknown-publisher warning for this unsigned installer."
fi
for cmd in gh docker sudo curl python3 sha256sum cmp mktemp flock; do
  command -v "$cmd" >/dev/null || die "Missing command: $cmd"
done
gh auth status >/dev/null || die "Authenticate GitHub CLI as the Kali user."
mkdir -p "$HOME/cytech-desktop-backups"
exec 9>"$HOME/cytech-desktop-backups/publish.lock"
flock -n 9 || die "Another desktop publication is already running."
docker_system inspect "$container" | python3 -c '
import json,sys
c=json.load(sys.stdin)[0]
assert c["State"]["Running"], "Web container is stopped"
labels=c["Config"]["Labels"]
assert labels["com.docker.compose.project"]=="techninxa_web" and labels["com.docker.compose.service"]=="app", "Unexpected container"
assert any(m["Destination"]=="/app/wwwroot/uploads" and m["Type"]=="volume" and m["RW"] for m in c["Mounts"]), "Persistent writable uploads volume missing"
'
work="$(mktemp -d)"
stamp="$(date -u +%Y%m%dT%H%M%SZ)-$$"
temp="/app/wwwroot/uploads/.cytech-desktop-$stamp.exe"
backup="$HOME/cytech-desktop-backups/$stamp"
previous=false
installed=false
verified=false
cleanup() {
  local status=$?
  trap - EXIT
  if [[ "$installed" == true && "$verified" != true ]]; then
    echo "Publication failed; restoring the previous EXE where available." >&2
    if [[ "$previous" == true ]]; then
      docker_system cp "$backup/previous.exe" "$container:$temp" &&
        docker_system exec -u 0 "$container" chmod 0644 "$temp" &&
        docker_system exec -u 0 "$container" mv -f "$temp" "$dest" || echo "RESTORE FAILED: use backup at $backup" >&2
    else
      docker_system exec -u 0 "$container" rm -f "$dest" || true
    fi
  fi
  docker_system exec -u 0 "$container" rm -f "$temp" >/dev/null 2>&1 || true
  rm -rf "$work"
  exit "$status"
}
trap cleanup EXIT
gh release view "$tag" --repo "$repo" --json isDraft,tagName,assets > "$work/release.json"
sha="$(gh api "repos/$repo/commits/$tag" --jq .sha)"
[[ "$sha" =~ ^[0-9a-f]{40}$ && "$tag" == *-"$(printf '%s' "$sha" | cut -c1-12)" ]] || die "Release tag does not match its source commit."
gh run list --repo "$repo" --workflow windows-ci.yml --commit "$sha" --branch main --event push --json status,conclusion > "$work/runs.json"
python3 - "$work/runs.json" <<'PY'
import json,sys
assert any(r["status"]=="completed" and r["conclusion"]=="success" for r in json.load(open(sys.argv[1]))), "No passing Windows main CI for the release commit"
PY
if [[ "$tag" == production-* ]]; then
  gh run list --repo "$repo" --workflow production-release.yml --commit "$sha" --branch main --event workflow_dispatch --json status,conclusion > "$work/signed-runs.json"
  python3 - "$work/signed-runs.json" <<'PY'
import json,sys
assert any(r["status"]=="completed" and r["conclusion"]=="success" for r in json.load(open(sys.argv[1]))), "Signed production verification did not pass"
PY
fi
gh release download "$tag" --repo "$repo" --pattern "$asset" --pattern "$asset.sha256" --dir "$work"
python3 - "$work" "$asset" "$tag" <<'PY'
import hashlib,json,pathlib,struct,sys
d=pathlib.Path(sys.argv[1]); name=sys.argv[2]; tag=sys.argv[3]
release=json.loads((d/"release.json").read_text())
assert release["tagName"]==tag and not release["isDraft"], "Release is not published"
p=d/name
with p.open("rb") as f:
    head=f.read(64)
    assert head[:2]==b"MZ" and p.stat().st_size>1_000_000, "Not a Windows installer"
    f.seek(struct.unpack_from("<I",head,60)[0])
    assert f.read(4)==b"PE\0\0", "Invalid PE header"
with p.open("rb") as f: digest=hashlib.file_digest(f,"sha256").hexdigest()
parts=(d/(name+".sha256")).read_text(encoding="utf-8-sig").split()
assert parts==[digest,name], "SHA-256 sidecar mismatch"
a=next(a for a in release["assets"] if a["name"]==name)
assert a["size"]==p.stat().st_size, "Release asset size mismatch"
if a.get("digest"): assert a["digest"]=="sha256:"+digest,"GitHub asset digest mismatch"
print("Release EXE verified:",digest)
PY
mkdir -p "$backup"
if docker_system exec "$container" test -e "$dest"; then
  docker_system cp "$container:$dest" "$backup/previous.exe"
  sha256sum "$backup/previous.exe" > "$backup/previous.exe.sha256"
  previous=true
fi
docker_system cp "$work/$asset" "$container:$temp"
docker_system exec -u 0 "$container" chmod 0644 "$temp"
installed=true
docker_system exec -u 0 "$container" mv -f "$temp" "$dest"
curl -fsSL --retry 4 --retry-connrefused --connect-timeout 15 --max-time 360 "$url" -o "$work/live.exe"
cmp -s "$work/$asset" "$work/live.exe" || die "Public download differs from the validated release."
curl -fsSI --max-time 30 "$url" > "$work/headers"
grep -qi 'content-disposition:.*CytechManpower-Setup-win-x64.exe' "$work/headers" || die "Attachment filename did not match."
verified=true
echo "SUCCESS: $url"
sha256sum "$work/live.exe"
echo "Previous desktop installer backup: $backup"

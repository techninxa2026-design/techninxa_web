#!/usr/bin/env bash
# Publish a signed Manpower Android release through cytechbd.com/download-app.
# Run as the Kali user who has gh auth; use sudo only for Docker operations.
set -Eeuo pipefail
umask 077

repo="techninxa2026-design/cytech_manpower_ms"
tag="v1.4.11"
container="techninxa_web-app-1"
apk_path="/app/wwwroot/uploads/cytech-manpower.apk"
site_url="https://cytechbd.com/download-app"

die() { printf 'ERROR: %s\n' "$*" >&2; exit 1; }
say() { printf '\n[Cytech Android] %s\n' "$*"; }
docker_system() {
  sudo env -u DOCKER_CONTEXT -u CONTAINER_HOST \
    DOCKER_HOST=unix:///var/run/docker.sock docker "$@"
}

for tool in gh docker sudo base64 python3 sha256sum curl cmp mktemp; do
  command -v "$tool" >/dev/null || die "Missing command: $tool"
done
gh auth status >/dev/null || die "GitHub CLI is not logged in. Run gh auth login on Kali."

docker_system inspect "$container" >/dev/null || die "Existing Cytech web container is unavailable."
[[ "$(docker_system inspect --format '{{.State.Running}}' "$container")" == true ]] ||
  die "Web app container is not running."
[[ "$(docker_system inspect --format '{{index .Config.Labels "com.docker.compose.project"}}' "$container")" == techninxa_web ]] ||
  die "Unexpected Compose project. Refusing to modify unrelated container."
[[ "$(docker_system inspect --format '{{index .Config.Labels "com.docker.compose.service"}}' "$container")" == app ]] ||
  die "Unexpected Compose service."

docker_system inspect "$container" | python3 -c '
import json,sys
mounts=json.load(sys.stdin)[0]["Mounts"]
assert any(m["Destination"]=="/app/wwwroot/uploads" and m["Type"]=="volume" for m in mounts), "Uploads volume is not persistent"
' || die "No persistent APK uploads volume. Existing installer unchanged."

# Do not accidentally publish a different app/version or a stale release.
gh api "repos/$repo/contents/pubspec.yaml?ref=main" --jq .content | base64 --decode |
  grep -Eq '^version:[[:space:]]*1\.4\.11\+17[[:space:]]*$' ||
  die "Android main does not declare v1.4.11+17."
expected_sha="$(gh api "repos/$repo/commits/main" --jq .sha)"
[[ -n "$expected_sha" ]] || die "Unable to verify Android main commit."

if gh release view "$tag" --repo "$repo" >/dev/null 2>&1; then
  say "Using existing signed $tag GitHub release."
else
  say "Building signed Android $tag from tested main."
  old_id="$(gh run list --repo "$repo" --workflow android-release.yml --branch main \
    --limit 1 --json databaseId --jq '.[0].databaseId // 0')"
  gh workflow run android-release.yml --repo "$repo" --ref main -f "release_tag=$tag" ||
    die "Signed Android release workflow could not start."
  run_id=""
  for i in $(seq 1 30); do
    run_id="$(gh run list --repo "$repo" --workflow android-release.yml \
      --branch main --limit 15 --json databaseId,headSha \
      --jq 'map(select(.databaseId > '"$old_id"' and .headSha == "'"$expected_sha"'")) | first | .databaseId // empty')"
    [[ -n "$run_id" ]] && break
    sleep 3
  done
  [[ -n "$run_id" ]] || die "Workflow was dispatched but no run was found. Check Actions before retrying."
  say "Watching signed-release run #$run_id. Tests and signing must pass."
  gh run watch "$run_id" --repo "$repo" --exit-status ||
    die "Signed release failed. Existing website installer was not touched."
fi

gh release view "$tag" --repo "$repo" >/dev/null ||
  die "Signed APK release was not published."
release_sha="$(gh api "repos/$repo/git/ref/tags/$tag" --jq .object.sha)"
[[ "$release_sha" == "$expected_sha" ]] ||
  die "Release tag does not target tested Android main. Expected $expected_sha; got $release_sha."

work_dir="$(mktemp -d)"
trap 'rm -rf "$work_dir"' EXIT
mkdir -p "$work_dir/release"
say "Downloading and validating the signed release APK."
gh release download "$tag" --repo "$repo" --pattern cytech-manpower.apk \
  --pattern cytech-manpower.apk.sha256 --dir "$work_dir/release" ||
  die "Release APK or checksum was not available."
(cd "$work_dir/release" && sha256sum --check cytech-manpower.apk.sha256) ||
  die "Published SHA-256 checksum did not match APK."

python3 - "$work_dir/release/cytech-manpower.apk" <<'PY'
import sys,zipfile
from pathlib import Path
apk=Path(sys.argv[1])
if apk.stat().st_size < 2_000_000:
    raise SystemExit("Unexpectedly small APK")
with zipfile.ZipFile(apk) as z:
    if "AndroidManifest.xml" not in z.namelist():
        raise SystemExit("Missing APK AndroidManifest.xml")
    damaged=z.testzip()
    if damaged is not None:
        raise SystemExit("Damaged APK entry: "+damaged)
print("Signed APK ZIP manifest and CRC verified.")
PY

stamp="$(date -u +%Y%m%dT%H%M%SZ)"
backup_dir="$HOME/cytech-apk-backups/manpower-$stamp"
mkdir -p "$backup_dir"
chmod 700 "$backup_dir"
had_previous=0
if docker_system exec "$container" test -s "$apk_path"; then
  docker_system cp "$container:$apk_path" "$backup_dir/previous.apk"
  sha256sum "$backup_dir/previous.apk" > "$backup_dir/previous.apk.sha256"
  had_previous=1
fi

temp_path="/app/wwwroot/uploads/.cytech-$stamp.apk"
say "Replacing the website installer atomically (SQL and containers unchanged)."
docker_system cp "$work_dir/release/cytech-manpower.apk" "$container:$temp_path"
docker_system exec -u 0 "$container" chmod 0644 "$temp_path"
docker_system exec -u 0 "$container" mv -f "$temp_path" "$apk_path"

say "Verifying the public download byte-for-byte."
if curl -fsSL --retry 4 --retry-connrefused --connect-timeout 15 --max-time 360 \
  "$site_url" -o "$work_dir/live.apk" &&
  cmp -s "$work_dir/release/cytech-manpower.apk" "$work_dir/live.apk"; then
  say "SUCCESS: $site_url now serves signed Cytech Manpower $tag."
  sha256sum "$work_dir/live.apk"
  printf 'Previous installer backup: %s\n' "$backup_dir"
else
  printf 'Website download mismatch: restoring previous installer.\n' >&2
  if [[ "$had_previous" == 1 ]]; then
    docker_system cp "$backup_dir/previous.apk" "$container:$temp_path"
    docker_system exec -u 0 "$container" chmod 0644 "$temp_path"
    docker_system exec -u 0 "$container" mv -f "$temp_path" "$apk_path"
  else
    docker_system exec -u 0 "$container" rm -f "$apk_path"
  fi
  die "Public APK verification failed; previous installer restored where available."
fi


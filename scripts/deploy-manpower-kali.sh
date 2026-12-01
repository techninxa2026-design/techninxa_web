#!/usr/bin/env bash
# Deploy into the existing cytechbd.com Docker project. Never run compose down -v.
set -Eeuo pipefail
umask 077
PROJECT=techninxa_web
SOURCE=/srv/CYTECH_HOSTING/ASP.NET/cytechbd.com/source
BACKUP_ROOT="$HOME/cytech-deployment-backups"
STAMP="$(date -u +%Y%m%dT%H%M%SZ)"
BACKUP_DIR=""
stage=preflight
on_error(){
  printf '\n[ERROR] Deployment failed during %s\n' "$stage" >&2
  if [[ -n "$BACKUP_DIR" ]]; then printf 'Backup location: %s\n' "$BACKUP_DIR" >&2; fi
  echo "No automatic SQL rollback or destructive cleanup was attempted." >&2
}
trap on_error ERR
for item in docker python3 git curl sha256sum; do
  command -v "$item" >/dev/null || { echo "Missing: $item" >&2; exit 1; }
done
docker compose version >/dev/null
[[ -d "$SOURCE/.git" && -f "$SOURCE/.env" ]] || {
  echo "Expected existing source checkout and .env at $SOURCE" >&2; exit 1;
}
cd "$SOURCE"
[[ "$(git branch --show-current)" == main ]] || { echo "Please use git switch main first" >&2; exit 1; }
docker compose -p "$PROJECT" config -q
app_id="$(docker compose -p "$PROJECT" ps -q app)"
db_id="$(docker compose -p "$PROJECT" ps -q db)"
[[ -n "$app_id" && -n "$db_id" ]] || { echo "Existing app and SQL containers are required" >&2; exit 1; }
for cid in "$app_id" "$db_id"; do
  [[ "$(docker inspect -f '{{.State.Running}}' "$cid")" == true ]] || { echo "An existing container is stopped" >&2; exit 1; }
  [[ "$(docker inspect -f '{{index .Config.Labels "com.docker.compose.project"}}' "$cid")" == "$PROJECT" ]] || {
    echo "Unexpected Docker project name; refusing to deploy" >&2; exit 1;
  }
done
docker inspect "$app_id" "$db_id" | python3 -c '
import json,sys
app,db=json.load(sys.stdin)
a={m["Destination"]:m for m in app["Mounts"]}
d={m["Destination"]:m for m in db["Mounts"]}
for p in ("/app/wwwroot/uploads","/var/lib/techninxa/keys"):
    assert p in a and a[p]["Type"]=="volume", "Missing persisted application mount: "+p
assert "/var/opt/mssql" in d and d["/var/opt/mssql"]["Type"]=="volume", "Missing SQL data volume"
'
# Parse connection and port from validated Docker Compose configuration.
readarray -t settings < <(docker compose -p "$PROJECT" config --format json | python3 -c '
import json,re,sys
cfg=json.load(sys.stdin);env=cfg["services"]["app"]["environment"]
parts={}
for p in env.get("ConnectionStrings__DefaultConnection","").split(";"):
    if "=" in p:
        k,v=p.split("=",1);parts[k.strip().lower()]=v.strip()
db=parts.get("database") or parts.get("initial catalog") or ""
host=parts.get("server") or parts.get("data source") or ""
if not re.fullmatch(r"[A-Za-z][A-Za-z0-9_]*",db) or host.lower() not in ("db","db,1433"):
    sys.exit("Unsafe or external DB connection; inspect .env manually")
if "cytechbd.com" not in [x.strip() for x in env.get("AllowedHosts","").split(";")]:
    sys.exit("AllowedHosts is missing cytechbd.com")
ports=[str(p["published"]) for p in cfg["services"]["app"].get("ports",[]) if str(p.get("target"))=="8080"]
if len(ports)!=1 or not ports[0].isdigit():sys.exit("Cannot detect mapped HTTP port")
print(db);print(ports[0])
')
if (( ${#settings[@]} != 2 )); then echo "Invalid SQL configuration or HTTP port" >&2; exit 1; fi
db_name="${settings[0]}"
web_port="${settings[1]}"
printf 'Project: %s | DB: %s | Port: %s\n' "$PROJECT" "$db_name" "$web_port"
curl -fsS --max-time 15 "http://127.0.0.1:$web_port/health/ready" >/dev/null || {
  echo "Existing site is not ready. Investigate before changing it." >&2; exit 1;
}

stage=backup
mkdir -p "$BACKUP_ROOT"
BACKUP_DIR="$(mktemp -d "$BACKUP_ROOT/manpower-$STAMP-XXXXXX")"
chmod 700 "$BACKUP_DIR"
cp .env "$BACKUP_DIR/source.env"
chmod 600 "$BACKUP_DIR/source.env"
git rev-parse HEAD > "$BACKUP_DIR/target-commit.txt"
old_image="$(docker inspect -f '{{.Image}}' "$app_id")"
old_tag="techninxa-web:before-manpower-$STAMP"
docker image tag "$old_image" "$old_tag"
printf '%s\n' "$old_tag" > "$BACKUP_DIR/previous-image.txt"
echo "Backing up existing uploads and DataProtection keys..."
docker cp "$app_id:/app/wwwroot/uploads" "$BACKUP_DIR/uploads"
docker cp "$app_id:/var/lib/techninxa/keys" "$BACKUP_DIR/keys"
if docker exec "$app_id" sh -c 'test -d /app/App_Data/Manpower' >/dev/null 2>&1; then
  docker cp "$app_id:/app/App_Data/Manpower" "$BACKUP_DIR/manpower-evidence"
fi
echo "Backing up SQL Server and verifying database checksums..."
sql_file="cytech-$db_name-$STAMP.bak"
sql_path="/var/opt/mssql/backup/$sql_file"
docker exec -u 0 "$db_id" sh -c 'mkdir -p /var/opt/mssql/backup && chown 10001:0 /var/opt/mssql/backup && chmod 770 /var/opt/mssql/backup'
sqlcmd(){
  docker compose -p "$PROJECT" exec -T db sh -c \
    'SQLCMDPASSWORD="$MSSQL_SA_PASSWORD" exec /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -C -b -Q "$1"' sh "$1"
}
sqlcmd "BACKUP DATABASE [$db_name] TO DISK = N'$sql_path' WITH INIT, CHECKSUM, STATS=10;"
sqlcmd "RESTORE VERIFYONLY FROM DISK = N'$sql_path' WITH CHECKSUM;"
docker cp "$db_id:$sql_path" "$BACKUP_DIR/$sql_file"
[[ -s "$BACKUP_DIR/$sql_file" ]] || { echo "Empty SQL backup; aborting" >&2; exit 1; }
(cd "$BACKUP_DIR" && sha256sum "$sql_file" > sql-backup.sha256 && sha256sum -c sql-backup.sha256)
docker exec -u 0 "$db_id" rm -f "$sql_path"
echo "Backup verified: $BACKUP_DIR"

stage=build
docker compose -p "$PROJECT" build app
stage=migration
# Applies both EF migrations, without resetting existing administrator credentials.
docker compose -p "$PROJECT" run --rm --no-deps app --migrate
stage=restart
# Recreate app only; do not restart or remove the existing db/volumes.
docker compose -p "$PROJECT" up -d --no-deps app
stage=verification
ready=0
for attempt in $(seq 1 24); do
  if curl -fsS --max-time 8 "http://127.0.0.1:$web_port/health/ready" >/dev/null 2>&1; then
    ready=1;break
  fi
  sleep 4
done
[[ "$ready" == 1 ]] || { echo "New app readiness failed; inspect Compose logs" >&2; exit 1; }
root_code="$(curl -sS --max-time 15 -o /dev/null -w '%{http_code}' -H 'Host: cytechbd.com' "http://127.0.0.1:$web_port/")"
portal_code="$(curl -sS --max-time 15 -o /dev/null -w '%{http_code}' -H 'Host: cytechbd.com' "http://127.0.0.1:$web_port/manpower")"
register_code="$(curl -sS --max-time 15 -o /dev/null -w '%{http_code}' -H 'Host: cytechbd.com' -H 'X-Forwarded-Proto: https' "http://127.0.0.1:$web_port/manpower/register")"
[[ "$root_code" == 200 && "$portal_code" == 302 && "$register_code" == 200 ]] || {
  echo "HTTP checks failed: home=$root_code portal=$portal_code register=$register_code" >&2; exit 1;
}
echo "DEPLOYMENT VERIFIED: /, /manpower, /manpower/register"
echo "Backup: $BACKUP_DIR"
echo "Original app image: $old_tag"
echo "Visit https://cytechbd.com/manpower and copy backups off-server."

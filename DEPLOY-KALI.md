# Kali / Portainer deployment

This repository currently serves Cytech Engineering at the root and retains the Techninxa IT & IoT portfolio. The application uses .NET 10, SQL Server EF migrations and SignalR. Do not replace SQL Server with MariaDB without a separate tested migration project.

## First installation (Kali SSH)
Ensure Docker Compose v2, at least 2 GB available for SQL Server alone, sufficient disk and an unused host port (default 8105). The selected Docker subnet must not overlap an existing network. The SQL Server Express edition has capacity limits; verify licensing and sizing for production.

```sh
git clone https://github.com/techninxa2026-design/techninxa_web.git
cd techninxa_web
cp .env.example .env
chmod 600 .env
nano .env
docker compose config -q
docker compose build app
docker compose up -d --wait db
```

Replace both password placeholders with the same strong randomly generated password for the first database migration; set the real DNS names in ALLOWED_HOSTS. Do not paste secrets into GitHub or chat. For an existing database, restore and validate a backup before migrating; copy existing uploads into the app-uploads volume separately. Never run down -v on production.

```sh
read -r -p 'Admin email: ' BootstrapAdmin__Email
read -r -s -p 'New admin password (14+ characters): ' BootstrapAdmin__Password; echo
export BootstrapAdmin__Email BootstrapAdmin__Password
docker compose run --rm -e BootstrapAdmin__Email -e BootstrapAdmin__Password app --migrate
unset BootstrapAdmin__Email BootstrapAdmin__Password
docker compose up -d app
curl -fsS http://127.0.0.1:8105/health
curl -fsS http://127.0.0.1:8105/health/ready
```

Legacy plaintext admin credentials are deliberately rejected. The migration command can create or reset one named account with ASP.NET Identity password hashing. Reset any remaining legacy accounts using the same command. For an existing database inspect duplicates first. Use a separate limited SQL login for normal application traffic after initial migration (grant read/write on this database only); update APP_CONNECTION_STRING and recreate app. Use privileged credentials only for a one-off migration. SQL certificate validation is relaxed only for the private container connection; use a trusted certificate if DB is remote.

## Cloudflare / Portainer
Use the existing host-level cloudflared connector. Configure the public hostname (example dotnet.techninxa.com) with service HTTP http://127.0.0.1:8105. Enable HTTPS redirects at Cloudflare. The application trusts forwarded headers only from the configured Docker gateway. Check forwarded HTTPS and login over the public URL, not raw HTTP. If the tunnel is containerized rather than host-level, this loopback origin will not work; attach a suitable private network and explicitly configure that proxy's IP. No database port is published. Portainer can inspect the Compose containers, logs and named volumes; do not deploy a second copy of the same stack. For a Git-backed Portainer deployment use the same compose file, set variables securely, and run the migration command first.

## Release checks and updates
- Check GitHub Actions build and smoke test against a clean disposable SQL database before merge.
- Check the actual public domain and all interactive forms, admin actions, SignalR chat and uploads in a browser. Configure CHAT_USERNAME and CHAT_PASSWORD only if company chat is needed; keep them private.
- Confirm third-party product-image reuse permission and availability, public company information and placeholder content before publication.
- Back up SQL Server via native BACKUP DATABASE and securely copy persistent upload and key volumes; test restoration. Ensure key storage permissions remain private.
- Build a new image and run the one-off migration only after a backup; use versioned image tags in production and keep the prior image available. Rollback of incompatible schema requires restoring a tested backup.
- Monitor app and DB with Beszel/Portainer; alert on disk usage, restart loops and HTTP availability.

## Update the existing CytechBD installation

Run on Kali after taking a current SQL Server backup. The `techninxa_web` Compose project name selects the existing database, uploads and key volumes.

```bash
cd /srv/CYTECH_HOSTING/ASP.NET/cytechbd.com/source
git pull --ff-only origin main
docker compose -p techninxa_web build app
docker compose -p techninxa_web run --rm --no-deps app --migrate
docker compose -p techninxa_web up -d --no-deps app
curl -fsS --retry 10 --retry-connrefused http://127.0.0.1:8105/health/ready
```

The catalogue migration creates a new table and imports the 38 original sections on its first run. The team portfolio migration adds a link field and connects existing members to their published portfolios where the repo confirms the match. The update uses the existing admin accounts, projects, team records and upload volume. Use the database owner connection for the migration if the running site's SQL login has limited permissions.

On the dashboard, open **Teams → Edit** to update a member's photo or portfolio link. The public team cards use the uploaded photo and open the member's published portfolio or their Cytech profile. Keep the existing `app-uploads` volume mounted during the update.

## Set or reset an admin login

Run this in Bash on the Kali host, from the site source directory. Use an existing admin email to reset that account or an email you control to create a new admin. Choose a password of 14–128 characters. The password prompt keeps it off screen and out of shell history.

```bash
(
  read -r -p 'Admin email: ' BootstrapAdmin__Email
  read -r -s -p 'New admin password: ' BootstrapAdmin__Password
  echo
  export BootstrapAdmin__Email BootstrapAdmin__Password
  docker compose -p techninxa_web run --rm --no-deps \
    -e BootstrapAdmin__Email -e BootstrapAdmin__Password app --reset-admin
)
```

Sign in at <https://cytechbd.com/AdminAccess>. The dashboard links to **Manage Products**, portfolio projects, team members, time slots, holidays, meetings and client inquiries. Company chat uses its separate configured login.


## Safe existing-site manpower update (cytechbd.com)

Your already-live installation is at /srv/CYTECH_HOSTING/ASP.NET/cytechbd.com/source.
It uses the existing Docker Compose project techninxa_web, SQL Server, uploads,
encryption keys, Cloudflare Tunnel and port 8105. Do NOT create a second Compose
project, reset the administrator, replace the SQL data volume, or run down -v.

On the Kali laptop:

~~~bash
cd /srv/CYTECH_HOSTING/ASP.NET/cytechbd.com/source
git fetch origin
git switch main
git pull --ff-only origin main
bash -n scripts/deploy-manpower-kali.sh
bash scripts/deploy-manpower-kali.sh
~~~

The checked-in deployment script refuses to proceed unless:
- The existing app and db containers belong to project techninxa_web and run.
- SQL Server, app uploads and encryption keys have persistent Docker volumes.
- APP_CONNECTION_STRING points to the existing internal db service.
- AllowedHosts contains cytechbd.com and the original site passes readiness.

Before any rebuild or migration, the script backs up the existing private
.env, uploads, DataProtection keys, any prior Manpower evidence, and makes a
SQL Server native BACKUP DATABASE using WITH CHECKSUM. It runs RESTORE
VERIFYONLY, copies the backup to the Kali host, verifies its SHA-256 and
retains the old application image under a timestamped tag. It then builds
the new .NET 10 app (with Tesseract English OCR and ImageMagick), applies
EF Core migrations to both DB contexts without resetting the admin, and
recreates only the app container. It keeps the original db and volumes.

Backups are stored in a timestamped folder under the current user's
~/cytech-deployment-backups directory (or wherever you securely copy them).
Copy that folder off the laptop as well; a same-disk backup does not
protect against whole-device failure.

After success, verify:

~~~bash
docker compose -p techninxa_web ps
curl -fsS http://127.0.0.1:8105/health/ready
curl -I https://cytechbd.com/manpower
docker compose -p techninxa_web logs --tail=100 app
~~~

Also test registration, role-scoped group visibility, chat, public work
notices, real permit OCR (printed 16385 sample), attendance, engineer
approval, payroll and print pages through HTTPS. The readiness probes
do not replace functional acceptance tests. The web portal is persisted
in SQL Server, but does NOT yet synchronize offline Flutter phone data.

CAUTION: A schema migration cannot be safely undone only by switching the
Docker image tag. For full rollback, use the saved image together with a
tested SQL Server database and attachment restore. Review these backups
before any manual restoration.

# Cytech Manpower — permanent Engineer-owned workforce

## Business rule

A worker can be permanently associated with exactly one Engineer, company, and
work location at a time. The flag is **off by default** for every existing worker.
An assigned Engineer may check **Make permanent** next to the selected worker in
the Public notice composer. The claim and booking are committed in one SQL Server
SERIALIZABLE transaction; another Engineer cannot claim the same worker.

This is a workforce scheduling rule, not a constraint on the worker's legal right
to resign or work elsewhere. Admin can view audit history but cannot grant
authorization on behalf of an active owning Engineer.

A permanent worker may be booked at their registered company *and exact location*
without an extra approval. They may also be booked elsewhere when their owning
Engineer directly publishes that notice. Any other publisher, including Admin and
Supervisor, must request one-time permission for **that worker, requester, team,
company, location, and date**. The owning Engineer can approve or reject; the
first successful booking consumes the approval and older/pending/rejected requests
cannot be replayed. Approval does not bypass duplicate-booking or approved-leave
checks. A second booking for the same day remains forbidden.

Only the owning Engineer can remove permanent status. Release is audited and
invalidates outstanding pending/unused approvals. Existing notices, payroll,
permits, appeals, and account-deletion history remain intact.

## Web workflow

1. Engineer opens **Public notices**, chooses their team, company, location,
   date and workers, then checks **Make permanent** on eligible workers.
2. A scheduling manager attempting another company/site receives a conflict.
   They submit the same form with **Request Engineer approval** instead of
   publishing a notice.
3. The owning Engineer sees requests under **Permanent workers & site
   approvals**, approves/rejects, and can select **Remove permanent** if ending
   the assignment.
4. The requester publishes the notice after approval. Status changes to
   **used**, and availability is updated for that date.

Browser POSTs require anti-forgery tokens. API endpoints use revocable bearer
sessions: GET /permanent-work, POST /permanent-work/toggle,
POST /permanent-work/requests, POST /permanent-work/requests/{id}/review.

Privacy: the requesting Supervisor/Engineer only sees their own request
destination and status, **never another Engineer's original company/location**.
Owner sees their workers and incoming requests, Admin sees audit history,
Members have no access to these endpoints.

## Data and rollout

Migration: `20261213000100_ManpowerPermanentWorkers`. Adds
`MmPermanentWorkers` (filtered unique active WorkerId) and
`MmPermanentWorkRequests` with row-version conflict checks and request status.

Release order: deploy the web/API and migrations first, then trigger and publish
signed Android `v1.4.4` (build `10`) using the **same keystore** as previous
production downloads. Do not use a debug APK for public downloads.

On Kali, after the web PR is merged:

```bash
cd /srv/CYTECH_HOSTING/ASP.NET/cytechbd.com/source
git switch main
git pull --ff-only origin main
sudo env -u DOCKER_HOST -u DOCKER_CONTEXT -u CONTAINER_HOST DOCKER_HOST=unix:///var/run/docker.sock bash scripts/deploy-manpower-kali.sh
```

When the Android `main` branch is merged and its CI is green:

```bash
cd /srv/CYTECH_HOSTING/ASP.NET/cytechbd.com/source
bash scripts/publish-manpower-android-kali.sh
```

The publishing script triggers GitHub's **signed** v1.4.4 workflow, waits for
the release, validates the archive and checksum, backs up the old APK, installs
the new APK in the persistent `uploads` volume, and byte-compares the public
`https://cytechbd.com/download-app` download. No release is considered ready
until the public-byte comparison succeeds.

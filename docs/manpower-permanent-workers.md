# Permanent workers — Create/Edit Team workflow

The **Permanent** checkbox belongs in **Teams → Create Team / Edit Team**
beside each registered worker. It is not a work-notice field.

## Workflow

1. **Admin** opens **Teams**, creates/edits a team and checks each worker who
   should belong to the team.
2. Next to the member checkbox is a separate **Permanent** checkbox.
   The permanent checkbox is enabled only for selected members.
3. When at least one member is permanent, Admin chooses **Responsible
   Engineer** from the selected registered Engineers in the team.
   Engineer eligibility accepts an active account requested as Engineer or
   one with an active group Engineer role. An Engineer cannot own themselves.
4. Clicking **Create Team / Save changes** persists membership, permanent
   designations and Engineer owner together in a SERIALIZABLE transaction.
5. Outside bookings by other publishers require the responsible Engineer to
   approve that **worker + requester + team + company + site + date**.
   Owner Engineer may publish directly. Same-day duplicate bookings and
   approved leave are blocked independently.
6. The owning Engineer reviews requests in **Public Notices → Permanent
   workers & site approvals** on web or Android.
7. **Edit Team**: uncheck Permanent to release a worker; removing the worker
   from that team or deleting the team also releases them. Pending or unused
   Engineer approvals are invalidated on release. Marking again requires an
   active Engineer and no conflicting future outside booking.

Permanent membership has **no fixed company or location**: it is attached to
the team and its responsible Engineer. Unlike older site-based records,
therefore no company/location match implicitly grants outsider permission.
Legacy site-based records remain auditable and keep their old rules until
manually released. An active worker can only have one active permanent owner.
An old Android client that doesn't include permanent flags will preserve
existing flags for retained team members rather than silently clearing them.
Old clients cannot make someone permanent through a notice request.

## Role safeguards

- Only Admin can change team permanent flags.
- Only the assigned, active Engineer may approve/reject outside requests.
- A Supervisor/other Engineer/Admin cannot bypass approval by editing a
  client checkbox or using the REST API.
- Another team's Engineer and non-Admin mobile bootstrap cannot access the
  owner's private permanent roster.
- All changes are authenticated, authorized, audited and SQL transactional.
- Admin may uncheck/remove permanent at the source, but cannot
  impersonate the owner to approve a temporary outside assignment.

## Version and deployment order

Web/API and SQL migration first, then signed **Android v1.4.5+11** using the
existing production keystore, and finally the downloaded APK must match the
published GitHub release checksum.

On Kali (after both PRs merge and CI succeeds), deploy the web first:

```bash
cd /srv/CYTECH_HOSTING/ASP.NET/cytechbd.com/source
git switch main
git pull --ff-only origin main
sudo env -u DOCKER_HOST -u DOCKER_CONTEXT -u CONTAINER_HOST DOCKER_HOST=unix:///var/run/docker.sock bash scripts/deploy-manpower-kali.sh
```

After the deployment prints `DEPLOYMENT VERIFIED`, publish Android:

```bash
cd /srv/CYTECH_HOSTING/ASP.NET/cytechbd.com/source
bash scripts/publish-manpower-android-kali.sh
```

The publishing script invokes the signed release workflow for v1.4.5,
verifies checksum and APK archive, creates a backup and installs the installer
to the persistent uploads volume; then byte-compares the public
https://cytechbd.com/download-app response. It is not a debug APK.

# Cytech Manpower — select Teams inside Group (web and Flutter)

## Correct workflow

1. **Admin** creates one or more Teams and selects registered workers in
   **Teams → Create/Edit Team**. Permanent workers remain managed there.
2. Admin opens **Groups & chat → People → Assign existing teams to this group**.
3. Admin selects one or more **created Teams**, not individual workers.
   The form shows team names and member counts, an assignment date and a
   group-role policy. **Registered role** explicitly grants each worker their
   account's registered Supervisor/Engineer/Member role for this group.
   An explicit role policy can instead grant one role to all members of a Team.
4. The system persists a Group ↔ Team link and materializes the team's
   **active, non-admin worker members** into existing `MmAssignments`.
   These assignments are used by all existing chat, attendance, engineer
   approval, issues, notices and group access controls.
5. **Edit Team** synchronizes added/removed workers to every group linked
   to that Team. **Delete Team** removes those links and recalculates group
   memberships; groups, archived attendance, permit photos and payroll
   histories are retained.
6. Removing a linked Team from a group removes its workers **only when they
   are not still members of another linked Team**. Shared workers appear
   exactly once in group access.
7. Admin can view all team links; a non-admin mobile bootstrap exposes
   only their effective group membership, not the Admin's team-link editor.

## Compatibility and safeguards

The database migration `20261213000300_ManpowerGroupTeams` creates
`MmGroupTeams` with a unique GroupId + TeamId index and restricted FKs.
It is additive; legacy groups' personal assignments are left intact
until Admin explicitly chooses their source Teams. The first team-based
save intentionally replaces that group's **live access roster** with the
selected Team memberships; historic official records remain unchanged.

Team role precedence for a worker appearing in multiple linked Teams:
Engineer > Supervisor > Member. The same Team cannot be linked twice.
Workspaces with linked Teams reject the legacy one-person assign/remove
endpoints so older clients cannot bypass the link model. For now, older
unlinked groups retain the legacy endpoints for compatibility.

The web Admin uses antiforgery-protected POSTs `groups/teams/save` and
`groups/teams/remove`. Flutter Admin uses atomic bearer-authenticated
`PUT /api/v1/manpower/groups/{groupId}/teams` with
`{"teams":[{"teamId":"...","role":"auto","assignedOn":"YYYY-MM-DD"}]}`.
The response includes the current synchronized memberCount.
Only Admin can modify group links.

## Release and Kali deployment

Deploy web/API + migration first, then publish the signed Flutter
**v1.4.6+12** APK using the same established production signing key:

```bash
cd /srv/CYTECH_HOSTING/ASP.NET/cytechbd.com/source
git switch main
git pull --ff-only origin main
sudo env -u DOCKER_HOST -u DOCKER_CONTEXT -u CONTAINER_HOST DOCKER_HOST=unix:///var/run/docker.sock bash scripts/deploy-manpower-kali.sh
```

After `DEPLOYMENT VERIFIED`, as the normal `kali` account:

```bash
cd /srv/CYTECH_HOSTING/ASP.NET/cytechbd.com/source
bash scripts/publish-manpower-android-kali.sh
```

The publisher triggers GitHub's signed-release workflow, validates
the APK and SHA-256 checksum, preserves a previous installer backup,
installs to the persistent uploads Docker volume and byte-compares
the public `https://cytechbd.com/download-app` response.

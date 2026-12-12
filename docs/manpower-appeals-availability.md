# Manpower appeals, Engineer notices and availability

This is an additive MVC/API release. Deploy the **web/API and SQL migration before releasing
Android 1.4.3**. The source-of-truth is SQL Server. No Flutter-side confirmation counts
as committed until the server returns success.

## Role matrix

| Capability | Member in a group | Engineer in a group | Supervisor in a group | Manpower Admin |
|---|---|---|---|---|
| Submit/cancel own pending appeal | Yes | Only if also Member elsewhere | Only if also Member elsewhere | No |
| Engineer review | No | Own assigned group only | No | No (Admin is second stage) |
| Final Admin review | No | No | No | Yes, after Engineer approval |
| Publish work notice | No | Yes | Yes | Yes |
| View daily availability | No | Yes | Yes | Yes |
| See other team's assignment/client details | No | No | No | Admin sees identified active teams |

The assignment role recorded against an **active group** is authoritative. Requested
registration roles do not grant privileges. A person may have different roles in multiple groups.

## Appeals

Member chooses a group in which they are assigned as Member, a date (last seven to next ninety
days), and one of the approved categories: illness, family emergency, urgent personal matter,
medical appointment, transport disruption or other. Other needs an explanation of at least five
characters. Only one unresolved request per member/group/date is allowed.

States:

- `pending_engineer`: submitted; only assigned group Engineer can approve/reject.
- `pending_admin`: Engineer approved; **not final**; Admin can approve/reject.
- `approved`: both Engineer and Admin approved; affects availability.
- `rejected`: either reviewer rejected; terminal.
- `cancelled`: member cancelled while waiting for either decision; terminal.

The database records stage reviewers and timestamps, protects concurrent updates with
rowversion, and preserves historical appeal records after worker-account deletion.
SQL-backed notifications target Engineer/Admin on submission and the member on decisions.
The MVC portal offers an appeal popup on Overview and role-dependent Appeals review cards.
Android exposes the identical states through bearer-authenticated API endpoints.

## Notices and date conflicts

New notice forms select a team and specific workers belonging to it. Confirmed work notices
reserve each selected worker for their entire `WorkDate`; conflicting notices or fully
approved leave generate **409 Conflict**. Legacy notices without team ownership still block
the date and remain private. Team deletion does not erase historical notice bookings.

Workers in daily availability return `available`, `assigned` or `approved_leave`.
The service returns a team name only if *all* bookings are for one team the viewer is
authorized to inspect. Cross-team viewers receive an unavailable indicator only. The
back-end, not a hidden Flutter/web label, enforces this privacy.

## API and forms

`GET /api/v1/manpower/appeals`, `POST /appeals`,
`POST /appeals/{id}/cancel`, `POST /appeals/{id}/engineer`,
`POST /appeals/{id}/admin`, `GET /availability?date=yyyy-MM-dd`.
Work notices use `POST /notices` and a `teamId`.

MVC: `/manpower?tab=appeals`, `/manpower?tab=availability&date=yyyy-MM-dd`
and the corresponding CSRF-protected appeal form actions.

## Release sequence

1. Check all CI jobs, including isolated SQL migrations, Flask-free Python API smoke
   checks, role-gated browser tests, and Flutter widget/debug build checks.
2. Merge reviewed web PR, then deploy with `scripts/deploy-manpower-kali.sh` on the
   existing Cytech Kali Docker host. That script validates the host configuration,
   backs up persistent uploads/keys and SQL, migrates, rebuilds and tests readiness.
   Never use `docker compose down -v`.
3. Test Admin, Supervisor, Engineer and Member in the **live** environment using
   separate accounts, multiple teams and work dates. Verify pending/rejected/approved
   decisions and no disclosure of other teams' work details.
4. Merge Android PR and distribute a signed **v1.4.3+9** APK built with the existing
   production key. The website's official `/download-app` endpoint serves the signed
   APK from persistent uploads; do not replace it with a debug build.

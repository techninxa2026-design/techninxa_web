# Cytech Manpower — production web + Android integration

This document describes the **separate** Manpower web portal and API implemented alongside the existing CytechBD MVC website.

## Architecture and identity

- Public web portal: `https://cytechbd.com/manpower` (`/manpower/login`, `/manpower/register`).
- Production Android API: `https://cytechbd.com/api/v1/manpower`.
- Existing Compose project `techninxa_web`; SQL Server `Techninxa`; separate `Mm*` tables and `__ManpowerMigrationsHistory`.
- Web and Android read and write the **same** SQL Server records. The Android app does not import old offline demo datasets; device-local sample data must never be copied to production payroll.
- Corporate site admin retains its existing `/AdminAccess` login. Only the corporate admin can grant/revoke **Manpower Admin** to a password-protected worker in **Manpower → Accounts & payroll → Worker rates & accounts**. No global default "admin" account or password is created.
- Worker login (including Manpower Admin) is shared between web and Android. Each registered worker has a securely hashed password.
- API uses a cryptographically random 256-bit bearer token; only SHA-256 of the token is stored in the additive `MmApiSessions` table. Sessions expire after 12 hours and are revocable by logout, password reset or loss of Manpower Admin grant (for that account). Android stores the bearer token with `flutter_secure_storage`. All network calls require HTTPS.
- The corporate admin web cookie is **not** a mobile API credential. API authorizes every operation using the active worker identity loaded from SQL Server.

## Roles and access policies

| Role | Scope | Privileges |
| --- | --- | --- |
| Corporate admin | Separate existing site login | Manage company site; grant/revoke Manpower Admin; use Manpower portal |
| Manpower Admin | Global Manpower role granted by corporate admin | Manage workers, rates, teams, groups, assignments, notices, attendance, payroll, records, prints, complaints |
| Supervisor | Per group | View assigned group, chat, publish attendance with verified Work Permit, publish targeted notices, resolve complaints |
| Engineer | Per group | View group/chat, raise complaints, review and individually approve current attendance only in assigned group; cannot approve own authored report |
| Member | Per group | View assigned group/chat, attendance details and targeted notices; no approvals or administrative writes |

One worker may have different roles in different groups; group permissions are resolved for each request. Unassigned workers cannot read private group data or uploads. Existing corporate administrator account has web-only Manpower admin access, not automatic mobile access.

## API contract (v1)

All endpoints below are relative to `/api/v1/manpower`. All protected routes require `Authorization: Bearer <token>`. Requests are JSON unless marked multipart. Error responses use appropriate 400/401/403/404/409/429 statuses.

| Method | Endpoint | Access and purpose |
| --- | --- | --- |
| POST | `/auth/register` | Public signup (name, username, password; creates a Member with no role) |
| POST | `/auth/login` | Password verification; returns bearer, expiry and user |
| POST | `/auth/logout` | Revoke current bearer session |
| GET | `/auth/me` | Current user and group roles |
| GET | `/bootstrap` | Role-filtered SQL snapshot for UI, excludes protected wage amounts for nonadmins |
| GET | `/users` | Manpower Admin directory, including legacy removed accounts pending permanent deletion |
| DELETE | `/users/{id}` | Manpower Admin permanently deletes a non-admin account and access links; business history is retained |
| POST/DELETE | `/teams`; `/teams/{id}` | Manpower Admin team CRUD |
| POST | `/groups` | Manpower Admin group create/update |
| POST | `/groups/{id}/archive` | Archive; retains historical payroll/evidence |
| POST | `/groups/assign` | Assign team workers to Supervisor/Engineer/Member |
| DELETE | `/groups/{id}/members/{personId}` | Remove group assignment |
| POST/GET | `/groups/{id}/messages`; `/groups/{id}/events` | Member chat / group events |
| POST | `/groups/{id}/complaints` | Engineer complaint |
| POST | `/groups/{id}/complaints/{complaintId}/status` | Supervisor/Admin status updates |
| POST | `/notices` | Admin/Supervisor targeted notice |
| POST | `/workers` | Admin create/edit worker with initial password and current rate |
| POST | `/settings/overtime` | Admin future-shift OT multiplier (1.0, 1.5, 2.0) |
| POST | `/attendance/scan` | Multipart PTW photo preview; requires eligible publisher |
| POST | `/attendance/publish` | Multipart PTW + lines JSON + confirmed 5-digit code; record latest group/date and preserve audit trail |
| POST | `/attendance/{id}/approve` | Assigned engineer approves current report once |
| GET | `/attendance/{id}/permit` | Authenticated private evidence image |
| GET/POST | `/groups/{id}/image` | Private cover retrieval / Admin upload |
| GET | `/payroll?month=yyyy-MM&groupId={guid}` | Manpower Admin gross wage ledger |

Example for attendance publication: `multipart/form-data` fields `groupId`, `workDate` (`yyyy-MM-dd`), `confirmedCode`, `permit` (photo), and `linesJson` containing `[{"personId":"<guid>","present":true,"hours":8.5}]` for **all** assigned workers. The backend independently runs OCR, verifies serial, validates hours and roles, and commits records to SQL. The app's ML Kit preview alone does not authorize publication.

## Release, safety and verification

1. Inspect the feature PR and await the full ASP.NET Core CI (isolated SQL Server, all MVC+API smoke tests). Do not deploy an unverified change.
2. Keep existing Kali server, Docker project `techninxa_web`, Cloudflare Tunnel, port `8105`, persistent uploads/DataProtection/SQL/Manpower volumes. **Never run `docker compose down -v` in production.**
3. Existing source checkout is `/srv/CYTECH_HOSTING/ASP.NET/cytechbd.com/source`. Its working tree may contain an earlier **local Dockerfile HTTPS workaround**, so preserve/diff it rather than forcing a checkout.
4. After review and merge, execute the checked-in `scripts/deploy-manpower-kali.sh` using your working `sudo docker --host unix:///var/run/docker.sock` context. That script backs up current SQL, evidence, keys, uploads, and the previous image before migration and restarting only `app`. Test an off-laptop copy and restoration.
5. Verify `https://cytechbd.com/manpower/register` and `/manpower/login`, both web roles and the new `/api/v1/manpower/auth/login` on HTTPS; run registration, group permissions, PTW OCR, attendance, approval, corrected report, historical records, monthly payroll and evidence downloads.
6. Only after the backend is live, test the Android PR on a physical device over mobile data with real non-demo credentials, then merge/release the Android APK. Signed Play Store builds require your existing signing configuration, not a CI debug APK.

**Not automatically implemented:** backfilling old device-only `shared_preferences` demo records; external push notifications; bank payments or legally certified payslips. Payroll outputs are estimated gross earnings, not payment confirmation.

## Recovery

Existing administrator credentials are preserved. The new additive migration does not reset them. Historical attendance is retained when a group is archived. SQL backups **and** the private evidence volume must be copied off the Kali laptop; restoring an old image without a compatible SQL snapshot is not a complete rollback.

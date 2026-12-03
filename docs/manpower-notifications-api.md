# Manpower notifications

The ASP.NET MVC portal and Flutter app share notification records in the Manpower SQL database. Every API request below uses the existing Manpower bearer token and `/api/v1/manpower` API root.

## Routes

| Method | Path | Access | Purpose |
| --- | --- | --- | --- |
| `GET` | `/notifications?unreadOnly=false&take=100` | Any signed-in worker | Read the caller's notification inbox and unread count. `take` is capped at 200. |
| `GET` | `/notifications/sent?take=100` | Manpower Admin | Read the caller's sent announcements with recipient, read, and unread totals. `take` is capped at 200. |
| `POST` | `/notifications` | Manpower Admin | Send an update to all active workers, one active group, or selected active workers. |
| `POST` | `/notifications/{id}/read` | Recipient | Mark one notification as read. |
| `POST` | `/notifications/read-all` | Signed-in worker | Mark the caller's unread notifications as read. |
| `POST` | `/notifications/devices` | Signed-in Android app | Register or refresh the caller's Firebase Installation ID (FID). |
| `POST` | `/notifications/devices/unregister` | Signed-in Android app | Remove the caller's FID during app logout. |

`GET /notifications` returns `{ "unreadCount": 2, "notifications": [...] }`. Each row includes `id`, `title`, `message`, `category`, `priority`, `audienceType`, optional `groupId` and `groupName`, `createdByName`, `createdAt`, `isRead`, and optional `readAt`.

`GET /notifications/sent` returns `{ "notifications": [...] }`. Each row includes the announcement fields plus `recipientCount`, `readCount`, and `unreadCount`; only announcements authored by the authenticated administrator are returned.

## Send request

```json
{
  "title": "Site schedule update",
  "message": "The project briefing will begin at 9:30 AM tomorrow.",
  "category": "operations",
  "priority": "important",
  "audience": "group",
  "groupId": "<active-group-guid>",
  "recipientIds": []
}
```

Categories are `general`, `operations`, `maintenance`, and `safety`. Priorities are `normal`, `important`, and `urgent`. Audience is `all`, `group`, or `people`. For `people`, send `recipientIds` with 1–500 active worker IDs. For `group`, send an active `groupId`; the recipient list is snapshotted at send time. `recipientIds` is ignored for `all` and `group`.

The server stores one notification and a private recipient/read receipt per worker. Workers can only read or change their own receipts. Only Manpower Admin can send system updates. MVC uses the same service and tables, so messages and read status are shared between the portal and app.

## Android push delivery

Every newly saved notification receipt creates a SQL-backed push outbox job in the same save. This includes notifications created by MVC and by the versioned API, so a published notice or role-based activity reaches the signed-in Android devices of only its stored recipients. Browser push is not enabled. The existing in-app inbox remains the durable source of history and read status.

The Android app registers its Firebase Installation ID (FID) with `POST /notifications/devices` after an authenticated session and notification permission are granted. It removes that FID with `POST /notifications/devices/unregister` on logout. The server stores the FID for delivery, indexes it using a SHA-256 hash, and never returns it from the API. A FID registering under a different account on the same phone is reassigned to that account. Existing legacy FCM registration tokens remain deliverable during migration.

Both device routes accept `{"fid":"<firebase-installation-id>"}` and return `204 No Content` when successful. For older app builds only, `{"token":"<legacy-fcm-registration-token>"}` remains supported. The routes require the existing Manpower bearer session.

To enable the server transport, create a Firebase service-account JSON key and place it in the app's persistent `app-keys` volume as `/var/lib/techninxa/keys/firebase-service-account.json`. Set `FIREBASE_PROJECT_ID` in the deployment environment to the matching Firebase project ID, then recreate the app container. Do not commit or paste the service-account JSON into Git or application logs. If credentials are absent, the website/API and inbox continue to work while the worker leaves push jobs queued; jobs older than seven days expire.

## Automatic role-based activity

Business actions in either MVC or the mobile API add activity notifications to the same database. Each event snapshots active person IDs, so users only see alerts that were routed to their account.

| Event | Recipients |
| --- | --- |
| New web or Android registration | Active Manpower Admin accounts; the alert says which role was requested and that team/group assignment is pending. |
| Admin-created worker account, account approval, team/group membership or role change | The affected worker; other active admins receive an activity alert when an account is created or group access changes. |
| Hourly rate or overtime policy change | The affected worker for an individual rate change; all active workers and admins for a changed overtime multiplier. |
| Work notice published | Selected workers and active admins. |
| Attendance published | Assigned workers, assigned engineers with a review request, and active admins. |
| Attendance approved by an engineer | The publisher, group supervisors and active admins. |
| Issue submitted by an engineer | Group supervisors and active admins; status changes go to the issue author. |
| Team/group changes, account removal and inventory/supplier/stock changes | Affected workers and/or active admins, depending on the action. |

Chat messages stay in the group conversation to avoid turning every chat post into a duplicate system alert. The corporate administrator view aggregates admin activity; worker accounts keep their own delivery and read receipts.

This is an in-app inbox with unread badges. It refreshes while the web page is open and through the Android app's existing foreground sync. Android OS push uses Firebase Cloud Messaging when the client and server are configured; chat messages remain in group conversations and do not create system alerts.

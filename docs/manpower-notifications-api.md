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

This is an in-app inbox with unread badges. It refreshes while the web page is open and through the Android app's existing foreground sync. OS push delivery is not configured by these routes.

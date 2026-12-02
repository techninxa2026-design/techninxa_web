# Manpower notifications

The ASP.NET MVC portal and Flutter app share notification records in the Manpower SQL database. Every API request below uses the existing Manpower bearer token and `/api/v1/manpower` API root.

## Routes

| Method | Path | Access | Purpose |
| --- | --- | --- | --- |
| `GET` | `/notifications?unreadOnly=false&take=100` | Any signed-in worker | Read the caller's notification inbox and unread count. `take` is capped at 200. |
| `POST` | `/notifications` | Manpower Admin | Send an update to all active workers, one active group, or selected active workers. |
| `POST` | `/notifications/{id}/read` | Recipient | Mark one notification as read. |
| `POST` | `/notifications/read-all` | Signed-in worker | Mark the caller's unread notifications as read. |

`GET /notifications` returns `{ "unreadCount": 2, "notifications": [...] }`. Each row includes `id`, `title`, `message`, `category`, `priority`, `audienceType`, optional `groupId` and `groupName`, `createdByName`, `createdAt`, `isRead`, and optional `readAt`.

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

This is an in-app inbox with unread badges. It refreshes while the web page is open and through the Android app's existing foreground sync. OS push delivery is not configured by these routes.

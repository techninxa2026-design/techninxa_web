# Manpower inventory API

All inventory routes are admin-only and use the Manpower bearer token. Send
`Authorization: Bearer <token>` with each request. A signed-in worker without
Manpower administrator access receives `403`; a missing or expired token gets
`401`. The API root is `/api/v1/manpower`.

## Items

| Method | Path | Purpose |
| --- | --- | --- |
| `GET` | `/inventory/items?includeArchived=false&q=` | List items; optional search matches product, supplier name, and supplier address. |
| `GET` | `/inventory/items/{id}` | Read one item. |
| `POST` | `/inventory/items` | Create an item using multipart form data. |
| `PUT` | `/inventory/items/{id}` | Edit item and supplier details using multipart form data. |
| `DELETE` | `/inventory/items/{id}` | Permanently delete a never-used zero-stock item, or archive an item with history once its stock and open issues are cleared. |
| `POST` | `/inventory/items/{id}/restore` | Restore an archived item. |
| `GET` | `/inventory/items/{id}/photo` | Read the private product photo. |
| `GET` | `/inventory/items/{id}/business-card` | Read the optional private supplier business card. |

Create form fields: `name`, `unitPrice`, `initialQuantity`, required `photo`, and
either `supplierId` or the backwards-compatible `shopName` and `shopAddress`
fields. `businessCard` remains optional. Update fields: `name`, `unitPrice`,
either `supplierId` or `shopName` and `shopAddress`, optional replacement
`photo`, optional replacement `businessCard`, `removeBusinessCard` and the latest
`rowVersion` from the item response. Existing Flutter versions may omit
`unitPrice`; those items return `unitPrice: null` until an administrator records
the price. New clients should send `unitPrice` as a decimal with up to two places.
Images must be JPG, PNG or WEBP and no larger than 5 MB. Item details never
directly change stock.

Item responses include `supplierId`, `supplierName`, `supplierAddress`,
`unitPrice`, and the legacy `shopName` / `shopAddress` aliases. This lets older
mobile builds keep working while newer clients use stable supplier IDs.

## Suppliers

All supplier endpoints require the same administrator bearer token as inventory
items. A supplier profile is unique by normalized name and address. Existing
inventory rows are linked to supplier profiles by the database migration.

| Method | Path | Purpose |
| --- | --- | --- |
| `GET` | `/inventory/suppliers?q=&stock=all&take=300` | Search supplier name/address or linked product name, supplier fields, exact unit price, and exact quantity. `stock` supports `all`, `in-stock`, `out-of-stock`, `archived`, and `no-active-products`; `take` is 1–500. |
| `GET` | `/inventory/suppliers/{id}?q=&filter=active&take=500` | Read a supplier profile and its products. Product search includes name, supplier fields, exact unit price, and exact quantity. Product `filter` supports `active`, `in-stock`, `out-of-stock`, `archived`, and `all`. |
| `POST` | `/inventory/suppliers` | Create `{ "name": "...", "address": "..." }`. Duplicate normalized profiles return `409`. |
| `PUT` | `/inventory/suppliers/{id}` | Update `{ "name": "...", "address": "...", "rowVersion": "..." }`. Existing linked products receive the new supplier name/address; movement snapshots remain unchanged. |
| `DELETE` | `/inventory/suppliers/{id}` | Delete only when no inventory item or history is linked; otherwise returns `409`. |

Supplier list results include product counts, available units, unpriced product
count, and estimated stock value in BDT. The estimate multiplies each active
item's current quantity by its item-level unit price. It is a reference amount,
not a batch-cost accounting ledger. `estimatedStockValue` is the preferred
response field; `inventoryValue` is kept as an alias. This contract is ready
for the Flutter supplier directory and detail screens.

## Stock ledger

| Method | Path | Purpose |
| --- | --- | --- |
| `GET` | `/inventory/movements?itemId={id}&take=100` | Read recent append-only stock activity. |
| `GET` | `/inventory/issues/open?take=100` | Read issues that still need correction or reconciliation. |
| `POST` | `/inventory/items/{id}/stock/receive` | Add a stock receipt. |
| `POST` | `/inventory/items/{id}/stock/issues` | Issue available units to a named recipient. |
| `POST` | `/inventory/issues/{issueId}/correct` | Correct a mistaken issued quantity. |
| `POST` | `/inventory/issues/{issueId}/settle` | Record used and returned quantities. |

Stock requests use JSON. Each must include a new, non-empty `requestId` UUID;
retries must reuse that same UUID and the same request body. Replaying an
identical request is safe and returns `replayed: true`.

Replace each `requestId` below with a UUID generated once for that operation.
Keep it unchanged if the client retries the same request.

Receive stock:

```json
{ "quantity": 10, "reason": "Purchase", "requestId": "<uuid>" }
```

Issue stock:

```json
{ "quantity": 4, "recipientName": "Worker name", "reason": "Site work", "requestId": "<uuid>" }
```

Correct a mistaken issue from four units to three:

```json
{ "targetQuantity": 3, "reason": "One extra unit was selected", "requestId": "<uuid>" }
```

Reconcile four issued, two used and two returned:

```json
{ "usedQuantity": 2, "returnedQuantity": 2, "reason": "Work completed", "requestId": "<uuid>" }
```

For a quantity correction, send `targetQuantity` and a required `reason`. If
four units were issued but only three should have been, set `targetQuantity` to
`3`; one unit is returned to available stock and the original issue stays in
history. For final reconciliation, send `usedQuantity` and `returnedQuantity`.
If four units were issued, two used and two returned, send `2` and `2`; two
units are added back to available stock. The two workflows cannot double-count
the same units: corrections cannot reduce an issue below its already-recorded
used or returned quantity.

Responses use camelCase JSON. Item responses include `quantityOnHand`,
`isArchived`, `rowVersion`, `photoUrl`, and nullable `businessCardUrl`. Stock
command responses include the updated `item`, the appended `movement`, and
`replayed`. Invalid input returns `400`, unavailable stock or stale versions
return `409`, and missing records return `404`.

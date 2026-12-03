# Manpower worker rates

The Manpower admin web page and Android app use the same hourly-rate field on
`MmPeople`. These endpoints are admin-only and require the Manpower bearer token
in `Authorization: Bearer <token>`. A missing or expired token receives `401`;
a signed-in non-admin receives `403`.

## List paid workers

`GET /api/v1/manpower/admin/worker-rates`

Returns non-deleted, non-admin members and supervisors, including inactive
accounts. Each row contains `id`, `name`, `username`, `role`, `hourlyRate`,
`isActive`, and `company`. The company label comes from the worker's latest
assigned work notice. If no notice has a company, it falls back to active group
assignments and then team names. `rateUnit` is `BDT/hour`. `effectivePolicy`
explains that saved attendance rate snapshots are not recalculated.

Example response:

```json
{
  "workers": [
    {
      "id": "00000000-0000-0000-0000-000000000001",
      "name": "Example Worker",
      "username": "worker@example.com",
      "role": "supervisor",
      "hourlyRate": 250.00,
      "isActive": true,
      "company": "Example Company · Dhaka"
    }
  ],
  "rateUnit": "BDT/hour",
  "effectivePolicy": "Rate changes apply to future attendance. Existing attendance keeps its saved rate snapshot."
}
```

## Update one rate

`PUT /api/v1/manpower/admin/worker-rates/{workerId}`

Send JSON with only `hourlyRate`, for example `{"hourlyRate":275.50}`. The
endpoint accepts BDT/hour values from `0` through `1,000,000`, to two decimal
places. It updates only `MmPeople.HourlyRate`; name, username, requested role,
activation, assignments, and past attendance snapshots are untouched. A
successful change notifies the worker and Manpower administrators.

`400` means the rate is outside the allowed range. `404` means the target is
deleted, an administrator, or not a member/supervisor.

#!/usr/bin/env python3
"""Local-only SQL-backed Cytech Manpower smoke tests. No production records."""
import os
import re
import json
import time
import urllib.request
import urllib.error
from http.cookiejar import CookieJar

BASE = os.environ.get("MANPOWER_SMOKE_URL", "http://127.0.0.1:8105").rstrip("/")
ADMIN_USER = os.environ.get("MANPOWER_SMOKE_ADMIN", "qa-manpower")
ADMIN_PASSWORD = os.environ.get("MANPOWER_SMOKE_PASSWORD", "")
assert ADMIN_PASSWORD, "Set MANPOWER_SMOKE_PASSWORD in the isolated smoke environment"


class Session:
    def __init__(self):
        self.client = urllib.request.build_opener(
            urllib.request.HTTPCookieProcessor(CookieJar()))
        self.csrf = ""
        page = self.request("GET", "/manpower", expected=200, parse=False).decode()
        assert "manpower.js" in page and "__RequestVerificationToken" in page
        match = re.search(r'name="__RequestVerificationToken"[^>]*value="([^"]+)"', page)
        assert match, "Antiforgery token missing from Razor shell"
        self.csrf = match.group(1)

    def request(self, method, path, obj=None, expected=200, parse=True):
        payload = json.dumps(obj).encode() if obj is not None else None
        headers = {"Accept": "application/json"}
        if payload is not None:
            headers["Content-Type"] = "application/json"
        if method != "GET":
            headers["RequestVerificationToken"] = self.csrf
        req = urllib.request.Request(BASE + path, data=payload, method=method,
                                     headers=headers)
        try:
            with self.client.open(req, timeout=25) as res:
                code, content = res.status, res.read()
        except urllib.error.HTTPError as e:
            code, content = e.code, e.read()
        assert code == expected, (method, path, code, expected, content[:700])
        if not parse:
            return content
        if not content:
            return {}
        try:
            return json.loads(content)
        except json.JSONDecodeError:
            return content

    def post(self, path, obj=None, expected=200):
        return self.request("POST", path, obj if obj is not None else {},
                            expected=expected)

    def login(self, username, password, expected=200):
        return self.post("/manpower/api/auth/login",
                         {"username": username, "password": password}, expected)


admin = Session()
assert admin.request("GET", "/manpower/api/session")["signedIn"] is False
assert admin.login(ADMIN_USER, "incorrect-password", expected=401)
admin.login(ADMIN_USER, ADMIN_PASSWORD)
boot = admin.request("GET", "/manpower/api/bootstrap")
assert boot["isAdmin"] is True and boot["user"]["username"] == ADMIN_USER

suffix = str(int(time.time()))
password = "Cytech-Smoketest-ABC" + suffix
supervisor = "supervisor" + suffix
engineer = "engineer" + suffix
member = "member" + suffix

def create_worker(username, rate):
    result = admin.post("/manpower/api/admin/workers",
                        {"name": username.title(), "username": username,
                         "hourlyRate": rate, "password": password})
    assert result["hourlyRate"] == rate
    return result["id"]

supervisor_id = create_worker(supervisor, 300)
engineer_id = create_worker(engineer, 420)
member_id = create_worker(member, 230)
assert admin.post("/manpower/api/admin/workers",
                  {"name": "Duplicate", "username": member,
                   "hourlyRate": 210, "password": password}, expected=409)
team = admin.post("/manpower/api/teams",
                  {"name": "QA Field Team", "description": "Manpower E2E",
                   "memberIds": [supervisor_id, engineer_id, member_id]})
team_id = team["id"]
group = admin.post("/manpower/api/groups",
                   {"name": "QA Site Group", "description": "Smoke test only"})
group_id = group["id"]
admin.post(f"/manpower/api/groups/{group_id}/members", {
    "members": [
        {"userId": supervisor_id, "role": "supervisor", "assignedOn": "2026-12-01"},
        {"userId": engineer_id, "role": "engineer", "assignedOn": "2026-12-01"},
        {"userId": member_id, "role": "member", "assignedOn": "2026-12-01"},
    ]})
admin.request("PUT", "/manpower/api/admin/overtime", {"multiplier": 1.5})
admin_boot = admin.request("GET", "/manpower/api/bootstrap")
assert admin_boot["overtimeMultiplier"] == 1.5
assert any(g["id"] == group_id and len(g["members"]) == 3 for g in admin_boot["groups"])

worker = Session()
worker.login(member, password)
worker_boot = worker.request("GET", "/manpower/api/bootstrap")
assert worker_boot["isAdmin"] is False
assert any(x["id"] == group_id for x in worker_boot["groups"])
assert worker.request("POST", "/manpower/api/teams",
                      {"name": "unauthorized", "memberIds": []}, expected=403)
assert worker.request("GET", "/manpower/api/admin/accounts?year=2026&month=12",
                      expected=403)
assert worker.request("GET", "/manpower/api/groups/987654/room", expected=403)
worker.post(f"/manpower/api/groups/{group_id}/messages", {"text": "Hello site team"})
room = worker.request("GET", f"/manpower/api/groups/{group_id}/room")
assert any(m["body"] == "Hello site team" for m in room["messages"])

eng = Session()
eng.login(engineer, password)
eng_boot = eng.request("GET", "/manpower/api/bootstrap")
assert eng_boot["hasEngineerRole"] is True
issue = eng.post(f"/manpower/api/groups/{group_id}/complaints",
                 {"text": "Safety gloves must be replaced"})
assert issue["id"] > 0
assert eng.request("POST", f"/manpower/api/groups/{group_id}/attendance",
                   {"date": "2026-12-01", "permitToken": "bad", "members": []},
                   expected=403)
assert eng.request("GET", "/manpower/api/approvals") == []

sup = Session()
sup.login(supervisor, password)
sup_boot = sup.request("GET", "/manpower/api/bootstrap")
assert sup_boot["canPublishWorkNotice"] is True
assert sup.request("POST", f"/manpower/api/groups/{group_id}/attendance",
                   {"date": "2026-12-01", "permitToken": "bad-token",
                    "members": [{"userId": engineer_id, "present": True, "hours": 9}]},
                   expected=409)
notice = sup.post("/manpower/api/work-notices",
                  {"company": "Cytech QA Industry", "location": "Test site",
                   "date": "2026-12-02", "reportingTime": "07:30",
                   "instructions": "Wear a hard hat", "memberIds": [member_id]})
assert notice["id"] > 0
sup.request("PUT", f"/manpower/api/groups/{group_id}/complaints/{issue['id']}/status",
            {"status": "Under Review"})
room = eng.request("GET", f"/manpower/api/groups/{group_id}/room")
assert any(c["status"] == "Under Review" for c in room["complaints"])
worker_boot = worker.request("GET", "/manpower/api/bootstrap")
assert any(n["id"] == notice["id"] for n in worker_boot["notices"])
eng_boot = eng.request("GET", "/manpower/api/bootstrap")
assert all(n["id"] != notice["id"] for n in eng_boot["notices"])

accounts = admin.request("GET", "/manpower/api/admin/accounts?year=2026&month=12")
assert accounts["gross"] == 0
assert any(w["id"] == engineer_id for w in accounts["workers"])
no_records = admin.request("GET", "/manpower/api/attendance?date=2026-12-01")
assert no_records == []
assert admin.request("GET", "/manpower/api/admin/reports/daily.pdf?date=2026-12-01",
                     expected=400)["error"]

# Print a month with no attendance; it must still be a valid PDF.
pdf = admin.request("GET", "/manpower/api/admin/reports/monthly.pdf?year=2026&month=12",
                    parse=False)
assert pdf.startswith(b"%PDF-"), pdf[:20]

audit = admin.request("GET", "/manpower/api/admin/audit")
assert any(item["action"] == "GroupAssignmentsChanged" for item in audit)
assert any(item["action"] == "PublicWorkNoticePublished" for item in audit)

admin.request("DELETE", f"/manpower/api/teams/{team_id}")
admin.request("DELETE", f"/manpower/api/groups/{group_id}")
print("CYTECH MANPOWER E2E PASS: auth, role isolation, workers, teams, groups, chat, "
      "complaints, notices, OCR publication gate, attendance search, payroll, PDF and audit")

"""End-to-end manpower workflow on CI's disposable SQL Server, using HTTP only."""
import csv
from concurrent.futures import ThreadPoolExecutor
import http.cookiejar
import io
import json
import os
import re
import time
import urllib.error
import urllib.parse
import urllib.request
from datetime import date, timedelta
from html import unescape
from uuid import uuid4
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont

BASE = "http://127.0.0.1:" + os.environ.get("WEB_PORT", "8105")
TOKEN = "__RequestVerificationToken"
DATE = date.today().isoformat()
EARLY = (date.today()-timedelta(days=3)).isoformat()
ABSENT_DAY = (date.today()-timedelta(days=2)).isoformat()
DAY1 = (date.today()+timedelta(days=1)).isoformat()
DAY2 = (date.today()+timedelta(days=2)).isoformat()
DAY3 = (date.today()+timedelta(days=3)).isoformat()
DAY4 = (date.today()+timedelta(days=4)).isoformat()
DAY5 = (date.today()+timedelta(days=5)).isoformat()
DAY6 = (date.today()+timedelta(days=6)).isoformat()
DAY7 = (date.today()+timedelta(days=7)).isoformat()
DAY8 = (date.today()+timedelta(days=8)).isoformat()
DAY9 = (date.today()+timedelta(days=9)).isoformat()
DAY10 = (date.today()+timedelta(days=10)).isoformat()

class NoRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, *args, **kwargs):
        return None

class CookiePolicy(http.cookiejar.DefaultCookiePolicy):
    def __init__(self):
        super().__init__(secure_protocols=("https", "wss", "http"))

def client():
    return urllib.request.build_opener(NoRedirect(), urllib.request.HTTPCookieProcessor(
        http.cookiejar.CookieJar(policy=CookiePolicy())))

def request(opener, path, expected=(200,), data=None, files=()):
    headers = {"X-Forwarded-Proto": "https"}
    if data is not None:
        fields = list(data.items()) if isinstance(data, dict) else list(data)
        if files:
            boundary = uuid4().hex
            headers["Content-Type"] = "multipart/form-data; boundary=" + boundary
            payload = b""
            for k, v in fields:
                payload += (f'--{boundary}\r\nContent-Disposition: form-data; name="{k}"\r\n\r\n{v}\r\n').encode()
            for name, filename, mime, value in files:
                payload += (f'--{boundary}\r\nContent-Disposition: form-data; name="{name}"; filename="{filename}"\r\n'
                            f'Content-Type: {mime}\r\n\r\n').encode() + value + b"\r\n"
            data = payload + f"--{boundary}--\r\n".encode()
        else:
            data = urllib.parse.urlencode(fields).encode()
    req = urllib.request.Request(BASE + path, data=data, headers=headers)
    try:
        response = opener.open(req, timeout=45)
    except urllib.error.HTTPError as e:
        response = e
    with response:
        body = response.read()
    assert response.code in expected, (path, response.code, expected, body[:400])
    print("manpower", path, response.code, flush=True)
    return response, body.decode(errors="replace")

def get(opener, path):
    return request(opener, path)[1]

def token(html):
    m = re.search(r'name="__RequestVerificationToken"[^>]*value="([^"]+)"',html)
    assert m, "Missing anti-forgery token"
    return unescape(m.group(1))

def post(opener, path, fields, expected=(302,), files=()):
    html=get(opener, "/manpower") if path != "/manpower/register" and path != "/manpower/login" else get(opener,path)
    return request(opener,path,expected,[*fields,(TOKEN,token(html))],files)

def jpeg_permit():
    image=Image.new("RGB",(1200,1650),(253,253,252))
    draw=ImageDraw.Draw(image)
    normal="/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf"
    heading=ImageFont.truetype(normal,33)
    text=ImageFont.truetype(normal,24)
    serial=ImageFont.truetype(normal,66)
    draw.rectangle((80,45,1120,1595),outline=(90,90,90),width=4)
    draw.text((170,75),"Permit-to-Work: General Work",font=heading,fill=(15,15,15))
    draw.text((850,150),"PTW No.",font=text,fill=(0,0,0))
    draw.text((878,200),"16385",font=serial,fill=(0,0,0))
    draw.text((150,320),"PART 1",font=heading,fill=(0,0,0))
    draw.text((150,390),"LOCATION of work",font=heading,fill=(0,0,0))
    draw.text((150,470),"DESCRIPTION of work",font=heading,fill=(0,0,0))
    draw.text((150,750),"PRE-PERMIT MEASURES",font=heading,fill=(0,0,0))
    draw.text((150,1130),"PRECAUTIONS to follow",font=heading,fill=(0,0,0))
    for y in range(520,1540,45):
        draw.line((135,y,1080,y),fill=(187,194,189),width=2)
        draw.line((420,y,420,y+45),fill=(215,220,215),width=1)
    payload=io.BytesIO()
    image.save(payload,format="JPEG",quality=92)
    return payload.getvalue()

op=client()
response,_=request(op,"/manpower",(302,))
assert "login" in response.headers["Location"].lower()
for path,fields,error in [
    ("/manpower/login",{"username":"missing_qa","password":"invalid123"},"Invalid username or password."),
    ("/manpower/register",{"name":"A","username":"bad","password":"short","role":"member"},"Enter valid details")]:
    clean=get(op,path)
    assert 'class="mm-error' not in clean, "Empty sign-in or registration alert"
    _,invalid=request(op,path,(200,),dict(fields,**{TOKEN:token(clean)}))
    assert 'role="alert"' in invalid and error in invalid, "A real validation error must be visible"
print("PASS login and signup have no empty alert and still show validation errors",flush=True)
random=uuid4().hex[:8]
accounts=[]
for name,role in [("QA Supervisor","supervisor"),("QA Engineer","engineer"),("QA Member","member"),("QA Outsider","outsider")]:
    opener=client()
    username=f"qa_{role}_{random}"
    register=get(opener,"/manpower/register")
    response,_=request(opener,"/manpower/register",(302,),
        {"name":name,"username":username,"password":"SmokePassword#2026",
          "role":role if role in ("member","supervisor","engineer") else "member",TOKEN:token(register)})
    assert response.headers["Location"].endswith("/manpower")
    assert name in get(opener,"/manpower")
    accounts.append((name,role,username,opener))
sup,eng,member,outsider=accounts
admin=client()
login=get(admin,"/AdminAccess")
response,_=request(admin,"/Home/Login",(302,),{
    "Username":"qa@example.test","Password":os.environ["SMOKE_ADMIN_PASSWORD"],TOKEN:token(login)})
assert response.headers["Location"].endswith("/Dashboard")
html=get(admin,"/manpower")
assert "Accounts &amp; payroll" in html
assert "Users &amp; roles" in html
assert "QA Supervisor" in get(admin,"/manpower?tab=users")
users_page=get(admin,"/manpower?tab=users")
bad_user,_=request(admin,"/manpower/workers/save",(302,),{
    "returnTab":"users","name":"A","username":"invalid-user",
    "password":"SmokePassword#2026","requestedRole":"engineer",
    TOKEN:token(users_page)})
assert "users" in bad_user.headers["Location"], (
    "Invalid Users form must return to Users, not unexpectedly switch to payroll")

first_group_page=get(admin,"/manpower?tab=groups")
assert "mm-groups-overview" in first_group_page
assert "mm-onboarding-card" in first_group_page
assert "Create a group workspace" in first_group_page

for name,role,username,_ in accounts:
    # Newly registered workers have no rate; admin sets the rate.
    html=get(admin,"/manpower?tab=accounts")
    container=re.search(r'<input type="hidden" name="id" value="([^"]+)"/><label>Name<input name="name" value="'+re.escape(name)+r'"',html)
    assert container, (name,"worker ID")
    request(admin,"/manpower/workers/save",(302,),{"id":container.group(1),"name":name,
        "username":username,"hourlyRate":"300",TOKEN:token(html)})
    if role=="supervisor":sup_id=container.group(1)
    if role=="engineer":eng_id=container.group(1)
    if role=="member":member_id=container.group(1)
    if role=="outsider":outsider_id=container.group(1)

html=get(admin,"/manpower?tab=teams")
response,_=request(admin,"/manpower/teams/save",(302,),[
    ("name","QA Work Team"),("description","Integration test"),
    ("members",sup_id),("members",eng_id),("members",member_id),(TOKEN,token(html))])
html=get(admin,"/manpower?tab=groups")
response,_=request(admin,"/manpower/groups/save",(302,),
    {"name":"QA Plant Alpha","description":"Test site",TOKEN:token(html)})
group_id=urllib.parse.parse_qs(urllib.parse.urlparse(response.headers["Location"]).query)["groupId"][0]
group_html=get(admin,"/manpower?tab=groups&groupId="+group_id)
assert 'name="teamIds"' in group_html
assert "Choose team members" not in group_html
team_match=re.search(r'<input type="checkbox" name="teamIds" value="([0-9a-f-]+)"/>\s*<span class="mm-group-team-icon" aria-hidden="true">T</span>\s*<span><b>QA Work Team</b>',group_html)
assert team_match, "Expected created team in Group assignment picker"
home_team_id=team_match.group(1)
room_url="/manpower?tab=groups&groupId="+group_id+"&teamId="+home_team_id
request(admin,"/manpower/groups/teams/save",(302,),{
    "groupId":group_id,"teamIds":home_team_id,
    "role":"auto","assignedOn":DATE,TOKEN:token(group_html)})
group_html=get(admin,"/manpower?tab=groups&groupId="+group_id)
assert "data-mm-open-attendance" not in get(sup[3],room_url), "Signup cannot confer leadership"
request(admin,"/manpower/users/assign",(302,),{
    "id":sup_id,"groupId":group_id,"teamId":home_team_id,"role":"supervisor",
    TOKEN:token(get(admin,"/manpower?tab=users"))})
assert "data-mm-open-attendance" in get(sup[3],room_url)
assert "Teams linked to this group" in group_html
assert "QA Work Team" in group_html
assert "Group roles for selected teams" in group_html
request(admin,"/manpower/groups/assign",(409,),{
    "groupId":group_id,"personId":member_id,
    "role":"member","assignedOn":DATE,TOKEN:token(group_html)})
assert "QA Plant Alpha" in get(sup[3],"/manpower?tab=groups&groupId="+group_id)
assert "QA Plant Alpha" not in get(outsider[3],"/manpower?tab=groups")
response,_=request(outsider[3],"/manpower/groups/message",(403,),
    {"groupId":group_id,"text":"Illegal post",TOKEN:token(get(outsider[3],"/manpower"))})
request(member[3],"/manpower/groups/message",(302,),
    {"groupId":group_id,"teamId":home_team_id,"text":"Member says hello",TOKEN:token(get(member[3],"/manpower"))})
assert "Member says hello" in get(sup[3],room_url)
assert "Member says hello" not in get(sup[3],"/manpower?tab=groups&groupId="+group_id), "Group directory must not leak Team chat"
request(eng[3],"/manpower/groups/complaint",(302,),
    {"groupId":group_id,"teamId":home_team_id,"text":"Replace damaged harness",TOKEN:token(get(eng[3],"/manpower"))})
assert "Replace damaged harness" in get(admin,room_url)
notice=get(admin,"/manpower?tab=notices")
request(admin,"/manpower/notices/save",(302,),[
    ("company","QA Testing Ltd"),("location","North work site"),("workDate",DATE),
    ("reportingTime","08:00"),("instructions","Report to gate three"),
    ("members",member_id),(TOKEN,token(notice))])
assert "QA Testing Ltd" in get(member[3],"/manpower?tab=notices")
assert "QA Testing Ltd" not in get(outsider[3],"/manpower?tab=notices")

image=jpeg_permit()
# Real rotated page for the browser's automatic permit scan.
Image.open(io.BytesIO(image)).rotate(90,expand=True).save("/tmp/cy-permit-qa.jpg",quality=96)
assert len(image)>30000, len(image)
s=get(sup[3],room_url)
response,payload=request(sup[3],"/manpower/attendance/scan",(200,),[
    ("groupId",group_id),("teamId",home_team_id),(TOKEN,token(s))],
    [("permit","qa-permit.jpg","image/jpeg",image)])
assert json.loads(payload)["code"]=="16385",payload
assert 'name="attendance_'+eng_id.replace("-","")+'"' not in s
assert s.count('data-mm-attendance-row')==2
def allow_late_fixture(site,team,day):
    # CI may run before or after the Bangladesh cutoff. Use the real workflow.
    fields={"groupId":site,"workDate":day}
    if team: fields["teamId"]=team
    url="/manpower/attendance/published?"+urllib.parse.urlencode(fields)
    gate=json.loads(get(sup[3],url))
    if gate["status"]=="open": return
    assert gate["status"]=="locked",gate
    _,pending=request(sup[3],"/manpower/attendance/late-requests",(200,),
                      {**fields,TOKEN:token(get(sup[3],"/manpower"))})
    assert json.loads(pending)["status"]=="pending"
    overview=get(admin,"/manpower")
    request_ids=re.findall('data-mm-request="([^"]+)"',overview)
    assert len(request_ids)==1,request_ids
    request(admin,f"/manpower/attendance/late-requests/{request_ids[0]}/decide",(302,),
            {"decision":"approve",TOKEN:token(overview)})
    assert json.loads(get(sup[3],url))["canPublish"]

allow_late_fixture(group_id,home_team_id,DATE)
response,_=request(sup[3],"/manpower/attendance/publish",(302,),[
    ("groupId",group_id),("teamId",home_team_id),("workDate",DATE),("confirmedCode","16385"),("workedUnderCompany","QA Testing Ltd"),("reviewEngineerId",eng_id),
    ("attendance_"+sup_id.replace("-",""),"present"),("attendance_"+sup_id.replace("-",""),"absent"),("overtime_"+sup_id.replace("-",""),"1"),
    ("attendance_"+member_id.replace("-",""),"absent"),(TOKEN,token(s))],
    [("permit","qa-permit.jpg","image/jpeg",image)])
records=get(admin,"/manpower?tab=records")
assert "16385" in records and "QA Plant Alpha" in records
assert "NOT YET APPROVED" in records
engineer_page=get(eng[3],"/manpower?tab=approvals")
report_id=re.search(r'name="reportId" type="hidden" value="([^"]+)"',engineer_page)
assert report_id, "engineer inbox empty"
request(eng[3],"/manpower/attendance/approve",(302,),{
    "reportId":report_id.group(1),TOKEN:token(engineer_page)})
request(eng[3],"/manpower/attendance/approve",(409,),{
    "reportId":report_id.group(1),TOKEN:token(get(eng[3],"/manpower"))})
records=get(admin,"/manpower?tab=records")
assert "ENGINEER APPROVED" in records and "QA Engineer" in records
daily=get(admin,"/manpower/print/daily?date="+DATE)
assert "16385" in daily and "mm-approved" in daily and "QA Engineer" in daily
monthly=get(admin,"/manpower/print/monthly?month="+DATE[:7])
assert "QA Supervisor" in monthly and "QA Engineer — Worker breakdown" not in monthly
assert "2,700.00" in monthly, "9h at 300/hr and one absent worker expected 2,700 BDT gross"
assert "APPROVED" in monthly
request(outsider[3],"/manpower/attendance/"+report_id.group(1)+"/permit",(403,))
# A repeated submission must preserve the original report, review and payroll.
latest_page=get(sup[3],room_url)
duplicate_message=f"Attendance has already been published for this group and team on {DATE}."
assert json.loads(get(sup[3],f"/manpower/attendance/published?groupId={group_id}&teamId={home_team_id}&workDate={DATE}"))["published"] is True
_,error=request(sup[3],"/manpower/attendance/publish",(409,),[
    ("groupId",group_id),("teamId",home_team_id),("workDate",DATE),("confirmedCode","55555"),
    ("attendance_"+sup_id.replace("-",""),"absent"),("attendance_"+member_id.replace("-",""),"present"),
    (TOKEN,token(latest_page))])
assert duplicate_message in error
records=get(admin,"/manpower?tab=records")
assert "Superseded" not in records and "ENGINEER APPROVED" in records and "55555" not in records
monthly=get(admin,"/manpower/print/monthly?month="+DATE[:7])
assert "2,700.00" in monthly and "APPROVED" in monthly
assert 'name="reportId" type="hidden"' not in get(eng[3],"/manpower?tab=approvals")
print("PASS a second web publication cannot replace the approved report or payroll",flush=True)
# Real mobile API shares the SQL state and rejects forged/outsider permissions.
def api(method, path, payload=None, bearer=None, expected=200):
    headers={"Content-Type":"application/json"}
    if bearer: headers["Authorization"]="Bearer "+bearer
    req=urllib.request.Request(BASE+"/api/v1/manpower"+path,
        data=None if payload is None else json.dumps(payload).encode(),
        headers=headers,method=method)
    for attempt in range(2):
        # CI uses one shared IP for many authenticated test personas.
        # Respect the real production login cap rather than weakening it.
        try: resp=urllib.request.urlopen(req,timeout=40)
        except urllib.error.HTTPError as e: resp=e
        with resp: data=resp.read()
        if (resp.status==429 and method=="POST" and path=="/auth/login"
                and expected==200 and attempt==0):
            print("CI waiting for login rate limit window",flush=True)
            time.sleep(65)
            continue
        if isinstance(expected,tuple):
            assert resp.status in expected,(method,path,resp.status,expected,data[:350])
            return resp.status
        assert resp.status==expected,(method,path,resp.status,expected,data[:350])
        return json.loads(data) if data else {}
    raise AssertionError("Login exceeded its permitted retry")

api("GET","/bootstrap",expected=401)
api("POST","/auth/register",{
    "name":"Unauthorized Admin","username":"qa_forged_admin_"+random,
    "password":"SmokePassword#2026","role":"admin"},expected=400)
worker_login=api("POST","/auth/login",
    {"username":sup[2],"password":"SmokePassword#2026"})
sup_token=worker_login["token"]
assert len(sup_token)>30
worker_boot=api("GET","/bootstrap",bearer=sup_token)
assert any(g["id"]==group_id for g in worker_boot["groups"])
assert any(e["text"]=="Member says hello" for e in worker_boot["events"]), "MVC chat message must sync to the Flutter bootstrap"
assert worker_boot["user"]["isAdmin"] is False
api("POST","/teams",{"name":"Unauthorized team","description":"", "memberIds":[]},
    bearer=sup_token,expected=403)
api("GET","/users",bearer=sup_token,expected=403)
assert worker_boot["user"]["requestedRole"] == "supervisor"
assert worker_boot["user"]["isAdmin"] is False
outsider_token=api("POST","/auth/login",
    {"username":outsider[2],"password":"SmokePassword#2026"})["token"]
assert all(g["id"]!=group_id for g in api("GET","/bootstrap",bearer=outsider_token)["groups"])
assert api("POST","/auth/login",{"username":sup[2],"password":"wrong"},
    expected=401)["error"]
# Appeals are group-member requests with independent Engineer and Admin stages.
member_token=api("POST","/auth/login",{
    "username":member[2],"password":"SmokePassword#2026"})["token"]
eng_token=api("POST","/auth/login",{
    "username":eng[2],"password":"SmokePassword#2026"})["token"]
api("GET","/availability?date="+DATE,bearer=outsider_token,expected=403)
assert "Worker availability" in get(sup[3],"/manpower?tab=availability&date="+DATE)
assert "Submit an appeal" in get(member[3],"/manpower"), "Member overview must have the appeal popup"
api("POST","/appeals",{
    "groupId":group_id,"workDate":DAY3,"category":"illness",
    "explanation":"Unwell; request time off."
},bearer=sup_token,expected=403)
created=api("POST","/appeals",{
    "groupId":group_id,"workDate":DAY3,"category":"illness",
    "explanation":"Unwell; request time off."
},bearer=member_token,expected=201)
appeal_id=created["id"]
assert created["status"]=="pending_engineer"
api("POST","/appeals",{
    "groupId":group_id,"workDate":DAY3,"category":"illness"
},bearer=member_token,expected=409)
assert "Unwell; request time off." in get(eng[3],"/manpower?tab=appeals")
api("POST",f"/appeals/{appeal_id}/engineer",{"approve":True},
    bearer=sup_token,expected=403)
api("POST",f"/appeals/{appeal_id}/admin",{"approve":True},
    bearer=eng_token,expected=403)
engineer_review=api("POST",f"/appeals/{appeal_id}/engineer",{"approve":True},
    bearer=eng_token)
assert engineer_review["status"]=="pending_admin"
assert engineer_review["adminDecision"]=="pending"
api("POST",f"/appeals/{appeal_id}/engineer",{"approve":True},
    bearer=eng_token,expected=409)
assert "Awaiting Admin" in get(admin,"/manpower?tab=appeals")
request(admin,"/manpower/appeals/admin",(302,),{
    "id":appeal_id,"approve":"true",TOKEN:token(get(admin,"/manpower?tab=appeals"))})
assert api("GET","/appeals",bearer=member_token)["appeals"][0]["status"]=="approved"
leave=api("GET","/availability?date="+DAY3,bearer=sup_token)["workers"]
assert next(w for w in leave if w["id"]==member_id)["status"]=="approved_leave"
api("POST","/notices",{
    "company":"Rejected because on leave","location":"Test","date":DAY3,
    "teamId":home_team_id,"reportingTime":"08:00","memberIds":[member_id]
},bearer=sup_token,expected=409)

# First-stage rejection is terminal and cannot be overridden by Admin.
rejected=api("POST","/appeals",{
    "groupId":group_id,"workDate":DAY4,"category":"urgent_personal"
},bearer=member_token,expected=201)["id"]
api("POST",f"/appeals/{rejected}/engineer",{"approve":False},bearer=eng_token)
assert next(a for a in api("GET","/appeals",bearer=member_token)["appeals"]
    if a["id"]==rejected)["status"]=="rejected"
request(admin,"/manpower/appeals/admin",(302,),{
    "id":rejected,"approve":"true",TOKEN:token(get(admin,"/manpower?tab=appeals"))})
assert next(a for a in api("GET","/appeals",bearer=member_token)["appeals"]
    if a["id"]==rejected)["status"]=="rejected"

# A member can cancel an outstanding request even after Engineer approval.
cancelled=api("POST","/appeals",{
    "groupId":group_id,"workDate":DAY5,"category":"family_emergency"
},bearer=member_token,expected=201)["id"]
api("POST",f"/appeals/{cancelled}/engineer",{"approve":True},bearer=eng_token)
api("POST",f"/appeals/{cancelled}/cancel",bearer=sup_token,expected=403)
assert api("POST",f"/appeals/{cancelled}/cancel",
    bearer=member_token)["status"]=="cancelled"
api("POST",f"/appeals/{cancelled}/admin",{"approve":True},
    bearer=eng_token,expected=403)
api("POST",f"/appeals/{cancelled}/engineer",{"approve":True},
    bearer=eng_token,expected=409)
api("POST",f"/appeals/{appeal_id}/cancel",bearer=member_token,expected=409)

# Admin-stage rejection also ends the request and is visible to the member.
final_reject=api("POST","/appeals",{
    "groupId":group_id,"workDate":DAY6,"category":"medical_appointment"
},bearer=member_token,expected=201)["id"]
api("POST",f"/appeals/{final_reject}/engineer",{"approve":True},
    bearer=eng_token)
request(admin,"/manpower/appeals/admin",(302,),{
    "id":final_reject,"approve":"false",TOKEN:token(get(admin,"/manpower?tab=appeals"))})
assert next(a for a in api("GET","/appeals",bearer=member_token)["appeals"]
    if a["id"]==final_reject)["status"]=="rejected"

# Engineer-owned permanent staff cannot accept a different company OR worksite
# without that exact Engineer approving worker, requester, team, location and date.
home_team=next(t["id"] for t in worker_boot["teams"] if t["name"]=="QA Work Team")
# Admin must designate permanent status in Create/Edit Team, not in notices.
api("POST","/notices",{
    "company":"QA Testing Ltd","location":"North work site","date":DAY7,
    "teamId":home_team,"reportingTime":"08:00",
    "memberIds":[member_id],"permanentMemberIds":[member_id]
},bearer=eng_token,expected=400)
api("POST","/teams",{
    "id":home_team,"name":"QA Work Team","description":"Integration test",
    "memberIds":[sup_id,eng_id,member_id],
    "permanentMemberIds":[member_id],"permanentEngineerId":eng_id
},bearer=sup_token,expected=403)
request(admin,"/manpower/teams/save",(302,),[
    ("id",home_team),("name","QA Work Team"),("description","Integration test"),
    ("members",sup_id),("teamEngineerId",eng_id),("members",member_id),
    ("permanentSelectionProvided","true"),("permanentMembers",member_id),
    (TOKEN,token(get(admin,"/manpower?tab=teams")))])
claimed=api("POST","/notices",{
    "company":"QA Testing Ltd","location":"North work site","date":DAY7,
    "teamId":home_team,"reportingTime":"08:00",
    "memberIds":[member_id]
},bearer=eng_token)
assert claimed["id"]
owned=api("GET","/permanent-work",bearer=eng_token)
assert len(owned["permanent"])==1 and owned["permanent"][0]["workerId"]==member_id
assert owned["permanent"][0]["teamId"]==home_team
assert owned["permanent"][0]["teamName"]=="QA Work Team"
route_with_permanent=api("GET",f"/groups/{group_id}/attendance-routing?teamId={home_team}",bearer=sup_token)
assert route_with_permanent["permanentWorkerIds"]==[member_id],route_with_permanent
permanent_page=get(sup[3],room_url)
assert 'data-mm-permanent="true"' in permanent_page
for row in permanent_page.split('data-mm-attendance-row')[1:]:
    status=row.split('value="present"',1)[1].split('/>',1)[0]
    assert ('checked' in status)==('data-mm-permanent="true"' in row),status[:400]

assert all(not t["permanentMemberIds"] for t in
    api("GET","/bootstrap",bearer=member_token)["teams"])
assert 'name="permanentMembers"' in get(admin,"/manpower?tab=teams")
team_ui=get(admin,"/manpower?tab=teams")
assert 'data-mm-permanent-engineer' not in team_ui and 'name="permanentEngineerId"' not in team_ui
assert 'data-mm-responsible-engineers' in team_ui and 'name="teamEngineerId"' in team_ui
assert 'name="permanentMembers"' not in get(eng[3],"/manpower?tab=notices")
restricted=next(w for w in api("GET","/availability?date="+DAY10,
    bearer=sup_token)["workers"] if w["id"]==member_id)
assert restricted["status"]=="permanent_approval_required"
assert not restricted["available"] and restricted["teamName"] is None and restricted["company"] is None
assert next(w for w in api("GET","/availability?date="+DAY10,
    bearer=eng_token)["workers"] if w["id"]==member_id)["available"]
assert "Change permanent in Edit Team" not in get(eng[3],"/manpower?tab=notices")
api("POST","/permanent-work/toggle",{
    "workerId":member_id,"teamId":home_team,"company":"QA Testing Ltd",
    "location":"North work site","active":True
},bearer=sup_token,expected=403)
api("POST","/notices",{
    "company":"Outside Customer","location":"North work site","date":DAY8,
    "teamId":home_team,"reportingTime":"08:00","memberIds":[member_id]
},bearer=sup_token,expected=409)
api("POST","/notices",{
    "company":"QA Testing Ltd","location":"Different site","date":DAY8,
    "teamId":home_team,"reportingTime":"08:00","memberIds":[member_id]
},bearer=sup_token,expected=409)
api("POST","/permanent-work/requests",{
    "company":"Outside Customer","location":"South construction yard","workDate":DAY8,
    "memberIds":[member_id]
},bearer=sup_token,expected=400)
api("POST","/permanent-work/requests",{
    "company":"Outside Customer","location":"South construction yard","workDate":DAY8,
    "teamId":home_team,"memberIds":[member_id]
},bearer=sup_token,expected=201)
asked=api("GET","/permanent-work",bearer=eng_token)["requests"]
assert len(asked)==1 and asked[0]["status"]=="pending"
request_id=asked[0]["id"]
borrower_view=api("GET","/permanent-work",bearer=sup_token)
assert borrower_view["permanent"]==[]
assert len(borrower_view["requests"])==1 and borrower_view["requests"][0]["ownRequest"]
assert "North work site" not in json.dumps(borrower_view), "Do not reveal permanent Engineer's worksite."
api("POST",f"/permanent-work/requests/{request_id}/review",{
    "approve":True
},bearer=sup_token,expected=403)
api("POST",f"/permanent-work/requests/{request_id}/review",{
    "approve":True
},bearer=member_token,expected=403)
api("POST","/notices",{
    "company":"Outside Customer","location":"South construction yard","date":DAY8,
    "teamId":home_team,"reportingTime":"08:00","memberIds":[member_id]
},bearer=sup_token,expected=409)
api("POST",f"/permanent-work/requests/{request_id}/review",{
    "approve":True
},bearer=eng_token)
api("POST",f"/permanent-work/requests/{request_id}/review",{
    "approve":True
},bearer=eng_token,expected=409)
api("POST","/notices",{
    "company":"Outside Customer","location":"Different yard","date":DAY8,
    "teamId":home_team,"reportingTime":"08:00","memberIds":[member_id]
},bearer=sup_token,expected=409)
allowed=api("POST","/notices",{
    "company":"Outside Customer","location":"South construction yard","date":DAY8,
    "teamId":home_team,"reportingTime":"08:00","memberIds":[member_id]
},bearer=sup_token)
assert allowed["id"]
assert api("GET","/permanent-work",bearer=eng_token)["requests"][0]["status"]=="used"
api("POST","/notices",{
    "company":"Outside Customer","location":"South construction yard","date":DAY8,
    "teamId":home_team,"reportingTime":"11:00","memberIds":[member_id]
},bearer=sup_token,expected=409)
api("POST","/notices",{
    "company":"Other customer","location":"Temporary site","date":DAY9,
    "teamId":home_team,"reportingTime":"08:00","memberIds":[member_id]
},bearer=sup_token,expected=409)
# A corporate website Administrator without a Manpower bearer identity also
# requires one-time Engineer consent; site admins may not bypass the lock.
request(admin,"/manpower/permanent-work/requests",(302,),[
    ("teamId",home_team),("workDate",DAY10),
    ("company","Admin project"),("location","Site Z"),
    ("members",member_id),(TOKEN,token(get(admin,"/manpower?tab=notices")))])
corporate_request=next(r for r in api("GET","/permanent-work",bearer=eng_token)["requests"]
    if r["date"]==DAY10)
assert corporate_request["requesterName"]=="Cytech Administrator"
api("POST",f"/permanent-work/requests/{corporate_request['id']}/review",
    {"approve":True},bearer=eng_token)
request(admin,"/manpower/notices/save",(302,),[
    ("teamId",home_team),("workDate",DAY10),
    ("company","Admin project"),("location","Site Z"),
    ("reportingTime","08:00"),("members",member_id),
    (TOKEN,token(get(admin,"/manpower?tab=notices")))])
assert api("GET","/permanent-work",bearer=eng_token)["requests"][0]["status"]=="used"
# The admin edits the team to remove the Permanent checkbox.
api("POST","/permanent-work/requests",{
    "teamId":home_team,"workDate":DAY9,
    "company":"Other customer","location":"Temporary site",
    "memberIds":[member_id]
},bearer=sup_token,expected=201)
team_page=get(admin,"/manpower?tab=teams")
request(admin,"/manpower/teams/save",(302,),[
    ("id",home_team),("name","QA Work Team"),("description","Integration test"),
    ("members",sup_id),("teamEngineerId",eng_id),("members",member_id),
    ("permanentSelectionProvided","true"),
    (TOKEN,token(team_page))])
assert api("GET","/permanent-work",bearer=eng_token)["permanent"]==[]
assert api("GET",f"/groups/{group_id}/attendance-routing?teamId={home_team}",bearer=sup_token)["permanentWorkerIds"]==[]

assert any(r["date"]==DAY9 and r["status"]=="rejected" for r in
    api("GET","/permanent-work",bearer=eng_token)["requests"])
released=api("POST","/notices",{
    "company":"Other customer","location":"Temporary site","date":DAY9,
    "teamId":home_team,"reportingTime":"08:00","memberIds":[member_id]
},bearer=sup_token)
assert released["id"]
print("PASS permanent team membership, one-time owner consent, privacy and admin uncheck",flush=True)

# Corporate admin alone can promote a registered person to mobile Manpower Admin.
html=get(admin,"/manpower?tab=accounts")
request(admin,"/manpower/accounts/admin-role",(302,),{
    "id":member_id,"enabled":"true",TOKEN:token(html)})
admin_login=api("POST","/auth/login",
    {"username":member[2],"password":"SmokePassword#2026"})
admin_token=admin_login["token"]
assert admin_login["user"]["isAdmin"] is True
users=api("GET","/users",bearer=admin_token)["users"]
assert any(u["username"]==sup[2] and u["requestedRole"]=="supervisor" for u in users)
assert any(u["username"]==eng[2] and u["requestedRole"]=="engineer" for u in users)
assert any(u["username"]==outsider[2] and u["requestedRole"]=="member" for u in users)
assert any(g["id"]==group_id for g in api("GET","/bootstrap",bearer=admin_token)["groups"])
# API write coverage: every operation persists in the same SQL database as MVC.
paid_id=api("POST","/workers",{"name":"PO Worker","username":"po_worker_"+random,
    "password":"StrongPassword123!","hourlyRate":300,"requestedRole":"member"},bearer=admin_token)["id"]
# Team engineers are optional even for permanent workers. No stale approval
# or null corporate-admin identity may grant permission to publish outside work.
optional_team=api("POST","/teams",{"name":"Optional engineer QA","memberIds":[paid_id],
    "permanentMemberIds":[paid_id]},bearer=admin_token)["id"]
def check_optional(expected):
    data=next(t for t in api("GET","/bootstrap",bearer=admin_token)["teams"] if t["id"]==optional_team)
    assert data["permanentMemberIds"]==[paid_id]
    assert data.get("responsibleEngineerId")==expected and data.get("permanentEngineerId")==expected
check_optional(None)
assert "no team engineer" in api("POST","/permanent-work/requests",{
    "teamId":optional_team,"workDate":DAY9,"company":"QA","location":"Other site",
    "memberIds":[paid_id]},bearer=admin_token,expected=409)["error"]
def edit_optional(owner):
    request(admin,"/manpower/teams/save",(302,),[
        ("id",optional_team),("name","Optional engineer QA"),("members",paid_id),
        ("permanentSelectionProvided","true"),("permanentMembers",paid_id),
        ("teamEngineerId",owner),(TOKEN,token(get(admin,"/manpower?tab=teams")))])
edit_optional(eng_id)
check_optional(eng_id)
api("POST","/permanent-work/requests",{
    "teamId":optional_team,"workDate":DAY9,"company":"QA","location":"Other site",
    "memberIds":[paid_id]},bearer=admin_token,expected=201)
edit_optional("")
check_optional(None)
assert any(r["workerId"]==paid_id and r["status"]=="rejected" for r in
    api("GET","/permanent-work",bearer=eng_token)["requests"])
api("POST","/teams",{"id":optional_team,"name":"Optional engineer QA",
    "memberIds":[paid_id],"permanentMemberIds":[]},bearer=admin_token)
print("PASS optional team engineer with permanent workers, assignment and clearing pending approvals",flush=True)
api_team=api("POST","/teams",{"name":"API integration crew","description":"API test",
    "memberIds":[sup_id,eng_id,paid_id]},bearer=admin_token)["id"]
api_group=api("POST","/groups",{"name":"API test deployment","description":"Android/web shared"},
    bearer=admin_token)["id"]
api("PUT",f"/groups/{api_group}/assignments",{"members":[
    {"personId":sup_id,"role":"supervisor","assignedOn":DATE},
    {"personId":eng_id,"role":"engineer","assignedOn":DATE}
]},bearer=admin_token)
api("PUT",f"/groups/{api_group}/assignments",{"members":[
    {"personId":sup_id,"role":"invalid","assignedOn":DATE}
]},bearer=admin_token,expected=400)
# An admin may delete exactly one report, even in a group without Team rooms.
# Use the same work date, scan and publisher as the existing approved team report.
legacy_room="/manpower?tab=groups&groupId="+api_group
allow_late_fixture(api_group,None,DATE)
request(sup[3],"/manpower/attendance/publish",(302,),[
    ("groupId",api_group),("workDate",DATE),("confirmedCode","16385"),("reviewEngineerId",eng_id),
    ("attendance_"+sup_id.replace("-",""),"present"),(TOKEN,token(get(sup[3],legacy_room)))],
    [("permit","group-permit.jpg","image/jpeg",image)])
legacy=next(a for a in api("GET","/bootstrap",bearer=admin_token)["attendance"] if a["groupId"]==api_group)
legacy_id=legacy["id"]
api("POST",f"/attendance/{legacy_id}/approve",bearer=eng_token)
report_url=f"/manpower?tab=records&reportId={legacy_id}"
delete_url=f"/manpower/attendance/{legacy_id}/delete"
detail=get(admin,report_url)
assert "Individual attendance" in detail and "ENGINEER APPROVED" in detail and "QA Supervisor" in detail
assert delete_url in detail
request(admin,f"/manpower/attendance/{legacy_id}/permit")
request(sup[3],report_url,(403,))
for actor in (sup[3],eng[3]):
    request(actor,delete_url,(403,),{"confirmation":legacy_id,TOKEN:token(get(actor,legacy_room))})
request(admin,delete_url,(400,),{"confirmation":legacy_id})
request(admin,delete_url,(400,),{TOKEN:token(detail)})
request(admin,delete_url,(400,),{"confirmation":report_id.group(1),TOKEN:token(detail)})
assert "ENGINEER APPROVED" in get(admin,report_url)
delete_fields={"confirmation":legacy_id,"groupId":api_group,"q":"16385","fromDate":DATE,
               "toDate":DATE,"recordsPage":1,TOKEN:token(detail)}
result,_=request(admin,delete_url,(302,),delete_fields)
back=urllib.parse.parse_qs(urllib.parse.urlparse(result.headers["Location"]).query)
assert back["tab"]==["records"] and back["groupId"]==[api_group] and back["q"]==["16385"]
assert back["fromDate"]==back["toDate"]==[DATE] and "reportId" not in back
request(admin,delete_url,(404,),delete_fields)
request(admin,report_url,(404,))
request(admin,f"/manpower/attendance/{legacy_id}/permit",(404,))
request(admin,"/manpower/attendance/"+report_id.group(1)+"/permit")
assert not any(e.get("referenceId")==legacy_id for e in json.loads(get(admin,f"/manpower/groups/{api_group}/events")))
assert json.loads(get(admin,f"/manpower/attendance/published?groupId={api_group}&workDate={DATE}"))["published"] is False
assert "ENGINEER APPROVED" in get(admin,"/manpower?tab=records&reportId="+report_id.group(1))
print("PASS confirmed admin-only report deletion, related data, filters and freed group date",flush=True)

# Android sends Team links, not Person IDs; the role-scoped group access
# projection must still preserve Supervisor and Engineer permissions.
api("PUT",f"/groups/{api_group}/teams",{"teams":[
    {"teamId":api_team,"role":"auto","assignedOn":DATE}
]},bearer=admin_token)
def appoint(person,site,team,role="supervisor",expected=200):
    return api("POST",f"/users/{person}/assign",{"groupId":site,"teamId":team,"role":role},
        bearer=admin_token,expected=expected)
def leader(team):
    data=api("GET","/bootstrap",bearer=admin_token)
    return next(t.get("leaderId") for t in data["teams"] if t["id"]==team)
assert leader(home_team)==sup_id and leader(api_team) is None
assert "QA Work Team" in appoint(sup_id,api_group,api_team,"Team Leader",409)["error"]
api("GET",f"/groups/{api_group}/attendance-routing?teamId={api_team}",bearer=sup_token,expected=403)
# A stale web form is also denied, with no membership or role reassignment.
request(admin,"/manpower/users/assign",(302,),{
    "id":sup_id,"groupId":api_group,"teamId":api_team,"role":"supervisor",
    TOKEN:token(get(admin,"/manpower?tab=users"))})
assert "already leads QA Work Team" in get(admin,"/manpower?tab=users")
assert leader(home_team)==sup_id and leader(api_team) is None
appoint(sup_id,group_id,home_team,"member")
assert leader(home_team) is None
# Competing admins cannot give one person two teams even across groups.
with ThreadPoolExecutor(max_workers=2) as pool:
    bids=[pool.submit(appoint,sup_id,site,team,"supervisor",(200,409))
          for site,team in [(group_id,home_team),(api_group,api_team)]]
    outcomes=[bid.result() for bid in bids]
assert sorted(outcomes)==[200,409],outcomes
assert [leader(home_team),leader(api_team)].count(sup_id)==1
if outcomes[0]==200:appoint(sup_id,group_id,home_team,"member")
else:appoint(sup_id,api_group,api_team,"member")
# Two people cannot take the same slot concurrently.
with ThreadPoolExecutor(max_workers=2) as pool:
    bids=[pool.submit(appoint,person,api_group,api_team,"team_leader",(200,409))
          for person in [sup_id,paid_id]]
    outcomes=[bid.result() for bid in bids]
assert sorted(outcomes)==[200,409],outcomes
winner=[sup_id,paid_id][outcomes.index(200)]
assert leader(api_team)==winner
appoint(winner,api_group,api_team,"member")
appoint(sup_id,api_group,api_team)
appoint(sup_id,api_group,api_team) # idempotent
assert "QA Supervisor" in appoint(paid_id,api_group,api_team,"supervisor",409)["error"]
assert leader(api_team)==sup_id
print("PASS single team leader, cross-group conflict, explicit transfer and concurrent admin decisions",flush=True)
linked_group=next(g for g in api("GET","/bootstrap",bearer=admin_token)["groups"]
    if g["id"]==api_group)
assert linked_group["teamAssignments"]==[{"teamId":api_team,"role":"auto","assignedOn":DATE,
    "memberRoles":{sup_id:"supervisor",eng_id:"engineer",paid_id:"member"}}]
assert {r["role"] for r in linked_group["members"]}=={"supervisor","engineer","member"}
assert any(g["id"]==api_group and len(g["teamAssignments"])==1 for g in
    api("GET","/bootstrap",bearer=sup_token)["groups"]), "Workers see only Teams they belong to"
api("PUT",f"/groups/{api_group}/assignments",{"members":[]},
    bearer=admin_token,expected=409)
api("PUT",f"/groups/{api_group}/teams",{"teams":[
    {"teamId":api_team,"role":"auto","assignedOn":DATE},
    {"teamId":api_team,"role":"auto","assignedOn":DATE}
]},bearer=admin_token,expected=400)
api("PUT",f"/groups/{api_group}/teams",{"teams":[
    {"teamId":api_team,"role":"auto","assignedOn":DATE}
]},bearer=sup_token,expected=403)

assert any(g["id"]==api_group and len(g["members"])==3 for g in
    api("GET","/bootstrap",bearer=admin_token)["groups"])
assert any(g["id"]==api_group for g in api("GET","/bootstrap",bearer=sup_token)["groups"])
assert any(t["id"]==api_team for t in api("GET","/bootstrap",bearer=sup_token)["teams"])
assert "API integration crew" in get(admin,"/manpower?tab=teams"), "API-created team must render in MVC"
assert "API test deployment" in get(admin,"/manpower?tab=groups"), "API-created group must render in MVC"
# One supervisor belongs to both crews. An admin approval in A must never
# override B's Member policy, even though the legacy group projection is Supervisor.
appoint(sup_id,api_group,api_team,"member")
room_a={"teamId":api_team,"role":"member","assignedOn":DATE}
room_b={"teamId":home_team,"role":"auto","assignedOn":DATE}
api("PUT",f"/groups/{api_group}/teams",{"teams":[room_a,room_b]},bearer=admin_token)
def route_path(team):
    return f"/groups/{api_group}/attendance-routing?teamId={team}"
api("GET",route_path(api_team),bearer=sup_token,expected=403)
api("POST",f"/users/{sup_id}/assign",{"teamId":api_team,"groupId":api_group,"role":"team_leader"},
    bearer=sup_token,expected=403)
request(admin,"/manpower/users/assign",(302,),{"id":sup_id,"teamId":api_team,
    "groupId":api_group,"role":"Team Leader",TOKEN:token(get(admin,"/manpower?tab=users"))})
assert set(api("GET",route_path(api_team),bearer=sup_token)["workerIds"])=={sup_id,paid_id}
assert "API integration crew" in appoint(sup_id,api_group,home_team,"supervisor",409)["error"]
api("PUT",f"/groups/{api_group}/teams",{"teams":[dict(room_b,role="supervisor")]},
    bearer=admin_token,expected=409)
assert leader(home_team) is None and leader(api_team)==sup_id
# A shared physical Team cannot receive a different leader through another group.
appoint(eng_id,api_group,home_team)
assert "QA Engineer" in appoint(paid_id,group_id,home_team,"supervisor",409)["error"]
assert leader(home_team)==eng_id
print("PASS same-group duplicate blocked and one leader across links of a shared team",flush=True)
api("GET",route_path(home_team),bearer=sup_token,expected=403)
assert "data-mm-open-attendance" in get(sup[3],f"/manpower?tab=groups&groupId={api_group}&teamId={api_team}")
assert "data-mm-open-attendance" not in get(sup[3],f"/manpower?tab=groups&groupId={api_group}&teamId={home_team}")
mobile=next(g for g in api("GET","/bootstrap",bearer=sup_token)["groups"] if g["id"]==api_group)
assert {t["teamId"]:t["memberRoles"][sup_id] for t in mobile["teamAssignments"]}=={api_team:"supervisor",home_team:"member"}
api("POST",f"/users/{sup_id}/assign",{"teamId":api_team,"groupId":api_group,"role":"member"},bearer=admin_token)
api("GET",route_path(api_team),bearer=sup_token,expected=403)
api("POST",f"/users/{sup_id}/assign",{"teamId":api_team,"groupId":api_group,"role":"team_leader"},bearer=admin_token)
api("PUT",f"/groups/{api_group}/teams",{"teams":[dict(room_a,role="auto")]},bearer=admin_token)
api("GET",route_path(home_team),bearer=sup_token,expected=403)
assert leader(home_team) is None, "Unlinking the last leadership grant must release the slot"
assert sup_id in api("GET",route_path(api_team),bearer=sup_token)["workerIds"]
print("PASS Supervisor / Team Leader approval, demotion, team isolation and engineer exclusion",flush=True)
chat=api("POST",f"/groups/{api_group}/messages",{"text":"Message from mobile","teamId":api_team},
    bearer=sup_token)
assert chat["id"]
assert any(e["text"]=="Message from mobile" for e in
    api("GET",f"/groups/{api_group}/events?teamId={api_team}",bearer=sup_token))
web_events=json.loads(get(sup[3],"/manpower/groups/"+api_group+"/events?teamId="+api_team))
assert any(e["text"]=="Message from mobile" and e["authorId"]==sup_id for e in web_events), "MVC conversation polling must retain author identity"
assert "Message from mobile" in get(admin,"/manpower?tab=groups&groupId="+api_group+"&teamId="+api_team), "Flutter chat message must render in MVC"
eng_token=api("POST","/auth/login",{"username":eng[2],
    "password":"SmokePassword#2026"})["token"]
eng_boot=api("GET","/bootstrap",bearer=eng_token)
assert any(n["company"]=="QA Testing Ltd" for n in eng_boot["workNotices"]), "MVC notice must sync to the Flutter bootstrap"
complaint=api("POST",f"/groups/{api_group}/complaints",
    {"text":"Site safety equipment check","teamId":api_team},bearer=eng_token)["id"]
api("POST",f"/groups/{api_group}/complaints/{complaint}/status",
    {"status":"Under Review","teamId":api_team},bearer=admin_token)
# Work Events: create on the selected Team, notify all its users, verify
# private document access, enforce finishing date and permanently delete.
event_path=f"/groups/{api_group}/teams/{api_team}/work-events"
event_url="/manpower?tab=groups&groupId="+api_group+"&teamId="+api_team
event_form=get(admin,event_url)
request(admin,"/manpower/groups/work-events/create",(302,),[
    ("groupId",api_group),("teamId",api_team),
    ("title","Safety commissioning"),("requiredWorkerCount","20"),
    ("startDate",DATE),("endDate",DAY1),
    ("memberIds",sup_id),("memberIds",paid_id),
    (TOKEN,token(event_form))
],files=[("document","test-work.pdf","application/pdf",
         b"%PDF-1.7\\n1 0 obj<<>>endobj\\n%%EOF")])
events=api("GET",event_path,bearer=eng_token)["workEvents"]
created_work=next(e for e in events if e["title"]=="Safety commissioning")
event_id=created_work["id"]
assert set(created_work["memberIds"])=={sup_id,paid_id}
assert created_work["documentName"]=="test-work.pdf"
assert created_work["hasDocument"] is True
assert created_work["requiredWorkerCount"]==20 and created_work["completedWorkerCount"]==0 and not created_work["endedAt"]
assert not created_work["description"]
summary=next(e for e in api("GET",event_path,bearer=sup_token)["workEvents"] if e["id"]==event_id)
assert summary["title"]=="Safety commissioning" and summary["startDate"]==DATE
assert summary["canViewDetails"] is False and summary["canLinkAttendance"] is True
assert summary["requiredWorkerCount"] is None and summary["memberIds"]==[] and not summary["memberNames"]
assert summary["documentName"] is None and summary["endDate"] is None and not summary["hasDocument"]
api("GET",event_path+"/"+event_id+"/document",bearer=sup_token,expected=403)

request(sup[3],"/manpower/groups/work-events/create",(403,),[("groupId",api_group),("teamId",api_team),("title","Forbidden"),("startDate",DATE),("requiredWorkerCount","1"),("memberIds",sup_id),(TOKEN,token(get(sup[3],event_url)))])
assert any(e["id"]==event_id for e in api("GET","/bootstrap",bearer=eng_token)["workEvents"])
assert "Safety commissioning" in get(sup[3],event_url)
assert "Safety commissioning" not in get(outsider[3],"/manpower?tab=groups&groupId="+api_group)
req=urllib.request.Request(BASE+"/api/v1/manpower"+event_path+"/"+event_id+"/document",
    headers={"Authorization":"Bearer "+eng_token})
with urllib.request.urlopen(req,timeout=30) as result:
    assert result.status==200 and result.read().startswith(b"%PDF-")
api("GET",event_path,bearer=outsider_token,expected=403)
api("POST",event_path+"/"+event_id+"/end",bearer=eng_token,expected=403)
api("POST",event_path+"/"+event_id+"/end",bearer=sup_token,expected=403)
edit_url="/manpower/groups/work-events/"+event_id+"/edit"
edit_fields=[("groupId",api_group),("teamId",api_team),("title","Safety commissioning phase 2"),
    ("requiredWorkerCount","20"),("startDate",DATE),("memberIds",sup_id),("version",created_work["version"])]
request(sup[3],edit_url,(403,),edit_fields+[(TOKEN,token(get(sup[3],event_url)))])
request(admin,edit_url,(302,),edit_fields+[(TOKEN,token(get(admin,event_url)))])
edited=next(e for e in api("GET",event_path,bearer=admin_token)["workEvents"] if e["id"]==event_id)
assert edited["title"]=="Safety commissioning phase 2" and edited["memberIds"]==[sup_id],edited
assert edited["version"]!=created_work["version"] and edited["documentName"]=="test-work.pdf"
assert edited["requiredWorkerCount"]==20 and edited["endDate"] is None

notice=api("POST","/notices",{"company":"API Work Ltd","location":"Plant 7",
    "date":DAY1,"reportingTime":"08:30","instructions":"Safety check",
    "teamId":api_team,"memberIds":[sup_id,paid_id]},bearer=admin_token)
assert notice["id"]
assert any(n["id"]==notice["id"] for n in
    api("GET","/bootstrap",bearer=sup_token)["workNotices"])
assert "API Work Ltd" in get(sup[3],"/manpower?tab=notices"), "Flutter notice must render in MVC"
# Same-team supervisors see the assigned team, never the other team's work.
visible=api("GET","/availability?date="+DAY1,bearer=sup_token)["workers"]
assert eng_id not in {w["id"] for w in visible}
api("POST","/notices",{"company":"Missing team","location":"Area C","date":DAY2,
    "reportingTime":"08:00","memberIds":[sup_id]},bearer=sup_token,expected=400)
api("POST","/notices",{"company":"Invalid crew","location":"Site A","date":DAY2,
    "teamId":api_team,"reportingTime":"08:00","memberIds":[eng_id]},bearer=admin_token,expected=400)
assert next(w for w in visible if w["id"]==sup_id)["teamName"]=="API integration crew"
assert not next(w for w in visible if w["id"]==sup_id)["available"]
api("POST","/notices",{
    "company":"Double book","location":"Blocked","date":DAY1,
    "teamId":api_team,"reportingTime":"09:00","memberIds":[sup_id]
},bearer=admin_token,expected=409)
# Engineer can publish for a team they belong to, but not for other teams.
created_by_engineer=api("POST","/notices",{
    "company":"Engineer work notice","location":"Field B","date":DAY2,
    "teamId":api_team,"reportingTime":"08:00","memberIds":[sup_id]
},bearer=eng_token)
assert created_by_engineer["id"]
assert "Engineer work notice" in get(sup[3],"/manpower?tab=notices")
api("POST","/notices",{
    "company":"Not our team","location":"Forbidden","date":DAY7,
    "teamId":api_team,"reportingTime":"08:00","memberIds":[outsider_id]
},bearer=eng_token,expected=400)
# Outside Engineer can see a busy worker but no details of another team.
private_team=api("POST","/teams",{"name":"Private Team R","description":"Privacy test",
    "memberIds":[outsider_id]},bearer=admin_token)["id"]
private_group=api("POST","/groups",{"name":"Private Group R",
    "description":"Separate work scope"},bearer=admin_token)["id"]
api("PUT",f"/groups/{private_group}/assignments",{"members":[{
    "personId":outsider_id,"role":"engineer","assignedOn":DATE}]},bearer=admin_token)
hidden=api("GET","/availability?date="+DAY1,bearer=outsider_token)["workers"]
worker_in_other_team=next(w for w in hidden if w["id"]==sup_id)
assert worker_in_other_team["available"] is False
assert worker_in_other_team["teamName"] is None
assert worker_in_other_team["company"] is None
assert "API integration crew" not in get(outsider[3],
    "/manpower?tab=availability&date="+DAY1)
# New engineer also cannot publish to the original team without membership.
api("POST","/notices",{
    "company":"Unauthorized","location":"Forbidden","date":DAY7,
    "teamId":api_team,"reportingTime":"08:00","memberIds":[sup_id]
},bearer=outsider_token,expected=403)
api("POST","/settings/overtime",{"multiplier":1.5},bearer=admin_token)
api("POST","/workers",{"name":"Invalid Role Worker",
    "username":"invalid_role_"+random,"password":"StrongPassword123!",
    "hourlyRate":250,"requestedRole":"admin"},bearer=admin_token,expected=400)
api_new=api("POST","/workers",{"name":"API Created Worker",
    "username":"api_created_"+random,"password":"StrongPassword123!",
    "hourlyRate":250},bearer=admin_token)["id"]
assert api_new
# Requesting Engineer is NOT sufficient to grant group permissions.
api("POST",f"/users/{api_new}/manage",{
    "name":"API Created Worker","username":"api_created_"+random,
    "requestedRole":"engineer","active":False,"hourlyRate":250
},bearer=admin_token)
users=api("GET","/users",bearer=admin_token)["users"]
assert next(u for u in users if u["id"]==api_new)["isActive"] is False
api("POST",f"/users/{api_new}/manage",{
    "name":"API Created Worker","username":"api_created_"+random,
    "requestedRole":"engineer","active":True,"hourlyRate":250
},bearer=admin_token)
new_token=api("POST","/auth/login",{"username":"api_created_"+random,
    "password":"StrongPassword123!"})["token"]
new_boot=api("GET","/bootstrap",bearer=new_token)
assert new_boot["groups"]==[]
def api_multipart(path,fields,token_,expected=200,photo=True):
    boundary="cytech-api-"+uuid4().hex
    buf=b""
    for key,value in fields.items():
        buf+=(f"--{boundary}\r\nContent-Disposition: form-data; name=\"{key}\"\r\n\r\n{value}\r\n").encode()
    if photo: buf+=(f"--{boundary}\r\nContent-Disposition: form-data; name=\"permit\"; filename=\"permit.jpg\"\r\n"
          "Content-Type: image/jpeg\r\n\r\n").encode()+image+b"\r\n"
    buf+=f"--{boundary}--\r\n".encode()
    req=urllib.request.Request(BASE+"/api/v1/manpower"+path,data=buf,
        headers={"Authorization":"Bearer "+token_,
            "Content-Type":"multipart/form-data; boundary="+boundary},method="POST")
    for attempt in range(2):
        try: res=urllib.request.urlopen(req,timeout=60)
        except urllib.error.HTTPError as e: res=e
        with res: body=res.read()
        if res.status!=429 or attempt: break
        print("CI waiting for public write rate limit window",flush=True)
        time.sleep(65)
    assert res.status in (expected if isinstance(expected,tuple) else (expected,)),(path,res.status,expected,body[:300])
    return json.loads(body) if body else {}

edit_path=event_path+"/"+event_id+"/edit"
patch={"title":"Safety commissioning","startDate":EARLY,"endDate":DAY1,"version":edited["version"],
       "requiredWorkerCount":2,"memberIdsJson":json.dumps([sup_id,paid_id])}
api_multipart(edit_path,patch,eng_token,expected=403,photo=False)
api_multipart(edit_path,dict(patch,version=created_work["version"]),admin_token,expected=409,photo=False)
api_multipart(edit_path,dict(patch,requiredWorkerCount=0),admin_token,expected=400,photo=False)
assert api_multipart(edit_path,patch,admin_token,photo=False)["id"]==event_id
updated=next(e for e in api("GET",event_path,bearer=eng_token)["workEvents"] if e["id"]==event_id)
assert updated["requiredWorkerCount"]==2 and set(updated["memberIds"])=={sup_id,paid_id}
assert updated["documentName"]=="test-work.pdf" and updated["endDate"]==DAY1
scan=api_multipart("/attendance/scan",{"groupId":api_group,"teamId":api_team},sup_token)
assert scan["code"]=="16385"
members=[
    {"personId":sup_id,"present":True,"hours":8,"regularHours":8,"overtimeHours":0},
    {"personId":paid_id,"present":True,"hours":9,"regularHours":8,"overtimeHours":1}
]
invalid=[dict(members[0],regularHours=7,overtimeHours=1),members[1]]
allow_late_fixture(api_group,api_team,DATE)
api_multipart("/attendance/publish",{"groupId":api_group,"teamId":api_team,"workDate":DATE,
    "confirmedCode":"16385","workedUnderCompany":"API Work Ltd","reviewEngineerId":eng_id,"linesJson":json.dumps(invalid)},sup_token,expected=400)
missing_status=[{k:v for k,v in members[0].items() if k!="present"},members[1]]
api_multipart("/attendance/publish",{"groupId":api_group,"teamId":api_team,"workDate":DATE,
    "confirmedCode":"16385","workedUnderCompany":"API Work Ltd","reviewEngineerId":eng_id,"linesJson":json.dumps(missing_status)},sup_token,expected=400)
route_options=api("GET",f"/groups/{api_group}/attendance-routing?teamId={api_team}",bearer=sup_token)
assert "API Work Ltd" in route_options["companies"] and any(e["id"]==eng_id for e in route_options["engineers"])
assert set(route_options["workerIds"])=={sup_id,paid_id}
all_absent=[{"personId":sup_id,"present":False},{"personId":paid_id,"present":False,"hours":9,"overtimeHours":1}]
absent_post={"groupId":api_group,"teamId":api_team,"workDate":ABSENT_DAY,"confirmedCode":"12345",
    "linesJson":json.dumps(all_absent)}
# Backdated shifts are locked regardless of the runner's local time. The two
# clients share one queue and only the requester can use this permission.
late_fields={"groupId":api_group,"teamId":api_team,"workDate":ABSENT_DAY}
late_url="/attendance/late-requests"
late_gate="/attendance/published?"+urllib.parse.urlencode(late_fields)
def late_status(bearer):return api("GET",late_gate,bearer=bearer)["status"]
def late_queue(bearer):return api("GET","/bootstrap",bearer=bearer)["lateAttendanceRequests"]
assert late_status(sup_token)=="locked" and late_status(admin_token)=="open"
assert "10:30 PM" in api_multipart("/attendance/publish",absent_post,sup_token,expected=423,photo=False)["error"]
web_fields={**late_fields,TOKEN:token(get(sup[3],event_url))}
request(sup[3],"/manpower/attendance/publish",(423,),{**web_fields,"confirmedCode":"12345",
    "attendance_"+sup_id.replace("-",""):"absent","attendance_"+paid_id.replace("-",""):"absent"})
api("POST",late_url,late_fields,bearer=eng_token,expected=403)
api("POST",late_url,late_fields,bearer=admin_token,expected=403)
request(sup[3],"/manpower"+late_url,(400,),late_fields)
request(sup[3],"/manpower"+late_url,(200,),web_fields)
assert api("POST",late_url,late_fields,bearer=sup_token)["status"]=="pending"
# An explicit team leader still appears in the queue with a Member default.
api("PUT",f"/groups/{api_group}/teams",{"teams":[room_a]},bearer=admin_token)
pending=late_queue(admin_token)
assert len(pending)==1 and pending[0]["requesterName"]=="QA Supervisor"
api("POST",f"/users/{sup_id}/assign",{"teamId":api_team,"groupId":api_group,"role":"member"},bearer=admin_token)
assert late_queue(admin_token)==[]
api("POST",f"/users/{sup_id}/assign",{"teamId":api_team,"groupId":api_group,"role":"supervisor"},bearer=admin_token)
assert pending[0]["teamName"]=="API integration crew" and pending[0]["workDate"].startswith(ABSENT_DAY)
assert not late_queue(sup_token) and not late_queue(eng_token)
assert late_status(sup_token)=="pending"
request(sup[3],"/manpower"+late_url,(403,))
decision_url=late_url+"/"+pending[0]["id"]+"/decide"
api("POST",decision_url,{"decision":"approve"},bearer=sup_token,expected=403)
api("POST",decision_url,{"decision":"approve"},bearer=eng_token,expected=403)
overview=get(admin,"/manpower")
assert pending[0]["id"] in overview and "Late attendance requests" in overview
api("PUT",f"/groups/{api_group}/teams",{"teams":[dict(room_a,role="auto")]},bearer=admin_token)
request(admin,"/manpower"+decision_url,(302,),{"decision":"decline",TOKEN:token(overview)})
assert late_status(sup_token)=="declined"
assert api("POST",late_url,late_fields,bearer=sup_token)["status"]=="pending"
api("POST",decision_url,{"decision":"approve"},bearer=admin_token,expected=409)
retry=late_queue(admin_token)
assert len(retry)==1 and retry[0]["id"]!=pending[0]["id"]
decision_url=late_url+"/"+retry[0]["id"]+"/decide"
api("POST",decision_url,{"decision":"approve"},bearer=admin_token)
api("POST",decision_url,{"decision":"approve"},bearer=admin_token,expected=409)
assert late_status(sup_token)=="approved" and not late_queue(admin_token)
assert json.loads(get(sup[3],"/manpower"+late_gate))["canPublish"]
assert api("GET",late_gate.replace(ABSENT_DAY,EARLY),bearer=sup_token)["status"]=="locked"
other_scope=f"/attendance/published?groupId={group_id}&teamId={home_team_id}&workDate={ABSENT_DAY}"
api("GET",other_scope,bearer=sup_token,expected=403) # prior team lost its publishing grant
api_multipart("/attendance/publish",dict(absent_post,linesJson=json.dumps(all_absent+[{"personId":eng_id,"present":True}])),sup_token,expected=400,photo=False)
assert late_status(sup_token)=="approved", "Rejected data must not consume an approval"
absent_report=api_multipart("/attendance/publish",absent_post,sup_token,photo=False)
assert late_status(sup_token)=="published"
assert api("POST",late_url,late_fields,bearer=sup_token)["published"] is True
print("PASS late attendance gate, per-date scope, web/mobile requests, admin decisions and retry",flush=True)
empty=next(a for a in api("GET","/bootstrap",bearer=sup_token)["attendance"] if a["id"]==absent_report["id"])
assert empty["hours"]=={sup_id:0,paid_id:0} and not any(empty["present"].values())
second_po=api_multipart(event_path,{"title":"Second matching PO","startDate":DATE,
    "memberIdsJson":json.dumps([sup_id,paid_id])},admin_token,photo=False)["id"]
# A company by itself goes to Cytech, with no photo and no pending approval.
single=[members[0],{"personId":paid_id,"present":False}]
api_multipart("/attendance/publish",{"groupId":api_group,"teamId":api_team,"workDate":DATE,
    "confirmedCode":"01234","workplace":"Plant B","linesJson":json.dumps(single)},sup_token,expected=403,photo=False)
direct=api_multipart("/attendance/publish",{"groupId":api_group,"teamId":api_team,"workDate":EARLY,
    "confirmedCode":"01234","workedUnderCompany":"API Work Ltd","workplace":"Plant B",
    "linesJson":json.dumps(single)},admin_token,photo=False)
assert direct["approvalStatus"]=="published" and direct["permitCode"]=="01234"
saved=next(a for a in api("GET","/bootstrap",bearer=admin_token)["attendance"] if a["id"]==direct["id"])
assert saved["workplace"]=="Plant B" and saved["reviewEngineerName"]=="Cytech" and not saved["permit"]["imagePath"]
assert saved["hours"]=={sup_id:8,paid_id:0} and saved["present"]=={sup_id:True,paid_id:False}
api("POST",f"/attendance/{direct['id']}/approve",bearer=eng_token,expected=403)
assert next(e for e in api("GET",event_path,bearer=eng_token)["workEvents"] if e["id"]==event_id)["completedWorkerCount"]==1
api_multipart("/attendance/publish",{"groupId":api_group,"teamId":api_team,"workDate":DATE,
    "linesJson":json.dumps(members)},sup_token,expected=400,photo=False)
api_multipart("/attendance/publish",{"groupId":api_group,"teamId":api_team,"workDate":DATE,
    "confirmedCode":"16385","workedUnderCompany":"Unknown Company","reviewEngineerId":eng_id,"linesJson":json.dumps(members)},sup_token,expected=400)
published=api_multipart("/attendance/publish",{
    "groupId":api_group,"teamId":api_team,"workDate":DATE,
    "linesJson":json.dumps(members),"reviewEngineerId":eng_id},sup_token)
assert next(e for e in api("GET",event_path,bearer=eng_token)["workEvents"] if e["id"]==event_id)["completedWorkerCount"]==1
assert published["permitCode"]=="16385"
check_day=f"/attendance/published?groupId={api_group}&teamId={api_team}&workDate="
assert api("GET",check_day+DATE,bearer=sup_token)["published"] is True
assert api("GET",check_day+DAY2,bearer=sup_token)["published"] is False
api("GET",check_day+DATE,bearer=outsider_token,expected=403)
# The pending report reserves the day, including attempts by another publisher.
rejected=api_multipart("/attendance/publish",dict(absent_post,workDate=DATE),admin_token,expected=409,photo=False)
assert duplicate_message in rejected["error"]
assert not next(a for a in api("GET","/bootstrap",bearer=admin_token)["attendance"] if a["id"]==published["id"])["isSuperseded"]
api("POST",f"/attendance/{published['id']}/approve",bearer=sup_token,expected=403)
api("POST",f"/attendance/{published['id']}/approve",bearer=admin_token,expected=403)
approval=api("POST",f"/attendance/{published['id']}/approve",bearer=eng_token)
assert approval["engineerName"]=="QA Engineer"
finished=next(e for e in api("GET",event_path,bearer=eng_token)["workEvents"] if e["id"]==event_id)
assert finished["completedWorkerCount"]==2 and finished["endedAt"],finished
api_multipart(edit_path,dict(patch,version=finished["version"]),admin_token,expected=400,photo=False)
overlap=next(e for e in api("GET",event_path,bearer=eng_token)["workEvents"] if e["id"]==second_po)
assert overlap["completedWorkerCount"]==2 and overlap["endedAt"],overlap
api("DELETE",f"/groups/{api_group}/teams/{api_team}/activity/workevent/{event_id}",
    bearer=sup_token,expected=403)
api("DELETE",f"/groups/{api_group}/teams/{api_team}/activity/workevent/{event_id}",
    bearer=admin_token,expected=204)
assert all(e["id"]!=event_id for e in api("GET",event_path,bearer=admin_token)["workEvents"])
api("GET",event_path+"/"+event_id+"/document",bearer=eng_token,expected=404)

api("POST",f"/attendance/{published['id']}/approve",bearer=eng_token,expected=409)
ledger=api("GET",f"/payroll?month={DATE[:7]}&groupId={api_group}",bearer=admin_token)
expected_pay=5250+(2400 if EARLY[:7]==DATE[:7] else 0)
assert ledger["totalGross"]==expected_pay,(ledger["totalGross"],expected_pay)
# Historical, complete exports must use work date, team and current revision.
previous=(date.today()-timedelta(days=1)).isoformat()
request(admin,"/manpower/attendance/publish",(302,),[
    ("groupId",api_group),("teamId",api_team),("workDate",previous),("confirmedCode","01234"),
    ("attendance_"+sup_id.replace("-",""),"absent"),
    ("attendance_"+paid_id.replace("-",""),"absent"),(TOKEN,token(get(admin,event_url)))])
scope=f"groupId={api_group}&teamId={api_team}"
dates=f"fromDate={previous}&toDate={DATE}&{scope}"
def read_attendance_csv(session,filters):
    res,body=request(session,"/manpower/attendance/download?"+filters)
    assert "attachment" in res.headers["Content-Disposition"] and "text/csv" in res.headers["Content-Type"]
    return list(csv.DictReader(io.StringIO(body.lstrip("\ufeff"))))
exported=read_attendance_csv(admin,dates)
assert len(exported)==4 and [r["Date"] for r in exported]==[previous,previous,DATE,DATE],exported
assert all(r["Status"]=="Absent" and r["Permit number"]=="01234" and float(r["Total hours"])==0 for r in exported[:2])
assert all(r["Review"]=="Approved" and r["Approved by"]=="QA Engineer" for r in exported[2:])
assert sum(float(r["Overtime hours"]) for r in exported)==1
assert len(read_attendance_csv(admin,dates+"&q=01234"))==2
assert len(read_attendance_csv(admin,f"fromDate={DATE}&{scope}"))==2
assert len(read_attendance_csv(sup[3],dates))==2
assert len(read_attendance_csv(eng[3],dates))==2
request(outsider[3],"/manpower/attendance/download?"+dates,(404,))
request(admin,"/manpower/attendance/download?fromDate="+DATE+"&toDate="+previous,(400,))
request(admin,"/manpower/attendance/download?fromDate="+DAY2+"&"+scope,(404,))
print_range=get(admin,"/manpower/attendance/download?format=print&"+dates)
assert "01234" in print_range and "16385" in print_range and "12345" not in print_range
assert "QA Plant Alpha" not in print_range
mobile_download="/attendance/reports?"+dates
assert len(api("GET",mobile_download,bearer=admin_token)["attendance"])==2
assert [a["id"] for a in api("GET",mobile_download,bearer=eng_token)["attendance"]]==[published["id"]]
assert not api("GET",mobile_download,bearer=outsider_token)["attendance"]
api("GET","/attendance/reports?fromDate="+DATE+"&toDate="+previous,bearer=admin_token,expected=400)
mobile_request=urllib.request.Request(BASE+"/api/v1/manpower"+mobile_download+"&format=csv",
    headers={"Authorization":"Bearer "+admin_token})
with urllib.request.urlopen(mobile_request,timeout=30) as response:
    assert list(csv.DictReader(io.StringIO(response.read().decode("utf-8-sig"))))==exported
# Race a web form and the mobile API on one unused date. Exactly one can succeed.
race_day=DAY9
allow_late_fixture(api_group,api_team,race_day)
race_token=token(get(admin,event_url))
with ThreadPoolExecutor(max_workers=2) as pool:
    mobile=pool.submit(api_multipart,"/attendance/publish",dict(absent_post,workDate=race_day),sup_token,(200,409),False)
    web=pool.submit(request,admin,"/manpower/attendance/publish",(302,409),[
        ("groupId",api_group),("teamId",api_team),("workDate",race_day),("confirmedCode","57777"),
        ("attendance_"+sup_id.replace("-",""),"absent"),("attendance_"+paid_id.replace("-",""),"absent"),
        (TOKEN,race_token)])
    mobile_result=mobile.result()
    web_response,web_body=web.result()
assert (web_response.code==302) != ("id" in mobile_result),(web_response.code,mobile_result)
assert "already been published" in (mobile_result["error"] if web_response.code==302 else web_body)
race_reports=[a for a in api("GET","/bootstrap",bearer=admin_token)["attendance"] if a["groupId"]==api_group and a["date"]==race_day]
assert len(race_reports)==1 and not race_reports[0]["isSuperseded"]
print("PASS same-day mobile and web attempts leave exactly one report",flush=True)
print("PASS day, range, team, search, approval and private attendance downloads",flush=True)
api("GET",f"/payroll?month={DATE[:7]}",bearer=sup_token,expected=403)
req=urllib.request.Request(BASE+f"/api/v1/manpower/attendance/{published['id']}/permit",
    headers={"Authorization":"Bearer "+eng_token})
with urllib.request.urlopen(req,timeout=30) as result:
    assert result.status==200 and result.headers["Content-Type"].startswith("image/")
    assert len(result.read())>30000

# Individual approvals must match a linked team, and survive a roster refresh.
api("POST",f"/users/{api_new}/assign",{
    "teamId":home_team,"groupId":api_group,"role":"engineer"
},bearer=admin_token,expected=409)
api("POST",f"/users/{api_new}/assign",{
    "teamId":api_team,"groupId":api_group,"role":"engineer"
},bearer=admin_token,expected=409)
api("POST","/teams",{
    "id":api_team,"name":"API integration crew","description":"API test",
    "memberIds":[sup_id,eng_id,paid_id,api_new]
},bearer=admin_token,expected=409)
def engineer_roster():
    return next(t for t in api("GET","/bootstrap",bearer=admin_token)["teams"] if t["id"]==api_team)
assert engineer_roster()["responsibleEngineerId"]==eng_id and api_new not in engineer_roster()["memberIds"]
api("POST","/teams",{"id":api_team,"name":"API integration crew","description":"API test",
    "memberIds":[sup_id,paid_id]},bearer=admin_token)
assert engineer_roster().get("responsibleEngineerId") is None
api("POST",f"/users/{api_new}/assign",{
    "teamId":api_team,"groupId":api_group,"role":"member"
},bearer=admin_token)
assert engineer_roster().get("responsibleEngineerId") is None, "A requested role is not an appointment"
api("POST",f"/users/{api_new}/assign",{
    "teamId":api_team,"groupId":api_group,"role":"engineer"
},bearer=admin_token)
api("POST","/teams",{"id":api_team,"name":"API integration crew","description":"API test",
    "memberIds":[sup_id,paid_id,api_new]},bearer=admin_token)
assert engineer_roster()["responsibleEngineerId"]==api_new
print("PASS second engineer rejected on roster and role writes, replacement and refresh",flush=True)
assigned_boot=api("GET","/bootstrap",bearer=new_token)
assert any(g["id"]==api_group and any(m["personId"]==api_new and
    m["role"]=="engineer" for m in g["members"]) for g in assigned_boot["groups"])
assert any(t["id"]==api_team for t in assigned_boot["teams"])
assert not any(a["id"]==published["id"] for a in assigned_boot["attendance"])
api("GET",f"/attendance/{published['id']}/permit",bearer=new_token,expected=403)
api("POST",f"/attendance/{published['id']}/approve",bearer=new_token,expected=403)
assert not any(e.get("referenceId")==published["id"] for e in api("GET",f"/groups/{api_group}/events?teamId={api_team}",bearer=new_token))
assert not api("GET",mobile_download,bearer=new_token)["attendance"]

# Non-admin cannot manage any account, even after choosing a privileged role.
api("POST",f"/users/{api_new}/manage",{
    "name":"Self Service","username":"api_created_"+random,
    "requestedRole":"supervisor","active":True,"hourlyRate":250
},bearer=new_token,expected=403)

# Deleted users cannot revoke themselves, another user, or an administrator.
api("DELETE",f"/users/{api_new}",bearer=sup_token,expected=403)
api("DELETE",f"/users/{member_id}",bearer=admin_token,expected=403)
deleted=api("DELETE",f"/users/{api_new}",bearer=admin_token)
assert deleted["deleted"] is True and deleted["archived"] is False
api("GET","/auth/me",bearer=new_token,expected=401)
assert all(p["id"]!=api_new for p in api("GET","/users",bearer=admin_token)["users"])
assert all(p["id"]!=api_new for p in api("GET","/bootstrap",bearer=admin_token)["people"])
api("DELETE",f"/users/{api_new}",bearer=admin_token,expected=404)


html=get(admin,"/manpower?tab=accounts")
request(admin,"/manpower/accounts/admin-role",(302,),{
    "id":member_id,"enabled":"false",TOKEN:token(html)})
api("GET","/auth/me",bearer=admin_token,expected=401)
api("POST","/auth/logout",bearer=sup_token,expected=204)
api("GET","/auth/me",bearer=sup_token,expected=401)

# Old archive endpoint is deliberately disabled: Admin must permanently delete.
request(admin,"/manpower/groups/archive",(410,),{
    "id":group_id,TOKEN:token(get(admin,"/manpower?tab=groups&groupId="+group_id))})
assert "QA Plant Alpha" in get(admin,"/manpower?tab=records")
assert "QA Plant Alpha" in get(admin,"/manpower/print/monthly?month="+DATE[:7])

# A web-admin deletion permanently removes the account. Preserve historical wages.
html=get(admin,"/manpower?tab=users")
request(admin,"/manpower/users/delete",(302,),{
    "id":eng_id,"confirmation":eng[2],TOKEN:token(html)})
html=get(admin,"/manpower?tab=users")
assert eng[2] not in html
api("GET","/auth/me",bearer=eng_token,expected=401)
request(admin,"/manpower/users/delete",(302,),{
    "id":member_id,"confirmation":member[2],TOKEN:token(html)})
archived_payroll=get(admin,"/manpower/print/monthly?month="+DATE[:7])
assert "QA Member" in archived_payroll, "Permanently deleted workers must retain payroll history."
assert "QA Engineer" in get(admin,"/manpower?tab=records"), "Historical attendance must survive account deletion."
# When Admin explicitly deletes the Group, its records must actually leave SQL.
group_delete_html=get(admin,"/manpower?tab=groups&groupId="+group_id)
request(admin,"/manpower/groups/delete",(302,),{
    "id":group_id,"confirmation":"QA Plant Alpha",TOKEN:token(group_delete_html)})
assert "QA Plant Alpha" not in get(admin,"/manpower?tab=records"), "Group was archived rather than permanently removed"
assert "QA Plant Alpha" not in get(admin,"/manpower/print/monthly?month="+DATE[:7]), "Deleted Group payroll still exists"

# Supply disposable test personas for browser acceptance checks. This file
# stays only on the CI runner and is never included in an artifact or commit.
browser_engineer=client()
browser_engineer_username="qa_browser_engineer_"+random
browser_registration=get(browser_engineer,"/manpower/register")
request(browser_engineer,"/manpower/register",(302,),{
    "name":"QA Browser Engineer","username":browser_engineer_username,
    "password":"SmokePassword#2026","role":"engineer",
    TOKEN:token(browser_registration)})
directory=get(admin,"/manpower?tab=accounts")
new_worker=re.search(
    r'<input type="hidden" name="id" value="([^"]+)"/><label>Name<input name="name" value="QA Browser Engineer"',
    directory)
assert new_worker, "Could not locate new test Engineer in Admin accounts"
browser_eng_id=new_worker.group(1)
browser_member=client()
browser_member_username="qa_browser_member_"+random
browser_member_registration=get(browser_member,"/manpower/register")
request(browser_member,"/manpower/register",(302,),{
    "name":"QA Browser Member","username":browser_member_username,
    "password":"SmokePassword#2026","role":"member",
    TOKEN:token(browser_member_registration)})
directory=get(admin,"/manpower?tab=accounts")
browser_member_row=re.search(
    r'<input type="hidden" name="id" value="([^"]+)"/><label>Name<input name="name" value="QA Browser Member"',
    directory)
assert browser_member_row, "Could not locate new browser Member in Admin accounts"
browser_member_id=browser_member_row.group(1)
team_page=get(admin,"/manpower?tab=teams")
request(admin,"/manpower/teams/save",(302,),[
    ("name","QA Browser Crew"),("description","Browser role verification"),
    ("members",browser_eng_id),("members",browser_member_id),
    (TOKEN,token(team_page))])
# The temporary API-Admin token was revoked during the account-delete tests.
# The corporate Admin web session is still valid; use the Groups form.
browser_group_page=get(admin,"/manpower?tab=groups&groupId="+api_group)
browser_team_match=re.search(
    r'<input type="checkbox" name="teamIds" value="([0-9a-f-]+)"/>\s*<span class="mm-group-team-icon" aria-hidden="true">T</span>\s*<span><b>QA Browser Crew</b>',
    browser_group_page)
assert browser_team_match, "New Team must appear in the Group selector"
request(admin,"/manpower/groups/teams/save",(302,),{
    "groupId":api_group,"teamIds":browser_team_match.group(1),
    "role":"auto","assignedOn":DATE,TOKEN:token(browser_group_page)})
assert "QA Browser Crew" in get(admin,"/manpower?tab=groups&groupId="+api_group)
assert "QA Browser Engineer" in get(admin,"/manpower?tab=groups&groupId="+api_group+"&teamId="+browser_team_match.group(1))
# Team isolation: a Supervisor from a different linked Team must not read
# or publish private chat and issue activity in the Browser crew's workspace.
other_team=browser_team_match.group(1)
# A second Team can publish on the same date. Repeating it in that Team is blocked.
other_room=f"/manpower?tab=groups&groupId={api_group}&teamId={other_team}"
other_post=[("groupId",api_group),("teamId",other_team),("workDate",DATE),("confirmedCode","83641"),
    ("attendance_"+browser_member_id.replace("-",""),"present"),(TOKEN,token(get(admin,other_room)))]
request(admin,"/manpower/attendance/publish",(302,),other_post)
_,error=request(admin,"/manpower/attendance/publish",(409,),other_post)
assert duplicate_message in error
both=get(admin,f"/manpower?tab=records&groupId={api_group}&fromDate={DATE}")
assert "83641" in both and "16385" in both
print("PASS one report per group, team and day",flush=True)
# Account cleanup deliberately revokes earlier bearer sessions. Reauthenticate
# active Team members before checking cross-Team authorization.
fresh_supervisor=api("POST","/auth/login",{
    "username":sup[2],"password":"SmokePassword#2026"})["token"]
# The original Engineer account was deleted by the retention test above.
# Use an active Engineer linked only to the Browser Team for cross-Team denial.
browser_engineer_token=api("POST","/auth/login",{
    "username":browser_engineer_username,"password":"SmokePassword#2026"})["token"]
api("GET",f"/groups/{api_group}/events?teamId={other_team}",
    bearer=fresh_supervisor,expected=403)
api("POST",f"/groups/{api_group}/messages",
    {"teamId":other_team,"text":"Cross-team leak attempt"},
    bearer=fresh_supervisor,expected=403)
api("POST",f"/groups/{api_group}/complaints",
    {"teamId":api_team,"text":"Cross-team issue attempt"},
    bearer=browser_engineer_token,expected=403)
assert "Cross-team leak attempt" not in get(admin,
    "/manpower?tab=groups&groupId="+api_group+"&teamId="+other_team)
# The engineer's PO authorization covers the group, even without access to that
# Team's chat. Supervisors still see only title/start.
cross_po_room="/manpower?tab=groups&groupId="+api_group+"&teamId="+api_team
request(admin,"/manpower/groups/work-events/create",(302,),[
    ("groupId",api_group),("teamId",api_team),("title","Cross-team PO review QA"),
    ("startDate",DATE),("requiredWorkerCount","1"),("memberIds",sup_id),
    (TOKEN,token(get(admin,cross_po_room)))
],files=[("document","cross-review.pdf","application/pdf",b"%PDF-1.7\n1 0 obj<<>>endobj\n%%EOF")])
cross_po=next(e for e in api("GET",event_path,bearer=browser_engineer_token)["workEvents"] if e["title"]=="Cross-team PO review QA")
assert cross_po["canViewDetails"] and cross_po["requiredWorkerCount"]==1 and cross_po["memberIds"]==[sup_id]
assert any(e["id"]==cross_po["id"] and e["canViewDetails"] for e in api("GET","/bootstrap",bearer=browser_engineer_token)["workEvents"])
assert "Cross-team PO review QA" in get(browser_engineer,"/manpower?tab=approvals")
cross_public=next(e for e in api("GET",event_path,bearer=fresh_supervisor)["workEvents"] if e["id"]==cross_po["id"])
assert cross_public["memberIds"]==[] and cross_public["documentName"] is None


Path("/tmp/cy-manpower-browser-personas.json").write_text(json.dumps({
    "groupId":api_group,"workDate":DATE,"openDate":DAY2,"lateDate":(date.today()-timedelta(days=7)).isoformat(),
    "teamsByRole":{"supervisor":api_team,
                   "engineer":other_team,"member":other_team},
    "accounts":[
      {"role":"supervisor","username":sup[2]},
      {"role":"engineer","username":browser_engineer_username},
      {"role":"member","username":browser_member_username},
    ],
    "password":"SmokePassword#2026",
}),encoding="utf-8")

print("Manpower end-to-end smoke passed",flush=True)


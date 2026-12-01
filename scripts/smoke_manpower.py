"""End-to-end manpower workflow on CI's disposable SQL Server, using HTTP only."""
import http.cookiejar
import io
import json
import os
import re
import urllib.error
import urllib.parse
import urllib.request
from datetime import date
from html import unescape
from uuid import uuid4

from PIL import Image, ImageDraw, ImageFont

BASE = "http://127.0.0.1:" + os.environ.get("WEB_PORT", "8105")
TOKEN = "__RequestVerificationToken"
DATE = date.today().isoformat()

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
random=uuid4().hex[:8]
accounts=[]
for name,role in [("QA Supervisor","supervisor"),("QA Engineer","engineer"),("QA Member","member"),("QA Outsider","outsider")]:
    opener=client()
    username=f"qa_{role}_{random}"
    register=get(opener,"/manpower/register")
    response,_=request(opener,"/manpower/register",(302,),
        {"name":name,"username":username,"password":"SmokePassword#2026",TOKEN:token(register)})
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
for person,role in ((sup_id,"supervisor"),(eng_id,"engineer"),(member_id,"member")):
    html=get(admin,"/manpower?tab=groups&groupId="+group_id)
    request(admin,"/manpower/groups/assign",(302,),{
        "groupId":group_id,"personId":person,"role":role,"assignedOn":DATE,TOKEN:token(html)})
assert "QA Plant Alpha" in get(sup[3],"/manpower?tab=groups&groupId="+group_id)
assert "QA Plant Alpha" not in get(outsider[3],"/manpower?tab=groups")
response,_=request(outsider[3],"/manpower/groups/message",(403,),
    {"groupId":group_id,"text":"Illegal post",TOKEN:token(get(outsider[3],"/manpower"))})
request(member[3],"/manpower/groups/message",(302,),
    {"groupId":group_id,"text":"Member says hello",TOKEN:token(get(member[3],"/manpower"))})
assert "Member says hello" in get(sup[3],"/manpower?tab=groups&groupId="+group_id)
request(eng[3],"/manpower/groups/complaint",(302,),
    {"groupId":group_id,"text":"Replace damaged harness",TOKEN:token(get(eng[3],"/manpower"))})
assert "Replace damaged harness" in get(admin,"/manpower?tab=groups&groupId="+group_id)
notice=get(admin,"/manpower?tab=notices")
request(admin,"/manpower/notices/save",(302,),[
    ("company","QA Testing Ltd"),("location","North work site"),("workDate",DATE),
    ("reportingTime","08:00"),("instructions","Report to gate three"),
    ("members",eng_id),("members",member_id),(TOKEN,token(notice))])
assert "QA Testing Ltd" in get(member[3],"/manpower?tab=notices")
assert "QA Testing Ltd" not in get(outsider[3],"/manpower?tab=notices")

image=jpeg_permit()
assert len(image)>30000, len(image)
s=get(sup[3],"/manpower?tab=groups&groupId="+group_id)
response,payload=request(sup[3],"/manpower/attendance/scan",(200,),[
    ("groupId",group_id),(TOKEN,token(s))],
    [("permit","qa-permit.jpg","image/jpeg",image)])
assert json.loads(payload)["code"]=="16385",payload
response,_=request(sup[3],"/manpower/attendance/publish",(302,),[
    ("groupId",group_id),("workDate",DATE),("confirmedCode","16385"),
    ("present_"+sup_id.replace("-",""),"on"),("hours_"+sup_id.replace("-",""),"8"),
    ("present_"+eng_id.replace("-",""),"on"),("hours_"+eng_id.replace("-",""),"9"),
    ("hours_"+member_id.replace("-",""),"0"),(TOKEN,token(s))],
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
assert "QA Supervisor" in monthly and "QA Engineer" in monthly
assert "2,700.00" in monthly, "8h+9h at 300/hr expected 5,100 BDT gross"
assert "APPROVED" in monthly
request(outsider[3],"/manpower/attendance/"+report_id.group(1)+"/permit",(403,))
# A corrected report for the same group/date supersedes payroll and starts fresh approval.
latest_page=get(sup[3],"/manpower?tab=groups&groupId="+group_id)
request(sup[3],"/manpower/attendance/publish",(302,),[
    ("groupId",group_id),("workDate",DATE),("confirmedCode","16385"),
    ("present_"+sup_id.replace("-",""),"on"),("hours_"+sup_id.replace("-",""),"8"),
    ("present_"+eng_id.replace("-",""),"on"),("hours_"+eng_id.replace("-",""),"8"),
    ("hours_"+member_id.replace("-",""),"0"),(TOKEN,token(latest_page))],
    [("permit","qa-permit.jpg","image/jpeg",image)])
records=get(admin,"/manpower?tab=records")
assert "Superseded" in records
assert "NOT YET APPROVED" in records
monthly=get(admin,"/manpower/print/monthly?month="+DATE[:7])
assert "2,400.00" in monthly
assert "2,700.00" not in monthly, "corrected hours must replace the previous payroll effective row"
new_inbox=get(eng[3],"/manpower?tab=approvals")
new_report=re.search(r'name="reportId" type="hidden" value="([^"]+)"',new_inbox)
assert new_report and new_report.group(1)!=report_id.group(1)
request(eng[3],"/manpower/attendance/approve",(302,),{
    "reportId":new_report.group(1),TOKEN:token(new_inbox)})
# Real mobile API shares the SQL state and rejects forged/outsider permissions.
def api(method, path, payload=None, bearer=None, expected=200):
    headers={"Content-Type":"application/json"}
    if bearer: headers["Authorization"]="Bearer "+bearer
    req=urllib.request.Request(BASE+"/api/v1/manpower"+path,
        data=None if payload is None else json.dumps(payload).encode(),
        headers=headers,method=method)
    try: resp=urllib.request.urlopen(req,timeout=40)
    except urllib.error.HTTPError as e: resp=e
    with resp: data=resp.read()
    assert resp.status==expected,(method,path,resp.status,expected,data[:350])
    return json.loads(data) if data else {}

assert api("GET","/bootstrap",expected=401)=={}
worker_login=api("POST","/auth/login",
    {"username":sup[2],"password":"SmokePassword#2026"})
sup_token=worker_login["token"]
assert len(sup_token)>30
worker_boot=api("GET","/bootstrap",bearer=sup_token)
assert any(g["id"]==group_id for g in worker_boot["groups"])
assert worker_boot["user"]["isAdmin"] is False
assert api("POST","/teams",{"name":"Unauthorized team","description":"", "memberIds":[]},
    bearer=sup_token,expected=403)=={}
outsider_token=api("POST","/auth/login",
    {"username":outsider[2],"password":"SmokePassword#2026"})["token"]
assert all(g["id"]!=group_id for g in api("GET","/bootstrap",bearer=outsider_token)["groups"])
assert api("POST","/auth/login",{"username":sup[2],"password":"wrong"},
    expected=401)["error"]
# Corporate admin alone can promote a registered person to mobile Manpower Admin.
html=get(admin,"/manpower?tab=accounts")
request(admin,"/manpower/accounts/admin-role",(302,),{
    "id":member_id,"enabled":"true",TOKEN:token(html)})
admin_login=api("POST","/auth/login",
    {"username":member[2],"password":"SmokePassword#2026"})
admin_token=admin_login["token"]
assert admin_login["user"]["isAdmin"] is True
assert any(g["id"]==group_id for g in api("GET","/bootstrap",bearer=admin_token)["groups"])
html=get(admin,"/manpower?tab=accounts")
request(admin,"/manpower/accounts/admin-role",(302,),{
    "id":member_id,"enabled":"false",TOKEN:token(html)})
assert api("GET","/auth/me",bearer=admin_token,expected=401)=={}
assert api("POST","/auth/logout",bearer=sup_token,expected=204)=={}
assert api("GET","/auth/me",bearer=sup_token,expected=401)=={}

# Group archive does not erase the official financial/permit archive.
request(admin,"/manpower/groups/archive",(302,),{
    "id":group_id,TOKEN:token(get(admin,"/manpower?tab=groups&groupId="+group_id))})
assert "QA Plant Alpha" in get(admin,"/manpower?tab=records")
assert "QA Plant Alpha" in get(admin,"/manpower/print/monthly?month="+DATE[:7])
print("Manpower end-to-end smoke passed",flush=True)

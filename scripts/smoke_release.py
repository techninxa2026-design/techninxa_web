"""Exercise public and admin workflows against the isolated release database."""
import base64
import http.cookiejar
import json
import os
import re
import time
import urllib.error
import urllib.parse
import urllib.request
from datetime import datetime, timedelta
from html import unescape
from uuid import uuid4
from zoneinfo import ZoneInfo

BASE = "http://127.0.0.1:" + os.environ.get("WEB_PORT", "8105")
TOKEN = "__RequestVerificationToken"
PNG = base64.b64decode("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCABOr5nAAAAAASUVORK5CYII=")


class NoRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, *args, **kwargs):
        return None


class LoopbackPolicy(http.cookiejar.DefaultCookiePolicy):
    def __init__(self):
        # Accept Secure cookies over this private loopback connection to the
        # app behind the HTTPS-terminating proxy.
        super().__init__(secure_protocols=("https", "wss", "http"))


def client():
    jar = http.cookiejar.CookieJar(policy=LoopbackPolicy())
    return urllib.request.build_opener(NoRedirect(), urllib.request.HTTPCookieProcessor(jar))


def request(opener, path, expected, data=None, token=None, files=()):
    headers = {"X-Forwarded-Proto": "https"}
    if data is not None:
        fields = list(data.items()) if isinstance(data, dict) else list(data)
        if token:
            fields.append((TOKEN, token))
        if files:
            boundary = uuid4().hex
            headers["Content-Type"] = f"multipart/form-data; boundary={boundary}"
            parts = [
                f'--{boundary}\r\nContent-Disposition: form-data; name="{name}"\r\n\r\n{value}\r\n'.encode()
                for name, value in fields
            ]
            for name, filename, mime_type, payload in files:
                parts.append(
                    f'--{boundary}\r\nContent-Disposition: form-data; name="{name}"; filename="{filename}"\r\n'
                    f"Content-Type: {mime_type}\r\n\r\n".encode() + payload + b"\r\n"
                )
            data = b"".join(parts) + f"--{boundary}--\r\n".encode()
        else:
            data = urllib.parse.urlencode(fields).encode()
    req = urllib.request.Request(BASE + path, data=data, headers=headers)
    try:
        response = opener.open(req, timeout=15)
    except urllib.error.HTTPError as error:
        response = error
    with response:
        body = response.read().decode(errors="replace")
    assert response.code in expected, (path, response.code, expected, body[:300])
    print(path, response.code, flush=True)
    return response, body


def captured(pattern, body):
    match = re.search(pattern, body, re.IGNORECASE | re.DOTALL)
    assert match, f"Missing {pattern}"
    return unescape(match.group(1))


def field(body, name):
    return captured(rf'name="{re.escape(name)}"[^>]*value="([^"]*)"', body)


def token_from(body):
    return field(body, TOKEN)


def row_for(body, label):
    return next(row for row in re.findall(r"<tr\b.*?</tr>", body, re.DOTALL) if label in row)


def get(opener, path):
    return request(opener, path, (200,))[1]


anon = client()
for attempt in range(30):
    try:
        request(anon, "/health/ready", (200,))
        break
    except (OSError, AssertionError):
        time.sleep(2)
else:
    raise RuntimeError("Application not ready")

for path in ["/about", "/products", "/contact", "/networking-services",
             "/electrical-supply-installation", "/Projects", "/makeschedule",
             "/AdminAccess", "/CompanyChat", "/health"]:
    get(anon, path)
homepage = get(anon, "/")
it_page = get(anon, "/it-iot-services")
assert homepage.index('id="services"') < homepage.index('id="product-categories"')
engineering_slugs = ("industrial-products", "system-integration", "installation-commissioning",
                     "maintenance-support", "technical-consultation")
all_services = (*engineering_slugs, "electrical", "networking", "it-services", "manpower")
engineering_page = get(anon, "/services")
assert homepage.count("data-cy-service-row") == len(all_services)
for service in all_services:
    assert f'id="{service}"' in homepage
    assert f'cy-service-title-{service}' in homepage
    assert f'/assets/home-services/{service}.webp' in homepage
for service in engineering_slugs:
    assert f'href="/services#{service}"' in homepage
    assert f'id="{service}"' in engineering_page
for service in ("web-development", "mobile-apps", "custom-software", "iot-embedded"):
    assert f'href="/it-iot-services#{service}"' in homepage
    assert f'id="{service}"' in it_page
assert get(anon, "/products").count("data-cy-product-card") == 38
assert "Industrial Networking" in get(anon, "/products/industrial-networking")

for path in ["/Dashboard", "/timeslots", "/Team", "/admin/products", "/InsertProject"]:
    response, _ = request(anon, path, (302,))
    assert response.headers["Location"].endswith("/AdminAccess")

request(anon, "/uploads/chat/nonexistent.pdf", (401,))
request(anon, "/companyChatHub/negotiate?negotiateVersion=1", (401,), {})
request(anon, "/products/not-a-real-product", (404,))
request(anon, "/contact", (400,), {})
token = token_from(get(anon, "/contact"))
for action in ("Add", "Delete", "Toggle"):
    request(anon, f"/Home/{action}", (401,), {"id": "1", "startTime": "09:00", "endTime": "10:00"}, token)
request(anon, "/admin/products/add", (302,), {"Title": "Redirect only"}, token)

admin = client()
login = get(admin, "/AdminAccess")
_, rejected = request(admin, "/Home/Login", (200,), {"Username": "qa@example.test", "Password": "incorrect"}, token_from(login))
assert "admin username or password is incorrect" in rejected
response, _ = request(admin, "/Home/Login", (302,),
                      {"Username": "qa@example.test", "Password": os.environ["SMOKE_ADMIN_PASSWORD"]},
                      token_from(rejected))
assert response.headers["Location"].endswith("/Dashboard")
assert 'href="/admin/products"' in get(admin, "/Dashboard")
for path in ["/meetingstojoin", "/clientsmesseges", "/timeslots", "/setholydays", "/Team",
             "/ProjectList", "/InsertProject", "/Team/Create", "/admin/products"]:
    get(admin, path)

# One imported product can be edited with the same public URL.
catalogue = get(admin, "/admin/products")
seed_edit = captured(r'href="(/admin/products/\d+/edit)"', row_for(catalogue, "Industrial Networking"))
seed_form = get(admin, seed_edit)
product = {
    "Title": "Industrial Networking QA",
    "Family": "Networking & Connectivity",
    "Description": "Updated catalogue fixture.",
    "ProductTypes": "Industrial Ethernet switches\nFiber media converters",
    "BrandNames": "MOXA",
}
request(admin, seed_edit, (302,), {**product, "Version": field(seed_form, "Version")}, token_from(seed_form))
assert "Industrial Networking QA" in get(anon, "/products/industrial-networking")

# Product creation, validation, updating, stale forms and deletion.
product_form = get(admin, "/admin/products/add")
product["Title"] = "CI Catalogue Product"
request(admin, "/admin/products/add", (400,), product)
_, rejected = request(admin, "/admin/products/add", (200,), {**product, "Family": "Invalid"}, token_from(product_form))
assert "Choose a product family." in rejected
request(admin, "/admin/products/add", (302,), product, token_from(product_form))
product_path = "/products/ci-catalogue-product"
assert "Fiber media converters" in get(anon, product_path)
assert "CI Catalogue Product" in get(anon, "/networking-services")
assert "quotation and availability for CI Catalogue Product" in get(anon, "/contact?productSlug=ci-catalogue-product")
row = row_for(get(admin, "/admin/products"), product["Title"])
edit_path = captured(r'href="(/admin/products/\d+/edit)"', row)
delete_path = captured(r'action="(/admin/products/\d+/delete)"', row)
edit_form = get(admin, edit_path)
product["Version"] = field(edit_form, "Version")
product["Title"] = "CI Catalogue Product Revised"
request(admin, edit_path, (302,), product, token_from(edit_form))
request(admin, edit_path, (302,), {**product, "Title": "Stale product edit"}, token_from(edit_form))
assert "CI Catalogue Product Revised" in get(anon, product_path)
row = row_for(get(admin, "/admin/products"), product["Title"])
request(admin, delete_path, (302,), {"version": field(row, "version")}, token_from(row))
request(anon, product_path, (404,))
assert "CI Catalogue Product Revised" not in get(anon, "/networking-services")

# Team upload, editing, toggling and removing the public profile.
legacy_photo, _ = request(anon, "/uploads/teams/66ee5c6f556a4df68dde77c535745ef5.jpg", (200,))
assert legacy_photo.headers["Content-Type"] == "image/jpeg"
team_form = get(admin, "/Team/Create")
team = {"Name": "CI Test Member", "Department": "Engineering", "Role": "QA Engineer",
        "DisplayOrder": "1", "IsActive": "true", "AltText": "Test member profile photo"}
image = ("ImageFile", "photo.png", "image/png", PNG)
_, invalid = request(admin, "/Team/Create", (200,), team, token_from(team_form),
                     [("ImageFile", "invalid.png", "image/png", b"not an image")])
assert "Choose a valid JPG, PNG or WEBP image." in invalid
_, invalid = request(admin, "/Team/Create", (200,), {**team, "PortfolioUrl": "/arabinda"}, token_from(team_form))
assert "Enter a listed Cytech portfolio path" in invalid
request(admin, "/Team/Create", (302,), team, token_from(team_form), [image])
team_list = get(admin, "/Team")
team_row = row_for(team_list, team["Name"])
team_id = captured(r'href="/Team/Edit/(\d+)"', team_row)
public_team = get(anon, "/it-iot-services")
assert "CI Test Member" in public_team
team_portfolio = f"/team/{team_id}/portfolio"
assert f'href="{team_portfolio}"' in public_team
team_image = captured(r'src="(/uploads/teams/[^"]+)"\s+alt="Test member profile photo"', public_team)
get(anon, team_image)
profile = get(anon, team_portfolio)
assert "CI Test Member" in profile and "QA Engineer" in profile and f'src="{team_image}"' in profile
edit_team_path = f"/Team/Edit/{team_id}"
team["Name"] = "Edited CI Team Member"
team["Id"] = team_id
team["PortfolioUrl"] = "https://portfolio.example.test/qa/"
request(admin, edit_team_path, (302,), team, token_from(get(admin, edit_team_path)), [image])
request(anon, team_image, (404,))
portfolio_redirect, _ = request(anon, team_portfolio, (302,))
assert portfolio_redirect.headers["Location"] == team["PortfolioUrl"]
assert team["Name"] in get(anon, "/it-iot-services")
team_token = token_from(get(admin, "/Team"))
request(admin, f"/Team/Toggle/{team_id}", (302,), {}, team_token)
assert team["Name"] not in get(anon, "/it-iot-services")
request(anon, team_portfolio, (404,))
request(admin, f"/Team/Toggle/{team_id}", (302,), {}, team_token)
assert team["Name"] in get(anon, "/it-iot-services")
request(admin, f"/Team/Delete/{team_id}", (302,), {}, team_token)
assert team["Name"] not in get(admin, "/Team")
request(anon, team_portfolio, (404,))

# Exercise a five-member directory in the disposable CI database, including
# one member without a custom template. No uploaded production data is used.
if os.environ.get("CYTECH_LAYOUT_FIXTURES") == "1":
    assert "Database=TechninxaSmoke;" in os.environ["APP_CONNECTION_STRING"]
    for index, (name, role, link) in enumerate((
        ("Studio Lead", "Founder", "/ashik"),
        ("QA Sales Specialist", "Chief Sales Officer (CSO)", ""),
        ("Mehedi Hasan", "Laravel Developer", "/mehadi"),
        ("Sumaiya Amrin", "MERN Stack Developer", "/amrin"),
        ("Senior Engineering Specialist", "ASP.NET (MVC) Developer", "/labib"),
    ), 1):
        data = {"Name": name, "Department": "Sales & Marketing" if not link else "IT",
                "Role": role, "DisplayOrder": str(index), "IsActive": "true", "PortfolioUrl": link}
        request(admin, "/Team/Create", (302,), data, token_from(get(admin, "/Team/Create")))

# Portfolio cover, gallery, text, visibility and deletion.
project_form = get(admin, "/InsertProject")
project = {"Title": "CI Portfolio Project", "Category": "Software", "Status": "published",
           "Overview": "An isolated portfolio fixture.", "Technologies": ".NET",
           "FeatureTitles": "Working gallery", "FeatureDescriptions": "One uploaded example."}
cover = ("HeroImage", "cover.png", "image/png", PNG)
gallery = ("Images", "gallery.png", "image/png", PNG)
request(admin, "/Home/AddProject", (302,), project, token_from(project_form), [cover, gallery])
portfolio_path = "/Projects/Details/ci-portfolio-project"
portfolio = get(anon, portfolio_path)
assert "Working gallery" in portfolio and ".NET" in portfolio
uploads = set(re.findall(r'(/uploads/projects/\d+/[a-f0-9]+\.png)', portfolio))
assert len(uploads) == 2
for upload in uploads:
    get(anon, upload)
project_row = row_for(get(admin, "/ProjectList"), project["Title"])
edit_project = captured(r'href="(/Project/Edit/\d+)"', project_row)
delete_project = captured(r'action="(/Project/Delete/\d+)"', project_row)
project["Id"] = edit_project.split("/")[-1]
project["Slug"] = "ci-portfolio-project"
project["Status"] = "draft"
project_edit_form = get(admin, edit_project)
_, invalid = request(admin, edit_project, (200,),
                     {**project, "ShortDescription": "a" * 301}, token_from(project_edit_form))
assert "maximum length" in invalid
request(admin, edit_project, (302,), project, token_from(project_edit_form), [cover])
request(anon, portfolio_path, (404,))
project["Status"] = "published"
project["Title"] = "Edited CI Portfolio Project"
request(admin, edit_project, (302,), project, token_from(get(admin, edit_project)))
assert "Edited CI Portfolio Project" in get(anon, portfolio_path)
request(admin, delete_project, (302,), {}, token_from(get(admin, "/ProjectList")))
request(anon, portfolio_path, (404,))

# Corporate inquiries, weekly holidays and public booking.
contact = get(anon, "/contact")
request(anon, "/contact", (302,), {"Name": "CI smoke test", "Email": "qa@example.test",
        "Phone": "01700000000", "Company": "CI", "ServiceDivision": "Networking Services",
        "InquiryType": "Request a quotation", "Details": "Automated isolated database smoke test."}, token_from(contact))
assert "CI smoke test" in get(admin, "/clientsmesseges")

slots_token = token_from(get(admin, "/timeslots"))
request(admin, "/Home/Add", (302,), {"startTime": "09:00", "endTime": "10:00"}, slots_token)
booking_date = datetime.now(ZoneInfo("Asia/Dhaka")).date() + timedelta(days=3)
slot_path = f"/makeschedule/slots?date={booking_date}"
slot = json.loads(get(anon, slot_path))["slots"][0]
assert slot["startTime"] == "09:00"
slot_id = slot["id"]
request(admin, "/Home/Toggle", (302,), {"id": slot_id}, slots_token)
assert not json.loads(get(anon, slot_path))["slots"]
request(admin, "/Home/Toggle", (302,), {"id": slot_id}, slots_token)

holiday_token = token_from(get(admin, "/setholydays"))
day = booking_date.strftime("%A")
request(admin, "/setholydays", (302,), {"model[0].Day": day, "model[0].IsHoliday": "true"}, holiday_token)
assert json.loads(get(anon, slot_path))["holiday"]
request(admin, "/setholydays", (302,), {"model[0].Day": day, "model[0].IsHoliday": "false"}, holiday_token)

book = {"name": "CI booked meeting", "email": "qa@example.test", "meetingDate": str(booking_date),
        "startTime": "09:00", "endTime": "10:00"}
booking_token = token_from(get(anon, "/makeschedule"))
_, booked = request(anon, "/makeschedule/book", (200,), book, booking_token)
assert json.loads(booked)["success"], booked
_, duplicate = request(anon, "/makeschedule/book", (200,), book, booking_token)
assert not json.loads(duplicate)["success"]
assert "CI booked meeting" in get(admin, "/meetingstojoin")
request(admin, "/Home/Delete", (302,), {"id": slot_id}, slots_token)
assert "/Home/Toggle/" + str(slot_id) not in get(admin, "/timeslots")
request(admin, "/CompanyChat/Messages", (401,))
request(admin, "/AdminLogout", (302,), {}, slots_token)
request(admin, "/Dashboard", (302,))
request(admin, "/admin/products", (302,))
print("Release smoke checks passed.")

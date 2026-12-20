"""Isolated Docker CI test: Android and Windows download routes and home card."""
import os
import subprocess
import urllib.error
import urllib.request

base = "http://127.0.0.1:" + os.environ.get("WEB_PORT", "8105")
root = "/app/wwwroot/uploads"
apk = root + "/cytech-manpower.apk"
exe = root + "/cytech-manpower-desktop.exe"

def container(command):
    subprocess.run(["docker", "compose", "exec", "-T", "-u", "0", "app", "sh", "-c", command], check=True)

def request(path, status=200, method="GET", headers=None):
    req = urllib.request.Request(base + path, method=method, headers={"X-Forwarded-Proto":"https", **(headers or {})})
    try:
        response = urllib.request.urlopen(req, timeout=20)
    except urllib.error.HTTPError as err:
        response = err
    with response:
        assert response.code == status, (path, response.code, status)
        return response.headers, response.read()

def check(path, content, filename, mime):
    h, body = request(path)
    assert body == content
    assert filename in h["Content-Disposition"]
    assert mime in h["Content-Type"]
    assert "no-store" in h["Cache-Control"]
    h, body = request(path, method="HEAD")
    assert body == b"" and int(h["Content-Length"]) == len(content)
    h, body = request(path, status=206, headers={"Range":"bytes=0-3"})
    assert body == content[:4] and h["Content-Range"].startswith("bytes 0-3/")

# Refuse any pre-existing files: this test is exclusively for empty CI uploads.
container(f"test ! -e {apk} && test ! -e {exe}")
try:
    request("/download-app", 503)
    request("/download-desktop", 503)
    _, home = request("/")
    assert b'href="/download-desktop"' not in home and b'href="/download-app"' not in home
    container(f"printf 'FakeApk' > {apk}; chmod 0644 {apk}")
    check("/download-app", b"FakeApk", "Cytech-Manpower.apk", "application/vnd.android.package-archive")
    request("/download-desktop", 503)
    _, home = request("/")
    assert b'href="/download-app"' in home and b'href="/download-desktop"' not in home
    container(f"printf 'MZ-test-installer' > {exe}; chmod 0644 {exe}")
    check("/download-desktop", b"MZ-test-installer", "CytechManpower-Setup-win-x64.exe", "application/octet-stream")
    _, home = request("/")
    assert b'href="/download-app"' in home and b'href="/download-desktop"' in home
    assert b"cytech-manpower-download.svg" in home
    container(f"rm {apk}")
    request("/download-app", 503)
    _, home = request("/")
    assert b'href="/download-desktop"' in home and b'href="/download-app"' not in home
    assert b"cytech-manpower-download.svg" not in home
finally:
    container(f"rm -f {apk} {exe}")
print("Independent Android/Windows availability, attachments, HEAD and range responses passed.")

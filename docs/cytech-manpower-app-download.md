# Cytech Manpower app download

The home page QR code and Android download button both open `/download-app`. The route serves the APK at `wwwroot/uploads/cytech-manpower.apk` as a direct attachment. If the APK is absent, the route shows a short availability page.

The `uploads` directory is backed by the existing `app-uploads` Docker volume, so the published APK persists when the web container is rebuilt. Do not commit APK binaries to the web source repository.

Build and sign the Android APK with the release signing key, then copy it into the running app container:

```bash
sudo docker cp /path/to/Cytech-Manpower.apk techninxa_web-app-1:/app/wwwroot/uploads/cytech-manpower.apk
```

Verify the download route returns the installer:

```bash
curl -I https://cytechbd.com/download-app
```

Keep using the same Android release signing key for subsequent app updates so existing installations can upgrade.


## Update the website installer to Cytech Manpower v1.4.3

The Android app version in GitHub main is 1.4.3+9 and uses the existing
com.techninxa.cytech_mms application identifier. **A passing debug build
does not mean a signed production installer has been published.** The signed
release is built by the Android repository's existing android-release.yml
GitHub Actions workflow using protected signing secrets.

From the existing Kali web source checkout, after this script has merged into
main, run the following **as the Kali user** (not as root):

```bash
cd /srv/CYTECH_HOSTING/ASP.NET/cytechbd.com/source
git switch main
git pull --ff-only origin main
bash scripts/publish-manpower-android-kali.sh
```

The script verifies the running Docker Compose service and persistent uploads
volume, checks the Android main version, triggers the v1.4.3 signed-release
workflow only if that tag is not published, watches the workflow and refuses
to install if tests/signing fail. It then checks the release tag points at the
expected Android main commit, downloads the APK and SHA-256 file, checks
archive CRC, saves an existing website APK to
`~/cytech-apk-backups/`, copies the new APK atomically into the already-mounted
`/app/wwwroot/uploads/` volume and compares the website's downloaded bytes
with the signed release. On a mismatch it restores the previous installer.

This does not restart the web app, change SQL, or delete volumes. The website
download and QR code continue to use:

https://cytechbd.com/download-app

This script needs a working `gh auth status` as the Kali user,
the preconfigured Android GitHub signing secrets, sudo Docker access and
outbound access to GitHub and cytechbd.com. An existing signing keystore must
be preserved for users upgrading an already-installed APK. If the signed
workflow fails because secrets were not configured, complete the existing
Android signing setup first rather than building an unsigned or debug APK.

## Windows desktop download

The same home card now displays independent Android and Windows download buttons. The Android QR and /download-app remain unchanged. /download-desktop serves a single Windows EXE attachment from the persistent uploads volume (cytech-manpower-desktop.exe). Install it normally; Cytech Manpower appears in Start/Search and Installed Apps, and users can pin it to the taskbar. The same online account and web backend are used. No Store is involved.

After the web revision is deployed, use the exact tested desktop release tag:

    bash scripts/publish-manpower-desktop-kali.sh desktop-RELEASE_COMMIT_PREFIX --allow-unsigned

Unsigned desktop previews have an explicit acknowledgment because they are not publicly trusted code-signed releases. Remove the flag and use the production- release tag once a trusted publisher certificate and signed production validation are available. The script requires the exact release commit's Windows CI to have passed, validates the EXE, SHA-256 and release metadata, copies atomically to the existing uploads volume, verifies the public download byte-for-byte and attachment filename, and rolls back the previous EXE if verification fails. It does not change the APK, SQL, or existing volume.

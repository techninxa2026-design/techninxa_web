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

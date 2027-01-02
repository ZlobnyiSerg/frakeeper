# Frakeeper gallery kit

[Product overview](../README.md) · [Local storage stack](compose.yaml) · [Gallery services](compose.gallery.yaml) · [Private S3 service](compose.seaweedfs.yaml)

The kit runs the web app, a camera receiver and a single-node object store on one host. The owner app listens on loopback. Guest access is opt-in. The built-in S3 endpoint has no published host port.

## Start a new library

From the repository root, use a POSIX shell, OpenSSL and a working Podman installation with Compose. On macOS, start the Podman machine before running these commands. The launcher prefers `podman-compose`, then `podman compose`, and falls back to Docker Compose when Podman is absent.

~~~sh
./deploy/gallery.sh
./deploy/gallery.sh ps
./deploy/gallery.sh exec -T archive cat /state/owner-password.txt
~~~

Open [the owner app](http://127.0.0.1:5180/). The last command prints the owner password. Keep it private. The launcher creates separate random credentials for FTP and the local S3 service under `deploy/.private/` on first use. Protect this directory and the container runtime account. Container administrators can inspect environment variables.

| Service | Access | Persistent data |
| --- | --- | --- |
| `archive` | `127.0.0.1:5180` | `state` holds SQLite, owner credentials and Data Protection keys. `cache` holds previews and scratch files |
| `camera` | TCP 2121 and 30000 through 30004 on the configured IPv4 address | `incoming` is writable only by the receiver and mounted read-only by the app |
| `seaweedfs` | S3 on the internal network at port 8333 | `objects` contains the private bucket and its metadata |

Use `./deploy/gallery.sh stop` and `./deploy/gallery.sh start` with the same environment. Run `./deploy/gallery.sh` again after changing settings so Compose can recreate the affected containers. Keep all volumes. Removing a volume can destroy originals, the catalogue or both. The project name defaults to `frakeeper-gallery`. Set `FRAKEEPER_PROJECT` before first launch for an independent test instance. Keep the same name for that library.

## Sony α7C II (ILCE-7CM2)

Use a private, trusted camera network. The lightweight receiver accepts passive, binary FTP uploads. Plain FTP exposes the credentials and payload to anyone able to observe that traffic. Sony recommends encrypted transfers. For an untrusted network use an FTPS-capable external receiver and the [standalone stack](../README.md#start-with-docker-compose) with its incoming folder mounted read-only.

1. Reserve an IPv4 address for the server. Set `FRAKEEPER_FTP_HOST` to that LAN address and restart with `./deploy/gallery.sh`. Restrict incoming TCP 2121 and 30000–30004 to the camera network. With a VM, verify that the host forwards the same ports on that address. The default `127.0.0.1` is for testing on the same machine.
2. Connect the camera to that network. Open **MENU → Network → FTP Transfer → FTP Transfer Func. → Server Setting → Server 1**. See [Sony's server registration guide](https://helpguide.sony.net/di/ftp_2360/v1/en/contents/FTP_server_registration.html).
3. In **Destination Settings**, set **Host Name** to the LAN address, **Port** to `2121` and **Secure Protocol** to **Off** for the bundled receiver. Use **Passive Mode → On**. Under **Directory Settings**, set **Specify Directory** to `/` and **Directory Hierarchy** to **Standard**.
4. Set **User** to `camera` and **Password** to the value after `CAMERA_PASSWORD=` in `deploy/.private/camera.env`. The owner password and S3 keys do not belong on the camera.
5. Turn on **FTP Function** and **Auto FTP Transfer**. For stills, choose **Auto FTP Target → Still Image → All**. Additional choices depend on firmware. See [Sony's automatic transfer guide](https://helpguide.sony.net/di/ftp_2360/v1/en/contents/auto_transfer.html).
6. Send a test picture. Check that the **ftp** source is online, that monitoring is enabled and that the import finishes. Open the picture and verify its original before relying on the transfer.

The receiver permits directory creation, listing and new uploads. Downloads, active connections, append, rename, delete and resume are disabled. Files are staged under a hidden name. Completion publishes the file with a no-replace hard link. Name collisions receive a fresh suffix. The service uses a dedicated Linux volume that supports hard links. Aborted uploads stay out of the catalogue. A sender that closes the data connection normally can still leave a truncated file, so keep the card until verification.

The initial kit catalogue enables **Copy** monitoring on **ftp**. Turning it off in the app persists across restarts. The card source is a separate read-only mount. Use `FRAKEEPER_CARD` for an existing absolute path or place copies in `deploy/sources/card`. Select the card root to include both DCIM photos and MP4 clips outside DCIM. The app skips camera video thumbnails in `M4ROOT/THMBNL`. It does not import ZIP archives, camera databases or Sony XML files.

## External storage

For a fresh deployment, follow [Connect an external bucket](../README.md#connect-an-external-bucket). Set `FRAKEEPER_S3_CONFIG` to the absolute path of a protected environment file **before** starting the kit. The launcher then omits SeaweedFS. Retain the same variables when stopping and restarting the stack. The local object store uses [SeaweedFS 4.60](https://github.com/seaweedfs/seaweedfs/releases/tag/4.60), licensed under [Apache 2.0](https://github.com/seaweedfs/seaweedfs/blob/4.60/LICENSE). The FTP server uses [pyftpdlib](https://github.com/giampaolo/pyftpdlib) under [MIT](https://github.com/giampaolo/pyftpdlib/blob/master/LICENSE).

- Use a private bucket with a dedicated prefix. Grant the service only the read, write, multipart and abort capabilities it needs. Keep public bucket access disabled. The browser never receives an S3 credential or bucket URL.
- The adapter uses path-style requests with a configured endpoint and signing region. For Yandex use `https://storage.yandexcloud.net` and `ru-central1`. The optional `Frakeeper__S3__SecretKeyFile` replaces `Frakeeper__S3__SecretKey` when you mount a secret into the app. Use exactly one. HTTP is for loopback tests or the isolated internal service with explicit `AllowHttp=true`.
- Originals use keys under `<prefix>/originals/<first two hash characters>/<sha256>`. The day, original name and album membership are catalogue data. Writes use [conditional creation](https://yandex.cloud/en/docs/storage/s3/api-ref/object/upload) and a full SHA-256 read-back. Uploads above 64 MiB use 16 MiB parts, with at most 10,000 parts. Configure a lifecycle policy for abandoned multipart uploads.
- A credential rotation can keep the same bucket. A different endpoint, bucket or prefix changes the store identity. Pending copies will stop rather than switch stores. An existing local catalogue does not automatically move local originals when you configure S3. Use a new library and verified copies for migration.
- Index still references files in place. Move is disabled when S3 is configured. For S3 media, the app verifies a complete temporary local copy before analysis or serving a range. Allow free space for concurrent transfers and budget for reads, especially when seeking through large videos.
- The FTP inbox retains incoming copies. Check its free space. Maintain independent backups of `state`, S3 objects and configuration. Store catalogue snapshots separately from the service host. A snapshot contains references and decisions, not media. A restore from a verified local replica disables watches and guest links.

## Publish a gallery on a dedicated host

In an album, choose **Share**. Create a link or protect it with a separate password of at least eight characters. Each replacement generates a new GUID. Guests with a password receive an album-scoped HTTP-only cookie for up to eight hours. **Close access** revokes the link. Treat links as secrets. Do not send a password and link together.

For public use, point a dedicated hostname at your TLS reverse proxy, set `FRAKEEPER_PUBLIC_URL=https://gallery.example.com` and run the launcher. Keep the owner app bound to loopback. The app accepts this additional hostname only for the gallery, its media and built assets. The proxy must preserve the configured host, keep URLs out of access logs and avoid caching guest responses. Never forward the camera or S3 ports.

Example Caddy configuration for a proxy running on the same host, with the default web port. Replace the hostname in both settings.

~~~caddyfile
gallery.example.com {
    @guest path /a/* /api/shared/* /assets/* /mark.svg
    handle @guest {
        reverse_proxy 127.0.0.1:5180 {
            header_up Host gallery.example.com
        }
    }
    handle {
        respond 404
    }
}
~~~

Before sharing, open the URL in a private browser window. Check that the password prompt hides the title and thumbnails. Verify that `/api/session` and `/api/albums` on the guest hostname return 404. Test revocation in the same window. No external DNS, certificate or cloud deployment is performed by the launcher.

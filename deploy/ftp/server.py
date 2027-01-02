"""Receive camera uploads on a trusted LAN. Only the intake volume is mounted."""
import ipaddress
import logging
import os
from pathlib import Path
import signal
from uuid import uuid4

from pyftpdlib.authorizers import DummyAuthorizer
from pyftpdlib.filesystems import AbstractedFS
from pyftpdlib.handlers import DTPHandler, FTPHandler
from pyftpdlib.log import config_logging
from pyftpdlib.servers import FTPServer


class Inbox(AbstractedFS):
    def open(self, filename, mode):
        target = Path(filename)
        if mode != "wb" or target.name.startswith(".") or target.suffix.lower() not in {
            ".jpg", ".jpeg", ".arw", ".hif", ".heic", ".heif", ".mp4", ".xmp"
        }:
            raise PermissionError("Unsupported upload")
        # Never open an existing original for writing, even for simultaneous STORs.
        output = target.with_name(f".upload-{uuid4().hex}.part").open("xb")
        output.destination = target
        return output


class Upload(DTPHandler):
    def close(self):
        # Publish before pyftpdlib sends 226. A hard link is atomic and never replaces
        # an existing name. Both entries are in the same private inbox volume.
        f = self.file_obj
        if self.receive and f is not None and not f.closed:
            partial = Path(f.name)
            try:
                if self.transfer_finished:
                    f.flush()
                    os.fsync(f.fileno())
                    if not f.tell():
                        raise OSError("Empty upload")
                # The control connection may close without a final STOR response.
                f.close()
                if self.transfer_finished:
                    target = f.destination
                    try:
                        os.link(partial, target)
                    except FileExistsError:
                        os.link(partial, target.with_name(f"{target.stem}-{uuid4().hex}{target.suffix}"))
            except OSError:
                self.transfer_finished = False
                self._resp = ("451 Cannot save upload.", logging.warning)
            finally:
                partial.unlink(missing_ok=True)
        super().close()


class Camera(FTPHandler):
    abstracted_fs = Inbox
    dtp_handler = Upload
    passive_ports = range(30000, 30005)
    proto_cmds = {cmd: spec for cmd, spec in FTPHandler.proto_cmds.items()
                  if cmd not in {"APPE", "STOU", "REST", "PORT", "EPRT", "RETR", "SITE CHMOD"}}

    def ftp_STOR(self, file, mode="w"):
        if self._current_type != "i":
            self.respond("504 Select binary mode first.")
            return
        return super().ftp_STOR(file, mode)


if __name__ == "__main__":
    os.umask(0o077)
    config_logging(level=logging.WARNING)
    password = os.environ.pop("CAMERA_PASSWORD")
    if len(password) < 12:
        raise SystemExit("Set a camera password of at least 12 characters.")
    Camera.masquerade_address = str(ipaddress.IPv4Address(os.environ["CAMERA_ADDRESS"]))
    Camera.authorizer = DummyAuthorizer()
    Camera.authorizer.add_user("camera", password, "/incoming", perm="elwm")
    server = FTPServer(("0.0.0.0", 2121), Camera)
    server.max_cons = 12
    server.max_cons_per_ip = 6
    def stop(signum, frame):
        raise SystemExit(0)

    signal.signal(signal.SIGTERM, stop)
    try:
        server.serve_forever()
    finally:
        server.close_all()

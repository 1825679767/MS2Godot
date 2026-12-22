#!/usr/bin/env python3
"""Runs ms2-webhost and checks that commands written right behind "open" count.

    test_webhost.py --host <ms2-webhost> --cef-dir <the folder setup-webview.sh made> --work <empty folder>

CEF makes a browser in a later task than the one that asks for it, so the game's first "size", "focus", "show" and "go" reach
the host before the page has a browser. The page served here reports its own state; no other server is asked."""
import argparse
import http.server
import os
import shutil
import struct
import subprocess
import sys
import threading
import time
import urllib.parse

HEADER = 64
MAGIC = 0x5732534D
MAX_W, MAX_H = 1024, 1024
PAGE = b"""<!doctype html><body>page<script>
setInterval(() => fetch('/state?w=' + innerWidth + '&h=' + innerHeight + '&focus=' + document.hasFocus()
  + '&shown=' + (document.visibilityState === 'visible') + '&at=' + location.pathname), 100);
</script>"""


class Handler(http.server.BaseHTTPRequestHandler):
    def do_GET(self):
        url = urllib.parse.urlsplit(self.path)
        body = PAGE
        if url.path == "/state":
            q = dict(urllib.parse.parse_qsl(url.query))
            self.server.states[q["at"]] = (int(q["w"]), int(q["h"]), q["focus"] == "true", q["shown"] == "true")
            body = b""
        self.send_response(200)
        self.send_header("Content-Type", "text/html")
        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        self.wfile.write(body)

    def log_message(self, *args):
        pass


def main():
    a = argparse.ArgumentParser()
    a.add_argument("--host", required=True)
    a.add_argument("--cef-dir", required=True)
    a.add_argument("--work", required=True)
    a = a.parse_args()
    cef, work = os.path.abspath(a.cef_dir), os.path.abspath(a.work)
    os.makedirs(work, exist_ok=True)
    exe = os.path.join(cef, "ms2-webhost")   # Chromium looks for its data files beside the executable
    shutil.copy2(a.host, exe)

    web = http.server.ThreadingHTTPServer(("127.0.0.1", 0), Handler)
    web.states = {}
    threading.Thread(target=web.serve_forever, daemon=True).start()
    site = "http://127.0.0.1:%d" % web.server_port

    env = dict(os.environ, LD_LIBRARY_PATH=cef)
    host = subprocess.Popen([exe, "--cef-dir=" + cef, "--cache-dir=" + os.path.join(work, "cache"),
                             "--log-file=" + os.path.join(work, "webview.log")],
                            cwd=cef, env=env, stdin=subprocess.PIPE, stdout=subprocess.PIPE, text=True)
    events = []
    threading.Thread(target=lambda: events.extend(iter(host.stdout.readline, "")), daemon=True).start()
    failures = []

    def wait(what, true, seconds=5):
        end = time.monotonic() + seconds
        while time.monotonic() < end:
            if true():
                return True
            time.sleep(0.05)
        failures.append(what)
        return False

    def frame(n):
        path = os.path.join(work, "frame%d" % n)
        with open(path, "wb") as f:
            f.write(struct.pack("<I", MAGIC).ljust(HEADER, b"\0"))
            f.truncate(HEADER + MAX_W * MAX_H * 4)
        return path

    def send(*lines):   # one write: the host reads them all before CEF has made the browser
        host.stdin.write("".join("\t".join(map(str, l)) + "\n" for l in lines))
        host.stdin.flush()

    def last(at):
        return web.states.get(at)

    try:
        if not wait("the host is ready", lambda: "ready\n" in events or "nosandbox\n" in events, 20) or "nosandbox\n" in events:
            print("webhost: the host cannot run here:", events)
            return 2
        send(("open", 1, MAX_W, MAX_H, 800, 600, frame(1), site + "/one"), ("focus", 1, 1), ("size", 1, 500, 300))
        send(("open", 2, MAX_W, MAX_H, 640, 480, frame(2), site + "/two"), ("show", 2, 0))
        send(("open", 3, MAX_W, MAX_H, 640, 480, frame(3), "about:blank"), ("go", 3, site + "/three"))
        send(("open", 4, MAX_W, MAX_H, 640, 480, frame(4), site + "/four"), ("size", 4, 320, 200), ("size", 4, 400, 240),
             ("focus", 4, 1), ("focus", 4, 0))
        for at in ("/one", "/two", "/four"):
            wait("the page %s loads" % at, lambda: last(at), 15)
        wait("a size sent behind the open counts", lambda: (last("/one") or ())[:2] == (500, 300))
        wait("the page's frame has that size",
             lambda: struct.unpack("<II", open(os.path.join(work, "frame1"), "rb").read(20)[12:]) == (500, 300) or take(work, 1))
        wait("a focus sent behind the open counts", lambda: (last("/one") or (0, 0, False))[2])
        wait("a hide sent behind the open counts", lambda: last("/two") and not last("/two")[3])
        wait("an address sent behind the open is loaded", lambda: last("/three"))
        wait("the last of two sizes counts", lambda: (last("/four") or ())[:2] == (400, 240))
        if last("/four") and last("/four")[2]:
            failures.append("a focus taken back behind the open does not stay")
        send(("size", 1, 420, 310))
        wait("a size sent later counts too", lambda: last("/one")[:2] == (420, 310) if last("/one") else False)
        send(*[("close", n) for n in (1, 2, 3, 4)], ("quit",))
        wait("the host ends", lambda: host.poll() is not None)
    finally:
        if host.poll() is None:
            host.kill()
        host.wait()
        web.shutdown()
    print("last states:", web.states)
    for f in failures:
        print("webhost FAIL:", f)
    print("webhost:", "FAIL" if failures else "ok")
    return 1 if failures else 0


def take(work, n):
    """The game's side of a frame: it has taken the one published, so the host may write the next."""
    with open(os.path.join(work, "frame%d" % n), "r+b") as f:
        f.seek(4)
        published = f.read(4)
        f.seek(8)
        f.write(published)
    return False


if __name__ == "__main__":
    sys.exit(main())

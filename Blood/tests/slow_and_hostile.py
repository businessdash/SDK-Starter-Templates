#!/usr/bin/env python3
"""Runs the built server against a stand-in Business Dash that takes six
seconds to answer, and checks two things a unit test can't:

1. Visitors waiting on Business Dash never hold up anyone else.
2. Broken and hostile bytes on the wire never stop the server.

    blood build -o /tmp/bd-site
    python3 tests/slow_and_hostile.py /tmp/bd-site [port]
"""
import json
import os
import socket
import subprocess
import sys
import threading
import time
import urllib.request
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

binary = os.path.abspath(sys.argv[1])
port = int(sys.argv[2]) if len(sys.argv) > 2 else 8080
root = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
WAIT = 6
SLOW = 30


class SlowBusinessDash(BaseHTTPRequestHandler):
    def do_GET(self):
        if "slow" in self.path:
            time.sleep(WAIT)
        body = json.dumps({"name": "Form", "fields": [], "items": []}).encode()
        self.send_response(200)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        self.wfile.write(body)

    def log_message(self, *args):
        pass


class StandIn(ThreadingHTTPServer):
    request_queue_size = 256


def fetch(path):
    start = time.monotonic()
    with urllib.request.urlopen(f"http://127.0.0.1:{port}{path}", timeout=60) as r:
        r.read()
        return r.status, time.monotonic() - start


def raw(data, wait=1.0):
    with socket.create_connection(("127.0.0.1", port), timeout=5) as s:
        s.settimeout(wait)
        try:
            s.sendall(data)
            return s.recv(4096)
        except OSError:
            return b""


api = StandIn(("127.0.0.1", 0), SlowBusinessDash)
threading.Thread(target=api.serve_forever, daemon=True).start()
env = {
    "PATH": os.environ["PATH"],
    "PORT": str(port),
    "BD_HOST": f"http://127.0.0.1:{api.server_port}",
    "BD_SITE_ID": "site",
    "BD_API_KEY": "sk_test_stand_in",
}
site = subprocess.Popen([binary], cwd=root, env=env, stderr=subprocess.PIPE)
try:
    for _ in range(100):
        try:
            fetch("/robots.txt")
            break
        except OSError:
            time.sleep(0.1)

    # Many visitors wait on Business Dash at once…
    slow = []
    waiting = [threading.Thread(target=lambda i=i: slow.append(fetch(f"/forms/slow-{i}"))) for i in range(SLOW)]
    start = time.monotonic()
    for t in waiting:
        t.start()
    time.sleep(1)
    # …while others read pages and files.
    quick = [fetch(p)[1] for _ in range(10) for p in ("/styles.css", "/forms/demo", "/quiz/sample", "/blog")]
    held = max(quick)
    for t in waiting:
        t.join()
    together = time.monotonic() - start
    print(f"{SLOW} slow pages took {together:.1f}s together; the slowest of {len(quick)} other pages took {held * 1000:.0f}ms")
    assert all(status == 200 for status, _ in slow) and len(slow) == SLOW
    assert held < 1.5, "a slow answer held up somebody else"
    assert together < WAIT * 2, "slow pages waited for each other"

    hostile = [
        b"\x00\xff\xfe\r\n\r\n",
        b"GET\r\n\r\n",
        b"GET / HTTP/9.9\r\n\r\n",
        b"GET /%zz HTTP/1.1\r\nHost: x\r\n\r\n",
        b"GET /../../etc/passwd HTTP/1.1\r\nHost: x\r\n\r\n",
        b"GET /..%2f..%2fetc/passwd HTTP/1.1\r\nHost: x\r\n\r\n",
        b"GET /\xff\xfe HTTP/1.1\r\nHost: \xff\r\nCookie: \xff\xfe=\xff; bd_session=\x01\r\n\r\n",
        b"GET /" + b"a" * 200_000 + b" HTTP/1.1\r\nHost: x\r\n\r\n",
        b"GET / HTTP/1.1\r\n" + b"X: y\r\n" * 5000 + b"\r\n",
        b"POST /forms/demo HTTP/1.1\r\nHost: x\r\nContent-Length: -1\r\n\r\n",
        b"POST /forms/demo HTTP/1.1\r\nHost: x\r\nContent-Length: 99999999999999999999\r\n\r\n",
        b"POST /forms/demo HTTP/1.1\r\nHost: x\r\nContent-Length: 50\r\n\r\nshort",
        b"POST /forms/demo HTTP/1.1\r\nHost: x\r\nTransfer-Encoding: chunked\r\n\r\nzz\r\n",
        b"POST /forms/demo HTTP/1.1\r\nHost: x\r\nContent-Length: 3\r\nTransfer-Encoding: chunked\r\n\r\n0\r\n\r\n",
        b"POST /quiz/sample HTTP/1.1\r\nHost: x\r\nContent-Type: multipart/form-data; boundary=\xff\r\nContent-Length: 4\r\n\r\n\xff\xfe\x00\x01",
        b"POST /give HTTP/1.1\r\nHost: x\r\nContent-Type: application/x-www-form-urlencoded\r\nContent-Length: 60\r\n\r\ncustom=99999999999999999999.99&fee_for=-1&coverFees=on&email=\xff",
        b"GET /give/manage HTTP/1.1\r\nHost: x\r\nCookie: bd_donor=\xff\xfe; bd_booking=~~~~\r\n\r\n",
        b"GET /book/x?week=9999-99-99&at=-99999-01-01T99:99:99Z&tz=../../etc/passwd HTTP/1.1\r\nHost: x\r\nCookie: bd_tz=%ff\r\n\r\n",
        b"GET /book/x?week=9999-12-31&tz=Asia/Tokyo HTTP/1.1\r\nHost: x\r\n\r\n",
        b"POST /chat HTTP/1.1\r\nHost: x\r\nCookie: bd_chat=aaaaaaaa~bbbbbbbb\r\nContent-Type: application/x-www-form-urlencoded\r\nContent-Length: 20\r\n\r\naction=send&message=",
        b"POST /api/bd/cart/add HTTP/1.1\r\nHost: x\r\nContent-Type: application/json\r\nContent-Length: 60000\r\n\r\n" + b"[" * 60000,
        b"POST /api/bd-auth/access/%ff%fe HTTP/1.1\r\nHost: x\r\nCookie: bd_session=\xff\r\nContent-Type: application/json\r\nContent-Length: 6\r\n\r\n[[[[[[",
        b"GET /api/bd-auth/access/" + b"%2e%2e%2f" * 500 + b" HTTP/1.1\r\nHost: x\r\nCookie: bd_session=" + b"a" * 4000 + b"\r\n\r\n",
    ]
    for data in hostile:
        answer = raw(data)
        assert b"root:" not in answer
        assert site.poll() is None, f"stopped by {data[:60]!r}"
        assert fetch("/quiz/sample")[0] == 200
    print(f"{len(hostile)} hostile requests, still answering")
finally:
    site.terminate()
    site.wait(10)
log = site.stderr.read().decode("utf8", "replace")
assert "sk_test_stand_in" not in log, "the key reached the log"
print("stopped cleanly" if site.returncode == 0 else f"exit code {site.returncode}")

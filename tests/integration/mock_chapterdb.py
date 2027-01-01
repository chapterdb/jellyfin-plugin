# A fake ChapterDB API for the integration tests. Every answer is synthetic; nothing here talks to
# the real service. It also serves a plugin repository (manifest + ZIPs) so Jellyfin can install and
# update the plugin the way users do.
#
#   POST /v1/match           decided by duration (scenario files) or by file hash (scale files)
#   POST /v1/chapter-sets    records the payload (GET /_submits shows them)
#   GET  /v1/keys/current    200 for the key "it-valid-key", else 401
#   POST /_mode {"mode": m}  normal | quota | ratelimit | error500 | malformed | drop | slow | unauthorized
#   POST /_publish {"version": "0.7.0"}  versions the manifest lists (starts at 0.6.0)
#   GET  /_stats, POST /_reset
#   GET  /manifest.json, /zips/<file>
import hashlib
import json
import os
import threading
import time
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

VALID_KEY = "it-valid-key"
ZIPS = os.environ.get("ZIP_DIR", "/zips")
lock = threading.RLock()
state = {"mode": "normal", "remaining": 500, "submits": [], "slow_left": 2, "flip": 0, "published": "0.6.0"}
stats = {}
active = {"now": 0, "max": 0}


def bump(key, n=1):
    with lock:
        stats[key] = stats.get(key, 0) + n


def ch(s, n):
    return {"start_ms": s, "name": n, "kind": "chapter"}


def marker(kind, s, e):
    return {"start_ms": s, "end_ms": e, "kind": kind}


def exact(set_id, chapters, content="descriptive"):
    return {"match": "exact", "scale": 1.0, "target_compatibility": "exact", "confidence": "exact", "content": content,
            "source_revision": 1, "chapter_set": {"id": set_id, "status": "verified"}, "chapters": chapters}


NAMED = [ch(0, "Cold Open"), marker("intro", 5000, 15000), ch(40000, "The Station"), ch(80000, "The Bridge"),
         marker("credits", 100000, 120000)]
MARKERS = [marker("intro", 5000, 15000), marker("credits", 100000, 120000)]
SUGGEST = {"match": "runtime", "scale": 1.0, "target_compatibility": "candidate", "confidence": "possible",
           "content": "structural", "source_revision": 1, "chapter_set": {"id": 3003, "status": "pending"},
           "chapters": [ch(0, "Opening"), ch(50000, "Part A"), ch(90000, "Ending")]}


def decide(body):
    """Scenario files have their own running times; scale files (120 s) are split by hash."""
    seconds = round(body.get("duration_ms", 0) / 1000)
    if seconds == 121:
        return 200, exact(1001, NAMED)
    if seconds == 122:
        return 200, SUGGEST
    if seconds == 123:
        return 200, exact(1003, MARKERS, "markers_only")
    if seconds == 124:  # the file with its own embedded chapters
        return 200, exact(1004, NAMED)
    if seconds != 120:
        return 404, {"detail": "No chapters for this file"}
    bucket = int(hashlib.md5(body.get("file_hash", "").encode()).hexdigest(), 16) % 4
    if bucket == 0:
        return 200, exact(50000 + int(body["file_hash"][-4:], 16), NAMED)
    if bucket == 1:
        return 200, exact(60000 + int(body["file_hash"][-4:], 16), MARKERS, "markers_only")
    if bucket == 2:
        return 200, SUGGEST
    return 404, {"detail": "No chapters for this file"}


class Handler(BaseHTTPRequestHandler):
    protocol_version = "HTTP/1.1"

    def log_message(self, *args):
        pass

    def body(self):
        if self.headers.get("Transfer-Encoding", "").lower() == "chunked":
            raw = b""
            while True:
                size = int(self.rfile.readline().strip(), 16)
                if size == 0:
                    self.rfile.readline()
                    break
                raw += self.rfile.read(size)
                self.rfile.readline()
        else:
            raw = self.rfile.read(int(self.headers.get("Content-Length", 0)))
        return json.loads(raw or b"{}")

    def reply(self, code, obj=None, headers=None, raw=None):
        data = raw if raw is not None else json.dumps(obj).encode()
        self.send_response(code)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(data)))
        with lock:
            remaining = state["remaining"]
        self.send_header("X-RateLimit-Limit", "500")
        self.send_header("X-RateLimit-Remaining", str(max(remaining, 0)))
        self.send_header("X-RateLimit-Window", "month")
        for k, v in (headers or {}).items():
            self.send_header(k, v)
        self.end_headers()
        self.wfile.write(data)

    def do_GET(self):
        if self.path == "/_stats":
            with lock:
                return self.reply(200, dict(stats, max_concurrent=active["max"], remaining=state["remaining"]))
        if self.path == "/_submits":
            with lock:
                return self.reply(200, state["submits"])
        if self.path == "/manifest.json":
            # Only versions up to the "published" one, so a test can release an update later.
            manifest = json.load(open(os.path.join(ZIPS, "manifest.json")))
            with lock:
                top = [int(x) for x in state["published"].split(".")]
            for plugin in manifest:
                plugin["versions"] = [v for v in plugin["versions"] if [int(x) for x in v["version"].split(".")][:3] <= top]
            return self.reply(200, manifest)
        if self.path.startswith("/zips/"):
            data = open(os.path.join(ZIPS, os.path.basename(self.path)), "rb").read()
            self.send_response(200)
            self.send_header("Content-Type", "application/zip")
            self.send_header("Content-Length", str(len(data)))
            self.end_headers()
            return self.wfile.write(data)
        if self.path == "/v1/keys/current":
            bump("keycheck")
            if self.headers.get("X-API-Key") != VALID_KEY:
                return self.reply(401, {"detail": "Invalid API key"})
            return self.reply(200, {"username": "it-user", "key_name": "integration", "scopes": ["read", "submit"]})
        self.reply(404, {"detail": "Not Found"})

    def do_POST(self):
        body = self.body()
        if self.path == "/_mode":
            with lock:
                state["mode"] = body["mode"]
                state["slow_left"] = 2
            return self.reply(200, {"mode": body["mode"]})
        if self.path == "/_publish":
            with lock:
                state["published"] = body["version"]
            return self.reply(200, {"published": body["version"]})
        if self.path == "/_reset":
            with lock:
                stats.clear()
                state.update(remaining=500, submits=[], mode="normal")
                active["max"] = 0
            return self.reply(200, {})
        with lock:
            active["now"] += 1
            active["max"] = max(active["max"], active["now"])
            mode = state["mode"]
        try:
            self.api(body, mode)
        finally:
            with lock:
                active["now"] -= 1

    def api(self, body, mode):
        route = self.path
        bump("requests")
        bump("ua:" + self.headers.get("User-Agent", "?"))
        if self.headers.get("X-API-Key") != VALID_KEY or mode == "unauthorized":
            bump("status:401")
            return self.reply(401, {"detail": "Invalid API key"})
        if mode == "drop":
            bump("dropped")
            self.close_connection = True
            self.connection.shutdown(2)
            return
        if mode == "slow":
            with lock:
                slow = state["slow_left"] > 0
                state["slow_left"] -= 1
            if slow:
                bump("slow")
                time.sleep(35)  # past the plugin's 30 s timeout; the plugin has given up, so just hang up
                self.close_connection = True
                return
        if mode == "error500":
            bump("status:500")
            return self.reply(500, {"detail": "Internal Server Error"})
        if mode == "malformed":
            bump("malformed")
            return self.reply(200, raw=b'{"match": "exact", "chapters": [')
        if mode == "quota" and route == "/v1/match":
            bump("status:429")
            return self.reply(429, {"detail": "Monthly allowance used"}, {"Retry-After": "86400", "X-RateLimit-Scope": "month"})
        if mode == "ratelimit":
            with lock:
                state["flip"] += 1
                limited = state["flip"] % 2 == 1
            if limited:
                bump("status:429-minute")
                return self.reply(429, {"detail": "Slow down"}, {"Retry-After": "1", "X-RateLimit-Scope": "minute"})
        if route == "/v1/chapter-sets":
            bump("submit")
            with lock:
                state["submits"].append(body)
            return self.reply(201, {"outcome": "created"})
        if route == "/v1/match":
            code, answer = decide(body)
            bump("match")
            if code == 200:
                bump("charged")
                with lock:
                    state["remaining"] -= 1
            else:
                bump("miss")
            return self.reply(code, answer)
        self.reply(404, {"detail": "Not Found"})


ThreadingHTTPServer(("0.0.0.0", 8080), Handler).serve_forever()

# Mock ChapterDB API for screenshots only: synthetic answers, no real data.
import json
from http.server import BaseHTTPRequestHandler, HTTPServer

def ch(s, n): return {"start_ms": s, "name": n, "kind": "chapter"}
EXACT = {"match": "exact", "scale": 1.0, "target_compatibility": "exact", "confidence": "exact", "content": "descriptive",
         "source_revision": 3, "chapter_set": {"id": 1001},
         "chapters": [ch(0, "Cold Open"), {"start_ms": 45000, "end_ms": 95000, "name": "Intro", "kind": "intro"},
                      ch(95000, "Arrival at the Station"), ch(210000, "The Long Night"), ch(360000, "Crossing the Bridge"),
                      ch(480000, "Dawn"), {"start_ms": 540000, "end_ms": 600000, "name": "Credits", "kind": "credits"}]}
SUGGEST = {"match": "runtime", "scale": 1.0, "target_compatibility": "candidate", "confidence": "high_confidence",
           "content": "descriptive", "source_revision": 1, "chapter_set": {"id": 2002},
           "chapters": [ch(0, "Prologue"), ch(150000, "The Letter"), ch(330000, "Storm Warning"), ch(510000, "Harbour Lights"),
                        ch(640000, "Epilogue"), {"start_ms": 690000, "end_ms": 720000, "name": "Credits", "kind": "credits"}]}

class H(BaseHTTPRequestHandler):
    def do_POST(self):
        if self.headers.get("Transfer-Encoding", "").lower() == "chunked":
            raw = b""
            while True:
                size = int(self.rfile.readline().strip(), 16)
                if size == 0:
                    self.rfile.readline(); break
                raw += self.rfile.read(size); self.rfile.readline()
        else:
            raw = self.rfile.read(int(self.headers.get("Content-Length", 0)))
        body = json.loads(raw or b"{}")
        d = body.get("duration_ms", 0)
        if self.path.endswith("/v1/match") and 590000 <= d <= 610000: self.reply(200, EXACT)
        elif self.path.endswith("/v1/match") and 710000 <= d <= 730000: self.reply(200, SUGGEST)
        elif self.path.endswith("/v1/match"): self.reply(404, {"detail": "No chapters for this file"})
        else: self.reply(200, {"outcome": "created"})
    def reply(self, code, obj):
        b = json.dumps(obj).encode(); self.send_response(code)
        self.send_header("Content-Type", "application/json"); self.send_header("Content-Length", str(len(b))); self.end_headers(); self.wfile.write(b)

HTTPServer(("0.0.0.0", 8080), H).serve_forever()

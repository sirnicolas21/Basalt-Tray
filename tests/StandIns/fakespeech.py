# A stand-in for a speech server. python fakespeech.py <port> [key]
# /set?mode=ok|old|basalt|err500|slow|noise|nojson &say=<text> changes how it answers: old listens where whisper.cpp's own server does by itself,
# basalt answers as Basalt does. &lang=<name> is the language that it says it heard, where it is asked to say. /seen says what the
# last recording came with, and how many there were.
import sys, json, time
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from urllib.parse import urlparse, parse_qs
PORT = int(sys.argv[1]); KEY = sys.argv[2] if len(sys.argv) > 2 else ""
st = {"mode": "ok", "say": "what was said", "lang": ""}; seen = {"count": 0}
class H(BaseHTTPRequestHandler):
    protocol_version = "HTTP/1.1"
    def log_message(self, *a): pass
    def out(self, code, d):
        b = d if isinstance(d, bytes) else json.dumps(d).encode()
        self.send_response(code); self.send_header("Content-Type", "application/json"); self.send_header("Content-Length", str(len(b))); self.end_headers(); self.wfile.write(b)
    def do_GET(self):
        u = urlparse(self.path)
        if u.path == "/set": st.update({k: v[0] for k, v in parse_qs(u.query, True).items()}); return self.out(200, st)
        if u.path == "/seen": return self.out(200, seen)
        if u.path == "/health": return self.out(200, {"status": "ok"})
        self.out(404, {"error": "not found"})
    def do_POST(self):
        body = self.rfile.read(int(self.headers.get("Content-Length", 0))); path = urlparse(self.path).path; mode = st["mode"]
        if mode == "basalt": return self.out(501 if path.startswith("/v1/audio") else 404, {"error": {"message": "not implemented"}})
        if path != ("/inference" if mode == "old" else "/v1/audio/transcriptions"): return self.out(404, b"File Not Found")
        if KEY and self.headers.get("Authorization") != "Bearer " + KEY: return self.out(401, {"error": "no"})
        edge = self.headers.get("Content-Type", "").split("boundary=")[-1].strip('"').encode(); fields = {}
        # As RFC 7578 has it: it begins with the edge, every part ends with a line break before the next edge, and the last edge closes it.
        parts = body.split(b"--" + edge)
        if not (body.startswith(b"--" + edge + b"\r\n") and body.endswith(b"\r\n--" + edge + b"--\r\n") and parts[-1] == b"--\r\n" and all(p.startswith(b"\r\n") and p.endswith(b"\r\n") for p in parts[1:-1])):
            return self.out(400, {"error": "a form that is not one"})
        for part in body.split(b"--" + edge):
            head, _, data = part.partition(b"\r\n\r\n")
            if b'name="' not in head: continue
            name = head.split(b'name="')[1].split(b'"')[0].decode(); data = data[:-2] if data.endswith(b"\r\n") else data
            fields[name] = len(data) if name == "file" else data.decode()
            if name == "file": seen.update(riff=data[:4].decode("latin1"), rate=int.from_bytes(data[24:28], "little"))
        seen.update(fields=fields, path=path, auth=self.headers.get("Authorization", ""), count=seen["count"] + 1)
        if mode == "err500": return self.out(500, {"error": "broken"})
        if mode == "slow": time.sleep(4)
        if mode == "nojson": return self.out(200, b"not json at all")
        answer = {"text": "  [BLANK_AUDIO] \n" if mode == "noise" else " " + st["say"] + "\n"}
        if fields.get("response_format") == "verbose_json" and st["lang"]: answer.update(task="transcribe", language=st["lang"], duration=3.0, segments=[])
        self.out(200, answer)
ThreadingHTTPServer(("127.0.0.1", PORT), H).serve_forever()

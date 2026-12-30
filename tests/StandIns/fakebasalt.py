# A stand-in for Basalt on another PC. python fakebasalt.py <port> <key, or - for none> [other]
# other: a server that is not Basalt. State is set with /set?loaded=1&loading=0&percent=40&paused=0&running=1 and read with /seen.
# More to set, each 0 for off: starting (503 while it starts), busy503 (503 with the whole answer), hostdeny (403, host not allowed),
# slow (so many answers of /health come 5 s late), hostile (figures and texts that no Basalt sends), nomap (a model without a map),
# plain200 (/health without Basalt's marks), redirect (a port that /health points to), big (a long /health), and rekey=<key>.
import sys, json, math, time, threading, hmac
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from urllib.parse import urlparse, parse_qs

port, key, other = int(sys.argv[1]), sys.argv[2], len(sys.argv) > 3
if key == "-": key = ""
st = {"loaded": 0, "loading": 0, "percent": -1, "paused": 0, "running": 0, "starting": 0, "busy503": 0, "hostdeny": 0, "slow": 0,
      "hostile": 0, "nomap": 0, "plain200": 0, "redirect": 0, "big": 0, "holdgpu": 0, "nofigs": 0}
seen = {"health": 0, "health_with_key": 0, "auth_headers": 0, "figures": 0, "refused": 0, "requests": 0, "posts": []}
lock = threading.Lock()

class H(BaseHTTPRequestHandler):
    protocol_version = "HTTP/1.1"
    def log_message(self, *a): pass
    def out(self, code, body, kind="application/json"):
        b = body.encode("utf-8")
        self.send_response(code); self.send_header("Content-Type", kind); self.send_header("Content-Length", str(len(b))); self.end_headers(); self.wfile.write(b)
    def allowed(self):
        with lock: k = key
        if not k: return True
        # As Basalt does it: the header as http.server read it, each byte one character, against the key as UTF-8.
        auth = self.headers.get("Authorization", "")
        given = auth[7:].strip() if auth.lower().startswith("bearer ") else ""
        if hmac.compare_digest(given.encode("latin-1", "replace"), k.encode("utf-8")): return True
        with lock: seen["refused"] += 1
        self.out(401, '{"error": {"type": "authentication_error", "message": "missing or wrong API key"}}')
        return False
    def do_GET(self):
        global key
        u = urlparse(self.path); q = parse_qs(u.query)
        with lock:
            if u.path not in ("/set", "/seen"):
                seen["requests"] += 1
                if self.headers.get("Authorization"): seen["auth_headers"] += 1
        if u.path == "/set":
            with lock:
                for k, v in q.items():
                    if k in st: st[k] = int(v[0])
                    if k == "rekey": key = v[0]
            return self.out(200, json.dumps(st))
        if u.path == "/seen":
            with lock: return self.out(200, json.dumps(seen))
        if other: return self.out(404, "404 page not found", "text/plain")
        if u.path == "/health":
            with lock:
                seen["health"] += 1
                if self.headers.get("Authorization"): seen["health_with_key"] += 1
                late = st["slow"] > 0
                if late: st["slow"] -= 1
                s = dict(st)
                h = {"status": "ok", "max_context": 262144, "model": "qwen4:35b-a3b", "images": True, "api_key": bool(key), "loaded": bool(st["loaded"]),
                     "loading": bool(st["loading"]), "service": "basalt", "percent": st["percent"] if st["percent"] >= 0 else None, "swap": None, "paused": bool(st["paused"])}
            if late: time.sleep(5)
            if s["redirect"]:
                self.send_response(307); self.send_header("Location", "http://127.0.0.1:%d/health" % s["redirect"]); self.send_header("Content-Length", "0"); self.end_headers()
                return
            if s["plain200"]: return self.out(200, '{"status": "ok"}')
            if s["starting"]: return self.out(503, json.dumps({"status": "starting", "service": "basalt", "api_key": bool(key), "startup": "loading the tokenizer"}))
            if s["hostdeny"]: return self.out(403, json.dumps({"error": {"type": "forbidden", "message": "Host 'pc-name:11434' is not allowed (DNS rebinding protection). Use the IP address, or start Basalt with an API key."}}))
            if s["hostile"]: h["model"] = "M" * 40000; h["max_context"] = 1e300; h["percent"] = "40%"
            if s["big"]: h["padding"] = "x" * 200000
            return self.out(503 if s["busy503"] else 200, json.dumps(h))
        if u.path == "/metrics":
            if not self.allowed(): return
            with lock: seen["figures"] += 1; run = st["running"]; loaded = st["loaded"]; hostile = st["hostile"]; nomap = st["nomap"]; nofigs = st["nofigs"]
            # nofigs: its state comes and its figures do not, as from a server that is too busy for them
            if nofigs and q.get("format") == ["prometheus"]: return self.out(500, '{"error": {"message": "busy"}}')
            t = time.time(); speed = 150 + 60 * math.sin(t / 3) if run else 0
            if hostile and q.get("format") == ["prometheus"]:
                return self.out(200, "basalt_requests_running 1\nbasalt_request_slots nan\nbasalt_decode_tokens_per_second -1e12\nbasalt_gpu_temperature_celsius 9e14\nbasalt_gpu_utilization_ratio 7\nbasalt_gpu_power_watts -3\n"
                    "basalt_gpu_memory_used_bytes -5\nbasalt_gpu_memory_total_bytes 0\nbasalt_kv_cache_used_tokens 1e15\nbasalt_prefill_tokens_per_second 1e14\n", "text/plain")
            if hostile:
                return self.out(200, json.dumps({"requests": [{"hit_rate": "high", "pcie_share": [1]}], "best": {"decode": {"tok_s": "fast"}},
                    "experts_map": {"kind": "experts", "tier": ["a"] * 576, "routed": [1e308] * 288 + ["x"] * 288, "recent": [-5] * 576}}))
            if q.get("format") == ["prometheus"]:
                lines = ["# HELP basalt_requests_running x", "basalt_requests_running %d" % run, "basalt_requests_waiting 0", "basalt_request_slots 2",
                    "basalt_gpu_memory_used_bytes %d" % ((21.4 if loaded else 1.2) * 2**30), "basalt_gpu_memory_total_bytes %d" % (32 * 2**30),
                    "basalt_gpu_temperature_celsius %d" % (71 if run else 44), "basalt_gpu_utilization_ratio %s" % (0.93 if run else 0), "basalt_gpu_power_watts %s" % (301.7 if run else 38.2), "basalt_kv_cache_used_tokens %d" % (48000 if loaded else 0),
                    "basalt_kv_cache_capacity_tokens 262144", "basalt_decode_tokens_per_second %.1f" % speed, "basalt_prefill_tokens_per_second 0"]
                return self.out(200, "\n".join(lines) + "\n", "text/plain")
            d = {"requests": [{"hit_rate": 0.953, "pcie_share": 0.02}], "best": {"decode": {"tok_s": 212.0}}}
            if loaded and not nomap:
                n = 576; ph = t / 2
                d["experts_map"] = {"kind": "experts", "tier": [2 if i % 11 == 0 else 3 if i % 37 == 0 else 0 for i in range(n)],
                    "routed": [max(0.0, 40 * math.sin(i * .21 + ph) + 30 * math.sin(i * .053 - ph)) if run else 0.0 for i in range(n)],
                    "recent": [max(0.0, 20 * math.sin(i * .21 + ph)) if run else 0.0 for i in range(n)]}
            return self.out(200, json.dumps(d))
        return self.out(404, '{"error": {"message": "not found"}}')
    def do_POST(self):
        n = int(self.headers.get("Content-Length") or 0); body = self.rfile.read(n).decode("utf-8") if n else ""
        with lock:
            seen["requests"] += 1
            if self.headers.get("Authorization"): seen["auth_headers"] += 1
        if other: return self.out(404, "404 page not found", "text/plain")
        if not self.allowed(): return
        with lock:
            seen["posts"].append(self.path)
            if self.path == "/pause":
                st["paused"] = 1
                if not st["holdgpu"]: st["loaded"] = 0      # holdgpu: a request there holds the GPU, and the model stays
            if self.path == "/wake": st["paused"] = 0
            if self.path == "/unload": st["loaded"] = 0
        return self.out(200, "{}")

ThreadingHTTPServer(("127.0.0.1", port), H).serve_forever()

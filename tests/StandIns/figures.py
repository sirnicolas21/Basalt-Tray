# A stand-in for a busy Basalt: the three answers the overlay asks for, with sample figures.
import http.server, json, math, random, sys, time
random.seed(7)
N = 576
tier = [2 if (i % 24) > 19 and i > 380 else 0 for i in range(N)]
base = [max(0.0, random.gauss(3, 4)) ** 1.6 for i in range(N)]
class H(http.server.BaseHTTPRequestHandler):
    def log_message(self, *a): pass
    def do_GET(self):
        t = time.time()
        if self.path == "/health": body, kind = json.dumps({"loaded": True, "paused": False, "loading": False}), "application/json"
        elif self.path.startswith("/metrics?format=prometheus"):
            body = "\n".join("basalt_%s %s" % kv for kv in [("decode_tokens_per_second", 142.6 + 6 * math.sin(t)), ("prefill_tokens_per_second", 2810.0), ("request_slots", 2), ("requests_running", 1), ("requests_waiting", 0),
                ("gpu_memory_used_bytes", 26.4 * 2 ** 30), ("gpu_memory_total_bytes", 32 * 2 ** 30), ("gpu_temperature_celsius", 67), ("gpu_utilization_ratio", 0.94), ("gpu_power_watts", 287.4), ("kv_cache_used_tokens", 48210), ("kv_cache_capacity_tokens", 524288), ("max_context_tokens", 262144)]) + "\n"
            kind = "text/plain"
        else:
            routed = [b * (0.6 + 0.8 * random.random()) for b in base]
            body = json.dumps({"experts_map": {"kind": "experts", "tier": tier, "routed": routed, "recent": [r * random.random() for r in routed]},
                               "requests": [{"hit_rate": 0.94, "pcie_share": 0.0}], "best": {"decode": {"tok_s": 188.4}}})
            kind = "application/json"
        b = body.encode(); self.send_response(200); self.send_header("Content-Type", kind); self.send_header("Content-Length", str(len(b))); self.end_headers(); self.wfile.write(b)
http.server.ThreadingHTTPServer(("127.0.0.1", int(sys.argv[1])), H).serve_forever()

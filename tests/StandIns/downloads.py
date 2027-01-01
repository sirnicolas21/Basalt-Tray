# A stand-in for GitHub and Hugging Face. python downloads.py <folder with the files that run.py made> <port>
# /set?off=0&huge=0&lie=0&drops=0... changes how it answers, /log says what it was asked since the last time.
import http.server, json, hashlib, os, re, sys, time, urllib.parse
D = sys.argv[1]; PORT = int(sys.argv[2]); BASE = "http://127.0.0.1:%d" % PORT
st = {"latest": "v9.8.0", "drops": "0", "model": "model1.bin", "lie": "0", "huge": "0", "off": "0"}
log = []
PACKS = {"own/repo": {"pack.basalt": None, "slow.basalt": "slow.bin"}, "own/repo2": {"other.basalt": "model2.bin"}, "own/extra": {"x.basalt": "model2.bin"},
         "ggerganov/whisper.cpp": {"ggml-large-v3-turbo-q5_0.bin": "model2.bin"}}
# whisper.cpp's releases, the newest first: its files for Windows are not at every one. /set?speech=none: at none. =lie: with a checksum that is not the file's.
def speech():
    b = blob("whisper-bin-x64.zip"); how = st.get("speech", "ok")
    files = [{"name": "whisper-bin-x64.zip", "size": len(b), "browser_download_url": BASE + "/dl/whisper-bin-x64.zip", "digest": "sha256:" + ("0" * 64 if how == "lie" else sha(b))},
             {"name": "whisper-bin-Win32.zip", "size": 5, "browser_download_url": BASE + "/dl/x", "digest": "sha256:" + "4" * 64}]
    return [{"tag_name": "v9.9.9", "assets": []}, {"tag_name": "b100", "assets": [] if how == "none" else files}]
# sherpa-onnx's tags and releases. Its models are releases too, and a tag can be without one. /set?sherpa=v9.9.10 names the newest program.
# /set?voice=none: no release has the files for Windows. =lie: with a checksum that is not the file's. =bad: the program in it does not speak.
def sherpa_tags(): return [{"name": n} for n in ("xcframework", "vocoder-models", st.get("sherpa", "v9.9.9"), "v9.9.8", "v1.12.0", "tts-models", "asr-models")]
def sherpa(tag):
    how = st.get("voice", "ok")
    if tag == "tts-models":
        b = blob("kokoro.tar.bz2")
        return {"tag_name": tag, "assets": [{"name": "kokoro-multi-lang-v1_0.tar.bz2", "size": len(b), "browser_download_url": BASE + "/dl/kokoro.tar.bz2", "digest": "sha256:" + sha(b)},
            {"name": "kokoro-int8-multi-lang-v1_0.tar.bz2", "size": 5, "browser_download_url": BASE + "/dl/x", "digest": "sha256:" + "5" * 64}]}
    if tag == "v9.9.8": return {"tag_name": tag, "assets": []}
    if tag != st.get("sherpa", "v9.9.9"): return None
    pack = "sherpa-bad.tar.bz2" if how == "bad" else "sherpa.tar.bz2"; b = blob(pack)
    return {"tag_name": tag, "assets": [] if how == "none" else [
        {"name": "sherpa-onnx-%s-win-x64-shared-MT-Release.tar.bz2" % tag, "size": len(b), "browser_download_url": BASE + "/dl/" + pack, "digest": "sha256:" + ("0" * 64 if how == "lie" else sha(b))},
        {"name": "sherpa-onnx-%s-win-x64-static-MT-Release.tar.bz2" % tag, "size": 5, "browser_download_url": BASE + "/dl/x", "digest": "sha256:" + "6" * 64}]}
def blob(name): return open(os.path.join(D, name), "rb").read()
def sha(b): return hashlib.sha256(b).hexdigest()
def release(tag):
    name = "basalt-%s-windows-x64.zip" % tag
    if not os.path.exists(os.path.join(D, name)): return None
    b = blob(name)
    return {"tag_name": tag, "html_url": "x", "assets": [
        {"name": name, "size": len(b), "browser_download_url": BASE + "/dl/" + name, "digest": "sha256:" + ("0" * 64 if tag == "v9.9.5" else sha(b))},
        {"name": "basalt-%s-windows-arm64.zip" % tag, "size": 5, "browser_download_url": BASE + "/dl/arm64", "digest": "sha256:" + "1" * 64},
        {"name": "release.json", "size": 5, "browser_download_url": BASE + "/dl/manifest", "digest": "sha256:" + "2" * 64}]}
# BasaltTray's own releases, as /set?own= names them: tag=file, one after the other with a comma between. No file: a release without the
# program. A ! before the tag: a draft. A ~ before it: a checksum that is not the file's.
def own():
    out = []
    for one in filter(None, st.get("own", "").split(",")):
        tag, name = one.split("="); b = blob(name) if name else b""
        out.append({"tag_name": tag.lstrip("!~"), "draft": tag[0] == "!", "prerelease": True, "assets": [{"name": "BasaltTray.exe", "size": len(b),
            "browser_download_url": BASE + "/dl/" + name, "digest": "sha256:" + ("0" * 64 if tag[0] == "~" else sha(b))}] if name else []})
    return out
class H(http.server.BaseHTTPRequestHandler):
    protocol_version = "HTTP/1.1"
    def log_message(self, *a): pass
    def out(self, code, body=b"", headers=None):
        self.send_response(code)
        for k, v in (headers or {}).items(): self.send_header(k, v)
        self.send_header("Content-Length", str(len(body))); self.end_headers()
        if self.command != "HEAD": self.wfile.write(body)
    def js(self, o): self.out(200 if o is not None else 404, json.dumps(o).encode())
    def ranged(self, b, cdn=False):
        r = self.headers.get("Range"); start = int(r.split("=")[1].split("-")[0]) if r else 0
        if start >= len(b): return self.out(416, b"", {"Content-Range": "bytes */%d" % len(b)})
        part = b[start:]
        self.send_response(206 if r else 200)
        if r: self.send_header("Content-Range", "bytes %d-%d/%d" % (start, len(b) - 1, len(b)))
        self.send_header("Content-Length", str(len(part))); self.end_headers()
        if self.command == "HEAD": return
        if cdn and int(st["drops"]) > 0:                 # the connection breaks after 3 MB
            st["drops"] = str(int(st["drops"]) - 1)
            self.wfile.write(part[:3 << 20]); self.wfile.flush(); self.close_connection = True; return
        for i in range(0, len(part), 1 << 20):
            self.wfile.write(part[i:i + (1 << 20)])
            if cdn: time.sleep(self.pace)
    def do_HEAD(self): self.do_GET()
    def do_GET(self):
        u = urllib.parse.urlsplit(self.path); p = u.path
        if p == "/log":
            o = list(log); log.clear(); return self.js(o)
        if p == "/set":
            st.update(dict(urllib.parse.parse_qsl(u.query))); return self.js(st)
        log.append("%s %s %s" % (self.command, self.path, self.headers.get("Range") or ""))
        if p == "/gh/releases/latest": return self.js(release(st["latest"]))
        if p.startswith("/gh/releases/tags/"): return self.js(release(p.rsplit("/", 1)[1]))
        if p == "/own/releases": return self.js(own())
        if p == "/whisper/releases": return self.js(speech())
        if p == "/sherpa/tags": return self.js(sherpa_tags())
        if p.startswith("/sherpa/releases/tags/"): return self.js(sherpa(p.rsplit("/", 1)[1]))
        if p == "/uv/latest":
            b = blob("uv-x86_64-pc-windows-msvc.zip")
            return self.js({"tag_name": "0.0.1", "assets": [
                {"name": "uv-x86_64-pc-windows-msvc.zip", "size": len(b), "browser_download_url": BASE + "/dl/uv-x86_64-pc-windows-msvc.zip", "digest": "sha256:" + sha(b)},
                {"name": "uv-x86_64-pc-windows-msvc.zip.sha256", "size": 96, "browser_download_url": BASE + "/dl/x", "digest": "sha256:" + "3" * 64}]})
        if p.startswith("/dl/"): return self.out(302, b"", {"Location": "/blob/" + p[4:] + "?signed=1"})      # a relative redirect
        if p.startswith("/blob/"): return self.ranged(blob(p[6:]))
        if p.startswith("/hf/api/models/") and p.endswith("/tree/main"):
            repo = p[len("/hf/api/models/"):-len("/tree/main")]
            if repo not in PACKS: return self.out(404, b"not found")
            files = [{"type": "file", "path": "README.md", "size": 10, "oid": "x"}]
            for name, f in PACKS[repo].items():
                b = blob(f or st["model"]); h = sha(b)
                if st.get("newer") == "1" and name == "other.basalt": h = "9" * 64
                files.append({"type": "file", "path": name, "oid": "y", "size": 10 ** 15 if st.get("hugelist") == "1" and name == "x.basalt" else len(b), "lfs": {"oid": h, "size": len(b)}})
            return self.js(files)
        if p.startswith("/hf/"):
            m = re.match(r"^/hf/([\w.-]+/[\w.-]+)/resolve/main/([\w.-]+)$", p)
            if not m or m.group(1) not in PACKS or m.group(2) not in PACKS[m.group(1)]: return self.out(404, b"not found")
            f = PACKS[m.group(1)][m.group(2)]
            if f:
                b = blob(f)
                return self.out(302, b"x" * 40, {"Location": BASE + "/cdn/" + f + "?signed=1", "X-Linked-Size": str(len(b)), "X-Linked-ETag": '"%s"' % sha(b)})
            b = blob(st["model"]); other = "model2.bin" if st["model"] == "model1.bin" else "model1.bin"
            return self.out(302, b"x" * 40, {"Location": BASE + "/cdn/" + st["model"] + "?signed=1",
                "X-Linked-Size": str(10 ** 15 if st["huge"] == "1" else len(b) + int(st["off"])),
                "X-Linked-ETag": '"%s"' % sha(blob(other) if st["lie"] == "1" else b)})
        if p.startswith("/cdn/"):
            self.pace = float(st.get("slow", "0.25")) if p == "/cdn/slow.bin" else 0.03
            return self.ranged(blob(p[5:]), True)
        self.out(404, b"not found")
http.server.ThreadingHTTPServer(("127.0.0.1", PORT), H).serve_forever()

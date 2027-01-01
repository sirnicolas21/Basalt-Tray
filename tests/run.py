"""Builds and runs the tests of BasaltTray. Needs Windows, the .NET 11 SDK and Python 3.

  python tests/run.py                     everything, about a quarter of an hour
  python tests/run.py Core Stop           only these
  python tests/run.py --lang el --theme light
  python tests/run.py Pictures --basalt D:\\basalt      takes the pictures of the README, into tests/work/run/pictures

Windows, a tray icon and an overlay bar come and go on the screen meanwhile. Stand-ins on 127.0.0.1 answer:
no Basalt and no model is downloaded, and a Basalt that runs on this PC is left alone. Only Core also asks the real GitHub and Hugging Face,
for their lists. What a run makes is in tests/work.
"""
import argparse, concurrent.futures, ctypes, glob, io, json, os, re, shutil, struct, subprocess, sys, tarfile, time, urllib.request, uuid, zipfile, zlib

HERE = os.path.dirname(os.path.abspath(__file__))
WORK, RUN, FILES = (os.path.join(HERE, "work", *p) for p in ((), ("run",), ("files",)))
STAND = os.path.join(HERE, "StandIns")
CSC = os.path.expandvars(r"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe")
SUITES = ["Windows", "FirstStart", "Core", "LoadMap", "Models", "Install", "Questions", "Servers", "Ask", "Comb", "Stop", "Renewal", "Terminal", "Voice", "Shot"]
failed = []

join = os.path.join
exe = lambda suite: join(HERE, suite, "bin", "Release", "net11.0-windows", "test.exe")


def write(path, text):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "w", encoding="utf-8", newline="") as f: f.write(text if isinstance(text, str) else json.dumps(text))


def folder(*parts):
    d = join(RUN, *parts); os.makedirs(d, exist_ok=True); return d


# The paths in quotes: cmd takes a & in one for the end of the command.
def link(at, to): subprocess.run('cmd /c mklink /J "%s" "%s"' % (at, to), check=True, stdout=subprocess.DEVNULL)


# While the PC's monitors are asleep the graphics card draws no window, and WPF shows nothing in one. The test programs are told
# then, and have the processor draw. Windows says how it is when it is asked to tell of each change.
def asleep():
    class Ear(ctypes.Structure): _fields_ = [("told", ctypes.WINFUNCTYPE(ctypes.c_ulong, ctypes.c_void_p, ctypes.c_ulong, ctypes.c_void_p)), ("context", ctypes.c_void_p)]
    state = []
    def told(context, kind, setting): state.append(ctypes.cast(setting, ctypes.POINTER(ctypes.c_uint32))[5]); return 0
    ear, which, handle = Ear(Ear._fields_[0][1](told), None), uuid.UUID("6fe69556-704a-47a0-8f24-c28d936fda47").bytes_le, ctypes.c_void_p()
    if ctypes.windll.powrprof.PowerSettingRegisterNotification(which, 2, ctypes.byref(ear), ctypes.byref(handle)): return False
    for _ in range(50):
        if state: break
        time.sleep(.01)
    ctypes.windll.powrprof.PowerSettingUnregisterNotification(handle)
    return state[:1] == [0]


# ---- what the stand-ins hand out ----

def make_files():
    done = join(FILES, "done")
    if os.path.exists(done) and os.path.getmtime(done) > max(map(os.path.getmtime, glob.glob(join(glob.escape(STAND), "*.cs")) + [__file__])): return
    if not os.path.exists(CSC): sys.exit("The stand-ins are built with the C# compiler that Windows has, and it is not there: " + CSC)
    os.makedirs(FILES, exist_ok=True)
    for name in ("basalt", "basalt-stop", "uv"):
        subprocess.run([CSC, "-nologo", "-out:" + join(FILES, name + ".exe"), join(STAND, name + ".cs")], check=True, stdout=subprocess.DEVNULL)
    for name, how in (("own-up", []), ("own-dead", ["-define:DEAD"])):
        subprocess.run([CSC, "-nologo", *how, "-out:" + join(FILES, name + ".exe"), join(STAND, "newtray.cs")], check=True, stdout=subprocess.DEVNULL)
    for name, how in (("ttyprobe", []), ("noconsole", ["-target:winexe"])):
        subprocess.run([CSC, "-nologo", *how, "-out:" + join(FILES, name + ".exe"), join(STAND, "ttyprobe.cs")], check=True, stdout=subprocess.DEVNULL)
    chunk = lambda kind, b: struct.pack(">I", len(b)) + kind + b + struct.pack(">I", zlib.crc32(kind + b))
    icon = b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", 32, 32, 8, 6, 0, 0, 0)) + chunk(b"IDAT", zlib.compress((b"\0" + b"\xf2\x66\x2b\xff" * 32) * 32)) + chunk(b"IEND", b"")
    project = '[project]\nname = "basalt"\nversion = "0"\nrequires-python = ">=3.8"\ndependencies = []\n\n[tool.uv]\npackage = false\n'
    for tag in ("v9.8.0", "v9.9.0", "v9.9.5", "v9.9.6"):
        top = "basalt-%s-windows-x64/" % tag
        with zipfile.ZipFile(join(FILES, top[:-1] + ".zip"), "w", zipfile.ZIP_DEFLATED) as z:
            z.writestr(top, "")
            z.write(join(FILES, "basalt.exe"), top + "bin/basalt.exe")
            z.writestr(top + "pyproject.toml", project)
            z.writestr(top + "serve/web/favicon-32.png", icon)
            z.writestr(top + "VERSION", tag)
            if tag == "v9.9.6": z.writestr(top + "fail-doctor", "")
    with zipfile.ZipFile(join(FILES, "uv-x86_64-pc-windows-msvc.zip"), "w") as z: z.write(join(FILES, "uv.exe"), "uv.exe")
    # whisper.cpp's archive for Windows, with a stand-in for its server and more beside it than the tray keeps
    subprocess.run([CSC, "-nologo", "-out:" + join(FILES, "whisper-server.exe"), join(STAND, "whisper.cs")], check=True, stdout=subprocess.DEVNULL)
    with zipfile.ZipFile(join(FILES, "whisper-bin-x64.zip"), "w", zipfile.ZIP_DEFLATED) as z:
        z.write(join(FILES, "whisper-server.exe"), "Release/whisper-server.exe")
        for name in ("whisper.dll", "ggml.dll", "ggml-cpu-x64.dll", "SDL2.dll", "whisper-cli.exe", "llama.dll"): z.writestr("Release/" + name, name)
    # sherpa-onnx's archive for Windows and the voice Kokoro, packed as the project packs them: a stand-in for the program that
    # speaks, a word list of a few words, and more beside both than the tray keeps
    subprocess.run([CSC, "-nologo", "-out:" + join(FILES, "sherpa-onnx-offline-tts.exe"), join(STAND, "kokoro.cs")], check=True, stdout=subprocess.DEVNULL)
    def tar(name, top, files):
        with tarfile.open(join(FILES, name), "w:bz2") as t:
            for path, b in files:
                b = b if isinstance(b, bytes) else b.encode("utf-8"); i = tarfile.TarInfo(top + "/" + path); i.size = len(b); t.addfile(i, io.BytesIO(b))
    tar("sherpa.tar.bz2", "sherpa-onnx-v9.9.9-win-x64-shared-MT-Release", [("bin/sherpa-onnx-offline-tts.exe", open(join(FILES, "sherpa-onnx-offline-tts.exe"), "rb").read()),
        ("bin/onnxruntime.dll", "x"), ("bin/onnxruntime_providers_shared.dll", "y"), ("bin/sherpa-onnx.exe", "z"), ("lib/sherpa-onnx-c-api.dll", "z"), ("include/c-api.h", "z")])
    # A program that does not speak: a newer release that wants to be started another way
    tar("sherpa-bad.tar.bz2", "sherpa-onnx-v9.9.12-win-x64-shared-MT-Release", [("bin/sherpa-onnx-offline-tts.exe", open(join(FILES, "whisper-server.exe"), "rb").read()), ("bin/onnxruntime.dll", "x")])
    known = [("it", "ɪ t"), ("make", "m ˈ A k"), ("token", "t ˈ O k ə n"), ("on", "ɑ n"), ("the", "ð i"), ("two", "t ˈ u"), ("hello", "h ə l ˈ O"), ("again", "ə ɡ ˈ ɛ n"), ("model", "m ˈ ɑ d ᵊ l"),
        ("slowly", "s l ˈ O l i"), ("crash", "k ɹ ˈ æ ʃ"), ("hi", "h ˈ I"), ("this", "ð ˈ ɪ s"), ("is", "ɪ z")] + [(chr(c), chr(c).upper()) for c in range(97, 123)]
    words = "".join("%s %s\n" % w for w in known)
    tar("kokoro.tar.bz2", "kokoro-multi-lang-v1_0", [("model.onnx", os.urandom(3 << 20)), ("voices.bin", "v"), ("tokens.txt", "a 1\n"), ("lexicon-us-en.txt", words), ("lexicon-gb-en.txt", words),
        ("lexicon-zh.txt", "x"), ("LICENSE", "Apache"), ("espeak-ng-data/en_dict", "e"), ("dict/jieba.dict", "d")])
    with zipfile.ZipFile(join(FILES, "evil.zip"), "w") as z: z.writestr("ok.txt", "fine"); z.writestr("../evil.txt", "out")
    for name, size in (("model1.bin", 40), ("model2.bin", 12), ("slow.bin", 48)):
        with open(join(FILES, name), "wb") as f: f.write(os.urandom(size << 20))
    write(join(FILES, "done"), "")


def models_json():
    pack = lambda **k: dict(k, successor=None)
    return {"models": [
        pack(id="A", name="Test Model A", type="moe", maxContext=262144, input=["text", "image"], maxGpus=2, expertsInRam=True, pack="https://huggingface.co/own/repo",
             packs=["pack.basalt", "slow.basalt"], guide="a.md", recommend={"kv": ["int8", "nvfp4"], "context": 4096}),
        pack(id="B", name="Test Model B", type="dense", maxContext=131072, input=["text"], maxGpus=1, expertsInRam=False, pack="https://huggingface.co/own/repo2",
             packs=["other.basalt"], guide="b.md", recommend={"kv": ["fp8"], "context": 8192})]}


# A Basalt folder with a stand-in installed in it.
def basalt_folder(d, port, settings, tag="v9.8.0", program="basalt.exe", docs=False):
    app = join(d, "versions", tag)
    os.makedirs(join(app, "bin"), exist_ok=True); os.makedirs(join(d, "models"), exist_ok=True)
    shutil.copy(join(FILES, program), join(app, "bin", "basalt.exe"))
    if docs: write(join(app, "docs", "models", "models.json"), models_json()); write(join(app, "docs", "models", "a.md"), "# A\n")
    link(join(d, "current"), app)
    write(join(d, "basalt-args.txt"), "--port %d\r\n" % port)
    if settings: write(join(d, "settings.json"), settings)
    return d


# ---- running ----

class StandIn:
    def __init__(self, *args):
        self.p = subprocess.Popen([sys.executable, join(STAND, args[0]), *map(str, args[1:])], stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    def __enter__(self): time.sleep(1.5); return self
    def __exit__(self, *_): self.p.kill(); self.p.wait()


class Downloads(StandIn):
    def __init__(self, port): super().__init__("downloads.py", FILES, port); self.at = "http://127.0.0.1:%d" % port
    def set(self, **k):
        plain = dict(off=0, huge=0, lie=0, model="model1.bin", latest="v9.8.0", drops=0, slow=0)
        urllib.request.urlopen(self.at + "/set?" + "&".join("%s=%s" % x for x in dict(plain, **k).items()), timeout=3).read()


def test(name, suite, *args, limit=170, env=None):
    out = join(RUN, name.replace(" ", "-") + ".txt")
    with open(out, "w", encoding="utf-8") as f:
        try: code = subprocess.run([exe(suite), *map(str, args)], stdout=f, stderr=subprocess.STDOUT, timeout=limit, env=dict(os.environ, UV_PYTHON_DOWNLOADS="never", **(env or {}))).returncode
        except subprocess.TimeoutExpired: code = "no end after %d s" % limit
    report(name, open(out, encoding="utf-8", errors="replace").read(), code)


def report(name, text, code):
    lines = text.splitlines()
    ok, bad = sum(l.startswith("ok") for l in lines), [l for l in lines if re.match("FAIL|STUCK|Unhandled", l)]
    if code or bad or not ok: failed.append(name)
    print("%-22s %3d ok%s" % (name, ok, "" if name not in failed else ", %d failed, ended with %s" % (len(bad), code)), flush=True)
    for l in bad + [l for l in lines if l.startswith("skip")]: print("    " + l[:400], flush=True)


def first_start(first, others):
    if first:
        come = join(RUN, "from"); os.makedirs(join(come, "models"), exist_ok=True)
        write(join(come, "basalt-args.txt"), "--port 18765 --alias test --max-context 4096 --lazy --ple-io ram")
        write(join(come, "settings.json"), {"updateOnStart": True, "model": {"repo": "own/repo", "file": "pack.basalt"}, "overlay": {"show": False, "lines": 1, "opacity": 60}})
        write(join(come, "api-key.txt"), "testkey-not-real")
        shutil.copy(join(FILES, "model2.bin"), join(come, "models", "pack.basalt"))
        with Downloads(18822) as d: d.set(); test("FirstStart first", "FirstStart", "first", d.at, folder("first"), come)
    if others:
        with Downloads(18821) as d:
            d.set(); test("FirstStart cancel", "FirstStart", "cancel", d.at, folder("cancel"))
            d.set(); test("FirstStart second", "FirstStart", "second", d.at, folder("cancel"))
        for mode in ("away", "arrive"):
            d = folder(mode); write(join(d, "settings.json"), {"updateOnStart": False, "language": "en", "theme": "dark", "overlay": {"show": False}}); write(join(d, "basalt-args.txt"), "--port 18769")
            test("FirstStart " + mode, "FirstStart", mode, "-", d)
        test("FirstStart leave", "FirstStart", "leave", "-", folder("leave"))
        with StandIn("fakebasalt.py", 18825, "key-r"):
            for n in ("remote", "remote again"): test("FirstStart " + n, "FirstStart", "remote", "http://127.0.0.1:18825", folder("remote"))
        test("FirstStart overlay", "FirstStart", "overlay", folder("overlay"))


def windows():
    first_start(True, False)
    with Downloads(18801) as d: d.set(); test("Windows", "Windows", join(RUN, "windows"), d.at, join(RUN, "first"), limit=300)


def core():
    known = glob.glob(join(options.basalt, "current", "docs", "models", "models.json")) if options.basalt else []
    test("Core", "Core", join(RUN, "core"), env={"BASALT_TEST_LIST": known[0] if known else "", "BASALT_TEST_FILES": FILES})


def load_map():
    test("LoadMap", "LoadMap", folder("load")); test("LoadMap big", "LoadMap", folder("load-big"), "big")


def voice():
    with Downloads(18831) as d, StandIn("fakespeech.py", 18832, "speech-key"):
        d.set(speech="ok"); test("Voice", "Voice", folder("voice"), d.at, "http://127.0.0.1:18832")


# A screen of its own, and the real one for one look at it. The PrintScreen key is not taken, and nothing goes to the real clipboard.
def shot(): test("Shot", "Shot", folder("shot"))


def models():
    d = basalt_folder(join(RUN, "models"), 18761, {"updateOnStart": False, "language": "en", "model": {"repo": "own/repo", "file": "pack.basalt", "folder": ""},
                      "network": {"share": False}, "overlay": {"show": False}}, docs=True)
    shutil.copy(join(FILES, "model1.bin"), join(d, "models", "pack.basalt"))
    with open(join(d, "models", "old.basalt"), "wb") as f: f.write(os.urandom(1 << 20))
    with Downloads(18811) as s: s.set(slow=0.25); test("Models", "Models", "run", d, s.at)


def install():
    with Downloads(18811) as s:
        for mode in ("install", "model", "offline", "move", "leave"): s.set(); test("Install " + mode, "Install", folder("install-" + mode), s.at, mode, limit=300, env={"BASALT_TEST_FILES": FILES})


def questions():
    with Downloads(18811) as s:
        for n, (mode, theme) in enumerate((("no", "dark"), ("no", "light"), ("cancel", "dark"), ("exit", "dark"), ("menu", "dark")), 1):
            d = folder("question-%s-%s" % (mode, theme))
            write(join(d, "settings.json"), {"updateOnStart": True, "language": "en", "theme": theme, "network": {"share": False}, "overlay": {"show": False}})
            write(join(d, "basalt-args.txt"), "--port 1875%d" % n)
            write(join(d, "models", "Qwen4-35B-A3B-NVFP4.basalt"), "dummy")       # without a model too, it would ask what it is for
            s.set(); test("Questions %s %s" % (mode, theme), "Questions", mode, d, s.at)
    test("Questions fit", "Questions", "fit")


def servers():
    d = basalt_folder(join(RUN, "servers"), 18791, None, tag="v0.11.0")
    write(join(d, "models", "Qwen4-35B-A3B-NVFP4.basalt"), "dummy model 14")
    with StandIn("fakebasalt.py", 18801, "key-for-a"), StandIn("fakebasalt.py", 18802, "key-for-b"), StandIn("fakebasalt.py", 18803, "-", "other"):
        test("Servers", "Servers", d, options.lang, options.theme, limit=400)


def ask():
    with StandIn("fakeask.py", 18841): test("Ask", "Ask", folder("ask"), options.lang, options.theme, 18841)


def renewal():
    d = folder("renewal")
    tray = basalt_folder(join(d, "tray"), 18851, {"updateOnStart": False, "language": options.lang, "theme": options.theme, "model": {"repo": "own/repo", "file": "m.basalt", "folder": ""},
                         "ask": {"bots": [{"name": "A", "hotkey": ""}]}, "overlay": {"show": False}}, program="basalt-stop.exe")
    write(join(tray, "models", "m.basalt"), "dummy")
    with Downloads(18852) as s: s.set(); test("Renewal", "Renewal", d, s.at, options.lang, options.theme, env={"BASALT_TEST_FILES": FILES})


# Real shells, cmd and Windows PowerShell, without the user's profile. The parts run side by side, in two goes: the tray's and the
# third one of the window need theirs in front, which other windows that come and go could cost them. The stand-in of Quick ask is the model that the window beside the terminal asks, and each part has one of its own.
def terminal():
    parts = [("shells", ("Code", "Command", "Screen", "Session"), ""), ("box", ("View",), "")] + [("window " + p, ("Tray", "Window") if p == "3" else ("Window",), p) for p in ("1", "2", "3", "45", "6", "7", "8")]
    def part(n):
        name, classes, which = parts[n]
        with StandIn("fakeask.py", 18861 + n):
            test("Terminal " + name, "Terminal", folder("terminal-%d" % n), options.lang, options.theme, *classes, limit=300,
                 env={"BASALT_TEST_FILES": FILES, "BASALT_TEST_STREAMS": join(HERE, "Terminal", "streams"), "BASALT_TEST_ASK": "http://127.0.0.1:%d" % (18861 + n), "TKPART": which or "1234567"})
    front = [n for n in range(len(parts)) if parts[n][2] in ("", "3") and parts[n][0] != "box"]
    for go in (front, [n for n in range(len(parts)) if n not in front]):
        with concurrent.futures.ThreadPoolExecutor(len(go)) as pool: list(pool.map(part, go))


def comb():
    for theme in ("dark", "light"): test("Comb " + theme, "Comb", folder("comb-" + theme), theme)


def stop():
    settings = lambda lang, bar: {"updateOnStart": False, "language": lang, "model": {"repo": "own/repo", "file": "m.basalt", "folder": ""}, "network": {"share": False}, "overlay": {"show": bar, "position": "top-left"}}
    def make(name, port, lang="en", bar=False, hang=False):
        d = basalt_folder(join(RUN, name), port, settings(lang, bar), program="basalt-stop.exe"); write(join(d, "models", "m.basalt"), "dummy")
        if hang: write(join(d, "current", "hang"), "")
        return d
    # One Basalt that is asked to stop, and one that does not listen.
    both = []
    with concurrent.futures.ThreadPoolExecutor() as pool:
        for how, port in (("clean", 18796), ("hang", 18797)): both.append(pool.submit(test, "Stop " + how, "Stop", "server", make("stop-" + how, port, hang=how == "hang"), port, how))
    for b in both: b.result()
    # A whole tray, ended from outside. taskkill meets another window first each time.
    cases = [("taskkill", "en", True, False, "ShowModels"), ("taskkill", "en", False, False, "ShowSettings"), ("taskkill", "en", True, False, "ShowServers"), ("taskkill", "en", True, False, ""),
             ("taskkill", "el", False, False, ""), ("session", "en", True, False, ""), ("calledoff", "en", False, False, ""), ("session", "en", False, True, ""),
             # Closed again before the end: what WPF leaves behind is met first.
             ("taskkill", "en", True, False, "ShowModels-"), ("taskkill", "en", False, False, "ShowSettings-"), ("taskkill", "en", True, False, "ShowAbout-"), ("taskkill", "en", True, False, "Menu"), ("taskkill", "en", True, False, "Menu-"),
             # While a job runs, which would start Basalt again at its end. And asked to close with no window named.
             ("taskkill", "en", True, False, "Job"), ("session", "en", False, False, "Job"), ("thread", "en", True, False, ""),
             # Asked to end in the middle of a restart: Basalt is not started once more.
             ("taskkill", "en", True, False, "Again")]
    cases += [("front%d" % k, "en", True, False, "Menu-") for k in range(6)]
    def outside(n, how, lang, bar, hang, more):
        d = make("end-%d" % n, 18830 + n, lang, bar, hang)
        p = subprocess.run([sys.executable, join(HERE, "Stop", "end.py"), exe("Stop"), d, str(18830 + n), how, more], capture_output=True, text=True)
        return p.stdout + p.stderr, p.returncode
    # Six at a time. Each is a whole tray: all at once took some 5 GB for a moment, which a PC whose own Basalt holds a model may not have.
    with concurrent.futures.ThreadPoolExecutor(6) as pool: done = list(pool.map(lambda c: outside(*c), [(n, *c) for n, c in enumerate(cases, 1)]))
    report("Stop from outside", "".join(t for t, _ in done), max(c for _, c in done))


def pictures():
    if not options.basalt or not os.path.isdir(join(options.basalt, "current")): sys.exit("Pictures needs an installed Basalt, for its list of models: --basalt <its folder>")
    demo, bar = folder("demo"), folder("bar")
    link(join(demo, "current"), os.path.realpath(join(options.basalt, "current")))
    write(join(demo, "settings.json"), {"updateOnStart": True, "language": "en", "theme": "dark", "overlay": {"show": False}, "model": {"repo": "jesdga/Qwen4-35B-A3B-Basalt", "file": "Qwen4-35B-A3B-NVFP4.basalt", "folder": "D:\\basalt\\models"}})
    write(join(demo, "basalt-args.txt"), "--alias qwen4:35b-a3b --port 11434 --max-running 2 --kv int8 --max-context 262144")
    menu = basalt_folder(join(RUN, "menu"), 18793, {"updateOnStart": False, "language": "en", "theme": "dark", "overlay": {"show": False}}, tag="v0.11.0")
    write(join(menu, "models", "Qwen4-35B-A3B-NVFP4.basalt"), "dummy"); write(join(bar, "basalt-args.txt"), "--port 18794")
    if subprocess.run([exe("Pictures"), demo, menu, bar, folder("pictures")]).returncode: failed.append("Pictures")
    # Honey, the note by the mouse and the screenshot tool, with the figures of a stand-in for a busy Basalt.
    busy = subprocess.Popen([sys.executable, join(HERE, "StandIns", "figures.py"), "18794"])
    try:
        if subprocess.run([exe("Pictures"), demo, menu, bar, folder("pictures"), "honey", join(HERE, "..", "pics", "about.png")]).returncode: failed.append("Pictures honey")
    finally: busy.kill()


# The About window shows the tray's own version and repository.
VERSION, HOME = (re.search("<%s>(.*?)</%s>" % (x, x), open(join(HERE, "..", "BasaltTray.csproj"), encoding="utf-8").read()).group(1) for x in ("Version", "RepositoryUrl"))


def build(suite):
    p = subprocess.run(["dotnet", "build", join(HERE, suite), "-c", "Release", "-p:Version=" + VERSION, "-p:RepositoryUrl=" + HOME, "-nologo", "-v:quiet"], capture_output=True, text=True)
    return "" if p.returncode == 0 else suite + " does not build:\n" + "\n".join(l for l in p.stdout.splitlines() if "error" in l)[:2000]


if __name__ == "__main__":
    sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("suites", nargs="*", metavar="suite", help="any of: " + " ".join(SUITES) + " Pictures")
    ap.add_argument("--lang", choices=("en", "el"), default="en"); ap.add_argument("--theme", choices=("dark", "light"), default="dark")
    ap.add_argument("--basalt", help="a folder with Basalt 0.11.0 installed: Core then reads its list of models, and not the one on GitHub")
    options = ap.parse_args()
    chosen = options.suites or SUITES
    unknown = [s for s in chosen if s not in SUITES + ["Pictures"]]
    if unknown: ap.error("there is no suite " + ", ".join(unknown))
    began = time.time()
    if os.path.isdir(RUN): subprocess.run('cmd /c rd /s /q "%s"' % RUN)        # rd does not go into links
    if os.path.isdir(RUN): sys.exit("Something still uses " + RUN + ". Is a test program of an earlier run left?")
    old = os.path.expandvars(r"%APPDATA%\Microsoft\Windows\Start Menu\Programs\Startup\Basalt.lnk")
    if os.path.exists(old): sys.exit("A tray that starts replaces " + old + " by an entry of its own. Start your BasaltTray once first.")
    os.makedirs(RUN, exist_ok=True)
    make_files()
    if asleep(): os.environ["BASALT_TEST_ASLEEP"] = "1"; print("The monitors are asleep: the processor draws the windows now. A check of how smoothly something moves can fail by that.", flush=True)
    with concurrent.futures.ThreadPoolExecutor(3) as pool: wrong = [w for w in pool.map(build, sorted(set(chosen))) if w]
    if wrong: sys.exit("\n".join(wrong))
    if not options.suites and subprocess.run([sys.executable, join(HERE, "texts.py")]).returncode: failed.append("texts")
    lane = lambda *steps: [f() for s, f in steps if s in chosen]
    lane(("Windows", windows), ("Comb", comb), ("Shot", shot))      # these read pixels of the screen, so nothing else may put a window there meanwhile
    with concurrent.futures.ThreadPoolExecutor() as pool:       # side by side, each with ports of its own
        jobs = [pool.submit(lane, ("Core", core), ("FirstStart", lambda: first_start("Windows" not in chosen, True)), ("LoadMap", load_map)),
                pool.submit(lane, ("Models", models), ("Install", install), ("Questions", questions)),
                pool.submit(lane, ("Servers", servers)), pool.submit(lane, ("Voice", voice))]        # the longest: it watches what the window does over minutes
    for j in jobs: j.result()
    lane(("Ask", ask), ("Renewal", renewal), ("Stop", stop), ("Terminal", terminal), ("Pictures", pictures))
    print("%s, %d s" % ("all fine" if not failed else "failed: " + ", ".join(failed), time.time() - began))
    sys.exit(bool(failed))

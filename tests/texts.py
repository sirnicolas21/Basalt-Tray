# Every text that the program shows, against Locale/Greek.cs: one without Greek, one that nothing shows any more, one that is there twice.
import collections, glob, html, os, re, sys

src = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
string = r'"((?:[^"\\]|\\.)*)"'
plain = lambda s: s.replace("\\n", "\n").replace('\\"', '"').replace("\\\\", "\\")
read = lambda f: open(f, encoding="utf-8-sig").read()

greek = [plain(k) for k in re.findall(r'^\s*\{ ' + string + ',', read(src + "/Locale/Greek.cs"), re.M)]
used = {"Top left", "Top middle", "Top right", "Bottom left", "Bottom middle", "Bottom right"}     # Overlay.Places, shown through Lang.T(Places[i])
bad = ["twice: " + repr(k) for k, n in collections.Counter(greek).items() if n > 1]
for f in glob.glob(src + "/**/*.cs", recursive=True):
    part = os.path.relpath(f, src).split(os.sep)
    if part[0] in ("bin", "obj", "tests") or part[-1] in ("Greek.cs", "Lang.cs"): continue
    for m in re.finditer(r'Lang\.T\(((?:"(?:[^"\\]|\\.)*"\s*\+?\s*)+)', read(f)):
        k = plain("".join(re.findall(string, m[1])))
        used.add(k)
        if k not in greek: bad.append("no Greek: %s: %r" % (part[-1], k))
for f in glob.glob(src + "/**/*.xaml", recursive=True):
    if os.path.relpath(f, src).split(os.sep)[0] in ("bin", "obj", "tests"): continue
    for m in re.finditer(r"\{l:T '((?:[^'\\]|\\.)*)'\}", read(f)):
        k = html.unescape(m[1]).replace("\\'", "'")
        used.add(k)
        if k not in greek: bad.append("no Greek: %s: %r" % (os.path.basename(f), k))
bad += ["not used: " + repr(k) for k in greek if k not in used]
for b in bad: print(b)
print(len(used), "texts,", len(greek), "in Greek,", len(bad), "problems")
sys.exit(bool(bad))

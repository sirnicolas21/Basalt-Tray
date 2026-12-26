# end.py <test.exe> <folder> <port> <taskkill|thread|session|calledoff|front0, front1, ...> : starts a whole tray, ends it from outside, says what became of it
import subprocess,sys,time,ctypes,urllib.request,os
from ctypes import wintypes as W
exe,folder,port,how=sys.argv[1:5]; more=[x for x in sys.argv[5:6] if x]; u=ctypes.WinDLL("user32"); u.GetWindow.restype=W.HWND; u.GetWindow.argtypes=[W.HWND,W.UINT]; u.GetWindowThreadProcessId.argtypes=[W.HWND,ctypes.c_void_p]; u.PostMessageW.argtypes=u.SendMessageW.argtypes=[W.HWND,W.UINT,W.WPARAM,W.LPARAM];
app=folder+r"\current"; p=subprocess.Popen([exe,"tray",folder]+more,stdout=open(folder+r"\tray.out","w"))
try:
    def up():
        try: urllib.request.urlopen(f"http://127.0.0.1:{port}/health",timeout=1).read(); return True
        except Exception: return False
    t=time.time()
    while not up() and time.time()-t<20: time.sleep(.2)
    time.sleep(3.5 if more and more[0].endswith("-") or how.startswith("front") else 2.5); wins=[]
    kinds={}; E=ctypes.WINFUNCTYPE(ctypes.c_bool,W.HWND,W.LPARAM)
    def each(h,l):
        pid=W.DWORD(); u.GetWindowThreadProcessId(h,ctypes.byref(pid))
        if pid.value==p.pid:
            b=ctypes.create_unicode_buffer(99); u.GetWindowTextW(h,b,99); wins.append((h,b.value,bool(u.IsWindowVisible(h)))); c=ctypes.create_unicode_buffer(99); u.GetClassNameW(h,c,99); kinds[h]=c.value
        return True
    u.EnumWindows(E(each),0); sig=[h for h,n,v in wins if n=="BasaltTray" and not v]
    ok=len(sig)==1 and p.poll() is None; t=time.time()
    if how.startswith("front"):         # the helper windows of the program, one after the other: that one is met first now
        own=[h for h,n,v in wins if not v and kinds[h].startswith(("WindowsForms10","HwndWrapper")) and not u.GetWindow(h,4) and u.GetWindowThreadProcessId(h,None)==u.GetWindowThreadProcessId(sig[0],None)]
        k=int(how[5:]); first=own[k] if k<len(own) else None
        if first: u.PostMessageW(first,0x10,0,0); more=more+[kinds[first][:24],[n for h,n,v in wins if h==first][0]]
        else: more=more+["no such window"]; ok=k>3; subprocess.run(["taskkill","/PID",str(p.pid)],capture_output=True)
    elif how=="taskkill": subprocess.run(["taskkill","/PID",str(p.pid)],capture_output=True)
    elif how=="thread": u.PostThreadMessageW(u.GetWindowThreadProcessId(sig[0],None),0x10,0,0)      # asked to close as a thread, with no window named
    else:
        ok&=u.SendMessageW(sig[0],0x11,0,0)==1; u.SendMessageW(sig[0],0x16,0 if how=="calledoff" else 1,0)
    if how=="calledoff":
        time.sleep(2); fine=p.poll() is None and up(); print("ok   " if ok and fine else "FAIL ",how,"the tray and Basalt go on"); subprocess.run(["taskkill","/PID",str(p.pid)],capture_output=True)
    try: code=p.wait(15)
    except subprocess.TimeoutExpired: code="still there"; print("      gone meanwhile:",[(n,kinds[h]) for h,n,v in wins if not u.IsWindow(h)]); p.kill()
    took=round(time.time()-t,1); log=open(folder+r"\logs\basalt.log",errors="replace").read(); hang=os.path.exists(app+r"\hang"); time.sleep(.3)
    fault=open(folder+r"\logs\tray-errors.log",errors="replace").read()[:300].replace("\n"," ") if os.path.exists(folder+r"\logs\tray-errors.log") else ""       # a mistake on the way out
    good=code==0 and not up() and "left by itself" in open(folder+r"\tray.out").read() and ("did not stop in time" in log if hang else "[server] stopped" in log and os.path.exists(app+r"\saved"))
    if how=="session": good&=took<4.8
    good&=not fault
    print("ok   " if ok and good else "FAIL ",how,"hang" if hang else "clean",more,"exit",code,"after",took,"s;",("error: "+fault+";") if fault else "","windows",[(n,v) for h,n,v in wins])
finally:
    if p.poll() is None: p.kill()       # its Basalt ends with it

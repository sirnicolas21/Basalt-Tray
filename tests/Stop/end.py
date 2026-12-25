# end.py <test.exe> <folder> <port> <taskkill|session|calledoff> : starts a whole tray, ends it from outside, says what became of it
import subprocess,sys,time,ctypes,urllib.request,os
from ctypes import wintypes as W
exe,folder,port,how=sys.argv[1:5]; more=[x for x in sys.argv[5:6] if x]; u=ctypes.WinDLL("user32"); u.SendMessageW.argtypes=[W.HWND,W.UINT,W.WPARAM,W.LPARAM]
app=folder+r"\current"; p=subprocess.Popen([exe,"tray",folder]+more,stdout=open(folder+r"\tray.out","w"))
try:
    def up():
        try: urllib.request.urlopen(f"http://127.0.0.1:{port}/health",timeout=1).read(); return True
        except Exception: return False
    t=time.time()
    while not up() and time.time()-t<20: time.sleep(.2)
    time.sleep(2.5); wins=[]
    E=ctypes.WINFUNCTYPE(ctypes.c_bool,W.HWND,W.LPARAM)
    def each(h,l):
        pid=W.DWORD(); u.GetWindowThreadProcessId(h,ctypes.byref(pid))
        if pid.value==p.pid:
            b=ctypes.create_unicode_buffer(99); u.GetWindowTextW(h,b,99); wins.append((h,b.value,bool(u.IsWindowVisible(h))))
        return True
    u.EnumWindows(E(each),0); sig=[h for h,n,v in wins if n=="BasaltTray" and not v]
    ok=len(sig)==1; t=time.time()
    if how=="taskkill": subprocess.run(["taskkill","/PID",str(p.pid)],capture_output=True)
    else:
        ok&=u.SendMessageW(sig[0],0x11,0,0)==1; u.SendMessageW(sig[0],0x16,0 if how=="calledoff" else 1,0)
    if how=="calledoff":
        time.sleep(2); fine=p.poll() is None and up(); print("ok   " if ok and fine else "FAIL ",how,"the tray and Basalt go on"); subprocess.run(["taskkill","/PID",str(p.pid)],capture_output=True)
    try: code=p.wait(15)
    except subprocess.TimeoutExpired: code="still there"; p.kill()
    took=round(time.time()-t,1); log=open(folder+r"\basalt.log",errors="replace").read(); hang=os.path.exists(app+r"\hang"); time.sleep(.3)
    good=code==0 and not up() and "left by itself" in open(folder+r"\tray.out").read() and ("did not stop in time" in log if hang else "[server] stopped" in log and os.path.exists(app+r"\saved"))
    if how=="session": good&=took<4.8
    print("ok   " if ok and good else "FAIL ",how,"hang" if hang else "clean",more,"exit",code,"after",took,"s; windows",[(n,v) for h,n,v in wins])
finally:
    if p.poll() is None: p.kill()       # its Basalt ends with it

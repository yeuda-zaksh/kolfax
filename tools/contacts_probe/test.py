import sys,socket,subprocess,threading,quopri,os
os.chdir(sys.argv[1])       # התיקייה שבה Probe.exe
def srv(f):
    s=socket.create_server(("127.0.0.1",0)); threading.Thread(target=lambda:f(s.accept()[0]),daemon=True).start(); return str(s.getsockname()[1])
got=[]
def opp(c):
    def rd(n):
        b=b""
        while len(b)<n: b+=c.recv(n-len(b))
        return b
    for _ in range(3):
        h=rd(3); body=rd(int.from_bytes(h[1:],"big")-3); got.append((h[0],body)); c.sendall(b"\xa0\0\7\x10\0\x20\0" if h[0]==0x80 else b"\xa0\0\3")
def at(c):
    while d:=c.recv(99): got.append(d); c.sendall(b"\r\nOK\r\n" if d!=b"AT+CPBW=?\r" else b"\r\n+CPBW: (1-500),40\r\n\r\nOK\r\n")
print("push",hex(subprocess.run([os.path.abspath("Probe.exe"),"push",srv(opp)],timeout=20).returncode)); p=got[1]; print([hex(x[0]) for x in got]); v=p[1][p[1].index(b"BEGIN"):]; print("name ok","ניסיון דיבורית".encode() in quopri.decodestring(v), "len ok", p[1][p[1].index(b"\xc3")+1:][:4]==len(v).to_bytes(4,"big"))
subprocess.run([os.path.abspath("Probe.exe"),"serial",srv(at)],timeout=20); print(open("serial.txt",encoding="utf-8").read())

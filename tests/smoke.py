"""Exercise a published build in an isolated workspace. Python 3.10+, no packages."""
from contextlib import contextmanager
import http.cookiejar, json, os, re, socket, subprocess, tempfile, time
from pathlib import Path
from urllib.request import build_opener, HTTPCookieProcessor
from urllib.parse import urlencode
from urllib.error import HTTPError, URLError

project = Path(__file__).resolve().parents[1]
client = build_opener(HTTPCookieProcessor(http.cookiejar.CookieJar()))
flags = getattr(subprocess, "CREATE_NO_WINDOW", 0)

def http(path, data=None, status=200):
    try:
        with client.open(url + path, None if data is None else urlencode(data).encode(), timeout=5) as resp:
            assert resp.status == status, (path, resp.status, status)
            assert resp.headers.get("X-Request-ID"), path
            assert "no-store" in resp.headers.get("Cache-Control", ""), path
            assert "frame-ancestors 'self'" in resp.headers.get("Content-Security-Policy", ""), path
            return resp.read().decode()
    except HTTPError as exc:
        if exc.code != status:
            raise
        return ""

def token():
    return re.search('name="__RequestVerificationToken"[^>]*value="([^"]+)"',http("/admin"))[1]

@contextmanager
def host():
    with (root / "server.log").open("a") as log:
        proc = subprocess.Popen(["dotnet","Oakhaven.Web.dll"], cwd=root/"out",env=env,
                                creationflags=flags,stdout=log,stderr=subprocess.STDOUT)
        print("PID",proc.pid,url,env["Oakhaven__Data"],flush=True)
        try:
            for _ in range(100):
                if proc.poll() is not None:
                    raise RuntimeError("Server exited")
                try:
                    http("/admin")
                    break
                except HTTPError:
                    raise
                except URLError:
                    time.sleep(.1)
            else:
                raise TimeoutError()
            yield
        finally:
            if proc.poll() is None:
                proc.terminate()
                proc.wait(timeout=10)

with tempfile.TemporaryDirectory(prefix="oakhaven-test-") as tmp:
    root = Path(tmp)
    with socket.socket() as sock:
        sock.bind(("127.0.0.1",0))
        port = str(sock.getsockname()[1])
    url = "http://127.0.0.1:"+port
    env = dict(os.environ,Oakhaven__Provider="Sqlite",TEMP=tmp,TMP=tmp,Oakhaven__Port=port,Oakhaven__Data=str(root/"data"))
    subprocess.run(["dotnet","publish","src/Oakhaven.Web","--artifacts-path",str(root/"build"),
                    "-o",str(root/"out"),"-p:UseAppHost=false","-p:UseSharedCompilation=false","--maxcpucount:1"],
                   cwd=project,env=env,check=True)
    manifest = json.loads(subprocess.check_output(["dotnet", "Oakhaven.Web.dll", "--manifest"],
                                                  cwd=root/"out", env=env))
    assert manifest["Version"] == 1 and [t["Key"] for t in manifest["Types"]] == ["standard", "fixture"]
    assert not (root/"data"/"oakhaven.db").exists()
    try:
        with host():
            assert "Bay City SC" in http("/fixtures")
            assert "Portside FC" in http("/admin")
            assert ".group" in http("/admin.css")
            assert "<svg" in http("/oak.svg") and "<svg" in http("/oakhaven.svg")
            assert "preview" in http("/admin.js")
            assert "header" in http("/site.css")
            values = {"__RequestVerificationToken":token(),"version":1,"field.title":"Fixtures",
                      "field.opponent":"Test United","field.stadium":"Park","field.date":"2027-04-01",
                      "bannerMode":"custom","banner":"Family day","heading":"First","body":"<b>Test</b>"}
            assert "Test United" in http("/admin/2",dict(values,operation="preview"))
            http("/admin/2",dict(values,operation="save"))
            http("/admin/2",dict(values,operation="publish"),409)
            assert "Test United" not in http("/fixtures")
        with host():
            assert "Test United" in http("/admin/2")
            assert "Test United" not in http("/fixtures")
            assert "Test United" not in http("/fixtures?draft=true")
            assert "Family day" not in http("/fixtures/visiting")
            values.update(version=2,operation="publish",__RequestVerificationToken=token())
            assert "Complete these fields" in http("/admin/2",{**values,"field.opponent":""})
            http("/admin/2",values)
            assert "Test United" in http("/fixtures")
            assert "&lt;b&gt;Test&lt;/b&gt;" in http("/fixtures")
            assert "Family day" in http("/fixtures/visiting")
            assert "Family day" not in http("/")
            http("/admin?handler=Create",dict(parent=2,title="Test page",slug="child",type="standard",
                                               __RequestVerificationToken=token()))
            assert "/fixtures/child" in http("/admin")
            http("/fixtures/child",status=404)
            http("/admin/2",dict(version=3,operation="save"),400)
        print("Oakhaven smoke checks passed")
    except Exception:
        print((root/"server.log").read_text(errors="replace")[-3500:])
        raise

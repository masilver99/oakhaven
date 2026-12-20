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
    assert manifest["Version"] == 1 and [t["Key"] for t in manifest["Types"]] == ["standard", "fixture", "notice", "navigation", "faq", "roster"]
    baseline = root / "previous.json"
    def check_manifest(*args):
        return subprocess.run(["dotnet", "Oakhaven.Web.dll", "--check-manifest", *args], cwd=root/"out",
                              env=env, timeout=10, capture_output=True, text=True)
    baseline.write_text(json.dumps(manifest), encoding="utf-8")
    assert check_manifest(baseline).returncode == 0
    manifest["Layout"]["Sections"][0]["Version"] += 1
    mismatch = manifest["Layout"]["Sections"][0]["Key"]
    baseline.write_text(json.dumps(manifest), encoding="utf-8")
    incompatible = check_manifest(baseline)
    assert incompatible.returncode == 1 and mismatch in incompatible.stderr
    baseline.write_text("{", encoding="utf-8")
    assert check_manifest(baseline).returncode == 2
    assert check_manifest().returncode == 2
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
            values.update({"field.price":"12.50", "field.remaining":"0", "field.ticketStatus":"available",
                           "field.linkUrl":"https://example.org/tickets", "field.newTab":"false"})
            for key, value, error in [("price","12.501","decimal places"), ("remaining","-1","at least"),
                                      ("newTab","off","listed option"), ("ticketStatus","On sale","listed option"),
                                      ("date","2027-02-29","valid date"), ("linkUrl","javascript:alert(1)","HTTP")]:
                bad = {**values, "field."+key:value}
                http("/admin/2",dict(bad,operation="preview"),422)
                assert error in http("/admin/2",dict(bad,operation="save"))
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
            live = http("/fixtures")
            assert "Test United" in live and "$12.50" in live and "0 remaining" in live
            assert 'href="https://example.org/tickets"' in live and 'target="_blank"' not in live
            assert "&lt;b&gt;Test&lt;/b&gt;" in http("/fixtures")
            assert "Family day" in http("/fixtures/visiting")
            assert "Family day" not in http("/")
            http("/admin?handler=Create",dict(parent=2,title="Test page",slug="child",type="standard",
                                               __RequestVerificationToken=token()))
            assert "/fixtures/child" in http("/admin")
            http("/fixtures/child",status=404)
            http("/admin/2",dict(version=3,operation="save"),400)
            notice = http("/admin?handler=Create", dict(parent=1, title="Match alert", type="notice",
                                                      __RequestVerificationToken=token()))
            assert "No public URL" in notice and "Publish content" in notice
            assert "<iframe" not in notice and "field.description" not in notice
            target = re.search('id="editor" action="([^"]+)"', notice)[1]
            form = {"__RequestVerificationToken":token(),"version":1,"itemName":"Match alert",
                    "field.message":"Kickoff delayed"}
            http(target, dict(form,operation="preview"),400)
            assert "Complete these fields" in http(target, {**form,"operation":"publish","field.message":""})
            assert "Content published." in http(target, dict(form,operation="publish"))
            assert "Match alert" not in http("/")
            http("/match-alert",status=404)
            http(target, dict(form, version=2, operation="save", **{"field.message":"Private update"}))
            shared = dict(Id="12345678-0000-4000-8000-000000000001", Type="notice", Version=1,
                          Values={}, SourceId=int(target.split("/")[-1]))
            quote = dict(Id="12345678-0000-4000-8000-000000000002", Type="quote", Version=1,
                         Values={"quote":"<b>Supporters</b>", "credit":"Club"})
            panel = dict(Id="12345678-0000-4000-8000-000000000003", Type="panel", Version=1,
                         Position="beside", Label="Internal name", Widgets=[quote, shared])
            bad_widget = dict(quote, Type="text", Values={"body":"Body", "linkUrl":"javascript:alert(1)"})
            invalid = json.dumps([dict(panel, Widgets=[bad_widget])])
            assert "Related link" in http("/admin/2",dict(values,version=3,operation="publish",sections=invalid))
            http("/admin/2",dict(values,version=3,operation="preview",sections=invalid),422)
            navigation = http("/admin?handler=Create", dict(parent=1, title="Club links", type="navigation",
                                                           __RequestVerificationToken=token()))
            nav = re.search('id="editor" action="([^"]+)"', navigation)[1]
            nav_id = nav.split("/")[-1]
            row = dict(Id="99999999-1111-4000-8000-000000000001", Values={"label":"Away fans", "destination":"page:3"})
            nav_form = {"version":1, "itemName":"Club links", "__RequestVerificationToken":token(), "operation":"publish"}
            for destination in ["page:"+nav_id, "page:5", "javascript:alert(1)"]:
                broken = dict(row, Values={"label":"Broken", "destination":destination})
                assert "Row 1" in http(nav, {**nav_form, "field.links":json.dumps([broken])})
            for invalid_id in [nav_id, target.split("/")[-1]]:
                http("/admin/2", {**values, "version":3, "operation":"preview", "field.navigation":invalid_id},422)
                assert "published target" in http("/admin/2", {**values, "version":3, "field.navigation":invalid_id})
            assert "Content published." in http(nav, {**nav_form, "field.links":json.dumps([row])})
            private = dict(row, Values={"label":"Draft link", "destination":"page:1"})
            http(nav, {**nav_form, "operation":"save", "version":2, "field.links":json.dumps([private])})
            values["field.navigation"] = nav_id
            values.update(version=3, sections=json.dumps([panel]))
            preview = http("/admin/2", dict(values,operation="preview"))
            assert "Private update" not in preview and "Kickoff delayed" in preview
            assert preview.index("&lt;b&gt;Supporters&lt;/b&gt;") < preview.index("Kickoff delayed")
            assert "Internal name" not in preview
            http("/admin/2", dict(values, operation="preview", sections=json.dumps([dict(panel,Type="cards")])),400)
            http("/admin/2", dict(values, operation="save"))
            assert "Kickoff delayed" not in http("/fixtures")
            http("/admin/2", dict(values, version=4, operation="publish"))
        with host():
            assert 'href="/fixtures/visiting">Away fans</a>' in http("/fixtures")
            assert "Draft link" not in http("/fixtures")
            assert "Private update" in http(target)
            assert "Match alert" not in http("/fixtures")
            assert "Kickoff delayed" in http("/fixtures") and "Private update" not in http("/fixtures")
            assert "Kickoff delayed" not in http("/fixtures/visiting")
            values.update(version=5, sections=json.dumps([dict(panel, Descendants=True)]),
                          __RequestVerificationToken=token())
            values["field.opponent"] = "Unpublished United"
            assert json.loads(http("/admin/2", dict(values,operation="impact"))) == ["/fixtures/visiting"]
            http("/admin/2", dict(values,operation="layout"))
            assert "Unpublished United" in http("/admin/2") and "Test United" in http("/fixtures")
            assert "Kickoff delayed" in http("/fixtures/visiting")
            http("/admin/2", dict(values,operation="layout"),409)
            hide = dict(panel, Override=True, Hidden=True, Widgets=[], Descendants=False)
            child = {"field.title":"Visiting supporters", "version":1, "operation":"publish",
                     "sections":json.dumps([hide]), "bannerMode":"inherit", "__RequestVerificationToken":token()}
            http("/admin/3", child)
            assert "Kickoff delayed" not in http("/fixtures/visiting")
            http("/admin/3", dict(child,version=2,sections="[]"))
            assert "Kickoff delayed" in http("/fixtures/visiting")
            database = "/admin/database/players"
            assert "Add record" in http(database)
            player = {"__RequestVerificationToken":token(), "operation":"save", "version":0,
                      "id":"00000000-0000-0000-0000-000000000000", "name":"Maya Ortiz", "slug":"maya",
                      "field.position":"Forward", "field.bio":"<b>Academy</b>"}
            draft = http(database, player)
            player["id"] = re.search('name="id" value="([^"]+)"', draft)[1]
            assert "Maya Ortiz" in http(database+"?q=Maya")
            assert "Maya Ortiz" not in http("/players")
            http("/players/maya",status=404)
            assert "Maya Ortiz" in http(database+"?handler=Preview&directory=4&id="+player["id"])
            player.update(operation="publish", version=1)
            assert "Position" in http(database, {**player, "field.position":""})
            http(database, player)
            http(database, player,409)
            assert 'href="/players/maya"' in http("/players")
            assert "Maya Ortiz" in http("/admin/4", {"operation":"preview", "field.title":"Directory",
                "version":1, "bannerMode":"inherit", "sample":player["id"], "__RequestVerificationToken":token()})
            assert "&lt;b&gt;Academy&lt;/b&gt;" in http("/players/maya")
            player.update(slug="maya-ortiz", version=2, operation="save", name="Private rename")
            http(database, player)
            assert "Maya Ortiz" in http("/players/maya")
            http("/players/maya-ortiz",status=404)
            http(database, dict(player, operation="publish", version=3))
            with client.open(url+"/players/maya", timeout=5) as moved:
                assert moved.url == url+"/players/maya-ortiz"
            assert "Private rename" in http("/players/maya-ortiz")
            faq = http("/admin?handler=Create", dict(parent=1, title="Tickets FAQ", type="faq",
                                                    __RequestVerificationToken=token()))
            faq_path = re.search('id="editor" action="([^"]+)"', faq)[1]
            question = dict(row, Values={"question":"Where?", "answer":"<b>Box office</b>"})
            http(faq_path, {"version":1, "operation":"publish", "itemName":"Tickets FAQ",
                            "field.questions":json.dumps([question]), "__RequestVerificationToken":token()})
            widget = dict(shared, Type="faq", SourceId=int(faq_path.split("/")[-1]))
            html = http("/admin/2", dict(values,operation="preview",sections=json.dumps([dict(panel,Widgets=[widget])])))
            assert "<summary>Where?</summary>" in html and "&lt;b&gt;Box office&lt;/b&gt;" in html
            settings = "/admin/settings/club.identity"
            assert "Club identity" in http("/admin/settings")
            changes = {"version":0, "operation":"save", "override.name":"on", "field.name":"Harbor <FC>"}
            http(settings, changes, 400)
            changes["__RequestVerificationToken"] = token()
            assert "80 characters" in http(settings, {**changes, "field.name":"x"*81})
            assert "Settings saved" in http(settings, changes)
            assert "Harbor &lt;FC&gt;" in http("/fixtures")
            http(settings, changes, 409)
        with host():
            assert "Private rename" in http("/players/maya")
            assert "Harbor &lt;FC&gt;" in http("/")
            http(settings, dict(changes, version=1, operation="reset", __RequestVerificationToken=token()))
            assert "Portside FC" in http("/") and "Harbor &lt;FC&gt;" in http(settings+"?revision=1")
        print("Oakhaven smoke checks passed")
    except Exception:
        print((root/"server.log").read_text(errors="replace")[-3500:])
        raise

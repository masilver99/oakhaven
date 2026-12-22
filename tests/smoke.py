"""Exercise a published build in an isolated workspace. Python 3.10+, no packages."""
from contextlib import contextmanager
import base64, hmac, secrets
from http.cookiejar import CookieJar
import json, os, re, socket, struct, subprocess, tempfile, time, zlib
from pathlib import Path
from urllib.request import build_opener, HTTPCookieProcessor, Request
from urllib.parse import urlencode
from urllib.error import HTTPError, URLError

project = Path(__file__).resolve().parents[1]
client = build_opener(HTTPCookieProcessor(CookieJar()))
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
        return exc.read().decode(errors="replace")

def blocks(*items):
    """The page body as the Blocks tab posts it: Text blocks of (heading, rich text body)."""
    return json.dumps([dict(Id=f"12345678-0000-4000-8000-0000000001{index:02d}", Type="text", Version=1,
                            Values={"heading":heading, "body":body}) for index, (heading, body) in enumerate(items)])

def login_token(path):
    return re.search('name="__RequestVerificationToken"[^>]*value="([^"]+)"', http(path))[1]

backups = {}
verify_path = "/admin/login?handler=Verify"

def challenge(page, code):
    return dict(ticket=re.search('name="ticket" value="([^"]+)"', page)[1], code=code,
                __RequestVerificationToken=re.search('name="__RequestVerificationToken"[^>]*value="([^"]+)"', page)[1])

def enroll(page, address):
    key = re.search('id="setup">([A-Z2-7]+)<', page)[1]
    counter = (int(time.time()) // 30).to_bytes(8, "big")
    digest = hmac.digest(base64.b32decode(key), counter, "sha1")
    offset = digest[-1] & 15
    code = (int.from_bytes(digest[offset:offset+4], "big") & 0x7fffffff) % 1000000
    payload = challenge(page, f"{code:06d}")
    http(verify_path, dict(payload, code="invalid"), 401)
    result = http(verify_path, payload)
    backups[address] = re.findall('<li><code>([A-F0-9]{24})</code>', result)
    assert len(set(backups[address])) == 10
    http(verify_path, payload, 401)
    return http("/admin")

def login(path, password, status=200, address=None):
    address = address or email
    page = http(path, dict(email=address, password=password, __RequestVerificationToken=login_token(path)), status)
    if not path.startswith("/admin") or status != 200:
        return page
    assert "Staff sign in" in http("/admin")
    if address not in backups:
        return enroll(page, address)
    return http(verify_path, challenge(page, backups[address].pop()))

def account(command, password=""):
    subprocess.run(["dotnet", "Oakhaven.Web.dll", command, email], cwd=root/"out", env=env,
                   input=password+"\n", text=True, check=True, timeout=30, stdout=subprocess.DEVNULL)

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
    env = dict(os.environ,Oakhaven__OptionalStaffMfa="false",Oakhaven__Provider="Sqlite",Oakhaven__Smtp__Host="",TEMP=tmp,TMP=tmp,Oakhaven__Port=port,Oakhaven__Data=str(root/"data"))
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
    email = "same@example.test"
    staff, member = secrets.token_urlsafe(24), secrets.token_urlsafe(24)
    account("--create-staff", staff)
    account("--create-member", member)
    def staff_password(password, use_mfa=False):
        path = "/admin/login"
        return http(path, dict(email=email, password=password, useMfa=str(use_mfa).lower(),
                               __RequestVerificationToken=login_token(path)))

    try:
        env["Oakhaven__OptionalStaffMfa"] = "true"
        with host():
            assert "Sign in with MFA" in http("/admin/login")
            assert "Sign in with MFA" not in http("/members/login")
            login("/admin/login", member, 401)
            assert "Set up your authenticator" in staff_password(staff, True)
            assert "Database" in staff_password(staff)
            assert "Password-only test sign-in" in http("/admin/audit")
        del env["Oakhaven__OptionalStaffMfa"]
        with host():
            assert "Staff sign in" in http("/admin")
            assert "Sign in with MFA" not in http("/admin/login")
            assert "Set up your authenticator" in staff_password(staff)
            signup = "/members/register"
            new_email = "new@example.test"
            chosen = secrets.token_urlsafe(24)
            def request_link(address):
                return http(signup, dict(email=address, role="Staff", active="true",
                                         __RequestVerificationToken=login_token(signup)))
            http(signup, dict(email=new_email), 400)
            assert "valid email" in request_link("bad")
            assert "Check your email" in request_link(new_email)
            assert "Check your email" in request_link(new_email)
            assert "Check your email" in request_link(email)
            message, = (root/"data"/"mail").glob("*.txt")
            link = message.read_text(encoding="utf-8").splitlines()[2]
            assert link.startswith(url+"/members/verify?code=")
            verify = link[len(url):]
            code = verify.split("=",1)[1]
            assert "link unavailable" in http("/members/verify?code=invalid")
            assert "Choose a password" in http(verify)
            def sign_in_new(path, status):
                return http(path, dict(email=new_email,password=chosen,
                                       __RequestVerificationToken=login_token(path)), status)
            sign_in_new("/members/login",401)
        with host():
            payload = dict(code=code, password=chosen, confirm=chosen, role="Staff")
            http("/members/verify", payload, 400)
            payload.update(__RequestVerificationToken=login_token(verify))
            assert "Passwords must match" in http("/members/verify",dict(payload,confirm="wrong"))
            assert "Membership activated" in http("/members/verify",payload)
            assert "link unavailable" in http("/members/verify",payload)
            assert "link unavailable" in http(verify)
            assert "Member hub" in sign_in_new("/members/login",200)
            sign_in_new("/admin/login",401)
            assert "Staff sign in" in http("/admin")
            http("/members?handler=Logout", dict(__RequestVerificationToken=login_token("/members")))
            assert code not in (root/"server.log").read_text(errors="replace")
            for path in ["/admin", "/admin/2", "/admin/settings", "/admin/database", "/admin/database/players?handler=Preview"]:
                assert "Staff sign in" in http(path)
            assert "Member sign in" in http("/members")
            http("/admin/login", dict(email=email, password=staff), 400)
            login("/admin/login", member, 401)
            login("/members/login", staff, 401)
            assert "Member hub" in login("/members/login", member)
            assert "Staff sign in" in http("/admin")
            assert "Staff sign in" in http("/admin/settings")
            assert "Staff sign in" in http("/admin/2", {"operation":"preview", "version":1})
            assert "Staff sign in" in http("/admin/database/players", {"operation":"save"})
            assert "Staff sign in" in http("/admin/settings/club.identity", {"operation":"reset"})
            assert "Portside FC" in login("/admin/login?ReturnUrl=https%3A%2F%2Fexample.invalid", staff)
            assert "Member hub" in http("/members")
            http("/members?handler=Logout", dict(__RequestVerificationToken=login_token("/members")))
            assert "Member sign in" in http("/members")
            assert "Database" in http("/admin")
            assert "Member hub" in login("/members/login", member)
            http("/admin/logout", {}, 400)
            http("/admin/logout", dict(__RequestVerificationToken=token()))
            assert "Staff sign in" in http("/admin")
            assert "Member hub" in http("/members")
            account("--suspend-member")
            assert "Member sign in" in http("/members")
            login("/members/login", member, 401)
            assert "Database" in login("/admin/login", staff)
            assert "Bay City SC" in http("/fixtures")
            assert "Portside FC" in http("/admin")
            assert ".group" in http("/admin.css")
            assert "<svg" in http("/oak.svg") and "<svg" in http("/oakhaven.svg")
            assert "preview" in http("/admin.js")
            assert "header" in http("/site.css")
            # Every admin screen carries the search dialog, and search finds screens, pages and setting names.
            for screen in ["/admin", "/admin/media", "/admin/settings", "/admin/database", "/admin/trash", "/admin/redirects",
                           "/admin/members", "/admin/staff", "/admin/audit", "/admin/planner"]:
                assert http(screen).count('id="admin-search"') == 1, screen
            assert 'id="admin-search"' not in http("/admin/media?Pick=true")
            def found(query):
                return {g["kind"]: g["hits"] for g in json.loads(http("/admin/api/search?" + urlencode(dict(q=query))))}
            assert "/admin/audit" in [h["url"] for h in found("audit")["Go to"]]
            assert any(h["url"] == "/admin/settings/club.identity#setting-tagline" for h in found("footer tagline")["Settings"])
            assert any(h["detail"].startswith("/fixtures ") for h in found("/fixtures")["Pages and content"])
            assert found("Community football") == {}
            http("/admin/api/search?" + urlencode(dict(q="x"*101)), status=400)
            saved_client, client = client, build_opener()
            http("/admin/api/search?q=media", status=401)
            client = saved_client
            values = {"__RequestVerificationToken":token(),"version":1,"field.title":"Fixtures",
                      "field.opponent":"Test United","field.stadium":"Park","field.date":"2027-04-01",
                      "bannerMode":"custom","banner":"Family day",
                      "body":blocks(("First", '<p>&lt;b&gt;Test&lt;/b&gt; <a href="page:3">Away guide</a></p>'))}
            values.update({"field.price":"12.50", "field.remaining":"0", "field.ticketStatus":"available",
                           "field.linkUrl":"https://example.org/tickets", "field.newTab":"false"})
            for key, value, error in [("price","12.501","decimal places"), ("remaining","-1","at least"),
                                      ("newTab","off","listed option"), ("ticketStatus","On sale","listed option"),
                                      ("date","2027-02-29","valid date"), ("linkUrl","javascript:alert(1)","HTTP")]:
                bad = {**values, "field."+key:value}
                http("/admin/2",dict(bad,operation="preview"),422)
                assert error in http("/admin/2",dict(bad,operation="save"))
            for markup in ["<b>Test</b>", "<p onclick=\"x()\">Test</p>", '<p><a href="javascript:alert(1)">x</a></p>']:
                http("/admin/2", dict(values, operation="preview", body=blocks(("First", markup))), 422)
                assert "Blocks / 1 / Text" in http("/admin/2", dict(values, operation="save", body=blocks(("First", markup))))
            # Fixtures allow no FAQ block, so the request is malformed rather than incomplete.
            faq = dict(Id="12345678-0000-4000-8000-000000000199", Type="faq", Version=1, Values={})
            http("/admin/2", dict(values, operation="preview", body=json.dumps([faq])), 400)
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
            assert "&lt;b&gt;Test&lt;/b&gt;" in live and 'href="/fixtures/visiting">Away guide</a>' in live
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
            for destination in ["page:"+nav_id, "page:999", "javascript:alert(1)"]:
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
            team = "/admin/staff"
            def staff_post(handler, **fields):
                fields.setdefault("access", "site")
                return http(team+"?handler="+handler, dict(fields, __RequestVerificationToken=login_token(team)))
            def account_id(page, address):
                return re.search('aria-label="'+re.escape(address.upper())+'"[^>]*>\\s*<input type="hidden" name="id" value="([^"]+)"', page)[1]
            owner_id = account_id(http(team), email)
            assert "one active administrator" in staff_post("Change", id=owner_id, role="Editor", active="true")
            invitee = "writer@example.test"
            for invalid in [{}, {"branch":999999}, {"collection":"unknown"}]:
                http(team+"?handler=Invite", dict(invalid, email=invitee, role="Editor", access="selected",
                                                 __RequestVerificationToken=login_token(team)), 400)
            page = staff_post("Invite", email=invitee, role="Editor", access="selected", branch=2)
            assert "Pending invitations" in page
            letter, = [p.read_text() for p in (root/"data"/"mail").glob("*.txt") if invitee in p.read_text()]
            link = letter.splitlines()[2]
            assert link.startswith(url+"/admin/accept?code=")
            path = link[len(url):]
            owner_client = client
            client = build_opener(HTTPCookieProcessor(CookieJar()))
            password = secrets.token_urlsafe(24)
            assert "Invitation unavailable" in http(path+"x")
            acceptance = dict(code=path.split("=")[1], password=password, confirm=password, role="Administrator", access="site",
                              email=email, __RequestVerificationToken=login_token(path))
            assert "Staff sign in" in http("/admin/accept", acceptance)
            assert "Invitation unavailable" in http("/admin/accept", acceptance)
            def writer_login():
                return login("/admin/login", password, address=invitee)
            editor = writer_login()
            http("/admin/media?Trash=true", status=403)
            for operation in ("review", "trash", "restore"):
                http("/admin/media?handler=Batch", dict(operation=operation, __RequestVerificationToken=token()), 403)
            http("/admin/media?handler=Purge", dict(confirm="x", __RequestVerificationToken=token()), 403)
            http("/admin/audit", status=403)
            assert 'href="/admin/3"' in editor and 'href="/admin/1"' not in editor and '/admin/database' not in editor
            assert "/fixtures/visiting" in http("/admin/3")
            http("/admin/1", status=404)
            http(database, status=404)
            http(database, dict(player, __RequestVerificationToken=token()), 404)
            http(database+"?handler=Preview&directory=4&id="+player["id"], status=404)
            for action in ("preview","impact","save"):
                http("/admin/1", dict(operation=action, __RequestVerificationToken=token()), 404)
            http("/admin?handler=Create", dict(parent=1, title="Outside", slug="outside", type="standard",
                                                __RequestVerificationToken=token()), 404)
            assert "/fixtures/inside" in http("/admin?handler=Create", dict(parent=2, title="Inside",
                slug="inside", type="standard", __RequestVerificationToken=token()))
            assert 'value="publish"' not in editor and '/admin/staff' not in editor and 'value="save"' in editor
            http(team, status=403)
            http(team+"?handler=Change", dict(id=owner_id, role="Editor", active="true",
                                             __RequestVerificationToken=token()), 403)
            http(settings, status=403)
            http(settings, dict(changes, __RequestVerificationToken=token()), 403)
            for endpoint, action in [("/admin/2","publish"),("/admin/2","layout"),(database,"publish")]:
                http(endpoint, dict(operation=action, __RequestVerificationToken=token()), 403)
            writer_client, client = client, owner_client
            writer_id = account_id(http(team), invitee)
            staff_post("Change", id=writer_id, role="Publisher", active="true", access="selected", branch=2)
            client = writer_client
            assert "Staff sign in" in http("/admin")
            assert 'value="publish"' in writer_login()
            http(team, status=403)
            http(settings, status=403)
            http("/admin/1", dict(operation="publish", __RequestVerificationToken=token()), 404)
            http(database, dict(player, operation="publish", __RequestVerificationToken=token()), 404)
            client = owner_client
            staff_post("Change", id=writer_id, role="Publisher", active="true", access="selected", collection="players")
            client = writer_client
            assert "Staff sign in" in http("/admin")
            assert "Add record" in writer_login()
            http("/admin/2", status=404)
            assert "Private rename" in http(database+"?id="+player["id"])
            http(database+"?handler=Preview&directory=4&id="+player["id"], status=404)
            client = owner_client
            staff_post("Change", id=writer_id, role="Publisher", active="true", access="selected", collection="players", branch=4)
            client = writer_client
            assert "Manage records" in writer_login()
            assert "Private rename" in http(database+"?handler=Preview&directory=4&id="+player["id"])
            client = owner_client
            staff_post("Change", id=writer_id, role="Administrator", active="true")
        with host():
            history = http("/admin/audit")
            assert "Settings changed" in history and "Record published" in history and "Content created" in history
            recovery = "/admin/recovery"
            def request_reset(address):
                return http(recovery, dict(email=address, __RequestVerificationToken=login_token(recovery)))
            assert request_reset("missing@example.test").count("check your email") == 1
            assert "check your email" in request_reset(email)
            message, = [p.read_text() for p in (root/"data"/"mail").glob("*.txt") if "/admin/recovery?" in p.read_text()]
            reset = message.splitlines()[2][len(url):]
            new_staff = secrets.token_urlsafe(24)
            payload = dict(code=reset.split("=")[1], password=new_staff, confirm=new_staff,
                           __RequestVerificationToken=login_token(reset))
            assert "Staff sign in" in http(recovery+"?handler=Reset", payload)
            http(recovery+"?handler=Reset", payload, 400)
            assert "Staff sign in" in http("/admin")
            login("/admin/login", staff, 401)
            def prompt():
                return http("/admin/login", dict(email=email, password=new_staff,
                                                __RequestVerificationToken=login_token("/admin/login")))
            used = backups[email][-1]
            assert "Database" in login("/admin/login", new_staff)
            audit = http("/admin/audit")
            assert "Staff password reset" in audit and "Access changed" in audit and used not in audit
            http("/admin/logout", dict(__RequestVerificationToken=token()))
            page = prompt()
            http(verify_path, challenge(page, used), 401)
            replacement = http(verify_path, dict(challenge(page, backups[email].pop()), replace="true"))
            assert "Database" in enroll(replacement, email)
            http("/admin/logout", dict(__RequestVerificationToken=token()))
        with host():
            # Phase 3: inherited page access, member groups and the Team Planner app mount.
            owner_client = client
            def cli_member(address, password):
                subprocess.run(["dotnet", "Oakhaven.Web.dll", "--create-member", address], cwd=root/"out", env=env,
                               input=password+"\n", text=True, check=True, timeout=30, stdout=subprocess.DEVNULL)
            coach, rival = "coach@example.test", "rival@example.test"
            coach_pw, rival_pw = secrets.token_urlsafe(24), secrets.token_urlsafe(24)
            cli_member(coach, coach_pw)
            cli_member(rival, rival_pw)
            client = build_opener(HTTPCookieProcessor(CookieJar()))
            anonymous = client
            assert "Club room" not in http("/")
            with client.open(url+"/club-room/coaches", timeout=5) as resp:
                assert "/members/login?ReturnUrl=%2Fclub-room%2Fcoaches" in resp.url
            assert "Member sign in" in http("/club-room/missing-page")
            assert "Member sign in" in http("/members/planner")
            http("/members/planner/api/practices/"+"0"*8+"-0000-0000-0000-"+"0"*12, status=401)
            http("/admin/planner", status=200)  # staff sign-in form
            assert "Staff sign in" in http("/admin/members")
            def member_session(address, password):
                global client
                client = build_opener(HTTPCookieProcessor(CookieJar()))
                assert "Member hub" in http("/members/login", dict(email=address, password=password,
                    __RequestVerificationToken=login_token("/members/login")))
                return client
            coach_client = member_session(coach, coach_pw)
            assert "Members only" in http("/club-room") and 'href="/club-room"' in http("/")
            assert "Access denied" in http("/club-room/coaches", status=403)
            http("/members/planner", status=403)
            assert "Team Planner" not in http("/members")
            rival_client = member_session(rival, rival_pw)
            client = owner_client
            assert "Database" in login("/admin/login", new_staff)
            assert "Website audience" in http("/admin/5") and 'href="/admin/members"' in http("/admin")
            members = http("/admin/members?q=example.test")
            def member_id(page, address):
                return re.search('aria-label="'+re.escape(address.upper())+'"[\\s\\S]*?name="id" value="([^"]+)"', page)[1]
            coach_id, rival_id = member_id(members, coach), member_id(members, rival)
            def grant(identifier, *groups, expires=""):
                fields = dict(id=identifier, __RequestVerificationToken=login_token("/admin/members"))
                if groups: fields["group"] = groups[0]
                if expires: fields["expires.coaches"] = expires
                return http("/admin/members?handler=Groups", fields)
            http("/admin/members?handler=Groups", dict(id=coach_id, group="staff", __RequestVerificationToken=login_token("/admin/members")), 400)
            assert "future" in http("/admin/members?handler=Groups", dict(id=coach_id, group="coaches", **{"expires.coaches":"2001-01-01"},
                __RequestVerificationToken=login_token("/admin/members")), 422)
            assert "Groups saved" in grant(coach_id, "coaches", expires="2099-12-31")
            assert "Groups saved" in grant(rival_id, "coaches")
            planner = "/admin/planner"
            def planner_post(handler, **fields):
                return http(planner+"?handler="+handler, dict(fields, __RequestVerificationToken=login_token(planner)))
            planner_post("Create", name="Under 12s")
            planner_post("Create", name="Under 14s")
            assert "already exists" in http(planner+"?handler=Create", dict(name="Under 12s", __RequestVerificationToken=login_token(planner)), 422)
            page = http(planner)
            def team_id(name):
                return re.search('aria-label="'+name+'"[^>]*>[\\s\\S]*?name="team" value="([^"]+)"', page)[1]
            u12, u14 = team_id("Under 12s"), team_id("Under 14s")
            assert "Private rename" in page
            planner_post("Assign", team=u12, coach=coach_id, player=player["id"])
            planner_post("Assign", team=u14, coach=rival_id, player=player["id"])
            http(planner+"?handler=Assign", dict(team=u12, player=str(secrets.token_hex(16)), __RequestVerificationToken=login_token(planner)), 400)
            client = coach_client
            assert "Coaching notes" in http("/club-room/coaches")
            # Search shows only what the visitor can open; restricted titles and excerpts stay hidden.
            found = http("/search?q=session+plans")
            assert 'href="/club-room/coaches"' in found and "Session plans" in found and 'role="search"' in http("/")
            assert 'href="/club-room"' in http("/search?q=volunteer")
            client = anonymous
            hidden = http("/search?q=volunteer+rotas")
            assert "No results" in hidden and "Club room" not in hidden
            assert "Enter 2 to 100" in http("/search?q=x") and "Home" in http("/search?q=home")
            client = coach_client
            assert 'href="/members/planner"' in http("/members")
            home = http("/members/planner")
            assert "Under 12s" in home and "Under 14s" not in home
            import datetime
            soon = (datetime.date.today() + datetime.timedelta(days=30)).isoformat()
            def schedule(team, focus):
                return http("/members/planner?handler=Schedule", dict(team=team, date=soon, time="18:30", focus=focus,
                    __RequestVerificationToken=login_token("/members/planner")))
            http("/members/planner?handler=Schedule", dict(team=u14, date=soon, focus="Sneaky",
                __RequestVerificationToken=login_token("/members/planner")), 404)
            practice = schedule(u12, "Passing drills")
            assert "Passing drills" in practice and "Private rename" in practice
            practice_path = re.search(r'action="(/members/planner/practices/[0-9a-f-]+)\?handler=Mark"', practice)[1]
            practice_id = practice_path.rsplit("/", 1)[1]
            mark = dict(player=player["id"], state="in", __RequestVerificationToken=login_token(practice_path))
            http(practice_path+"?handler=Mark", dict(mark, state="maybe"), 400)
            http(practice_path+"?handler=Mark", dict(mark, player=str(secrets.token_hex(16))), 400)
            assert "1 in" in http(practice_path+"?handler=Mark", mark)
            assert json.loads(http("/members/planner/api/practices/"+practice_id))["players"][0]["state"] == "in"
            client = rival_client
            rival_practice = schedule(u14, "Rival session")
            rival_path = re.search(r'action="(/members/planner/practices/[0-9a-f-]+)\?handler=Mark"', rival_practice)[1]
            http(practice_path, status=404)
            http("/members/planner/api/practices/"+practice_id, status=404)
            http(practice_path+"?handler=Mark", dict(mark, __RequestVerificationToken=login_token("/members/planner")), 404)
            client = coach_client
            http(rival_path, status=404)
            client = owner_client
            assert "Passing drills" in http(planner) and "coach@example.test" not in http(planner).lower().split("attendance report")[1]
            grant(coach_id)
            client = coach_client
            assert "No results" in http("/search?q=session+plans")
            http("/members/planner", status=403)
            http("/club-room/coaches", status=403)
            assert "Members only" in http("/club-room") and "Team Planner" not in http("/members")
            client = owner_client
            grant(coach_id, "coaches")
            toggle = "/admin/settings/club.planner"
            assert "Team Planner enabled" in http(toggle)
            http(toggle, {"version":0, "operation":"save", "override.enabled":"on", "field.enabled":"false",
                          "__RequestVerificationToken":token()})
            client = coach_client
            http("/members/planner", status=404)
            http(practice_path, status=404)
            http("/members/planner/api/practices/"+practice_id, status=404)
            assert "Team Planner" not in http("/members")
            client = owner_client
            http(toggle, {"version":1, "operation":"reset", "__RequestVerificationToken":token()})
            client = coach_client
            assert "1 in" in http(practice_path)
            client = owner_client
            draft = {"version":1, "field.title":"Club room", "bannerMode":"inherit", "__RequestVerificationToken":token(),
                     "body":blocks(("Members only", "<p>Season notices and volunteer rotas for signed-in members.</p>"))}
            assert "at least one member group" in http("/admin/5", dict(draft, operation="publish", accessMode="groups"), 422)
            http("/admin/5", dict(draft, operation="publish", accessMode="groups", accessGroup="coaches"))
            assert "Page access published" in http("/admin/audit") and "Member groups changed" in http("/admin/audit")
            client = rival_client
            assert "Members only" in http("/club-room")
            client = owner_client
            members = http("/admin/members?q=rival")
            assert "Member suspended" in http("/admin/members?handler=Status", dict(id=rival_id, active="false",
                __RequestVerificationToken=login_token("/admin/members")))
            client = rival_client
            assert "Member sign in" in http("/members")
            client = owner_client
            http("/admin/5", dict(draft, version=2, operation="publish", accessMode="inherit", __RequestVerificationToken=token()))
            client = anonymous
            assert "Members only" in http("/club-room") and "Member sign in" in http("/club-room/coaches")
            # Member password recovery: own token purpose, single use, and it ends existing sessions.
            member_recovery = "/members/recovery"
            def member_reset(address):
                return http(member_recovery, dict(email=address, __RequestVerificationToken=login_token(member_recovery)))
            for address in ("missing@example.test", rival, coach):
                assert "check your email" in member_reset(address)
            letters = [p.read_text() for p in (root/"data"/"mail").glob("*.txt") if member_recovery+"?" in p.read_text()]
            assert len(letters) == 1
            reset_link = letters[0].splitlines()[2][len(url):]
            assert "Member password recovery" in http(reset_link) and "unavailable" in http(member_recovery+"?code=forged")
            coach_new = secrets.token_urlsafe(24)
            fields = dict(code=reset_link.split("=", 1)[1], password=coach_new, confirm=coach_new)
            http("/admin/recovery?handler=Reset", dict(fields, __RequestVerificationToken=login_token("/admin/recovery")), 400)
            assert "matching passwords" in http(member_recovery+"?handler=Reset",
                dict(fields, confirm="different", __RequestVerificationToken=login_token(reset_link)))
            assert "Password reset" in http(member_recovery+"?handler=Reset", dict(fields, __RequestVerificationToken=login_token(reset_link)))
            http(member_recovery+"?handler=Reset", dict(fields, __RequestVerificationToken=login_token(member_recovery)), 400)
            client = coach_client
            assert "Member sign in" in http("/members")
            member_session(coach, coach_new)
            client = owner_client
            assert "Member password reset" in http("/admin/audit")
            client = owner_client
            http("/admin/logout", dict(__RequestVerificationToken=token()))
        with host():
            # Phase 4: Trash and restore, the sitemap and robots.txt.
            assert "Database" in login("/admin/login", new_staff)
            assert "Sitemap: "+url+"/sitemap.xml" in http("/robots.txt")
            sitemap = http("/sitemap.xml")
            assert "<loc>"+url+"/fixtures/visiting</loc>" in sitemap and "<loc>"+url+"/</loc>" in sitemap
            # Club room was made public at the end of Phase 3; its coaches page still needs the Coaches group.
            assert "/club-room</loc>" in sitemap and "/club-room/coaches" not in sitemap
            assert "/admin" not in sitemap and "Club links" not in sitemap and "/search" not in sitemap
            def version_of(node):
                return re.search(rf'data-id="{node}"[^>]*data-version="(\d+)"', http(f"/admin/{node}"))[1]
            def trash(node, status=200):
                return http(f"/admin/{node}?handler=Trash", dict(version=version_of(node), __RequestVerificationToken=token()), status)
            assert 'formaction="/admin/3?handler=Trash"' in http("/admin/3") and 'formaction="/admin/1?handler=Trash"' not in http("/admin/1")
            assert "Club links" in trash(3, 422)
            http("/admin/3?handler=Trash", dict(version="1", __RequestVerificationToken=token()), 409)
            created = http("/admin?handler=Create", dict(parent=1, title="Old news", slug="old-news", type="standard",
                                                        __RequestVerificationToken=token()))
            old_id = re.search('id="editor" action="/admin/([0-9]+)"', created)[1]
            http(f"/admin/{old_id}", {"version":1, "field.title":"Old news", "bannerMode":"inherit",
                                      "body":blocks(("Archive", "<p>Season review archive.</p>")),
                                      "operation":"publish", "__RequestVerificationToken":token()})
            assert "Season review" in http("/old-news") and "/old-news</loc>" in http("/sitemap.xml")
            assert 'href="/old-news"' in http("/search?q=season+review")
            assert "Moved to Trash" in trash(old_id)
            http("/old-news", status=404)
            http(f"/admin/{old_id}", status=404)
            assert "/old-news" not in http("/sitemap.xml") and "No results" in http("/search?q=season+review")
            assert "Old news" in http("/admin/trash") and "Old news" not in http("/admin")
            again = http("/admin?handler=Create", dict(parent=1, title="Old news", slug="old-news", type="standard",
                                                      __RequestVerificationToken=token()))
            assert "already in use" in again
            restored = http("/admin/trash?handler=Restore", dict(id=old_id, __RequestVerificationToken=token()))
            assert "Restored from Trash" in restored and "Season review" in http("/old-news")
            assert "Trash is empty" in http("/admin/trash")
            # Moves rewrite the branch and leave a permanent redirect; audience changes need confirmation.
            def move(node, parent, segment, status=200, **extra):
                return http(f"/admin/{node}?handler=Move", dict(version=version_of(node), moveParent=parent,
                            moveSegment=segment, __RequestVerificationToken=token(), **extra), status)
            assert 'name="moveParent"' in http(f"/admin/{old_id}") and 'name="moveParent"' not in http("/admin/1")
            assert "old address now redirects" in move(old_id, 2, "archive")
            with client.open(url+"/old-news?ref=1", timeout=5) as resp:
                assert resp.url == url+"/fixtures/archive?ref=1" and "Season review" in resp.read().decode()
            sitemap = http("/sitemap.xml")
            assert "/fixtures/archive</loc>" in sitemap and "/old-news" not in sitemap
            assert "already in use" in move(old_id, 1, "fixtures", 422)
            assert "inside itself" in move(2, old_id, "fixtures", 422)
            assert "reserved" in move(old_id, 1, "search", 422)
            review = move(old_id, 6, "archive", 422)
            assert "Confirm audience change" in review and "Members in Coaches" in review
            assert "old address now redirects" in move(old_id, 6, "archive", confirmAudience="true")
            assert "Member sign in" in http("/old-news") and "Member sign in" in http("/fixtures/archive")
            assert "/archive" not in http("/sitemap.xml")
            # Media: sniffed uploads, private drafts, audience-checked delivery and in-use protection.
            def upload(name, payload, alt="", handler="Upload"):
                boundary = "oakhaven" + secrets.token_hex(8)
                body = b"".join(f'--{boundary}\r\nContent-Disposition: form-data; name="{key}"\r\n\r\n{value}\r\n'.encode()
                                for key, value in (("__RequestVerificationToken", token()), ("alt", alt)))
                body += (f'--{boundary}\r\nContent-Disposition: form-data; name="file"; filename="{name}"\r\n'
                         'Content-Type: image/png\r\n\r\n').encode() + payload + f"\r\n--{boundary}--\r\n".encode()
                request = Request(url+"/admin/media?handler="+handler, body,
                                  {"Content-Type": "multipart/form-data; boundary="+boundary})
                try:
                    with client.open(request, timeout=10) as resp:
                        return resp.status, resp.read().decode()
                except HTTPError as exc:
                    return exc.code, exc.read().decode()
            def fetch(path):
                try:
                    with client.open(url+path, timeout=5) as resp:
                        return resp.status, resp.headers, resp.read(), resp.url
                except HTTPError as exc:
                    return exc.code, exc.headers, exc.read(), path
            def chunk(kind, data):
                return struct.pack(">I", len(data)) + kind + data + struct.pack(">I", zlib.crc32(kind + data))
            def png_header(width, height):
                return b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", width, height, 8, 2, 0, 0, 0))
            def make_png(width, height):
                row = b"\x00" + bytes([200, 40, 40]) * (width // 2) + bytes([40, 40, 200]) * (width - width // 2)
                return png_header(width, height) + chunk(b"IDAT", zlib.compress(row * height)) + chunk(b"IEND", b"")
            # Minimal TIFF EXIF with camera IFD, original capture time and explicit offset.
            def exif_tag(tag, kind, count, value):
                return struct.pack("<HHII", tag, kind, count, value)
            metadata = (b"II" + struct.pack("<HIH", 42, 8, 3) + exif_tag(271, 2, 6, 50)
                        + exif_tag(272, 2, 7, 56) + exif_tag(34665, 4, 1, 64) + bytes(4)
                        + b"Canon\0EOS R6\0\0" + struct.pack("<H", 2) + exif_tag(36867, 2, 20, 94)
                        + exif_tag(36881, 2, 7, 114) + bytes(4) + b"2026:11:02 12:55:22\0-05:00\0")
            png = make_png(700, 350)
            png = png[:33] + chunk(b"eXIf", metadata) + png[33:]
            status, page = upload("evil.png", b"<svg onload=alert(1)><script>alert(1)</script></svg>")
            assert status == 422 and "Upload a JPEG" in page
            status, page = upload("broken.png", b"\x89PNG\r\n\x1a\n" + b"\x00" * 200)
            assert status == 422 and "cannot be read" in page
            status, page = upload("huge.png", png_header(9000, 9000) + make_png(1, 1)[33:])
            assert status == 422 and "50 megapixels" in page
            status, page = upload("Squad Photo.PNG", png, alt="The squad")
            assert status == 200 and "Uploaded as a draft" in page and "squad-photo.png" in page
            assert "EOS R6" in page and "2026-11-02 12:55:22 -05:00" in page
            asset = re.search(r'name="id" value="([0-9a-f-]{36})"', page)[1]
            media_path = f"/media/{asset}/squad-photo.png"
            assert fetch(media_path)[0] == 404 and fetch(media_path+"?w=320")[0] == 404
            status, headers, content, _ = fetch(f"/admin/media/{asset}/file")
            assert status == 200 and content == png and headers["X-Content-Type-Options"] == "nosniff"
            assert "700 × 350 px" in page and f"/admin/media/{asset}/file?w=320" in page
            status, headers, content, _ = fetch(f"/admin/media/{asset}/file?w=320")
            assert status == 200 and headers["Content-Type"] == "image/webp" and content[:4] == b"RIFF"
            created = http("/admin?handler=Create", dict(parent=1, title="Gallery", slug="gallery", type="standard",
                                                        __RequestVerificationToken=token()))
            gallery = re.search('id="editor" action="(/admin/[0-9]+)"', created)[1]
            assert "Choose image" in created and "squad-photo.png (draft)" in http("/admin/media?Pick=true")
            gallery_form = {"version":1, "field.title":"Gallery", "bannerMode":"inherit", "field.image":asset,
                            "operation":"publish", "__RequestVerificationToken":token()}
            assert "Publish this media file first." in http(gallery, gallery_form)
            def media_update(version, **fields):
                return http("/admin/media?handler=Update", dict(id=asset, version=version, alt="The squad",
                            __RequestVerificationToken=token(), **fields))
            folder_page = http("/admin/media?handler=Folder", dict(folderName="Team photos",
                               __RequestVerificationToken=token()))
            folder = re.search(r'name="folderId" value="([0-9a-f-]{36})"', folder_page)[1]
            assert "Media saved" in media_update(1, published="true", accessMode="everyone",
                                                 destination=folder, assetTags="Lineup, Team, lineup",
                                                 title="Summer camp", description="Final training session")
            picker = http("/admin/media?Pick=true&Filter.TagMode=All&Filter.Tags=lineup,team&Filter.Folder=" + folder)
            assert "squad-photo.png" in picker and "Lineup, Team" in picker
            assert "squad-photo.png" not in http("/admin/media?Pick=true&Filter.TagMode=Untagged")
            assert "Only empty folders" in http("/admin/media?handler=DeleteFolder", dict(
                folderId=folder, version=1, __RequestVerificationToken=token()), 422)
            for term in ("summer", "TRAINING", "Squad Photo.PNG", "lineup"):
                found = http("/admin/media?" + urlencode({"Filter.Search":term, "Filter.Shape":"Landscape",
                                                          "Filter.MinWidth":700, "ViewMode":"Grid"}))
                assert "squad-photo.png" in found and "Summer camp" in found and "Final training session" in found
            assert "No files match" in http("/admin/media?Filter.MinWidth=701")
            assert "Page published" in http(gallery, gallery_form)
            assert f'value="{asset}" selected' in http(gallery)
            staff_client, client = client, anonymous
            gallery_page = http("/gallery")
            assert f'src="{media_path}?w=640"' in gallery_page and 'alt="The squad"' in gallery_page
            assert f'srcset="{media_path}?w=320 320w, {media_path}?w=640 640w, {media_path} 700w"' in gallery_page
            assert 'width="700"' in gallery_page and 'height="350"' in gallery_page
            assert 'class="oak-crop crop-header"' in gallery_page and 'href="/media/crops.css?v=' in gallery_page
            status, headers, content, _ = fetch(media_path)
            assert status == 200 and content == png and headers["Content-Type"] == "image/png"
            status, headers, content, _ = fetch(media_path+"?w=640")
            assert status == 200 and headers["Content-Type"] == "image/webp" and content[:4] == b"RIFF"
            assert "sandbox" in headers["Content-Security-Policy"]
            assert headers["Content-Location"] == media_path+"?w=640"
            # Any size is answered with the nearest copy up, or the original beyond the largest copy, without a redirect.
            status, headers, content, final = fetch(media_path+"?w=500")
            assert status == 200 and final.endswith("?w=500") and headers["Content-Location"] == media_path+"?w=640"
            status, headers, _, _ = fetch(media_path+"?h=100")
            assert status == 200 and headers["Content-Location"] == media_path+"?w=320"
            status, headers, content, _ = fetch(media_path+"?w=1280")
            assert status == 200 and content == png and headers["Content-Location"] == media_path
            assert headers["X-Content-Type-Options"] == "nosniff" and "sandbox" in headers["Content-Security-Policy"]
            assert fetch(f"/admin/media/{asset}/file")[3].startswith(url+"/admin/login")
            client = staff_client
            assert "Still used by Gallery" in http("/admin/media?handler=Update", dict(id=asset, version=2, alt="",
                __RequestVerificationToken=token()), 422)
            assert "Still used by Gallery" in http("/admin/media?handler=Delete", dict(id=asset, version=2,
                __RequestVerificationToken=token()), 422)
            assert "Media saved" in media_update(2, published="true", accessMode="groups", accessGroup="coaches")
            client = anonymous
            assert media_path not in http("/gallery")
            assert "/members/login" in fetch(media_path)[3] and "/members/login" in fetch(media_path+"?w=640")[3]
            client = staff_client
            def batch(key, version, operation, **changes):
                return json.loads(http("/admin/media?handler=Batch", dict(id=key, version=version, operation=operation,
                                  __RequestVerificationToken=token(), **changes)))
            assert not batch(asset, 3, "review")["saved"]
            assert not batch(asset, 3, "trash")["saved"]
            status, spare_page = upload("spare.png", png, alt="Original")
            spare = re.search(r'name="id" value="([0-9a-f-]{36})"', spare_page)[1]
            assert batch(spare, 1, "edit", titleMode="set", title="Spare image", addTags="Team",
                         destination=folder, published="true")["saved"]
            assert not batch(spare, 1, "trash")["saved"]
            assert fetch(f"/media/{spare}/spare.png")[0] == 404
            assert batch(spare, 2, "review")["saved"]
            assert batch(spare, 2, "trash")["saved"]
            assert fetch(f"/admin/media/{spare}/file")[0] == 404
            assert fetch(f"/admin/media/{spare}/file?trash=true")[2] == png
            assert "spare.png" not in http("/admin/media?Pick=true")
            assert "Spare image" in http("/admin/media?Trash=true")
            assert batch(spare, 3, "restore")["saved"]
            assert "Original" in http(f"/admin/media?selected={spare}")
            # Omitted fields keep their values; Clear, Remove tags and an explicit Unfiled destination change them.
            assert batch(spare, 4, "edit", titleMode="clear", altMode="set", alt="Per file", removeTags="TEAM",
                         destination="")["saved"]
            inspected = http(f"/admin/media?selected={spare}")
            assert "Per file" in inspected and 'value="Spare image"' not in inspected
            assert "spare.png" not in http("/admin/media?Filter.Tags=Team")
            assert "spare.png" not in http("/admin/media?Filter.Folder=" + folder)
            assert not batch(spare, 5, "edit", titleMode="set", title="  ")["saved"]
            assert batch(spare, 5, "trash")["saved"]
            assert "no longer available" in batch(spare, 6, "edit", altMode="set", alt="x")["message"]
            # Restore works without script, from the inspector's plain form, which must carry its antiforgery token.
            restore_form = re.search(r'handler=Restore"[^>]*>(.*?)</form>', http(f"/admin/media?Trash=true&selected={spare}"), re.S)[1]
            assert "__RequestVerificationToken" in restore_form
            restore = dict(id=spare, version=6, __RequestVerificationToken=token())
            assert "Restored as draft" in http("/admin/media?Trash=true&handler=Restore", restore)
            http("/admin/media?Trash=true&handler=Restore", restore, 422)
            assert batch(spare, 7, "trash")["saved"]
            purge = dict(id=spare, version=7, confirm="spare.png", __RequestVerificationToken=token())
            assert "File changed" in http("/admin/media?Trash=true&handler=Purge", purge, 422)
            purge["version"] = 8
            purge["confirm"] = "wrong"
            http("/admin/media?Trash=true&handler=Purge", purge, 422)
            purge["confirm"] = "spare.png"
            http("/admin/media?Trash=true&handler=Purge", purge)
            assert "Storage cleanup finished for 0 files" in http("/admin/media?Trash=true&handler=RetryCleanup",
                                                                  dict(__RequestVerificationToken=token()))
            # The multi-file queue answers in JSON for each file.
            status, queued = upload("queued.png", png, handler="Queue")
            assert status == 200 and json.loads(queued)["saved"], queued
            status, refused = upload("queued.svg", b"<svg/>", handler="Queue")
            assert status == 200 and not json.loads(refused)["saved"] and "Upload a JPEG" in json.loads(refused)["message"]
            assert fetch(f"/admin/media/{spare}/file?trash=true")[0] == 404
            assert not (root/"data"/"media"/spare.replace("-", "")).exists()
            # WebP: a published, restricted PNG with transparency becomes a separate private draft.
            def rgba_png(width, height):
                row = b"\x00" + bytes([30, 140, 70, 255]) * (width // 2) + bytes([30, 140, 70, 0]) * (width - width // 2)
                return (b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", width, height, 8, 6, 0, 0, 0))
                        + chunk(b"IDAT", zlib.compress(row * height)) + chunk(b"IEND", b""))
            crest_png = rgba_png(64, 32)
            status, crest_page = upload("crest.png", crest_png, alt="Club crest")
            crest = re.search(r'name="id" value="([0-9a-f-]{36})"', crest_page)[1]
            source_page = http("/admin/media?handler=Update", dict(id=crest, version=1, alt="Club crest", published="true",
                accessMode="groups", accessGroup="coaches", __RequestVerificationToken=token()))
            audience = re.search(r"<p>Published · ([^<]+)</p>", source_page)[1]
            assert "Convert to WebP" in source_page and 'value="lossless" checked="checked"' in source_page
            assert "__RequestVerificationToken" in re.search(r'id="convert-form">(.*?)</form>', source_page, re.S)[1]
            compared = json.loads(http("/admin/media?handler=WebPCompare", dict(id=crest, version=2, mode="lossless",
                                       __RequestVerificationToken=token())))
            assert compared["ok"] and compared["settings"].startswith("libwebp 1.6.0 · Lossless"), compared
            status, headers, preview, _ = fetch("/admin/media?handler=WebPPreview&token=" + compared["token"])
            assert status == 200 and preview[:4] == b"RIFF" and len(preview) == compared["bytes"]
            assert fetch("/admin/media?handler=WebPPreview&token=" + "0" * 32)[0] == 404
            assert not json.loads(http("/admin/media?handler=WebPCompare", dict(id=crest, version=1, mode="photo",
                                       __RequestVerificationToken=token())))["ok"]
            convert = dict(id=crest, version=2, mode="auto", token=compared["token"], __RequestVerificationToken=token())
            draft_page = http("/admin/media?handler=Convert", convert)
            assert "WebP draft created" in draft_page and "The original is unchanged" in draft_page and "Converted from" in draft_page
            webp = re.search(r'name="id" value="([0-9a-f-]{36})"', draft_page)[1]
            assert webp != crest and "crest.webp" in draft_page
            assert re.search(r"<p>Draft · ([^<]+)</p>", draft_page)[1] == audience
            assert "Already converted" in http("/admin/media?handler=Convert", convert)
            assert "Already WebP" in http("/admin/media?handler=Convert", dict(id=webp, version=1, mode="auto",
                __RequestVerificationToken=token()), 422)
            webp_bytes = fetch(f"/admin/media/{webp}/file")[2]
            # A lossless (VP8L) stream whose header marks alpha as used.
            assert webp_bytes[12:16] == b"VP8L" and (int.from_bytes(webp_bytes[21:25], "little") >> 28) & 1
            # The draft is an original in private storage, not a cached copy.
            for cached in (root/"data"/"renditions").glob("*"): cached.unlink()
            assert fetch(f"/admin/media/{webp}/file")[2] == webp_bytes
            assert fetch(f"/admin/media/{asset}/file?w=320")[0] == 200
            staff_client, client = client, anonymous
            assert fetch(f"/media/{webp}/crest.webp")[0] == 404
            client = staff_client
            published_webp = http("/admin/media?handler=Update", dict(id=webp, version=1, alt="Club crest", published="true",
                accessMode="groups", accessGroup="coaches", __RequestVerificationToken=token()))
            assert "Media saved" in published_webp
            client = anonymous
            assert "/members/login" in fetch(f"/media/{webp}/crest.webp")[3]
            client = staff_client
            assert "crest.png" in http(f"/admin/media?selected={crest}") and f"/media/{crest}/crest.png" in http(f"/admin/media?selected={crest}")
            assert "crest.webp" in http("/admin/media?Filter.Converted=true")
            # Cached copies: status reads the disk without rendering; clearing one size keeps the rest and the original.
            status, pitch_page = upload("pitch.png", make_png(1500, 750), alt="The pitch")
            pitch = re.search(r'name="id" value="([0-9a-f-]{36})"', pitch_page)[1]
            renditions = root/"data"/"renditions"
            def copies_of(item):
                return sorted(path.name.split("-")[1] for path in renditions.glob(item.replace("-", "") + "-*.webp"))
            pitch_page = http(f"/admin/media?selected={pitch}")
            assert "Cached copies · 0 of 3 cached" in pitch_page and pitch_page.count("On demand") == 3
            assert "No 2048 px copy: the original is 1500 px wide" in pitch_page and copies_of(pitch) == []
            for width in (320, 640):
                assert fetch(f"/admin/media/{pitch}/file?w={width}")[0] == 200
            pitch_page = http(f"/admin/media?selected={pitch}")
            assert copies_of(pitch) == ["320.webp", "640.webp"] and "Cached copies · 2 of 3 cached" in pitch_page
            clear_form = re.search(r'<form[^>]*handler=ClearCopy"[^>]*>(.*?)</form>', pitch_page, re.S)[1]
            assert "__RequestVerificationToken" in clear_form and 'name="width" value="320"' in clear_form
            assert "Clear all cached copies" in pitch_page
            http("/admin/media?handler=ClearCopy", dict(id=pitch, width=320), 400)
            cleared = http("/admin/media?handler=ClearCopy", dict(id=pitch, width=320, __RequestVerificationToken=token()))
            assert "Cleared the 320 px copy" in cleared and "Cached copies · 1 of 3 cached" in cleared
            assert copies_of(pitch) == ["640.webp"] and (root/"data"/"media"/pitch.replace("-", "")).exists()
            assert "has no 2048 px copy" in http("/admin/media?handler=ClearCopy", dict(id=pitch, width=2048,
                __RequestVerificationToken=token()), 422)
            status, headers, content, _ = fetch(f"/admin/media/{pitch}/file?w=320")
            assert status == 200 and content[:4] == b"RIFF" and copies_of(pitch) == ["320.webp", "640.webp"]
            assert fetch(f"/admin/media/{pitch}/file")[2] == make_png(1500, 750)
            cleared = http("/admin/media?handler=ClearCopies", dict(id=pitch, __RequestVerificationToken=token()))
            assert "Cleared 2 cached copies" in cleared and copies_of(pitch) == []
            assert "No copies were cached" in http("/admin/media?handler=ClearCopies", dict(id=pitch,
                __RequestVerificationToken=token()))
            assert "PDFs are always downloaded" not in cleared
            # A trashed file's copies cannot be managed from the library.
            assert "Moved to Media Trash" in http("/admin/media?handler=Delete", dict(id=pitch, version=1,
                __RequestVerificationToken=token()))
            http("/admin/media?handler=ClearCopies", dict(id=pitch, __RequestVerificationToken=token()), 404)
            http("/admin/media?handler=ClearCopy", dict(id=pitch, width=320, __RequestVerificationToken=token()), 404)
            # Focus point: crops are drawn by the browser, so moving the focus changes markup and never image bytes.
            status, headers, crops_css, _ = fetch("/media/crops.css")
            crops_css = crops_css.decode()
            assert status == 200 and headers["Content-Type"].startswith("text/css") and headers["X-Content-Type-Options"] == "nosniff"
            assert ".crop-card{aspect-ratio:1/1}" in crops_css and ".crop-header{aspect-ratio:3/1}" in crops_css
            assert ".oak-fx-37{--oak-fx:37%}" in crops_css and ".oak-fy-100{--oak-fy:100%}" in crops_css
            assert ".oak-fyt-5{--oak-fyt:.5%}" in crops_css and ".oak-fxh-7{--oak-fxh:.07%}" in crops_css
            assert headers["Cache-Control"] == "no-cache" and headers["ETag"]
            sheet_version = headers["ETag"].strip('"')
            status, headers, _, _ = fetch("/media/crops.css?v=" + sheet_version)
            assert status == 200 and "immutable" in headers["Cache-Control"]
            harbor_png = make_png(1500, 750)
            status, harbor_page = upload("harbor.png", harbor_png, alt="The harbor")
            harbor = re.search(r'name="id" value="([0-9a-f-]{36})"', harbor_page)[1]
            assert "Media saved" in http("/admin/media?handler=Update", dict(id=harbor, version=1, alt="The harbor",
                published="true", accessMode="everyone", __RequestVerificationToken=token()))
            focus_page = http(f"/admin/media?selected={harbor}")
            assert "Focus point · center" in focus_page and "Player card · 1:1" in focus_page and "Page header · 3:1" in focus_page
            assert "__RequestVerificationToken" in re.search(r'id="focus-form">(.*?)</form>', focus_page, re.S)[1]
            created = http("/admin?handler=Create", dict(parent=1, title="Harbor", slug="harbor", type="standard",
                                                        __RequestVerificationToken=token()))
            harbor_editor = re.search('id="editor" action="(/admin/[0-9]+)"', created)[1]
            assert "Page published" in http(harbor_editor, {"version":1, "field.title":"Harbor", "bannerMode":"inherit",
                "field.image":harbor, "operation":"publish", "__RequestVerificationToken":token()})
            def harbor_image():
                global client
                staff, client = client, anonymous
                try:
                    return re.search(r'<img [^>]*/media/' + harbor + r'[^>]*>', http("/harbor"))[0]
                finally:
                    client = staff
            image = harbor_image()
            # The attributes keep the original's proportions; the stylesheet's 3:1 rule shapes the box. Centered: no position classes.
            assert 'class="oak-crop crop-header"' in image and 'width="1500"' in image and 'height="750"' in image, image
            assert 'sizes="88vw"' in image
            original = fetch(f"/admin/media/{harbor}/file")[2]
            copies_before = copies_of(harbor)
            refused = http("/admin/media?handler=Focus", dict(id=harbor, version=2, focusX=120,
                focusY=20, __RequestVerificationToken=token()), 422)
            # The typed values stay in the form so the editor can correct them.
            assert "Enter the focus point" in refused and 'name="focusX" min="0" max="100" step="0.01" value="120"' in refused
            assert "Enter the focus point" in http("/admin/media?handler=Focus", dict(id=harbor, version=2, focusX="40,5",
                focusY=20, __RequestVerificationToken=token()), 422)
            http("/admin/media?handler=Focus", dict(id=harbor, version=2, focusX=40, focusY=20), 400)
            saved = http("/admin/media?handler=Focus", dict(id=harbor, version=2, focusX=40, focusY=20,
                __RequestVerificationToken=token()))
            assert "Focus saved" in saved and "Focus point · 40% across, 20% down" in saved
            # 20% down is 150 px; a 500 px band centered there would start above the top, so it clamps to 0%.
            image = harbor_image()
            assert 'class="oak-crop crop-header oak-fx-50 oak-fy-0"' in image, image
            assert "changed since you opened it" in http("/admin/media?handler=Focus", dict(id=harbor, version=2,
                focusX=40, focusY=90, __RequestVerificationToken=token()), 422)
            saved = http("/admin/media?handler=Focus", dict(id=harbor, version=3, focusX=40, focusY=60,
                __RequestVerificationToken=token()))
            # 60% down is 450 px; the band from 200 to 700 px sits 200 of the 250 spare pixels down: 80%.
            assert 'class="oak-crop crop-header oak-fx-50 oak-fy-80"' in harbor_image()
            assert fetch(f"/admin/media/{harbor}/file")[2] == original and copies_of(harbor) == copies_before
            reset = http("/admin/media?handler=Focus", dict(id=harbor, version=4, reset="true",
                __RequestVerificationToken=token()))
            assert "Focus reset to center" in reset and "Focus point · center" in reset
            assert 'class="oak-crop crop-header"' in harbor_image()
            # Redirects: added by hand, checked against pages and removed; then permanent deletion from Trash.
            assert 'href="/admin/redirects"' in http("/admin")
            redirects = http("/admin/redirects")
            assert "<td><code>/old-news</code>" in redirects and "<td><code>/fixtures/archive</code>" in redirects
            def redirect_post(handler, status=200, **fields):
                return http(f"/admin/redirects?handler={handler}", dict(fields, __RequestVerificationToken=token()), status)
            assert "already a page" in redirect_post("Add", 422, Path="/fixtures", Target=old_id)
            assert "reserved" in redirect_post("Add", 422, Path="/media", Target=old_id)
            assert "Redirect added" in redirect_post("Add", Path="/2024-Season", Target=3)
            with client.open(url+"/2024-season?ref=flyer", timeout=5) as resp:
                assert resp.url == url+"/fixtures/visiting?ref=flyer"
            assert "Removed /2024-season" in redirect_post("Remove", path="/2024-season")
            http("/2024-season", status=404)
            redirect_post("Remove", 404, path="/2024-season")
            assert "Moved to Trash" in trash(old_id)
            assert "Delete forever" in http("/admin/trash")
            assert "Type the title" in http("/admin/trash?handler=Delete", dict(id=old_id, confirm="Old",
                                                                                __RequestVerificationToken=token()), 422)
            deleted = http("/admin/trash?handler=Delete", dict(id=old_id, confirm="Old news", __RequestVerificationToken=token()))
            assert "forever" in deleted and "Trash is empty" in deleted
            http("/old-news", status=404)
            assert "<td><code>/old-news</code>" not in http("/admin/redirects")
            http(f"/admin/{old_id}", status=404)
            history = http("/admin/audit")
            assert "Redirect added" in history and "Redirect removed" in history and "Deleted from Trash" in history
            assert "Media uploaded" in history and "Media updated" in history
            assert "Moved to Trash" in history and "Restored from Trash" in history and "Page moved" in history
            http("/admin/logout", dict(__RequestVerificationToken=token()))
            assert "Staff sign in" in http("/admin/trash?handler=Restore", dict(id=old_id))
        env["Oakhaven__OptionalStaffMfa"] = "true"
        with host():
            assert "Verify your sign-in" in staff_password(new_staff, True)
            assert "Database" in staff_password(new_staff)
        del env["Oakhaven__OptionalStaffMfa"]
        with host():
            assert "Staff sign in" in http("/admin")
            assert "Database" in login("/admin/login", new_staff)
            account("--suspend-staff")
            assert "Staff sign in" in http("/admin/database")
            assert "Staff sign in" in http("/admin/2")
        # Backup and restore: one archive rebuilds the database, media and key ring in a fresh data directory.
        archive = root/"site.zip"
        def archive_command(*args):
            return subprocess.run(["dotnet", "Oakhaven.Web.dll", *args], cwd=root/"out", env=env, timeout=120,
                                  capture_output=True, text=True)
        made = archive_command("--backup", str(archive))
        assert made.returncode == 0 and "Backup written" in made.stdout, made.stdout + made.stderr
        assert archive_command("--backup", str(archive)).returncode == 2
        assert archive_command("--restore").returncode == 2
        original_data = env["Oakhaven__Data"]
        env["Oakhaven__Data"] = str(root/"restored")
        try:
            restored = archive_command("--restore", str(archive))
            assert restored.returncode == 0 and "from a Sqlite backup" in restored.stdout, restored.stdout + restored.stderr
            again = archive_command("--restore", str(archive))
            assert again.returncode == 1 and "empty database" in again.stderr
            assert sorted(p.name for p in (root/"restored"/"keys").iterdir()) == sorted(p.name for p in (root/"data"/"keys").iterdir())
            assert (root/"restored"/"media"/asset.replace("-", "")).read_bytes() == png
            assert (root/"restored"/"media"/webp.replace("-", "")).read_bytes() == webp_bytes
            assert any((root/"data"/"renditions").iterdir()) and not (root/"restored"/"renditions").exists()
            client = build_opener(HTTPCookieProcessor(CookieJar()))
            with host():
                assert "Member sign in" in http("/club-room/coaches") and "Gallery" in http("/gallery")
                http("/old-news", status=404)
                assert media_path not in http("/gallery")
                # The authenticator secret is protected by the restored key ring, so MFA sign-in still works.
                assert "Staff sign in" not in writer_login()
                # A site-wide publisher manages redirects, but only administrators delete forever.
                assert "Old address" in http("/admin/redirects") and "Delete forever" not in http("/admin/trash")
                status, _, content, _ = fetch(f"/admin/media/{asset}/file")
                assert status == 200 and content == png
                # Resized copies are a cache, so the backup leaves them out and the restored site makes them again.
                status, headers, content, _ = fetch(f"/admin/media/{asset}/file?w=640")
                assert status == 200 and headers["Content-Type"] == "image/webp"
                restored = http("/admin/media?Filter.Search=training&Filter.Tags=lineup&Filter.Folder=" + folder)
                assert "700 × 350 px" in restored and "Summer camp" in restored
        finally:
            env["Oakhaven__Data"] = original_data
        print("Oakhaven smoke checks passed")
    except Exception:
        print((root/"server.log").read_text(errors="replace")[-3500:])
        raise

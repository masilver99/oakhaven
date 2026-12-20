"""Upgrade rehearsal: run an earlier release, then the working tree on the same data. Python 3.10+, no packages.

Usage: python tests/upgrade.py [base-ref]   (default HEAD; in CI pass the merge base of the pull request)
"""
from contextlib import contextmanager
import io, os, re, secrets, socket, subprocess, sys, tarfile, tempfile, time
from pathlib import Path
from urllib.error import HTTPError, URLError
from urllib.request import urlopen

project = Path(__file__).resolve().parents[1]
base = sys.argv[1] if len(sys.argv) > 1 else "HEAD"
flags = getattr(subprocess, "CREATE_NO_WINDOW", 0)


def get(path):
    try:
        with urlopen(url + path, timeout=5) as resp:
            return resp.status, resp.read().decode()
    except HTTPError as exc:
        return exc.code, exc.read().decode()


@contextmanager
def host(out):
    with (root / "server.log").open("a") as log:
        proc = subprocess.Popen(["dotnet", "Oakhaven.Web.dll"], cwd=out, env=env, creationflags=flags,
                                stdout=log, stderr=subprocess.STDOUT)
        try:
            for _ in range(150):
                if proc.poll() is not None:
                    raise RuntimeError("Server exited")
                try:
                    get("/")
                    break
                except URLError:
                    time.sleep(.1)
            else:
                raise TimeoutError()
            yield
        finally:
            if proc.poll() is None:
                proc.terminate()
                proc.wait(timeout=10)


def publish(source, out):
    subprocess.run(["dotnet", "publish", "src/Oakhaven.Web", "-c", "Release", "--artifacts-path", str(out.parent / (out.name + "-build")),
                    "-o", str(out), "-p:UseAppHost=false", "-p:UseSharedCompilation=false", "--maxcpucount:1"],
                   cwd=source, env=env, check=True, stdout=subprocess.DEVNULL)


def command(out, *args, password=None):
    return subprocess.run(["dotnet", "Oakhaven.Web.dll", *args], cwd=out, env=env, timeout=120, text=True,
                          input=None if password is None else password + "\n", capture_output=True)


def titles():
    return {path: re.search(r"<title>([^<]*)</title>", get(path)[1])[1] for path in ("/", "/fixtures", "/players")}


with tempfile.TemporaryDirectory(prefix="oakhaven-upgrade-") as tmp:
    root = Path(tmp)
    with socket.socket() as sock:
        sock.bind(("127.0.0.1", 0))
        port = str(sock.getsockname()[1])
    url = "http://127.0.0.1:" + port
    env = dict(os.environ, Oakhaven__Provider="Sqlite", Oakhaven__Smtp__Host="", Oakhaven__Port=port,
               Oakhaven__Data=str(root / "data"), TEMP=tmp, TMP=tmp)
    try:
        archive = subprocess.run(["git", "archive", "--format=tar", base], cwd=project, check=True, capture_output=True).stdout
        with tarfile.open(fileobj=io.BytesIO(archive)) as tar:
            tar.extractall(root / "base", filter="data")
        publish(root / "base", root / "old")
        publish(project, root / "new")

        staff = secrets.token_urlsafe(24)
        assert command(root / "old", "--create-staff", "editor@example.test", password=staff).returncode == 0
        with host(root / "old"):
            before = titles()
            assert get("/")[0] == 200
        print("Base", base, "created a site:", before, flush=True)

        with host(root / "new"):
            assert titles() == before, "Pages changed during the upgrade"
            assert "Staff sign in" in get("/admin")[1]
        member = command(root / "new", "--create-member", "after@example.test", password=secrets.token_urlsafe(24))
        assert member.returncode == 0, member.stderr
        backup = command(root / "new", "--backup", str(root / "upgraded.zip"))
        assert backup.returncode == 0, backup.stdout + backup.stderr
        env["Oakhaven__Data"] = str(root / "restored")
        restore = command(root / "new", "--restore", str(root / "upgraded.zip"))
        assert restore.returncode == 0, restore.stdout + restore.stderr
        with host(root / "new"):
            assert titles() == before, "Pages changed during the restore"
        print("Upgrade rehearsal passed")
    except Exception:
        log = root / "server.log"
        if log.exists():
            print(log.read_text(errors="replace")[-3500:])
        raise

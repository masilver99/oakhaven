"""Full Phase 1 gate for a runner provisioned with the three disposable database servers."""
import os
from pathlib import Path
import subprocess
import sys
import tempfile

repo = Path(__file__).resolve().parents[1]
required = ["OAKHAVEN_TEST_" + name for name in ("SQLSERVER", "POSTGRES", "MYSQL")]
missing = [key for key in required if "Database={database}" not in os.getenv(key, "")]
if missing:
    sys.exit("Missing database templates (see docs/Architecture.md): " + ", ".join(missing))

with tempfile.TemporaryDirectory(prefix="oak-verify-") as tmp:
    root = Path(tmp)
    env = dict(os.environ, OAKHAVEN_REQUIRE_SERVERS="1", TMP=tmp, TEMP=tmp, TMPDIR=tmp)
    flags = ["Oakhaven.slnx", "-c", "Release", "--artifacts-path", str(root/"build"),
             "-p:UseAppHost=false", "-p:UseSharedCompilation=false", "--maxcpucount:1"]
    subprocess.run(["dotnet", "build", *flags, "-warnaserror"], cwd=repo, env=env, check=True)
    subprocess.run(["dotnet", "test", *flags, "--no-build", "--results-directory", str(root/"results")],
                   cwd=repo, env=env, check=True)
    for key in required:
        del env[key]
    subprocess.run([sys.executable, "tests/smoke.py"], cwd=repo, env=env, check=True)
    # The upgrade rehearsal starts from OAKHAVEN_UPGRADE_BASE (a commit or tag); CI passes the pull request base.
    subprocess.run([sys.executable, "tests/upgrade.py", os.getenv("OAKHAVEN_UPGRADE_BASE", "HEAD")],
                   cwd=repo, env=env, check=True)

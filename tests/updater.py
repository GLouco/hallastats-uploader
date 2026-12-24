"""The self-update from start to finish against a fake GitHub on this PC (Windows only, no packages needed).

  dotnet publish src -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:Version=1.0.0 -o old
  dotnet publish src -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:Version=1.0.1 -o new
  python tests/updater.py old/HallaStatsUploader.exe new/HallaStatsUploader.exe <empty work folder>

Every case is its own copy of the app with its own HALLASTATS_UPLOADER_HOME, so the installed app is left alone. App
windows open and close for about a minute. The buttons are pressed through Windows' accessibility interface.
"""
import hashlib, http.server, json, os, re, shutil, subprocess, sys, threading, time
from pathlib import Path

OLD, NEW, WORK = (Path(a).resolve() for a in sys.argv[1:4])
REPO = "GLouco/hallastats-uploader"
sha = lambda b: hashlib.sha256(b).hexdigest()
old_bytes, new_bytes = OLD.read_bytes(), NEW.read_bytes()
NEW_SHA = sha(new_bytes)


class Case:
    def __init__(self, name, tag="v1.0.1", window=False, sums=NEW_SHA, digest=NEW_SHA, status=200, host=None):
        self.name, self.tag, self.window, self.sums, self.digest, self.status, self.host = name, tag, window, sums, digest, status, host
        self.hits, self.results = [], []
        self.home = WORK / name
        case = self

        class Handler(http.server.BaseHTTPRequestHandler):
            def log_message(self, *a): pass

            def send(self, code, body, kind="application/json"):
                self.send_response(code); self.send_header("content-type", kind); self.send_header("content-length", str(len(body))); self.end_headers()
                try: self.wfile.write(body)
                except OSError: pass

            def do_GET(self):
                case.hits.append(self.path)
                assert "authorization" not in {k.lower() for k in self.headers} or self.path.startswith("/api/"), "token sent to GitHub"
                base = case.host or f"http://127.0.0.1:{case.port}"
                files = f"{base}/{REPO}/releases/download/{case.tag}"
                if self.path == f"/repos/{REPO}/releases/latest":
                    if case.status != 200: return self.send(case.status, b"{}")
                    assets = [{"name": "HallaStats-Uploader.exe", "size": len(new_bytes), "browser_download_url": f"{files}/HallaStats-Uploader.exe", "digest": case.digest and f"sha256:{case.digest}"},
                              {"name": "SHA256SUMS.txt", "size": 91, "browser_download_url": f"{files}/SHA256SUMS.txt", "digest": None}]
                    return self.send(200, json.dumps({"tag_name": case.tag, "assets": assets[: 2 if case.sums else 1]}).encode())
                if self.path.endswith("/HallaStats-Uploader.exe"): return self.send(200, new_bytes, "application/octet-stream")
                if self.path.endswith("/SHA256SUMS.txt"): return self.send(200, f"{case.sums}  HallaStats-Uploader.exe\r\n".encode(), "text/plain")
                self.send(404, b'{"error":"not in this test"}')

        self.server = http.server.ThreadingHTTPServer(("127.0.0.1", 0), Handler)
        self.port = self.server.server_address[1]
        threading.Thread(target=self.server.serve_forever, daemon=True).start()

    def start(self):
        for d in ("download", "temp", "replays"): (self.home / d).mkdir(parents=True)
        self.config = {"SiteUrl": f"http://127.0.0.1:{self.port}", "Token": "test-token-kept", "ReplayFolder": str(self.home / "replays"),
                       "HudHotkey": "", "CodexHotkey": "", "ScoutHotkey": "", "AutoScoutEnabled": False, "StartMinimized": True}
        (self.home / "config.json").write_text(json.dumps(self.config))
        exe = self.home / "download" / "HallaStats-Uploader.exe"  # like a first run from Downloads: it installs itself
        exe.write_bytes(old_bytes)
        env = {**os.environ, "HALLASTATS_UPLOADER_HOME": str(self.home), "HALLASTATS_UPDATE_TEST_SERVER": f"http://127.0.0.1:{self.port}",
               "TEMP": str(self.home / "temp"), "TMP": str(self.home / "temp")}
        subprocess.Popen([str(exe)] + ([] if self.window else ["--minimized"]), env=env, cwd=exe.parent)

    installed = property(lambda s: s.home / "app" / "HallaStatsUploader.exe")
    log = property(lambda s: (s.home / "log.txt").read_text(encoding="utf-8", errors="replace") if (s.home / "log.txt").exists() else "")

    def wait(self, test, seconds):
        end = time.time() + seconds
        while time.time() < end:
            try:
                if test(): return True
            except OSError: pass
            time.sleep(0.4)
        return False

    def logged(self, text, seconds=45): return self.wait(lambda: text in self.log, seconds)

    def pids(self): return [p for p, path in processes() if path.lower().startswith(str(self.home).lower())]

    def ui(self, press=None): return ui(self.pids(), press)

    def check(self, what, ok):
        self.results.append((what, bool(ok)))

    def downloads_left(self): return [p for p in (self.home / "temp" / "HallaStats-Update").rglob("*") if p.is_file()]


def powershell(script):
    r = subprocess.run(["powershell", "-NoProfile", "-Command", script], capture_output=True, text=True, encoding="utf-8", errors="replace")
    return r.stdout


def processes():
    out = powershell("Get-Process | ? { $_.Name -match '^HallaStats-?Uploader$' } | % { \"$($_.Id)|$($_.Path)\" }")
    return [(int(a), b.strip()) for a, b in (l.split("|", 1) for l in out.splitlines() if "|" in l)]


def ui(pids, press=None):
    """All texts in the windows of these processes. press: the button to push."""
    if not pids: return ""
    return powershell(f"""[Console]::OutputEncoding=[Text.Encoding]::UTF8; Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$A=[Windows.Automation.AutomationElement]; $T=[Windows.Automation.TreeScope]
foreach($id in {','.join(map(str, pids))}) {{ foreach($w in $A::RootElement.FindAll($T::Children,(New-Object Windows.Automation.PropertyCondition($A::ProcessIdProperty,$id)))) {{
  foreach($e in $w.FindAll($T::Descendants,[Windows.Automation.Condition]::TrueCondition)) {{ $n=$e.Current.Name; $n
    if({'$true' if press else '$false'} -and $n -eq '{press or ''}') {{ $e.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke(); 'PRESSED' }} }} }} }}""")


def update(c):
    """Bad SHA256SUMS.txt, bad digest, then a good release: only the last one is installed."""
    c.check("installed itself and found v1.0.1", c.logged("v1.0.1 is available"))
    c.check("nothing downloaded before the click", not any("/download/" in h for h in c.hits))
    c.check("banner shown", "Update available (v1.0.1)" in c.ui())
    for n, label in enumerate(("SHA256SUMS.txt", "GitHub digest"), 1):
        if n == 2: c.sums = NEW_SHA; c.digest = "0" * 64; restart_check(c)
        c.check(f"wrong {label}: button pressed", "PRESSED" in c.ui("Install & Restart"))
        c.check(f"wrong {label}: refused", c.wait(lambda: c.log.count("SHA-256 mismatch") == n, 20))
        time.sleep(1.5)
        c.check(f"wrong {label}: told the user", "didn't match its checksum" in c.ui())
        c.check(f"wrong {label}: file deleted, app unchanged", not c.downloads_left() and c.installed.read_bytes() == old_bytes and len(c.pids()) == 1)
    c.digest = NEW_SHA; restart_check(c)
    before = c.pids()
    c.check("good release: button pressed", "PRESSED" in c.ui("Install & Restart"))
    c.check("good release: exe replaced", c.wait(lambda: c.installed.read_bytes() == new_bytes, 40))
    c.check("good release: old one closed, new one runs", c.wait(lambda: len(c.pids()) == 1 and c.pids() != before and processes_path(c) == [str(c.installed).lower()], 20))
    c.check("token and settings kept", (lambda n: all(n[k] == v for k, v in c.config.items()))(json.loads((c.home / "config.json").read_text(encoding="utf-8-sig"))))
    c.check("then: up to date (v1.0.1), download removed", c.logged("up to date (running v1.0.1") and not c.downloads_left())


def restart_check(c):
    """A changed release is only seen by the next check, so start the app again and wait for it."""
    n = c.log.count("v1.0.1 is available")
    for p in c.pids(): subprocess.run(["taskkill", "/F", "/PID", str(p)], capture_output=True)
    env = {**os.environ, "HALLASTATS_UPLOADER_HOME": str(c.home), "HALLASTATS_UPDATE_TEST_SERVER": f"http://127.0.0.1:{c.port}", "TEMP": str(c.home / "temp"), "TMP": str(c.home / "temp")}
    subprocess.Popen([str(c.installed)], env=env)
    c.wait(lambda: c.log.count("v1.0.1 is available") > n, 45)


def processes_path(c): return [path.lower() for _, path in processes() if path.lower().startswith(str(c.home).lower())]


def blocked(c):
    """The new version starts but can't replace the exe: the old one comes back."""
    c.logged("v1.0.1 is available")
    (c.home / "app" / "HallaStatsUploader.exe.new").mkdir()
    before = c.pids()
    c.check("button pressed", "PRESSED" in c.ui("Install & Restart"))
    c.check("old version started again", c.logged("starting the old version again", 30) and c.wait(lambda: len(c.pids()) == 1 and c.pids() != before and processes_path(c) == [str(c.installed).lower()], 20))
    c.check("exe unchanged", c.installed.read_bytes() == old_bytes)


def quiet(text):
    def run(c):
        c.check(f'log says "{text}"', c.logged(text))
        time.sleep(1)
        c.check("still running, no banner or message", len(c.pids()) == 1 and not re.search("Update|update", c.ui()))
        c.check("nothing downloaded", not any("/download/" in h for h in c.hits))
    return run


CASES = [
    (Case("update", window=True, sums="0" * 64), update),
    (Case("blocked", window=True), blocked),
    (Case("same-version", tag="v1.0.0"), quiet("up to date (running v1.0.0, latest v1.0.0)")),
    (Case("older-version", tag="v0.2.0"), quiet("up to date (running v1.0.0, latest v0.2.0)")),
    (Case("beta-tag", tag="v1.1.0-beta"), quiet("no usable download")),
    (Case("no-checksum", sums=None, digest=None), quiet("no usable download")),
    (Case("other-site", host="http://127.0.0.2:9"), quiet("no usable download")),
    (Case("error-500", status=500), quiet("check failed: HTTP 500")),
    (Case("rate-limited", status=403), quiet("check failed: HTTP 403")),
    (Case("offline"), quiet("check failed")),
]

if __name__ == "__main__":
    assert OLD.exists() and NEW.exists() and (not WORK.exists() or not any(WORK.iterdir())), "needs two exes and an empty work folder"
    for c, _ in CASES:
        if c.name == "offline": c.server.shutdown(); c.server.server_close()
        c.start()

    def run(c, f):
        try: f(c)
        except Exception as e: c.check(f"stopped: {e!r}", False)
    threads = [threading.Thread(target=run, args=x) for x in CASES]
    for t in threads: t.start()
    for t in threads: t.join()
    for c, _ in CASES:
        for p in c.pids(): subprocess.run(["taskkill", "/F", "/PID", str(p)], capture_output=True)
        for what, ok in c.results: print("ok  " if ok else "FAIL", f"{c.name}: {what}")
    bad = sum(not ok for c, _ in CASES for _, ok in c.results)
    print(f"{sum(len(c.results) for c, _ in CASES) - bad} ok, {bad} failed")
    sys.exit(bool(bad))

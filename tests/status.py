"""Connecting the app for the first time, against a fake HallaStats on this PC (Windows only, no packages needed).

  dotnet publish src -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o out
  python tests/status.py out/HallaStatsUploader.exe <empty work folder>

Presses Settings, Test connection and Save like a user, and reads what the main window says. It runs with its own
HALLASTATS_UPLOADER_HOME, so the installed app is left alone. The settings and main windows open for about half a minute.
"""
import http.server, json, os, shutil, subprocess, sys, threading, time
from pathlib import Path

EXE, WORK = (Path(a).resolve() for a in sys.argv[1:3])
assert EXE.exists() and (not WORK.exists() or not any(WORK.iterdir())), "needs an exe and an empty work folder"
REPLAYS = WORK / "BrawlhallaReplays"
GOOD, asked, failed = "hsu_good", [], 0


class Site(http.server.BaseHTTPRequestHandler):
    def log_message(self, *a): pass

    def do_GET(self):
        if self.path == "/api/uploader/me":
            asked.append(self.path)
            ok = self.headers.get("authorization") == f"Bearer {GOOD}"
            code, kind, body = (200, "application/json", {"user": {"displayName": "TestPlayer"}, "profile": {"name": "TestPlayer", "rating": 1850}, "uploaded": 0}) if ok \
                else (401, "application/json", {"error": "Token rejected"})
            body = json.dumps(body).encode()
        else: code, kind, body = 200, "text/html", b"<body style='background:#0b0f18'>"
        self.send_response(code); self.send_header("content-type", kind); self.send_header("content-length", str(len(body))); self.end_headers()
        self.wfile.write(body)


def ui(press=None, token=None):
    """Every text in the app's windows. press: the button to push. token: typed into the token field first."""
    r = subprocess.run(["powershell", "-NoProfile", "-Command", f"""[Console]::OutputEncoding=[Text.Encoding]::UTF8; Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$A=[Windows.Automation.AutomationElement]; $T=[Windows.Automation.TreeScope]
foreach($w in $A::RootElement.FindAll($T::Children,(New-Object Windows.Automation.PropertyCondition($A::ProcessIdProperty,{app.pid})))) {{
  $all=@($w.FindAll($T::Descendants,[Windows.Automation.Condition]::TrueCondition))
  if('{token or ''}') {{ $all | ? {{ $_.Current.Name -eq 'Upload token' -and $_.Current.ControlType.ProgrammaticName -eq 'ControlType.Edit' }} | % {{ $_.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue('{token or ''}') }} }}
  foreach($e in $all) {{ $e.Current.Name; if('{press or ''}' -and $e.Current.Name -eq '{press or ''}') {{ $e.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke(); 'PRESSED' }} }} }}"""],
        capture_output=True, text=True, encoding="utf-8", errors="replace")
    return r.stdout


def check(what, ok):
    global failed
    failed += not ok
    print("ok  " if ok else "FAIL", what, flush=True)


def says(what, *texts, seconds=12):
    end = time.time() + seconds
    while True:
        seen = ui()
        if all(t in seen for t in texts): return check(what, True)
        if time.time() > end:
            check(what, False)
            return print("     it says: " + " | ".join(l for l in seen.splitlines() if l.strip()))


server = http.server.ThreadingHTTPServer(("127.0.0.1", 0), Site)
threading.Thread(target=server.serve_forever, daemon=True).start()
REPLAYS.mkdir(parents=True); (WORK / "temp").mkdir()
(WORK / "config.json").write_text(json.dumps({"SiteUrl": f"http://127.0.0.1:{server.server_address[1]}", "ReplayFolder": str(REPLAYS), "AutoUpdate": False,
                                              "HudHotkey": "", "CodexHotkey": "", "ScoutHotkey": "", "AutoScoutEnabled": False}))
app = subprocess.Popen([str(EXE), "--portable"], env={**os.environ, "HALLASTATS_UPLOADER_HOME": str(WORK), "TEMP": str(WORK / "temp"), "TMP": str(WORK / "temp")})
try:
    says("before setup: not connected", "Not connected. New replays are not uploading", seconds=25)
    check("Settings opens", "PRESSED" in ui("Settings"))
    time.sleep(1)
    ui("Test connection", token=GOOD)
    says("Test connection: connected, and says to press Save", "Connected as TestPlayer (1,850 Elo). Folder found. Press Save to start uploading.")
    check("nothing is saved by the test alone", "Not connected. New replays" in ui() and GOOD not in (WORK / "config.json").read_text())
    ui("Save")
    says("Save: confirmed, and the badge says it watches the folder", "Connected! Auto-uploader is active", "Watching replays folder. TestPlayer", str(REPLAYS))
    shutil.rmtree(REPLAYS)
    says("folder gone: says so", "Replay folder not found. Pick your")
    REPLAYS.mkdir()
    says("folder back: watching again", "Watching replays folder. TestPlayer")
    ui("Settings"); time.sleep(1)
    ui(token="hsu_wrong"); ui("Save")
    says("wrong token: not connected, with the reason", "Not connected. HallaStats didn", "Token rejected")
finally:
    subprocess.run(["taskkill", "/F", "/T", "/PID", str(app.pid)], capture_output=True)
print(f"{failed} failed")
sys.exit(bool(failed))

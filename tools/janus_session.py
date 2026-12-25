#!/usr/bin/env python3
"""A real Janus session (its launcher, handler, hook, gamescope, private /dev) without its windows; started by janus-session.sh inside the
invisible screen. Commands: see there."""
import os, subprocess, sys, threading
root, here, dev, command = (os.environ[k] for k in ("JANUS", "HERE", "DEV", "COMMAND"))
for p in (root, root + "/src/host", root + "/src/gui", root + "/pylib"): sys.path.insert(0, p)
from PySide6.QtCore import QCoreApplication, QTimer
from src.gui.services import launcher_service
from src.gui.models import config as cfgmod
from src.gui.models.config import SessionConfig, InstanceConfig
import controller_input, profiles, scripting, steam_input, wayland_session as ws
APP = 367520
app = QCoreApplication(sys.argv[:1])
ids = [(profiles.steam_owner() if n == "OWNER" else profiles.find(n) or profiles.create(n)).id for n in os.environ["PLAYERS"].split(",")]
nodes = {}
for w in os.environ["NODES"].split(): nodes.setdefault(int(w.split("=")[0]), []).append(w.split("=")[1])
class Pads:
    def __init__(self, who, spares): self.nodes = dict(nodes); self._spares = list(spares)
    def status(self): return {}
    def stop(self): pass
    def spares(self): return self._spares
    def remove_player(self, n): pass
steam_input.check = lambda *a, **k: None       # "Disable Steam Input" is for the player to set, not for a test
controller_input.start_daemon = lambda game, who, verbose=False, spares=(), **k: Pads(who, spares)
out = ws.get_outputs()[0]; W, H, n = 1920, 1080, len(ids); stacked = bool(os.environ.get("STACKED"))
if n == 1: tiles = [(0, 0, W, H)]
elif n == 2: tiles = [(0, i * H // 2, W, H // 2) if stacked else (i * W // 2, 0, W // 2, H) for i in range(2)]
else: tiles = [(W // 2 * (i % 2), H // 2 * (i // 2), W // 2, H // 2) for i in range(n)]
c = SessionConfig(appid=APP, game_name="Hollow Knight", input_mode="janus", fps_limit=60, overrides=set())
c.script_options = dict(a.split("=", 1) for a in os.environ.get("OPTIONS", "").split(";") if a)
c.instances = [InstanceConfig(controller_index=i, instance_number=i + 1, gamescope_width=w, gamescope_height=h, pos_x=x, pos_y=y, monitor_name=out.name, profile_id=ids[i])
               for i, (x, y, w, h) in enumerate(tiles)]
script = scripting.load_handler(APP, c.script_options)
print("MESSAGE BEFORE:", scripting.launch_message(script), flush=True)
c = cfgmod.apply_script_defaults(c, script.sheet)
s = launcher_service.LauncherService()
s.instanceError.connect(lambda i, m: print("ERROR", i, m, flush=True))
def message(*a):
    print("MESSAGE", a[:-1] if callable(a[-1]) else a, flush=True)
    if callable(a[-1]): a[-1]()
s.scriptMessage.connect(message)
s.allFinished.connect(lambda: (print("ALL FINISHED", flush=True), QTimer.singleShot(1500, app.quit)))
def snippet(dll, seconds):
    r = subprocess.run([sys.executable, "-I", here + "/send.py", "Z:" + dll, seconds], capture_output=True, text=True)
    with open(dev + "/janus-answer.tmp", "w") as f: f.write(r.stdout + r.stderr[-600:])
    os.rename(dev + "/janus-answer.tmp", dev + "/janus-answer")
def look():
    if not os.path.exists(command): return
    with open(command) as f: lines = [l.split() for l in f if l.strip()]
    os.remove(command)
    for w in lines:
        if w[0] == "stop": s.stop_all(); print("STOPPED", flush=True); app.quit(); return
        if w[0] == "stick":
            with open(os.environ["RUN"] + "/pads.in", "w") as f: f.write(w[1] + " " + w[2] + "\n")
        if w[0] == "snippet": threading.Thread(target=snippet, args=w[1:3], daemon=True).start()
t = QTimer(); t.timeout.connect(look); t.start(100)
QTimer.singleShot(0, lambda: s.launch_config(c, script=script))
app.exec()

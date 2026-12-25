#!/usr/bin/env python3
"""Makes COUNT virtual Xbox pads with Janus's own code and keeps them until it is stopped. Writes their nodes ("PLAYER=/dev/input/...")
to FILE and reads "PLAYER X" lines (stick position) from the pipe FILE.in."""
import os, sys
sys.path.insert(0, os.environ["JANUS"] + "/src/host")
import padd
path, count = sys.argv[1], int(sys.argv[2])
pads = []
for i in range(count): pads.append(padd.create_xbox_pad(f"test{i + 1}"))
for _, nodes in pads: padd.wait_accessible(nodes)
os.mkfifo(path + ".in")
with open(path + ".tmp", "w") as f: f.write(" ".join(f"{i + 1}={n}" for i, (_, nodes) in enumerate(pads) for n in nodes))
os.rename(path + ".tmp", path)
outs = [padd.Output(fd) for fd, _ in pads]
with os.fdopen(os.open(path + ".in", os.O_RDWR), "r") as f:
    for line in f:
        p, x = line.split()
        x = max(-0.1, min(0.1, float(x)))      # never enough to move anything on the desktop
        outs[int(p) - 1].write([(padd.EV_ABS, 0, int(x * 32767))])

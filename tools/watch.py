#!/usr/bin/env python3
"""Shows the picture of the invisible test game in a window. Only looks: it sends nothing to the game."""
import os, sys
from PyQt5.QtCore import Qt, QTimer
from PyQt5.QtGui import QImage, QPainter
from PyQt5.QtWidgets import QApplication, QWidget

PATH = sys.argv[1] if len(sys.argv) > 1 else "/dev/shm/hkss-watch/view.jpg"


class View(QWidget):
    def __init__(self):
        super().__init__()
        self.setWindowTitle("Hollow Knight: test game (view only)")
        self.resize(1280, 720)
        self.image, self.stamp = None, 0
        timer = QTimer(self); timer.timeout.connect(self.look); timer.start(30)

    def look(self):
        try: stamp = os.stat(PATH).st_mtime_ns
        except OSError: return
        if stamp == self.stamp: return
        image = QImage(PATH)
        if not image.isNull(): self.image, self.stamp = image, stamp; self.update()

    def paintEvent(self, _):
        p = QPainter(self); p.fillRect(self.rect(), Qt.black); p.setRenderHint(QPainter.SmoothPixmapTransform)
        if self.image is None: p.setPen(Qt.white); p.drawText(self.rect(), Qt.AlignCenter, "Waiting for the test game"); return
        size = self.image.size().scaled(self.size(), Qt.KeepAspectRatio); r = self.rect()
        p.drawImage(r.adjusted((r.width() - size.width()) // 2, (r.height() - size.height()) // 2, -(r.width() - size.width() + 1) // 2, -(r.height() - size.height() + 1) // 2), self.image)


app = QApplication(sys.argv); w = View(); w.show(); sys.exit(app.exec_())

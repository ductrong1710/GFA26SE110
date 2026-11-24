"""Loopback-only Tello SDK simulator, with controllable battery and lost replies."""

import socket
import math
import threading
import time


class TelloSimulator:
    def __init__(self, *, battery=90, drop=(), ignore_land=False):
        self._socket = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
        self._socket.bind(("127.0.0.1", 0))
        self._socket.settimeout(.01)
        self.address = self._socket.getsockname()
        self.telemetry_address = None
        self.telemetry_enabled = True
        self.battery = battery
        self.height = 0
        self.yaw = 0
        self.yaw_clockwise_sign = 1
        self.position = (0., 0.)
        self.takeoff_drift = (0., 0.)
        self.takeoff_yaw = None
        self.course = 0.
        self.on_move = None
        self.tof_offset = 0
        self.commands = []
        self.drop = set(drop)
        self.ignore_land = ignore_land
        self._stop = threading.Event()
        self._thread = threading.Thread(target=self._run, daemon=True)

    def __enter__(self):
        self._thread.start()
        return self

    def __exit__(self, *_):
        self._stop.set()
        self._thread.join()
        self._socket.close()

    def _run(self):
        sent = 0
        while not self._stop.is_set():
            if self.telemetry_enabled and self.telemetry_address and time.monotonic() - sent >= .02:
                if self.telemetry_address[0] != "127.0.0.1":
                    raise ValueError("simulator only supports loopback")
                msg = f"h:{self.height};tof:{self.height+self.tof_offset};vgz:0;bat:{self.battery};yaw:{self.yaw};"
                self._socket.sendto(msg.encode(), self.telemetry_address)
                sent = time.monotonic()
            try:
                data, sender = self._socket.recvfrom(128)
            except (TimeoutError, ConnectionResetError):
                continue
            if sender[0] != "127.0.0.1":
                continue
            cmd = data.decode("ascii")
            self.commands.append(cmd)
            if cmd == "takeoff":
                self.height = 100
                self.position = tuple(a+b for a, b in zip(self.position, self.takeoff_drift))
                if self.takeoff_yaw is not None:
                    self.yaw = self.takeoff_yaw
            elif cmd == "land" and not self.ignore_land:
                self.height = 0
            elif cmd.startswith("up "):
                self.height += int(cmd.split()[1])
            elif cmd.startswith("down "):
                self.height -= int(cmd.split()[1])
            elif cmd.split()[0] in ('forward', 'back', 'right', 'left'):
                direction, cm = cmd.split()
                distance = int(cm)/100
                angle = math.radians(self.yaw*self.yaw_clockwise_sign)
                forward = distance*({'forward': 1, 'back': -1}.get(direction, 0))
                right = distance*({'right': 1, 'left': -1}.get(direction, 0))
                dx, dy = forward*math.cos(angle)-right*math.sin(angle), forward*math.sin(angle)+right*math.cos(angle)
                self.position = self.position[0]+dx, self.position[1]+dy
                self.course = math.degrees(math.atan2(dy, dx))%360
                if self.on_move:
                    self.on_move()
            if cmd not in self.drop and not cmd.startswith("rc "):
                self._socket.sendto(str(self.battery).encode() if cmd == "battery?" else b"OK", sender)

"""The setup window. The server runs on its own thread and talks to the window through a queue."""

import asyncio
import queue
import socket
import threading
import tkinter as tk
from tkinter import ttk

from . import protocol
from .server import MatchServer, Settings

DEFAULT_PORT = 27541
LOG_LINES = 500
POLL_MS = 100


class ServerThread:
    """Runs one MatchServer. Events are ("log", text), ("players", names), ("started", port), ("stopped", error)."""

    def __init__(self, settings):
        self.events = queue.SimpleQueue()
        self._settings = settings
        self._loop = asyncio.new_event_loop()
        self._stop = asyncio.Event()
        self._thread = threading.Thread(target=self._run, daemon=True)
        self._thread.start()

    def stop(self):
        if self._thread.is_alive():
            self._loop.call_soon_threadsafe(self._stop.set)

    def join(self, timeout):
        self._thread.join(timeout)

    def _run(self):
        error = None
        try:
            self._loop.run_until_complete(self._serve())
        except OSError as e:
            error = f"Could not start the server: {e.strerror or e}"
        except Exception as e:  # The window must show any failure instead of just looking stuck.
            error = f"The server failed: {e!r}"
        self.events.put(("stopped", error))

    async def _serve(self):
        server = MatchServer(self._settings, lambda text: self.events.put(("log", text)),
                             lambda names: self.events.put(("players", names)))
        await server.start()
        self.events.put(("started", server.port))
        await self._stop.wait()
        await server.stop()


def local_address():
    """This PC's address on its own network. Connecting a UDP socket sends nothing."""
    with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as s:
        try:
            s.connect(("192.0.2.1", 9))
            return s.getsockname()[0]
        except OSError:
            return "127.0.0.1"


class Window:
    def __init__(self, root):
        self.root = root
        self.server = None
        root.title("Cold Waters 1v1 server")
        root.minsize(560, 460)
        root.protocol("WM_DELETE_WINDOW", self.close)

        self.port = tk.StringVar(value=str(DEFAULT_PORT))
        self.code = tk.StringVar(value=protocol.new_join_code())
        self.mission = tk.StringVar(value="The Duel")
        self.distance = tk.StringVar(value="15000")
        self.depth = tk.StringVar(value="300")
        self.status = tk.StringVar(value="Stopped")
        self.players = tk.StringVar(value="Players: none")

        form = ttk.Frame(root, padding=12)
        form.pack(fill="x")
        form.columnconfigure(1, weight=1)
        self.inputs = []
        fields = (("Mission", self.mission), ("Starting distance (yards)", self.distance),
                  ("Starting depth (feet)", self.depth), ("Port", self.port))
        for row, (label, variable) in enumerate(fields):
            ttk.Label(form, text=label).grid(row=row, column=0, sticky="w", pady=3, padx=(0, 12))
            entry = ttk.Entry(form, textvariable=variable)
            entry.grid(row=row, column=1, columnspan=3, sticky="ew", pady=3)
            self.inputs.append(entry)

        row = len(fields)
        ttk.Label(form, text="Join code").grid(row=row, column=0, sticky="w", pady=3)
        ttk.Entry(form, textvariable=self.code, state="readonly").grid(row=row, column=1, sticky="ew", pady=3)
        ttk.Button(form, text="Copy", command=self.copy_code).grid(row=row, column=2, padx=(6, 0))
        self.new_code = ttk.Button(form, text="New code", command=lambda: self.code.set(protocol.new_join_code()))
        self.new_code.grid(row=row, column=3, padx=(6, 0))
        self.inputs.append(self.new_code)
        ttk.Label(form, text="Address on your network").grid(row=row + 1, column=0, sticky="w", pady=3)
        ttk.Label(form, text=local_address()).grid(row=row + 1, column=1, sticky="w", pady=3)

        bar = ttk.Frame(root, padding=(12, 0))
        bar.pack(fill="x")
        self.button = ttk.Button(bar, text="Start server", command=self.toggle)
        self.button.pack(side="left")
        ttk.Label(bar, textvariable=self.status).pack(side="left", padx=12)
        ttk.Label(bar, textvariable=self.players).pack(side="right")

        box = ttk.Frame(root, padding=12)
        box.pack(fill="both", expand=True)
        self.log = tk.Text(box, height=10, state="disabled", wrap="word")
        scroll = ttk.Scrollbar(box, command=self.log.yview)
        self.log.configure(yscrollcommand=scroll.set)
        scroll.pack(side="right", fill="y")
        self.log.pack(side="left", fill="both", expand=True)

    def copy_code(self):
        self.root.clipboard_clear()
        self.root.clipboard_append(self.code.get())

    def toggle(self):
        if self.server:
            self.button.configure(state="disabled")
            self.server.stop()
            return
        try:
            settings = self.read_settings()
        except ValueError as e:
            self.write(str(e))
            return
        self.set_inputs("disabled")
        self.button.configure(state="disabled")
        self.status.set("Starting")
        self.server = ServerThread(settings)
        self.root.after(POLL_MS, self.poll)

    def read_settings(self):
        numbers = []
        for label, variable in (("port", self.port), ("starting distance", self.distance),
                                ("starting depth", self.depth)):
            text = variable.get().strip()
            if not (text.isascii() and text.isdigit() and len(text) <= 6):
                raise ValueError(f"The {label} must be a whole number.")
            numbers.append(int(text))
        port, distance, depth = numbers
        if port == 0:
            raise ValueError("The port must be between 1 and 65535.")
        return Settings(port, self.code.get(), self.mission.get().strip(), distance, depth)

    def poll(self):
        while not self.server.events.empty():
            kind, value = self.server.events.get()
            if kind == "log":
                self.write(value)
            elif kind == "players":
                self.players.set("Players: " + (", ".join(value) or "none"))
            elif kind == "started":
                self.status.set(f"Running on port {value}")
                self.button.configure(text="Stop server", state="normal")
            else:
                if value:
                    self.write(value)
                self.server = None
                self.status.set("Stopped")
                self.players.set("Players: none")
                self.button.configure(text="Start server", state="normal")
                self.set_inputs("normal")
                return
        self.root.after(POLL_MS, self.poll)

    def set_inputs(self, state):
        for widget in self.inputs:
            widget.configure(state=state)

    def write(self, text):
        self.log.configure(state="normal")
        self.log.insert("end", text + "\n")
        extra = int(self.log.index("end-1c").split(".")[0]) - 1 - LOG_LINES
        if extra > 0:
            self.log.delete("1.0", f"{extra + 1}.0")
        self.log.configure(state="disabled")
        self.log.see("end")

    def close(self):
        if self.server:
            self.server.stop()
            self.server.join(2)
        self.root.destroy()


def main():
    root = tk.Tk()
    Window(root)
    root.mainloop()

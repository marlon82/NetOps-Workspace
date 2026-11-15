"""Small dependency-free TFTP server for NetOps Python scripts (RFC 1350, octet mode)."""
import os
import socket
import struct
import threading


class NetOpsTftpError(RuntimeError):
    pass


class NetOpsTftpServer:
    def __init__(self, root, host="0.0.0.0", port=69, allow_download=True, allow_upload=True,
                 overwrite=True, timeout=4, retries=5, on_event=None):
        self.root = os.path.abspath(os.fspath(root))
        self.host, self.port = host, int(port)
        self.allow_download, self.allow_upload, self.overwrite = allow_download, allow_upload, overwrite
        self.timeout, self.retries, self.on_event = float(timeout), int(retries), on_event
        self._socket = self._thread = None
        self._stop = threading.Event()

    @property
    def address(self):
        return self._socket.getsockname() if self._socket else (self.host, self.port)

    def start(self):
        if self._socket:
            raise NetOpsTftpError("The TFTP server is already running.")
        os.makedirs(self.root, exist_ok=True)
        self._socket = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
        self._socket.bind((self.host, self.port)); self._socket.settimeout(0.5)
        self.port = self._socket.getsockname()[1]
        self._stop.clear(); self._thread = threading.Thread(target=self._serve, name="NetOpsTftp", daemon=True); self._thread.start()
        self._event("server", "", "started on {0}:{1}".format(self.host, self.port))
        return self

    def stop(self):
        self._stop.set()
        if self._socket:
            self._socket.close()
        if self._thread and self._thread is not threading.current_thread():
            self._thread.join(timeout=2)
        self._socket = self._thread = None

    def wait(self, timeout=None):
        self._stop.wait(timeout)

    def _serve(self):
        while not self._stop.is_set():
            try:
                packet, client = self._socket.recvfrom(65535)
            except socket.timeout:
                continue
            except OSError:
                break
            threading.Thread(target=self._request, args=(packet, client), daemon=True).start()

    def _request(self, packet, client):
        try:
            if len(packet) < 4:
                return
            opcode = struct.unpack("!H", packet[:2])[0]
            fields = packet[2:].split(b"\0")
            name = fields[0].decode("utf-8", "replace")
            mode = fields[1].decode("ascii", "replace").lower() if len(fields) > 1 else ""
            if mode not in ("octet", "binary"):
                return self._error(client, 4, "Only octet mode is supported")
            path = self._path(name)
            if opcode == 1:
                if not self.allow_download: return self._error(client, 2, "Downloads are disabled")
                self._send(path, name, client)
            elif opcode == 2:
                if not self.allow_upload: return self._error(client, 2, "Uploads are disabled")
                self._receive(path, name, client)
        except Exception as error:
            self._event("error", "", str(error))

    def _send(self, path, name, client):
        if not os.path.isfile(path): return self._error(client, 1, "File not found")
        with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as sock, open(path, "rb") as source:
            sock.connect(client); sock.settimeout(self.timeout); block = 1; total = 0
            while True:
                data = source.read(512); packet = struct.pack("!HH", 3, block) + data
                self._exchange(sock, packet, block); total += len(data)
                if len(data) < 512: break
                block = (block + 1) & 0xffff
        self._event("download", name, "{0} bytes".format(total))

    def _receive(self, path, name, client):
        if os.path.exists(path) and not self.overwrite: return self._error(client, 6, "File already exists")
        os.makedirs(os.path.dirname(path), exist_ok=True); temporary = path + ".tftp-part"
        try:
            with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as sock, open(temporary, "wb") as target:
                sock.connect(client); sock.settimeout(self.timeout); sock.send(struct.pack("!HH", 4, 0)); expected = 1; total = 0
                while True:
                    packet = sock.recv(65535)
                    if len(packet) < 4 or struct.unpack("!H", packet[:2])[0] != 3: continue
                    block = struct.unpack("!H", packet[2:4])[0]
                    if block == expected:
                        data = packet[4:]; target.write(data); total += len(data); sock.send(struct.pack("!HH", 4, block))
                        expected = (expected + 1) & 0xffff
                        if len(data) < 512: break
                    else: sock.send(struct.pack("!HH", 4, (expected - 1) & 0xffff))
            os.replace(temporary, path); self._event("upload", name, "{0} bytes".format(total))
        finally:
            if os.path.exists(temporary): os.remove(temporary)

    def _exchange(self, sock, packet, block):
        for _ in range(self.retries):
            sock.send(packet)
            try:
                answer = sock.recv(65535)
                if len(answer) >= 4 and struct.unpack("!HH", answer[:4]) == (4, block): return
                if len(answer) >= 4 and struct.unpack("!H", answer[:2])[0] == 5: raise NetOpsTftpError(answer[4:-1].decode("utf-8", "replace"))
            except socket.timeout: pass
        raise NetOpsTftpError("TFTP client did not acknowledge block {0}.".format(block))

    def _path(self, name):
        if not name or any(char in name for char in ("\0", "\r", "\n")): raise NetOpsTftpError("Invalid file name")
        path = os.path.abspath(os.path.join(self.root, name.replace("/", os.sep).lstrip("/\\")))
        if os.path.commonpath((self.root, path)) != self.root: raise NetOpsTftpError("Path traversal is not allowed")
        return path

    def _error(self, client, code, message):
        with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as sock: sock.sendto(struct.pack("!HH", 5, code) + message.encode("ascii", "replace") + b"\0", client)
        self._event("error", "", message)

    def _event(self, operation, name, status):
        if self.on_event: self.on_event({"operation": operation, "file": name, "status": status})

    def __enter__(self): return self.start()
    def __exit__(self, exc_type, exc_value, traceback): self.stop()

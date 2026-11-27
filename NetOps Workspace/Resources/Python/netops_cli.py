"""NetOps Workspace CLI helper API (v1). Requires Paramiko and approved credentials."""
import re
import time
import os
import posixpath
import shlex


class NetOpsCliError(RuntimeError):
    pass


class NetOpsCli:
    def __init__(self, session, connect_timeout=90, command_timeout=30, quiet_time=0.45,
                 accept_unknown_host_keys=True):
        if not session.get("host"):
            raise ValueError("Session host is missing.")
        if not session.get("username") or not session.get("password"):
            raise ValueError("Session credentials are missing. Set RequiresCredentials=true and approve the run.")
        if str(session.get("protocol", "SSH")).upper() != "SSH":
            raise ValueError("NetOpsCli currently supports SSH sessions only.")
        try:
            import paramiko
        except ImportError as error:
            raise NetOpsCliError("Paramiko is missing. Install or reinstall the NetOps Python Runtime.") from error
        self.session = session
        self._paramiko = paramiko
        self._connect_timeout = connect_timeout
        self._accept_unknown_host_keys = accept_unknown_host_keys
        self.command_timeout = float(command_timeout)
        self.quiet_time = max(float(quiet_time), 0.1)
        self.client = paramiko.SSHClient()
        if accept_unknown_host_keys:
            self.client.set_missing_host_key_policy(paramiko.AutoAddPolicy())
        else:
            self.client.load_system_host_keys()
            self.client.set_missing_host_key_policy(paramiko.RejectPolicy())
        try:
            self.client.connect(session.get("connectHost") or session["host"], port=int(session.get("connectPort") or session.get("port") or 22),
                                username=session["username"], password=session["password"],
                                look_for_keys=False, allow_agent=False, timeout=connect_timeout,
                                banner_timeout=connect_timeout, auth_timeout=connect_timeout)
            self.channel = self.client.invoke_shell(width=240, height=1000)
            self.banner = self._read(2.0, self.quiet_time)
        except Exception as error:
            self.close()
            raise NetOpsCliError("SSH connection failed for {0}: {1}".format(session["host"], error)) from error

    def _read(self, timeout, quiet_time):
        deadline, quiet_deadline, chunks = time.monotonic() + float(timeout), None, []
        while time.monotonic() < deadline:
            if self.channel.recv_ready():
                chunks.append(self.channel.recv(65535).decode("utf-8", "replace"))
                quiet_deadline = time.monotonic() + quiet_time
            elif quiet_deadline is not None and time.monotonic() >= quiet_deadline:
                break
            elif self.channel.closed:
                break
            else:
                time.sleep(0.05)
        return "".join(chunks)

    def run(self, command, timeout=None, strip_echo=True, strip_prompt=True):
        command = str(command)
        if not command or "\r" in command or "\n" in command or "\x00" in command:
            raise ValueError("A CLI command must be one non-empty line.")
        try:
            self.channel.send(command + "\n")
            output = self._read(timeout or self.command_timeout, self.quiet_time)
        except Exception as error:
            raise NetOpsCliError("CLI command failed ({0}): {1}".format(command, error)) from error
        return self._clean(output, command, strip_echo, strip_prompt)

    def run_many(self, commands, timeout=None, stop_on_error=False):
        results = []
        for command in commands:
            output = self.run(command, timeout=timeout)
            results.append({"command": command, "output": output})
            if stop_on_error and re.search(r"(?im)^\s*(?:%|error\b|invalid\b|permission denied\b)", output):
                raise NetOpsCliError("Device rejected command {0}: {1}".format(command, output.strip()))
        return results

    def run_interactive(self, command, responses, timeout=None, strip_echo=True, strip_prompt=True):
        """Run a command and submit ordered prompt responses without logging them."""
        command = str(command)
        if not command or any(character in command for character in ("\r", "\n", "\x00")):
            raise ValueError("A CLI command must be one non-empty line.")
        try:
            self.channel.send(command + "\n")
            output = self._read(timeout or self.command_timeout, self.quiet_time)
            for response in responses:
                value = str(response)
                if any(character in value for character in ("\r", "\n", "\x00")):
                    raise ValueError("Interactive responses cannot contain line breaks or null characters.")
                self.channel.send(value + "\n")
                output += self._read(timeout or self.command_timeout, self.quiet_time)
        except Exception as error:
            raise NetOpsCliError("Interactive CLI command failed ({0}): {1}".format(command, error)) from error
        return self._clean(output, command, strip_echo, strip_prompt)

    def upload(self, local_path, remote_path, progress=None, create_directories=False):
        """Upload one file through NetOps' effective Direct/Relay connection route."""
        local_path = os.path.abspath(os.fspath(local_path))
        remote_path = self._remote_path(remote_path)
        if not os.path.isfile(local_path):
            raise FileNotFoundError("Local upload file was not found: {0}".format(local_path))
        try:
            with self.client.open_sftp() as sftp:
                if create_directories:
                    self._create_remote_directories(sftp, posixpath.dirname(remote_path))
                size = os.path.getsize(local_path)
                sftp.put(local_path, remote_path, callback=self._progress(progress, size), confirm=True)
            return {"direction": "upload", "localPath": local_path, "remotePath": remote_path,
                    "bytes": size}
        except Exception as error:
            raise NetOpsCliError("File upload failed ({0} -> {1}): {2}".format(local_path, remote_path, error)) from error

    def download(self, remote_path, local_path, progress=None, create_directories=True):
        """Download one file through NetOps' effective Direct/Relay connection route."""
        remote_path = self._remote_path(remote_path)
        local_path = os.path.abspath(os.fspath(local_path))
        try:
            parent = os.path.dirname(local_path)
            if create_directories and parent:
                os.makedirs(parent, exist_ok=True)
            with self.client.open_sftp() as sftp:
                size = int(sftp.stat(remote_path).st_size)
                sftp.get(remote_path, local_path, callback=self._progress(progress, size))
            return {"direction": "download", "localPath": local_path, "remotePath": remote_path,
                    "bytes": size}
        except Exception as error:
            raise NetOpsCliError("File download failed ({0} -> {1}): {2}".format(remote_path, local_path, error)) from error

    def scp_upload(self, local_path, remote_path, progress=None):
        """Upload one file with the SCP protocol through NetOps' effective route."""
        local_path = os.path.abspath(os.fspath(local_path))
        remote_path = self._remote_path(remote_path)
        if not os.path.isfile(local_path):
            raise FileNotFoundError("Local upload file was not found: {0}".format(local_path))
        name = self._scp_name(posixpath.basename(remote_path) or os.path.basename(local_path))
        size = os.path.getsize(local_path)
        channel = None
        transfer_client = None
        try:
            transfer_client = self._new_transfer_client()
            channel = transfer_client.get_transport().open_session()
            channel.settimeout(max(float(self._connect_timeout), 120.0))
            channel.exec_command("scp -t " + shlex.quote(remote_path))
            self._scp_ack(channel, "starting upload")
            channel.sendall("C0644 {0} {1}\n".format(size, name).encode("utf-8"))
            self._scp_ack(channel, "sending file header")
            sent = 0
            with open(local_path, "rb") as source:
                while True:
                    chunk = source.read(65536)
                    if not chunk:
                        break
                    channel.sendall(chunk)
                    sent += len(chunk)
                    self._report_progress(progress, sent, size)
            channel.sendall(b"\x00")
            self._scp_ack(channel, "finishing upload")
            return {"direction": "upload", "protocol": "SCP", "localPath": local_path,
                    "remotePath": remote_path, "bytes": size}
        except Exception as error:
            if isinstance(error, NetOpsCliError):
                raise
            raise NetOpsCliError("SCP upload failed ({0} -> {1}): {2}".format(local_path, remote_path, error)) from error
        finally:
            if channel is not None:
                try:
                    channel.close()
                except (EOFError, OSError):
                    pass
            if transfer_client is not None:
                try:
                    transfer_client.close()
                except (EOFError, OSError):
                    pass

    def scp_download(self, remote_path, local_path, progress=None, create_directories=True):
        """Download one file with the SCP protocol through NetOps' effective route."""
        remote_path = self._remote_path(remote_path)
        local_path = os.path.abspath(os.fspath(local_path))
        channel = None
        transfer_client = None
        try:
            parent = os.path.dirname(local_path)
            if create_directories and parent:
                os.makedirs(parent, exist_ok=True)
            transfer_client = self._new_transfer_client()
            channel = transfer_client.get_transport().open_session()
            channel.settimeout(max(float(self._connect_timeout), 120.0))
            channel.exec_command("scp -f " + shlex.quote(remote_path))
            channel.sendall(b"\x00")
            header = self._scp_line(channel)
            while header.startswith(b"T"):
                channel.sendall(b"\x00")
                header = self._scp_line(channel)
            if header[:1] in (b"\x01", b"\x02"):
                raise NetOpsCliError("SCP download was rejected: " + header[1:].decode("utf-8", "replace").strip())
            if not header.startswith(b"C"):
                raise NetOpsCliError("Unexpected SCP response: " + header.decode("utf-8", "replace").strip())
            parts = header.decode("utf-8", "replace").rstrip("\n").split(" ", 2)
            if len(parts) != 3:
                raise NetOpsCliError("Invalid SCP file header.")
            size = int(parts[1])
            channel.sendall(b"\x00")
            received = 0
            with open(local_path, "wb") as target:
                while received < size:
                    chunk = channel.recv(min(65536, size - received))
                    if not chunk:
                        raise NetOpsCliError("SCP connection closed before the file was complete.")
                    target.write(chunk)
                    received += len(chunk)
                    self._report_progress(progress, received, size)
            self._scp_ack(channel, "finishing download")
            channel.sendall(b"\x00")
            return {"direction": "download", "protocol": "SCP", "localPath": local_path,
                    "remotePath": remote_path, "bytes": size}
        except Exception as error:
            if isinstance(error, NetOpsCliError):
                raise
            raise NetOpsCliError("SCP download failed ({0} -> {1}): {2}".format(remote_path, local_path, error)) from error
        finally:
            if channel is not None:
                try:
                    channel.close()
                except (EOFError, OSError):
                    pass
            if transfer_client is not None:
                try:
                    transfer_client.close()
                except (EOFError, OSError):
                    pass

    def _new_transfer_client(self):
        """Open a dedicated SSH connection while the interactive CLI shell remains active."""
        client = self._paramiko.SSHClient()
        if self._accept_unknown_host_keys:
            client.set_missing_host_key_policy(self._paramiko.AutoAddPolicy())
        else:
            client.load_system_host_keys()
            client.set_missing_host_key_policy(self._paramiko.RejectPolicy())
        session = self.session
        client.connect(session.get("connectHost") or session["host"], port=int(session.get("connectPort") or session.get("port") or 22),
                       username=session["username"], password=session["password"], look_for_keys=False, allow_agent=False,
                       timeout=self._connect_timeout, banner_timeout=self._connect_timeout, auth_timeout=self._connect_timeout)
        return client

    @staticmethod
    def _scp_name(value):
        name = str(value)
        if not name or any(character in name for character in ("/", "\\", "\r", "\n", "\x00")):
            raise ValueError("The SCP target must contain a valid file name.")
        return name

    @staticmethod
    def _scp_line(channel):
        data = bytearray()
        while not data.endswith(b"\n"):
            chunk = channel.recv(1)
            if not chunk:
                raise NetOpsCliError("SCP connection closed while waiting for a response.")
            data.extend(chunk)
            if len(data) > 65536:
                raise NetOpsCliError("SCP response exceeded the supported size.")
        return bytes(data)

    @classmethod
    def _scp_ack(cls, channel, operation):
        code = channel.recv(1)
        if code == b"\x00":
            return
        if not code:
            raise NetOpsCliError("SCP connection closed while {0}.".format(operation))
        message = cls._scp_line(channel).decode("utf-8", "replace").strip()
        raise NetOpsCliError("SCP error while {0}: {1}".format(operation, message or "unknown error"))

    @staticmethod
    def _report_progress(callback, transferred, total):
        if callback is not None:
            percent = int(min(100, transferred * 100 / total)) if total else 0
            callback(int(transferred), int(total), percent)

    @staticmethod
    def _remote_path(value):
        path = str(value or "").strip().replace("\\", "/")
        if not path or "\x00" in path:
            raise ValueError("A non-empty remote file path is required.")
        return path

    @staticmethod
    def _progress(callback, expected_size):
        if callback is None:
            return None
        def report(transferred, total):
            effective_total = int(total or expected_size or 0)
            NetOpsCli._report_progress(callback, transferred, effective_total)
        return report

    @staticmethod
    def _create_remote_directories(sftp, directory):
        if not directory or directory == ".":
            return
        current = "/" if directory.startswith("/") else ""
        for part in directory.split("/"):
            if not part:
                continue
            current = posixpath.join(current, part)
            try:
                sftp.stat(current)
            except IOError:
                sftp.mkdir(current)

    def enable(self, password=None, timeout=None):
        output = self.run("enable", timeout=timeout, strip_prompt=False)
        if re.search(r"(?i)password\s*:\s*$", output):
            secret = self.session.get("password") if password is None else password
            if not secret:
                raise NetOpsCliError("Enable password was requested but is empty.")
            self.channel.send(str(secret) + "\n")
            output += self._read(timeout or self.command_timeout, self.quiet_time)
        return self._clean(output, "enable", True, True)

    @staticmethod
    def _clean(output, command, strip_echo, strip_prompt):
        text = output.replace("\r\n", "\n").replace("\r", "\n")
        lines = text.splitlines()
        if strip_echo and lines and lines[0].strip() == command.strip():
            lines.pop(0)
        if strip_prompt and lines and re.match(r"^\s*\S+(?:\([^)]*\))?[#>]\s*$", lines[-1]):
            lines.pop()
        return "\n".join(lines).strip("\n")

    def close(self):
        try:
            if getattr(self, "channel", None) is not None:
                self.channel.close()
        finally:
            if getattr(self, "client", None) is not None:
                self.client.close()

    def __enter__(self):
        return self

    def __exit__(self, exc_type, exc_value, traceback):
        self.close()

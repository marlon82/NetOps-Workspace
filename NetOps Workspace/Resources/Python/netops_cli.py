"""NetOps Workspace CLI helper API (v1). Requires Paramiko and approved credentials."""
import re
import time
import os
import posixpath


class NetOpsCliError(RuntimeError):
    pass


class NetOpsCli:
    def __init__(self, session, connect_timeout=20, command_timeout=30, quiet_time=0.45,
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
            percent = int(min(100, transferred * 100 / effective_total)) if effective_total else 0
            callback(int(transferred), effective_total, percent)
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

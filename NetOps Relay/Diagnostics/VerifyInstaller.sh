#!/usr/bin/env bash
set -euo pipefail
umask 077
installer=$1
root=$(mktemp -d /tmp/netops-relay-validation.XXXXXXXX)
port=$(python3 -c 'import socket; s=socket.socket(); s.bind(("127.0.0.1",0)); print(s.getsockname()[1]); s.close()')
pid=''
fake_pid=''
trap 'if [[ -n $pid ]]; then kill "$pid" 2>/dev/null || true; wait "$pid" 2>/dev/null || true; fi; if [[ -n $fake_pid ]]; then kill "$fake_pid" 2>/dev/null || true; wait "$fake_pid" 2>/dev/null || true; fi' EXIT
printf '%s\n' 'validation-pfx-password' | bash "$installer" --root "$root" --hostname 127.0.0.1 --targets 127.0.0.1/32 --api-port "$port" --pfx-password-stdin > "$root/install.log"
test -x "$root/opt/netops-relay/NetOps.Relay"
test -f "$root/etc/systemd/system/netops-relay.service"
test -f "$root/etc/netops-relay/server.key"
test -f "$root/etc/netops-relay/netops-client.pfx"
[[ $(stat -c %a "$root/etc/netops-relay/netops-client.pfx") == 600 ]]
echo 'PASS Linux installer creates executable, service unit, TLS and registered client certificate'
config_hash=$(sha256sum "$root/etc/netops-relay/appsettings.json" | cut -d' ' -f1)
client_hash=$(sha256sum "$root/etc/netops-relay/netops-client.pfx" | cut -d' ' -f1)
bash "$installer" --root "$root" > "$root/upgrade.log"
[[ $(sha256sum "$root/etc/netops-relay/appsettings.json" | cut -d' ' -f1) == "$config_hash" ]]
[[ $(sha256sum "$root/etc/netops-relay/netops-client.pfx" | cut -d' ' -f1) == "$client_hash" ]]
echo 'PASS upgrade preserves configuration and client identity'
printf '%s\n' 'validation-pfx-password' | bash "$installer" --root "$root/automatic" --targets 127.0.0.1/32 --api-port "$port" --pfx-password-stdin > "$root/auto.log"
python3 - "$root/automatic/etc/netops-relay/server.crt" "$root/automatic/etc/netops-relay/connection-info.txt" <<'PY'
import ssl, socket, sys
cert = ssl._ssl._test_decode_cert(sys.argv[1])
names = cert['subjectAltName']
assert ('DNS', socket.gethostname()) in names
assert any(kind == 'IP Address' and value != '127.0.0.1' for kind, value in names)
info = open(sys.argv[2]).read()
assert 'Relay API: https://' in info and 'Server certificate SHA-256:' in info
PY
echo 'PASS automatic setup uses existing Linux hostname/IPs and saves Windows connection details'
closed_port=$(python3 -c 'import socket; s=socket.socket(); s.bind(("127.0.0.1",0)); print(s.getsockname()[1]); s.close()')
xiq_port=$(python3 -c 'import socket; s=socket.socket(); s.bind(("127.0.0.1",0)); print(s.getsockname()[1]); s.close()')
cat > "$root/fake-xiq.py" <<'PY'
import http.server, ssl, sys
class Handler(http.server.BaseHTTPRequestHandler):
    def do_GET(self):
        body=b'{"data":{"network":{"devices":[]},"administration":{"profiles":[]}}}'
        self.send_response(200); self.send_header('Content-Type','application/json'); self.send_header('Content-Length',str(len(body))); self.end_headers(); self.wfile.write(body)
    def log_message(self, *args): pass
server=http.server.HTTPServer(('127.0.0.1',int(sys.argv[3])),Handler)
context=ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER); context.load_cert_chain(sys.argv[1],sys.argv[2]); server.socket=context.wrap_socket(server.socket,server_side=True)
server.handle_request()
PY
python3 "$root/fake-xiq.py" "$root/etc/netops-relay/server.crt" "$root/etc/netops-relay/server.key" "$xiq_port" > "$root/fake-xiq.log" 2>&1 &
fake_pid=$!
Relay__TcpPorts__0="$closed_port" Relay__XiqSeApiPorts__0="$xiq_port" "$root/opt/netops-relay/NetOps.Relay" --contentRoot "$root/etc/netops-relay" > "$root/service.log" 2>&1 &
pid=$!
ready=0
for iteration in $(seq 1 30); do
  if curl --silent --show-error --fail --cacert "$root/etc/netops-relay/server.crt" --cert-type P12 --cert "$root/etc/netops-relay/netops-client.pfx:validation-pfx-password" "https://127.0.0.1:$port/v1/capabilities" > "$root/capabilities.json" 2>/dev/null; then ready=1; break; fi
  sleep 0.2
done
[[ $ready == 1 ]] || { cat "$root/service.log" >&2; exit 1; }
python3 - "$root/capabilities.json" <<'PY'
import json, sys
info = json.load(open(sys.argv[1]))
assert info['protocolVersion'] == 1
assert info['relayVersion'] == '0.1.40'
assert info['operatingSystem']
assert 'xiq-se-sync' in info['features']
assert 'xiq-se-query' in info['features']
assert 'topology-discovery' in info['features']
assert 'image-distribution' in info['features']
PY
echo 'PASS installed Linux service runs and accepts the generated client through mutual TLS'
curl --silent --show-error --fail --cacert "$root/etc/netops-relay/server.crt" --cert-type P12 --cert "$root/etc/netops-relay/netops-client.pfx:validation-pfx-password" -H 'Content-Type: application/json' --data "{\"target\":\"127.0.0.1\",\"port\":$xiq_port,\"username\":\"test\",\"password\":\"secret\",\"acceptSelfSignedCertificate\":true,\"query\":\"{ network { devices { ip } } }\"}" "https://127.0.0.1:$port/v1/xiq-se/query" > "$root/xiq-result.json"
python3 - "$root/xiq-result.json" <<'PY'
import json, sys
result=json.load(open(sys.argv[1]))
assert result['statusCode'] == 200
assert json.loads(result['content'])['data']['network']['devices'] == []
PY
wait "$fake_pid"; fake_pid=''
echo 'PASS Relay executes the XIQ-SE HTTPS query locally and returns its GraphQL payload'
if curl --silent --fail --cacert "$root/etc/netops-relay/server.crt" "https://127.0.0.1:$port/v1/capabilities" > /dev/null 2>&1; then echo 'FAIL anonymous TLS accepted' >&2; exit 1; fi
echo 'PASS installed Linux service rejects clients without a certificate'
status=$(curl --silent --cacert "$root/etc/netops-relay/server.crt" --cert-type P12 --cert "$root/etc/netops-relay/netops-client.pfx:validation-pfx-password" -H 'Content-Type: application/json' --data '{"target":"127.0.0.2","timeoutMilliseconds":100}' -o /dev/null -w '%{http_code}' "https://127.0.0.1:$port/v1/ping")
[[ $status == 403 ]]
echo 'PASS installed Linux service enforces target-network allowlist'
for scenario in dns_failed connection_refused; do
  target=127.0.0.1
  [[ $scenario != dns_failed ]] || target=netops-test.invalid
  status=$(curl --silent --show-error --max-time 20 --http1.1 --cacert "$root/etc/netops-relay/server.crt" --cert-type P12 --cert "$root/etc/netops-relay/netops-client.pfx:validation-pfx-password" -H 'Connection: Upgrade' -H 'Upgrade: websocket' -H 'Sec-WebSocket-Version: 13' -H 'Sec-WebSocket-Key: dGhlIHNhbXBsZSBub25jZQ==' -D "$root/$scenario.headers" -o /dev/null -w '%{http_code}' "https://127.0.0.1:$port/v1/tcp?target=$target&port=$closed_port")
  [[ $status == 502 ]]
  grep -qi "X-NetOps-Relay-Error: $scenario" "$root/$scenario.headers"
  grep -q "reason=$scenario" "$root/service.log"
  echo "PASS Linux WebSocket upgrade returns safe $scenario diagnosis and audit reason"
done
cp -- "$installer" "$root/tampered.run"
printf x >> "$root/tampered.run"
if bash "$root/tampered.run" --help > "$root/tamper.log" 2>&1; then echo 'FAIL corrupted installer accepted' >&2; exit 1; fi
echo 'PASS installer rejects a modified payload'
if bash "$installer" --root /tmp/../.. > "$root/root-escape.log" 2>&1; then echo 'FAIL root prefix accepted' >&2; exit 1; fi
grep -q -- '--root must not resolve to the system root' "$root/root-escape.log"
echo 'PASS isolated installation rejects a prefix resolving to system root'
if printf 'short\n' | "$root/opt/netops-relay/NetOps.Relay" --initialize --config-dir "$root/invalid" --image-dir "$root/invalid-images" --hostname 127.0.0.1 --targets 127.0.0.1/32 > "$root/invalid.log" 2>&1; then echo 'FAIL short PFX password accepted' >&2; exit 1; fi
test ! -f "$root/invalid/appsettings.json"
echo 'PASS invalid bootstrap credentials leave no active configuration'
if grep -q 'validation-pfx-password' "$root/install.log" "$root/upgrade.log" "$root/service.log"; then echo 'FAIL secret in logs' >&2; exit 1; fi
echo 'PASS installer and service do not log PFX password'
kill "$pid"; wait "$pid" 2>/dev/null || true; pid=''
touch "$root/unrelated-sentinel"
cp "$root/opt/netops-relay/uninstall.sh" "$root/uninstall-copy.sh"
bash "$installer" --uninstall --root "$root" --yes > "$root/uninstall.log"
for path in opt/netops-relay etc/netops-relay var/lib/netops-relay etc/systemd/system/netops-relay.service; do test ! -e "$root/$path"; done
test -f "$root/unrelated-sentinel"
echo 'PASS uninstall removes all managed files and preserves unrelated data'
bash "$root/uninstall-copy.sh" --root "$root" --yes > /dev/null
echo 'PASS uninstall is idempotent'
mkdir -p "$root/redirect/opt" "$root/outside"
touch "$root/outside/preserve"
ln -s "$root/outside" "$root/redirect/opt/netops-relay"
if bash "$root/uninstall-copy.sh" --root "$root/redirect" --yes > "$root/redirect.log" 2>&1; then echo 'FAIL redirected removal accepted'; exit 1; fi
test -f "$root/outside/preserve"
echo 'PASS uninstall rejects redirected paths before deleting anything'
if bash "$root/uninstall-copy.sh" --root /tmp/../.. --yes >/dev/null 2>&1; then echo 'FAIL system root removal accepted'; exit 1; fi
echo 'PASS uninstall rejects system root'
echo 'VERIFIED 17 Linux installer checks (Ubuntu WSL; isolated prefix, no real system changes)'
printf 'Validation files: %s\n' "$root"

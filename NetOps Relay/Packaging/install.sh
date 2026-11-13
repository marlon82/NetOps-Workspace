#!/usr/bin/env bash
set -euo pipefail
umask 077

usage() {
  cat <<'HELP'
NetOps Relay installer (Linux x64, systemd)
sudo bash NetOpsRelay-0.1.28-linux-x64.run
sudo bash NetOpsRelay-0.1.28-linux-x64.run --targets 10.20.0.0/16

Options:
  --hostname NAME         Optional preferred endpoint; existing names/IPs are detected automatically
  --targets CIDRS         Comma-separated permitted device networks (required)
  --client-networks CIDRS Optional source-IP allowlist for Windows clients
  --api-port PORT         HTTPS port (default 7443)
  --no-start              Install and configure without enabling/starting service
  --pfx-password-stdin    Read the client PFX password from stdin (never an argument)
  --root DIRECTORY       Isolated installation prefix; skips accounts/systemd (testing)
  --uninstall [--yes]     Remove the installed relay and all managed data
  --help                  Show this help

Existing configuration and certificates are retained during upgrades.
DNS names and IP addresses are read from existing Linux configuration, never changed.
The installer does not change your firewall. TCP 7443 must be permitted as appropriate.
HELP
}

if [[ ${1:-} == --uninstall ]]; then exec bash "$(dirname -- "${BASH_SOURCE[0]}")/uninstall.sh" "${@:2}"; fi
hostname_value='' targets='' client_networks='' api_port=7443 prefix='' start_service=1 password_stdin=0
while (($#)); do
  case "$1" in
    --hostname|--targets|--client-networks|--api-port|--root)
      (($# >= 2)) || { echo 'Missing option value.' >&2; exit 2; }
      case "$1" in
        --hostname) hostname_value=$2;; --targets) targets=$2;;
        --client-networks) client_networks=$2;; --api-port) api_port=$2;; --root) prefix=$2;;
      esac
      shift 2;;
    --no-start) start_service=0; shift;;
    --pfx-password-stdin) password_stdin=1; shift;;
    --help|-h) usage; exit 0;;
    *) echo 'Unknown installer option.' >&2; usage >&2; exit 2;;
  esac
done

[[ $(uname -m) == x86_64 ]] || { echo 'This package requires Linux x64.' >&2; exit 1; }
source_dir=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd -P)
for command in install sha256sum; do command -v "$command" >/dev/null || { echo "Missing prerequisite: $command" >&2; exit 1; }; done
(cd "$source_dir" && sha256sum --check --status SHA256SUMS) || { echo 'Payload verification failed.' >&2; exit 1; }

if [[ -n $prefix ]]; then
  [[ $prefix == /* && $prefix != / ]] || { echo '--root must be an absolute isolated directory.' >&2; exit 2; }
  prefix=$(realpath -m -- "$prefix")
  [[ $prefix != / ]] || { echo '--root must not resolve to the system root.' >&2; exit 2; }
  start_service=0
else
  ((EUID == 0)) || { echo 'Run the installer with sudo.' >&2; exit 1; }
  command -v systemctl >/dev/null && [[ -d /run/systemd/system ]] || { echo 'A running systemd installation is required.' >&2; exit 1; }
fi

app_dir="$prefix/opt/netops-relay" config_dir="$prefix/etc/netops-relay" state_dir="$prefix/var/lib/netops-relay" unit_dir="$prefix/etc/systemd/system"
fresh=0
[[ -f $config_dir/appsettings.json ]] || fresh=1
if ((fresh)); then
  if [[ -z $targets ]]; then
    [[ -t 0 ]] || { echo '--targets is required for unattended first installation.' >&2; exit 2; }
    read -r -p 'Permitted device CIDRs, comma-separated: ' targets
  fi
  if ((password_stdin)); then
    IFS= read -r pfx_password || { echo 'PFX password input is missing.' >&2; exit 2; }
  else
    [[ -t 0 ]] || { echo 'Use --pfx-password-stdin for unattended installation.' >&2; exit 2; }
    read -r -s -p 'New Windows-client PFX password (at least 12 characters): ' pfx_password; printf '\n'
    read -r -s -p 'Repeat PFX password: ' confirmation; printf '\n'
    [[ $pfx_password == "$confirmation" ]] || { echo 'PFX passwords differ.' >&2; exit 2; }; unset confirmation
  fi
  [[ ${#pfx_password} -ge 12 ]] || { echo 'PFX password must have at least 12 characters.' >&2; exit 2; }
fi

created_user=0 created_group=0
if [[ -z $prefix ]]; then
  # Migrate ownership metadata for releases before 0.1.5 only when the original
  # installation and its locked, dedicated system account can be identified.
  if [[ ! -f $app_dir/.account-ownership && -f $app_dir/NetOps.Relay && -f $config_dir/appsettings.json && -f $unit_dir/netops-relay.service ]] &&
     grep -qx 'User=netops-relay' "$unit_dir/netops-relay.service" &&
     grep -qx 'ExecStart=/opt/netops-relay/NetOps.Relay --contentRoot /etc/netops-relay' "$unit_dir/netops-relay.service"; then
    legacy_entry=$(getent passwd netops-relay || true)
    IFS=: read -r legacy_name _ legacy_uid legacy_gid _ legacy_home legacy_shell <<< "$legacy_entry"
    if [[ $legacy_name == netops-relay && $legacy_home == /var/lib/netops-relay && ( $legacy_shell == /usr/sbin/nologin || $legacy_shell == /sbin/nologin ) && $legacy_uid =~ ^[0-9]+$ ]] && ((legacy_uid > 0 && legacy_uid < 1000)); then
      created_user=1
      [[ $(getent group netops-relay | cut -d: -f3) == "$legacy_gid" ]] && created_group=1
    fi
  fi
  getent group netops-relay >/dev/null || { groupadd --system netops-relay; created_group=1; }
  id netops-relay >/dev/null 2>&1 || { useradd --system --gid netops-relay --home-dir /var/lib/netops-relay --shell /usr/sbin/nologin netops-relay; created_user=1; }
fi
install -d -m 0755 "$app_dir" "$unit_dir"
install -m 0755 "$source_dir/uninstall.sh" "$app_dir/uninstall.sh"
if [[ ! -f $app_dir/.account-ownership ]]; then printf 'user=%s\ngroup=%s\n' "$created_user" "$created_group" > "$app_dir/.account-ownership"; fi
install -d -m 0750 "$config_dir"
install -d -m 0700 "$state_dir" "$state_dir/images"
install -m 0755 "$source_dir/NetOps.Relay" "$app_dir/NetOps.Relay.new"
if ((fresh)); then
  printf '%s\n' "$pfx_password" | "$app_dir/NetOps.Relay.new" --initialize --config-dir "$config_dir" --image-dir "$state_dir/images" --hostname "$hostname_value" --targets "$targets" --client-networks "$client_networks" --api-port "$api_port"
  unset pfx_password
fi
mv -f -- "$app_dir/NetOps.Relay.new" "$app_dir/NetOps.Relay"
install -m 0644 "$source_dir/netops-relay.service" "$unit_dir/netops-relay.service"
if [[ -z $prefix ]]; then
  chown root:netops-relay "$config_dir" "$config_dir/appsettings.json" "$config_dir/server.crt" "$config_dir/server.key"
  chmod 0640 "$config_dir/appsettings.json" "$config_dir/server.crt" "$config_dir/server.key"
  if [[ -f $config_dir/netops-client.pfx ]]; then chown root:root "$config_dir/netops-client.pfx"; chmod 0600 "$config_dir/netops-client.pfx"; fi
  chown netops-relay:netops-relay "$state_dir" "$state_dir/images"
  systemctl daemon-reload
  if ((start_service)); then systemctl enable netops-relay; systemctl restart netops-relay; systemctl is-active --quiet netops-relay; fi
fi
printf 'NetOps Relay installed in %s\n' "$app_dir"
printf 'Configuration: %s/appsettings.json\n' "$config_dir"
if ((fresh)); then printf 'Transfer %s/netops-client.pfx securely to Windows; keep its export password separate.\n' "$config_dir"; fi
if [[ -f $config_dir/connection-info.txt ]]; then printf 'Windows connection details: %s/connection-info.txt\n' "$config_dir"; fi
if [[ -z $prefix && $start_service == 1 ]]; then printf 'Service active. Logs: sudo journalctl -u netops-relay\n'; fi

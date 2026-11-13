#!/usr/bin/env bash
set -euo pipefail
prefix='' confirmed=0
while (($#)); do
  case "$1" in
    --root) (($# >= 2)) || exit 2; prefix=$2; shift 2;;
    --yes) confirmed=1; shift;;
    --help|-h) echo 'sudo bash /opt/netops-relay/uninstall.sh [--yes]'; echo 'Removes the service, dedicated account, configuration, certificates and cached images.'; exit 0;;
    *) echo 'Unknown uninstall option.' >&2; exit 2;;
  esac
done
if [[ -n $prefix ]]; then
  [[ $prefix == /* ]] || exit 2
  prefix=$(realpath -m -- "$prefix")
  [[ $prefix != / ]] || { echo 'Unsafe installation root.' >&2; exit 2; }
else
  ((EUID == 0)) || { echo 'Run with sudo.' >&2; exit 1; }
fi
# Resolve every parent before any mutation. Never traverse a redirected managed path.
paths=("$prefix/opt/netops-relay" "$prefix/etc/netops-relay" "$prefix/var/lib/netops-relay" "$prefix/etc/systemd/system/netops-relay.service" "$prefix/etc/systemd/system/netops-relay.service.d")
for path in "${paths[@]}"; do
  [[ $(realpath -m -- "$path") == "$path" ]] || { echo "Refusing redirected path: $path" >&2; exit 1; }
  if [[ -d $path ]] && findmnt -rn -o TARGET | awk -v p="$path" '$0 == p || index($0,p"/") == 1 { found=1 } END { exit !found }'; then
    echo "Refusing mounted installation data: $path" >&2; exit 1
  fi
done
printf 'Permanently removes NetOps Relay service, configuration, certificates and all cached images under:\n'
printf '  %s\n' "${paths[@]}"
if ((!confirmed)); then
  [[ -t 0 ]] || { echo 'Use --yes for unattended removal.' >&2; exit 2; }
  read -r -p 'Type REMOVE to continue: ' answer
  [[ $answer == REMOVE ]] || exit 2
fi
remove_user=0 remove_group=0
if [[ -z $prefix ]]; then
  # Only remove an identity dedicated to this installation; never an adopted account.
  marker=/opt/netops-relay/.account-ownership
  if [[ -f $marker && ! -L $marker ]]; then
    grep -qx 'user=1' "$marker" && remove_user=1 || true
    grep -qx 'group=1' "$marker" && remove_group=1 || true
  fi
  if ((remove_user)) && getent passwd netops-relay >/dev/null; then
    entry=$(getent passwd netops-relay)
    IFS=: read -r _ _ uid gid _ home shell <<< "$entry"
    [[ $home == /var/lib/netops-relay && ( $shell == /usr/sbin/nologin || $shell == /sbin/nologin ) && $uid != 0 ]] || { echo 'Service account changed; refusing removal.' >&2; exit 1; }
  fi
  if [[ -f /etc/systemd/system/netops-relay.service ]]; then
    systemctl stop netops-relay.service
    systemctl disable netops-relay.service
  fi
  if ((remove_user)) && getent passwd netops-relay >/dev/null; then userdel netops-relay; fi
  if ((remove_group)) && getent group netops-relay >/dev/null; then
    group_id=$(getent group netops-relay | cut -d: -f3)
    members=$(getent group netops-relay | cut -d: -f4)
    if [[ -z $members ]] && ! getent passwd | awk -F: -v gid="$group_id" '$4==gid {found=1} END {exit !found}'; then groupdel netops-relay; else echo 'Keeping group used by other accounts.'; fi
  fi
fi
for path in "${paths[@]}"; do rm -rf --one-file-system -- "$path"; done
if [[ -z $prefix ]]; then systemctl daemon-reload; systemctl reset-failed netops-relay.service 2>/dev/null || true; fi
echo 'NetOps Relay removed. Shared system journal entries and copies exported outside the installation are retained.'

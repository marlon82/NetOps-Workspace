#!/usr/bin/env bash
set -euo pipefail
archive_hash='@PAYLOAD_SHA256@'
payload_line=$(awk '/^__NETOPS_PAYLOAD__$/ {print NR + 1; exit}' "$0")
[[ -n $payload_line ]] || { echo 'Installer payload is missing.' >&2; exit 1; }
for command in sha256sum tar xz mktemp; do command -v "$command" >/dev/null || { echo "Missing prerequisite: $command" >&2; exit 1; }; done
actual_hash=$(tail -n "+$payload_line" "$0" | sha256sum | awk '{print $1}')
[[ $actual_hash == "$archive_hash" ]] || { echo 'Installer checksum verification failed.' >&2; exit 1; }
temporary=$(mktemp -d "${TMPDIR:-/tmp}/netops-relay.XXXXXXXX")
trap 'rm -rf -- "$temporary"' EXIT
tail -n "+$payload_line" "$0" | tar -xJf - --no-same-owner -C "$temporary"
bash "$temporary/install.sh" "$@"
exit 0
__NETOPS_PAYLOAD__

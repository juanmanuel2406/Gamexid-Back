#!/usr/bin/env bash
set -euo pipefail
cd /opt/gamexid
previous=$(readlink -f current)
target="releases/${1:?Indicá una versión o rollback}"
if [[ "$1" = rollback ]]; then target=$(readlink -f previous); fi
target=$(realpath -e "$target")
[[ "$target" == /opt/gamexid/releases/* && -x "$target/api/Gamexid.Api" && -f "$target/web/index.html" ]]
switch_release() {
  ln -sfn "$1" current.next
  mv -Tf current.next current
  systemctl restart gamexid-api
}
if ! switch_release "$target" || ! curl -fsS --retry 8 --retry-connrefused http://127.0.0.1:5099/api/health/live; then
  switch_release "$previous"
  exit 1
fi
ln -sfn "$previous" previous

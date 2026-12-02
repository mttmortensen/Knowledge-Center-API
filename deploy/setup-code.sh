#!/usr/bin/env bash
#
# Print a one-time setup code for enrolling a passkey on Knowledge Center. Runs the
# deployed API's CLI on MRTN-LAPPS against the production database:
#
#     ./deploy/setup-code.sh            # the only user (creates "matt" if there are none)
#     ./deploy/setup-code.sh matt       # a named user
#
# Then on the device: https://kc.mortensens.cc/login → "Use a setup code" → enter it →
# Face ID / Windows Hello / fingerprint. A code works once and expires in 48 hours.
# Once signed in, more devices can be added from the Passkeys page without this script.

set -euo pipefail

HOST="${HOST:-matt@10.0.0.232}"
API_DIR="${API_DIR:-/home/matt/Knowledge-Center-API}"

name=""
if [ $# -ge 1 ] && [ -n "$1" ]; then
    name=$(printf '%q' "$1")
fi

ssh "$HOST" "set -euo pipefail
    cd '$API_DIR/bin/publish'
    # Read the env file the way systemd does: KEY=value lines, no shell parsing (the
    # connection string's semicolons would end a command if it were sourced).
    while IFS= read -r line; do
        case \"\$line\" in ''|'#'*) continue ;; esac
        export \"\${line%%=*}=\${line#*=}\"
    done < '$API_DIR/kc-api.env'
    ASPNETCORE_ENVIRONMENT=Production /home/matt/.dotnet/dotnet Knowledge-Center-API.dll setup-code $name"

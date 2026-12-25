#!/usr/bin/env bash
set -euo pipefail
REPO="$(cd "$(dirname "$0")/.." && pwd)"
. "$REPO/tools/unity-sdk.sh"
lock_shared_sdk "$@"
prepare_shared_sdk
ASSEMBLY="${1:-$REPO/build/DrivenRides/DrivenRides.dll}"
LOG="$REPO/build/logs/check-route-line.log"
"$UNITY" -batchmode -nographics -projectPath "$SDK" -buildTarget Win64 \
    -executeMethod DrivenRides.BuildEditor.RouteLineChecks.Run -routeAssembly "$ASSEMBLY" -logFile "$LOG" \
    || { tail -60 "$LOG" >&2; exit 1; }
grep 'DrivenRidesRouteLineChecks' "$LOG"

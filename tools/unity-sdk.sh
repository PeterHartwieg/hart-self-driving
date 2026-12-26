#!/usr/bin/env bash
SDK_URL="https://github.com/hovgaardgames/bigambitions.git"
SDK_COMMIT="1e03ddd5071b77a32cfd8bba89f0c130ba6c7d73"
GAME_DLLS="${BA_GAME_DLLS:-$REPO/build/game-dlls}"
case "$(uname -s)" in
  MINGW*|MSYS*|CYGWIN*)
    SHARED_SDK=1
    SDK="$(cygpath -m "${BA_SDK:-$LOCALAPPDATA/DrivenRides/sdk-${SDK_COMMIT:0:12}}")"
    UNITY="${UNITY:-C:/Program Files/Unity/Hub/Editor/2022.3.62f2/Editor/Unity.exe}" ;;
  *)
    SHARED_SDK=0
    SDK="${BA_SDK:-$REPO/build/sdk}"
    UNITY="${UNITY:-/Applications/Unity/Hub/Editor/2022.3.62f2/Unity.app/Contents/MacOS/Unity}" ;;
esac

lock_shared_sdk() {
  if [ "$SHARED_SDK" = 0 ] || [ "${DR_SDK_LOCKED:-}" = "$SDK" ]; then return 0; fi
  local status=0
  DR_SDK_LOCKED="$SDK" python3 "$REPO/tools/shared-sdk.py" lock "$SDK" \
    "$(cygpath -m "$BASH")" "$REPO/tools/$(basename "$0")" "$@" || status=$?
  exit "$status"
}

prepare_shared_sdk() {
  if [ "$SHARED_SDK" = 0 ]; then return 0; fi
  [ -f "$GAME_DLLS/BigAmbitions.dll" ] || { echo "Game DLLs not found in $GAME_DLLS; set BA_GAME_DLLS" >&2; exit 1; }
  python3 "$REPO/tools/shared-sdk.py" prepare --sdk "$SDK" --url "$SDK_URL" --commit "$SDK_COMMIT" \
    --game-dlls "$GAME_DLLS" --mod "$REPO/unity/DrivenRides" --editor "$REPO/unity/BuildEditor"
  python3 "$REPO/tools/write-dll-metas.py" "$SDK/Assets/_BaDependencies/GameDlls"
}

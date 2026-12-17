#!/usr/bin/env bash
# Rebuilds every piece of generated game content from Assets/unity models in one
# go: buses, stops, fuel stations, roads, depots, city props, traffic, street
# furniture, buildings, pedestrians and footway paving, then relinks the routes.
# The same as Tools > RealBus > Build Everything in the editor.
#
# Close the Unity editor first: a project can only be open in one Unity at a time.
# Usage: tools/build_everything.sh
set -euo pipefail

PROJECT_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
UNITY_EDITOR="${REALBUS_UNITY_BIN:-/home/drac/Unity/Hub/Editor/6000.6.0f1/Editor/Unity}"
UNITY_XML_COMPAT="$(dirname "${UNITY_EDITOR}")/Data/PlaybackEngines/AndroidPlayer/NDK/toolchains/llvm/prebuilt/linux-x86_64/lib/libxml2.so.2"
LOG_FILE="${PROJECT_ROOT}/Logs/build_everything.log"

if [[ ! -x "${UNITY_EDITOR}" ]]; then
  echo "Unity editor not found: ${UNITY_EDITOR} (set REALBUS_UNITY_BIN)" >&2
  exit 1
fi
if [[ -f "${PROJECT_ROOT}/Temp/UnityLockfile" ]] && pgrep -f "projectPath ${PROJECT_ROOT}" >/dev/null; then
  echo "The project is open in Unity. Close the editor, or use Tools > RealBus > Build Everything there." >&2
  exit 1
fi
if [[ -f "${UNITY_XML_COMPAT}" ]]; then
  export LD_PRELOAD="${UNITY_XML_COMPAT}${LD_PRELOAD:+:${LD_PRELOAD}}"
fi
mkdir -p "$(dirname "${LOG_FILE}")"

echo "Building everything (log: ${LOG_FILE}) ..."
status=0
"${UNITY_EDITOR}" -batchmode -nographics -projectPath "${PROJECT_ROOT}" \
  -executeMethod BuildEverything.RunBatch -logFile "${LOG_FILE}" || status=$?
grep "\[BuildEverything\]" "${LOG_FILE}" | sed 's/^\[BuildEverything\] //' || true
exit "${status}"

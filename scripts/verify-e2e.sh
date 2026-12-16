#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "${SCRIPT_DIR}/.." && pwd)"

START_SECONDS="${SECONDS}"
BASE_TMP="${TMPDIR:-/tmp}"
BASE_TMP="${BASE_TMP%/}"
WORK_ROOT="$(mktemp -d "${BASE_TMP}/dotrack-e2e-XXXXXX")"

cleanup() {
  if [[ -n "${WORK_ROOT:-}" && -d "${WORK_ROOT}" ]]; then
    rm -rf "${WORK_ROOT}" || true
  fi
}
trap cleanup EXIT

to_native_path() {
  local input="$1"
  if command -v cygpath >/dev/null 2>&1; then
    cygpath -w "${input}"
  else
    printf '%s' "${input}"
  fi
}

FEED_DIR="${WORK_ROOT}/feed"
PLUGIN_FEED_DIR="${WORK_ROOT}/plugin-feed"
TOOLS_DIR="${WORK_ROOT}/tools"
HOME_DIR="${WORK_ROOT}/dotrack-home"
NUGET_CACHE_DIR="${WORK_ROOT}/nuget-cache"
PLUGIN_PROJ_DIR="${WORK_ROOT}/Acme.QuickStartPlugin"

mkdir -p "${FEED_DIR}" "${PLUGIN_FEED_DIR}" "${TOOLS_DIR}" "${HOME_DIR}" "${NUGET_CACHE_DIR}"

echo "==> [1/8] Packing 5 DotRack core packages into isolated local feed..."
bash "${SCRIPT_DIR}/pack-release.sh" --skip-tests --output "${FEED_DIR}"

FEED_NATIVE="$(to_native_path "${FEED_DIR}")"
PLUGIN_FEED_NATIVE="$(to_native_path "${PLUGIN_FEED_DIR}")"
TOOLS_NATIVE="$(to_native_path "${TOOLS_DIR}")"
HOME_NATIVE="$(to_native_path "${HOME_DIR}")"
NUGET_CACHE_NATIVE="$(to_native_path "${NUGET_CACHE_DIR}")"
PLUGIN_PROJ_NATIVE="$(to_native_path "${PLUGIN_PROJ_DIR}")"

AMBIENT_CACHE="${NUGET_PACKAGES:-${HOME}/.nuget/packages}"
FALLBACK_XML=""
if [[ -d "${AMBIENT_CACHE}" ]]; then
  AMBIENT_NATIVE="$(to_native_path "${AMBIENT_CACHE}")"
  FALLBACK_XML="  <fallbackPackageFolders>
    <add key=\"AmbientCache\" value=\"${AMBIENT_NATIVE}\" />
  </fallbackPackageFolders>"
fi

NUGET_CONFIG_PATH="${WORK_ROOT}/NuGet.config"
NUGET_CONFIG_NATIVE="$(to_native_path "${NUGET_CONFIG_PATH}")"
cat > "${NUGET_CONFIG_PATH}" <<EOF
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <config>
    <add key="globalPackagesFolder" value="${NUGET_CACHE_NATIVE}" />
  </config>
  <packageSources>
    <clear />
    <add key="DotRackLocalFeed" value="${FEED_NATIVE}" />
  </packageSources>
${FALLBACK_XML}
</configuration>
EOF

echo "==> [2/8] Installing dotrack CLI tool via dotnet tool install..."
dotnet tool install DotRack.Host \
  --tool-path "${TOOLS_NATIVE}" \
  --configfile "${NUGET_CONFIG_NATIVE}" \
  --version 0.1.0

DOTRACK_BIN="${TOOLS_DIR}/dotrack"
if [[ -f "${TOOLS_DIR}/dotrack.exe" ]]; then
  DOTRACK_BIN="${TOOLS_DIR}/dotrack.exe"
fi

export DOTRACK_HOME="${HOME_NATIVE}"
unset DOTRACK_NO_PLUGIN DOTRACK_PROFILE DOTRACK_OUTPUT DOTRACK_OUTPUT_FORMAT DOTRACK_VERBOSE DOTRACK_NUGET_CONFIG || true

echo "==> [3/8] Verifying installed dotrack version..."
VERSION_JSON="$("${DOTRACK_BIN}" version --output json)"
echo "${VERSION_JSON}"
grep -q '"commandName": "dotrack"' <<< "${VERSION_JSON}"

echo "==> [4/8] Scaffolding new dual-target plugin via dotrack plugin init..."
"${DOTRACK_BIN}" plugin init Acme.QuickStartPlugin \
  --dir "${PLUGIN_PROJ_NATIVE}" \
  --command quick-greet \
  --sdk-version 0.1.0 \
  --output json

echo "==> [5/8] Packing scaffolded plugin (net8.0 + net10.0) into local directory source..."
PACK_OUT="$(dotnet pack "${PLUGIN_PROJ_NATIVE}/Acme.QuickStartPlugin.csproj" \
  -c Release \
  -o "${PLUGIN_FEED_NATIVE}" \
  --configfile "${NUGET_CONFIG_NATIVE}" \
  -nr:false 2>&1)"
echo "${PACK_OUT}"
if grep -Eq 'NU5100|NU5128' <<< "${PACK_OUT}"; then
  echo "Error: unexpected NuGet warning (NU5100/NU5128) during plugin pack." >&2
  exit 1
fi

echo "==> [6/8] Configuring local NuGet directory source and installing plugin by ID..."
"${DOTRACK_BIN}" source disable nuget.org
"${DOTRACK_BIN}" source add local-plugins "${PLUGIN_FEED_NATIVE}"
"${DOTRACK_BIN}" plugin install Acme.QuickStartPlugin --source local-plugins --output json

echo "==> [7/8] Executing installed plugin command, config masking, and Shell completion..."
TEXT_OUT="$("${DOTRACK_BIN}" quick-greet DotRack)"
echo "Text output: ${TEXT_OUT}"
grep -q 'Hello, DotRack!' <<< "${TEXT_OUT}"

JSON_OUT="$("${DOTRACK_BIN}" quick-greet DotRack --output json)"
echo "${JSON_OUT}"
grep -q '"message": "Hello, DotRack!"' <<< "${JSON_OUT}"

"${DOTRACK_BIN}" config set api:secret e2e-super-secret-value
MASKED_VAL="$("${DOTRACK_BIN}" config get api:secret)"
if [[ "${MASKED_VAL}" != "********" ]]; then
  echo "Error: expected masked secret '********', got '${MASKED_VAL}'." >&2
  exit 1
fi
REVEALED_VAL="$("${DOTRACK_BIN}" config get api:secret --reveal)"
if [[ "${REVEALED_VAL}" != "e2e-super-secret-value" ]]; then
  echo "Error: expected revealed secret 'e2e-super-secret-value', got '${REVEALED_VAL}'." >&2
  exit 1
fi

BASH_COMP="$("${DOTRACK_BIN}" completion bash)"
grep -q 'dotrack __complete' <<< "${BASH_COMP}"
SUGGESTIONS="$("${DOTRACK_BIN}" __complete --line "dotrack quick")"
grep -q 'quick-greet' <<< "${SUGGESTIONS}"

echo "==> [8/8] Running dotrack doctor full-chain diagnostics..."
DOCTOR_JSON="$("${DOTRACK_BIN}" doctor --skip-network --output json)"
echo "${DOCTOR_JSON}"
grep -q '"healthy": true' <<< "${DOCTOR_JSON}"

ELAPSED=$((SECONDS - START_SECONDS))
echo "==> Fresh-environment 5-minute E2E closed loop PASSED in ${ELAPSED}s!"

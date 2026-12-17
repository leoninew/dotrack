#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "${SCRIPT_DIR}/.." && pwd)"

VERSION=""
OUTPUT_DIR="${REPO_ROOT}/artifacts/host-dist"
RIDS=()

DEFAULT_RIDS=(
  "linux-x64"
  "linux-arm64"
  "win-x64"
  "win-arm64"
  "osx-arm64"
  "osx-x64"
)

usage() {
  cat <<'EOF'
Usage: bash scripts/publish-host-binaries.sh [options]

Options:
  --version <ver>     Release version without leading 'v' (default: Directory.Build.props <VersionPrefix>)
  --output <dir>      Output directory for archives and checksums.txt (default: ./artifacts/host-dist)
  --rid <rid>         Target RID to build (repeatable or comma-separated).
                      Supported: linux-x64, linux-arm64, win-x64, win-arm64, osx-arm64, osx-x64
                      Default: all 6 platforms.
  -h, --help          Show this help message
EOF
}

while [[ $# -gt 0 ]]; do
  case "$1" in
    --version)
      VERSION="${2:?--version requires a value}"
      shift 2
      ;;
    --output)
      OUTPUT_DIR="${2:?--output requires a value}"
      shift 2
      ;;
    --rid)
      RAW_RID="${2:?--rid requires a value}"
      IFS=',' read -r -a SPLIT_RIDS <<< "${RAW_RID}"
      for item in "${SPLIT_RIDS[@]}"; do
        trimmed="$(printf '%s' "${item}" | tr -d '[:space:]')"
        if [[ -n "${trimmed}" ]]; then
          RIDS+=("${trimmed}")
        fi
      done
      shift 2
      ;;
    -h|--help)
      usage
      exit 0
      ;;
    *)
      echo "Error: unknown argument '$1'." >&2
      usage >&2
      exit 2
      ;;
  esac
done

if [[ -z "${VERSION}" ]]; then
  VERSION="$(sed -n 's/.*<VersionPrefix>\([^<]*\)<\/VersionPrefix>.*/\1/p' "${REPO_ROOT}/Directory.Build.props" | head -n 1 | tr -d '\r\n ')"
fi
VERSION="${VERSION#v}"
if [[ -z "${VERSION}" ]]; then
  echo "Error: version must not be empty." >&2
  exit 2
fi

if [[ "${#RIDS[@]}" -eq 0 ]]; then
  RIDS=("${DEFAULT_RIDS[@]}")
fi

is_supported_rid() {
  case "$1" in
    linux-x64|linux-arm64|win-x64|win-arm64|osx-arm64|osx-x64)
      return 0
      ;;
    *)
      return 1
      ;;
  esac
}

# Deduplicate and validate RIDs while preserving order.
VALID_RIDS=()
for rid in "${RIDS[@]}"; do
  if ! is_supported_rid "${rid}"; then
    echo "Error: unsupported RID '${rid}'. Supported: ${DEFAULT_RIDS[*]}" >&2
    exit 2
  fi
  already="false"
  for existing in "${VALID_RIDS[@]+"${VALID_RIDS[@]}"}"; do
    if [[ "${existing}" == "${rid}" ]]; then
      already="true"
      break
    fi
  done
  if [[ "${already}" == "false" ]]; then
    VALID_RIDS+=("${rid}")
  fi
done

to_native_path() {
  local input="$1"
  if command -v cygpath >/dev/null 2>&1; then
    cygpath -w "${input}"
  else
    printf '%s' "${input}"
  fi
}

hash_file() {
  local filename="$1"
  if command -v sha256sum >/dev/null 2>&1; then
    sha256sum "${filename}" | awk '{gsub(/^\*/, "", $2); printf "%s  %s\n", tolower($1), $2}'
  elif command -v shasum >/dev/null 2>&1; then
    shasum -a 256 "${filename}" | awk '{gsub(/^\*/, "", $2); printf "%s  %s\n", tolower($1), $2}'
  else
    echo "Error: neither sha256sum nor shasum is available." >&2
    exit 1
  fi
}

verify_checksums() {
  if command -v sha256sum >/dev/null 2>&1; then
    sha256sum -c checksums.txt
  elif command -v shasum >/dev/null 2>&1; then
    shasum -a 256 -c checksums.txt
  else
    echo "Error: neither sha256sum nor shasum is available for verification." >&2
    exit 1
  fi
}

create_zip_archive() {
  local stage_dir="$1"
  local entry_name="$2"
  local dest_zip="$3"

  rm -f "${dest_zip}"
  if command -v zip >/dev/null 2>&1; then
    (cd "${stage_dir}" && zip -q -j "${dest_zip}" "${entry_name}")
  elif command -v python3 >/dev/null 2>&1; then
    python3 - "${stage_dir}/${entry_name}" "${entry_name}" "${dest_zip}" <<'PY'
import sys, zipfile
src, arcname, dest = sys.argv[1], sys.argv[2], sys.argv[3]
with zipfile.ZipFile(dest, "w", compression=zipfile.ZIP_DEFLATED, compresslevel=9) as zf:
    zf.write(src, arcname)
PY
  elif command -v python >/dev/null 2>&1; then
    python - "${stage_dir}/${entry_name}" "${entry_name}" "${dest_zip}" <<'PY'
import sys, zipfile
src, arcname, dest = sys.argv[1], sys.argv[2], sys.argv[3]
with zipfile.ZipFile(dest, "w", compression=zipfile.ZIP_DEFLATED, compresslevel=9) as zf:
    zf.write(src, arcname)
PY
  elif command -v powershell.exe >/dev/null 2>&1; then
    local src_win dst_win
    src_win="$(to_native_path "${stage_dir}/${entry_name}")"
    dst_win="$(to_native_path "${dest_zip}")"
    powershell.exe -NoProfile -NonInteractive -Command \
      "Compress-Archive -LiteralPath '${src_win}' -DestinationPath '${dst_win}' -Force"
  else
    echo "Error: no zip tool (zip, python3, python, or powershell.exe) available to build ${dest_zip}." >&2
    exit 1
  fi
}

mkdir -p "${OUTPUT_DIR}"
ABS_OUTPUT_DIR="$(cd "${OUTPUT_DIR}" && pwd)"

TMP_ROOT="$(mktemp -d "${TMPDIR:-/tmp}/dotrack-host-pub.XXXXXX")"
trap 'rm -rf "${TMP_ROOT}"' EXIT

HOST_PROJ_NATIVE="$(to_native_path "${REPO_ROOT}/src/DotRack.Host/DotRack.Host.csproj")"

echo "==> Publishing self-contained single-file DotRack.Host v${VERSION} for RID(s): ${VALID_RIDS[*]}"

ARCHIVES=()
for rid in "${VALID_RIDS[@]}"; do
  PUB_DIR="${TMP_ROOT}/pub-${rid}"
  STAGE_DIR="${TMP_ROOT}/stage-${rid}"
  mkdir -p "${PUB_DIR}" "${STAGE_DIR}"

  PUB_DIR_NATIVE="$(to_native_path "${PUB_DIR}")"

  echo "  -> dotnet publish (${rid}, net10.0, self-contained single-file, PublishTrimmed=false)..."
  dotnet publish "${HOST_PROJ_NATIVE}" \
    -c Release \
    -f net10.0 \
    -r "${rid}" \
    --self-contained true \
    -p:PublishSingleFile=true \
    -p:IncludeNativeLibrariesForSelfExtract=true \
    -p:EnableCompressionInSingleFile=true \
    -p:InvariantGlobalization=false \
    -p:PublishTrimmed=false \
    -p:PackAsTool=false \
    -p:DebugType=none \
    -p:DebugSymbols=false \
    -p:Version="${VERSION}" \
    -o "${PUB_DIR_NATIVE}"

  if [[ "${rid}" == win-* ]]; then
    BIN_EXT=".exe"
    TARGET_NAME="dotrack.exe"
    ARCHIVE_NAME="dotrack-${VERSION}-${rid}.zip"
  else
    BIN_EXT=""
    TARGET_NAME="dotrack"
    ARCHIVE_NAME="dotrack-${VERSION}-${rid}.tar.gz"
  fi

  SRC_BIN=""
  if [[ -f "${PUB_DIR}/DotRack.Host${BIN_EXT}" ]]; then
    SRC_BIN="${PUB_DIR}/DotRack.Host${BIN_EXT}"
  elif [[ -f "${PUB_DIR}/dotrack${BIN_EXT}" ]]; then
    SRC_BIN="${PUB_DIR}/dotrack${BIN_EXT}"
  else
    echo "Error: published binary not found in ${PUB_DIR}:" >&2
    ls -la "${PUB_DIR}" >&2
    exit 1
  fi

  cp "${SRC_BIN}" "${STAGE_DIR}/${TARGET_NAME}"
  if [[ "${rid}" != win-* ]]; then
    chmod 0755 "${STAGE_DIR}/${TARGET_NAME}"
  fi

  ARCHIVE_PATH="${ABS_OUTPUT_DIR}/${ARCHIVE_NAME}"
  if [[ "${rid}" == win-* ]]; then
    create_zip_archive "${STAGE_DIR}" "${TARGET_NAME}" "${ARCHIVE_PATH}"
  else
    rm -f "${ARCHIVE_PATH}"
    if tar --version 2>/dev/null | grep -qi 'GNU tar'; then
      tar --mode=0755 -czf "${ARCHIVE_PATH}" -C "${STAGE_DIR}" "${TARGET_NAME}"
    else
      tar -czf "${ARCHIVE_PATH}" -C "${STAGE_DIR}" "${TARGET_NAME}"
    fi
  fi

  echo "  -> packed ${ARCHIVE_NAME}"
  ARCHIVES+=("${ARCHIVE_NAME}")
done

CHECKSUMS_PATH="${ABS_OUTPUT_DIR}/checksums.txt"
: > "${CHECKSUMS_PATH}"
(
  cd "${ABS_OUTPUT_DIR}"
  for archive in "${ARCHIVES[@]}"; do
    hash_file "${archive}" >> "${CHECKSUMS_PATH}"
  done
  echo "==> Verifying checksums.txt..."
  verify_checksums
)

echo "==> Done: ${#ARCHIVES[@]} archive(s) + checksums.txt in ${ABS_OUTPUT_DIR}"

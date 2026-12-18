#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "${SCRIPT_DIR}/.." && pwd)"

VERSION=""
OUTPUT_DIR="${REPO_ROOT}/artifacts/packages"
SKIP_TESTS="false"

usage() {
  cat <<'EOF'
Usage: bash scripts/pack-release.sh [options]

Options:
  --version <semver>   Override NuGet package version (default: Directory.Build.props VersionPrefix)
  --output <dir>       Output directory for packed .nupkg files (default: ./artifacts/packages)
  --skip-tests         Skip running dotnet test before packing
  -h, --help           Show this help message
EOF
}

while [[ $# -gt 0 ]]; do
  case "$1" in
    --version)
      VERSION="${2:-}"
      if [[ -z "${VERSION}" ]]; then
        echo "Error: --version requires a value." >&2
        exit 2
      fi
      shift 2
      ;;
    --output)
      OUTPUT_DIR="${2:-}"
      if [[ -z "${OUTPUT_DIR}" ]]; then
        echo "Error: --output requires a value." >&2
        exit 2
      fi
      shift 2
      ;;
    --skip-tests)
      SKIP_TESTS="true"
      shift
      ;;
    -h|--help)
      usage
      exit 0
      ;;
    *)
      echo "Error: unknown option '$1'." >&2
      usage >&2
      exit 2
      ;;
  esac
done

to_native_path() {
  local input="$1"
  if command -v cygpath >/dev/null 2>&1; then
    cygpath -w "${input}"
  else
    printf '%s' "${input}"
  fi
}

compute_sha256() {
  local file="$1"
  if command -v sha256sum >/dev/null 2>&1; then
    sha256sum "${file}"
  elif command -v shasum >/dev/null 2>&1; then
    shasum -a 256 "${file}"
  else
    echo "Warning: neither sha256sum nor shasum found; skipping hash for ${file}" >&2
  fi
}

SLN_PATH="$(to_native_path "${REPO_ROOT}/Dotrack.sln")"
mkdir -p "${OUTPUT_DIR}"
rm -f "${OUTPUT_DIR}"/*.nupkg "${OUTPUT_DIR}"/*.snupkg
OUTPUT_NATIVE="$(to_native_path "${OUTPUT_DIR}")"

VERSION_ARGS=()
if [[ -n "${VERSION}" ]]; then
  VERSION_ARGS+=("-p:Version=${VERSION}" "-p:PackageVersion=${VERSION}")
fi

echo "==> Building Dotrack.sln (Release, net8.0 + net10.0)..."
dotnet build "${SLN_PATH}" -c Release ${VERSION_ARGS[@]+"${VERSION_ARGS[@]}"}

if [[ "${SKIP_TESTS}" != "true" ]]; then
  echo "==> Running full dual-target test suite..."
  dotnet test "${SLN_PATH}" -c Release --no-build
fi

echo "==> Packing core Dotrack NuGet packages to ${OUTPUT_DIR}..."
dotnet pack "${SLN_PATH}" -c Release --no-build -o "${OUTPUT_NATIVE}" ${VERSION_ARGS[@]+"${VERSION_ARGS[@]}"}

EXPECTED_PREFIXES=(
  "Dotrack.Abstractions"
  "Dotrack.Core"
  "Dotrack.Host"
  "Dotrack.Plugins"
  "Dotrack.Sdk"
)

shopt -s nullglob
PACKED_FILES=("${OUTPUT_DIR}"/*.nupkg)
SYMBOL_FILES=("${OUTPUT_DIR}"/*.snupkg)
shopt -u nullglob

if [[ "${#PACKED_FILES[@]}" -ne 5 ]]; then
  echo "Error: expected exactly 5 core .nupkg packages, found ${#PACKED_FILES[@]}." >&2
  printf '  %s\n' ${PACKED_FILES[@]+"${PACKED_FILES[@]}"} >&2
  exit 1
fi

for prefix in "${EXPECTED_PREFIXES[@]}"; do
  matched="false"
  for pkg in "${PACKED_FILES[@]}"; do
    base="$(basename "${pkg}")"
    if [[ "${base}" == "${prefix}."*".nupkg" ]]; then
      matched="true"
      break
    fi
  done
  if [[ "${matched}" != "true" ]]; then
    echo "Error: missing expected package '${prefix}.*.nupkg' in ${OUTPUT_DIR}." >&2
    exit 1
  fi
done

EXPECTED_SYMBOL_PREFIXES=(
  "Dotrack.Abstractions"
  "Dotrack.Core"
  "Dotrack.Plugins"
)

if [[ "${#SYMBOL_FILES[@]}" -ne 3 ]]; then
  echo "Error: expected exactly 3 library .snupkg symbol packages, found ${#SYMBOL_FILES[@]}." >&2
  printf '  %s\n' ${SYMBOL_FILES[@]+"${SYMBOL_FILES[@]}"} >&2
  exit 1
fi

for prefix in "${EXPECTED_SYMBOL_PREFIXES[@]}"; do
  matched="false"
  for pkg in "${SYMBOL_FILES[@]}"; do
    base="$(basename "${pkg}")"
    if [[ "${base}" == "${prefix}."*".snupkg" ]]; then
      matched="true"
      break
    fi
  done
  if [[ "${matched}" != "true" ]]; then
    echo "Error: missing expected symbol package '${prefix}.*.snupkg' in ${OUTPUT_DIR}." >&2
    exit 1
  fi
done

echo "==> Verified 5 core packages and 3 symbol packages (SHA-256):"
for pkg in "${PACKED_FILES[@]}" "${SYMBOL_FILES[@]}"; do
  compute_sha256 "${pkg}"
done

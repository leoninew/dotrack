#!/bin/sh
# Dotrack one-line installer for Linux and macOS (POSIX sh compatible).
# Usage:
#   curl -fsSL https://raw.githubusercontent.com/leoninew/dotrack/develop/scripts/install.sh | sh
#   curl -fsSL https://raw.githubusercontent.com/leoninew/dotrack/develop/scripts/install.sh | sh -s -- --with dotrack-plugin-mirror
set -eu

main() {
  REPO="${DOTRACK_REPO:-leoninew/dotrack}"
  VERSION="${DOTRACK_VERSION:-}"
  INSTALL_DIR="${DOTRACK_INSTALL_DIR:-${HOME}/.local/bin}"
  BASE_URL="${DOTRACK_BASE_URL:-}"
  NO_PATH_HINT="false"
  FORCE="false"
  WITH_PLUGINS=""

  case "${DOTRACK_FORCE:-}" in
    1|true|TRUE|yes|YES) FORCE="true" ;;
  esac

  if [ -n "${DOTRACK_WITH:-}" ]; then
    OLD_IFS="$IFS"
    set -f
    IFS=','
    for p in $DOTRACK_WITH; do
      p_trimmed="$(printf '%s' "$p" | tr -d '[:space:]')"
      if [ -n "$p_trimmed" ]; then
        if [ -n "$WITH_PLUGINS" ]; then
          WITH_PLUGINS="${WITH_PLUGINS}
${p_trimmed}"
        else
          WITH_PLUGINS="$p_trimmed"
        fi
      fi
    done
    IFS="$OLD_IFS"
    set +f
  fi

  while [ "$#" -gt 0 ]; do
    case "$1" in
      --version)
        [ "$#" -ge 2 ] || die "--version requires a value"
        VERSION="$2"
        shift 2
        ;;
      --install-dir)
        [ "$#" -ge 2 ] || die "--install-dir requires a value"
        INSTALL_DIR="$2"
        shift 2
        ;;
      --base-url)
        [ "$#" -ge 2 ] || die "--base-url requires a value"
        BASE_URL="$2"
        shift 2
        ;;
      --repo)
        [ "$#" -ge 2 ] || die "--repo requires a value"
        REPO="$2"
        shift 2
        ;;
      --with)
        [ "$#" -ge 2 ] || die "--with requires a plugin package ID"
        if [ -n "$WITH_PLUGINS" ]; then
          WITH_PLUGINS="${WITH_PLUGINS}
$2"
        else
          WITH_PLUGINS="$2"
        fi
        shift 2
        ;;
      --force)
        FORCE="true"
        shift
        ;;
      --no-path-hint)
        NO_PATH_HINT="true"
        shift
        ;;
      -h|--help)
        print_usage
        exit 0
        ;;
      *)
        die "unknown option '$1'. Run with --help for usage."
        ;;
    esac
  done

  RID="$(detect_rid)"

  if [ -z "$VERSION" ]; then
    VERSION="$(fetch_latest_version "$REPO")"
  fi
  VERSION="${VERSION#v}"
  [ -n "$VERSION" ] || die "failed to resolve Dotrack version"

  TARGET_BIN="${INSTALL_DIR}/dotrack"
  SKIP_HOST_INSTALL="false"
  if [ "$FORCE" != "true" ] && [ -x "$TARGET_BIN" ]; then
    INSTALLED_VERSION="$(get_installed_version "$TARGET_BIN")"
    if [ -n "$INSTALLED_VERSION" ] && [ "$INSTALLED_VERSION" = "$VERSION" ]; then
      echo "==> dotrack v${VERSION} is already installed at ${TARGET_BIN}; skipping download (use --force to reinstall)."
      SKIP_HOST_INSTALL="true"
    fi
  fi

  if [ "$SKIP_HOST_INSTALL" != "true" ]; then
    if [ -z "$BASE_URL" ]; then
      BASE_URL="https://github.com/${REPO}/releases/download/v${VERSION}"
    fi
    BASE_URL="${BASE_URL%/}"

    ASSET="dotrack-${VERSION}-${RID}.tar.gz"
    ARCHIVE_URL="${BASE_URL}/${ASSET}"
    CHECKSUMS_URL="${BASE_URL}/checksums.txt"

    TMP_DIR="$(mktemp -d "${TMPDIR:-/tmp}/dotrack-install.XXXXXX")"
    STAGED_BIN=""
    trap 'rm -rf "$TMP_DIR" ${STAGED_BIN:+"$STAGED_BIN"}' EXIT INT TERM HUP

    echo "==> Installing dotrack v${VERSION} (${RID}) into ${INSTALL_DIR}..."
    download_file "$CHECKSUMS_URL" "${TMP_DIR}/checksums.txt"
    download_file "$ARCHIVE_URL" "${TMP_DIR}/${ASSET}"

    EXPECTED_HASH="$(awk -v target="$ASSET" '{
      f = $2
      sub(/^\*/, "", f)
      if (f == target) {
        print tolower($1)
        exit
      }
    }' "${TMP_DIR}/checksums.txt")"

    if [ -z "$EXPECTED_HASH" ]; then
      die "checksum entry for '${ASSET}' not found in checksums.txt"
    fi

    ACTUAL_HASH="$(compute_sha256 "${TMP_DIR}/${ASSET}")"
    if [ "$ACTUAL_HASH" != "$EXPECTED_HASH" ]; then
      die "SHA-256 checksum mismatch for '${ASSET}': expected ${EXPECTED_HASH}, got ${ACTUAL_HASH}"
    fi
    echo "==> SHA-256 verified (${ACTUAL_HASH})"

    EXTRACT_DIR="${TMP_DIR}/extract"
    mkdir -p "$EXTRACT_DIR"
    tar -xzf "${TMP_DIR}/${ASSET}" -C "$EXTRACT_DIR"

    [ -f "${EXTRACT_DIR}/dotrack" ] || die "extracted archive '${ASSET}' does not contain 'dotrack'"

    mkdir -p "$INSTALL_DIR"
    STAGED_BIN="${INSTALL_DIR}/.dotrack.tmp.$$"
    cp "${EXTRACT_DIR}/dotrack" "$STAGED_BIN"
    chmod 0755 "$STAGED_BIN"
    mv -f "$STAGED_BIN" "$TARGET_BIN"
    STAGED_BIN=""

    echo "==> Installed ${TARGET_BIN}"
  fi

  if [ -n "$WITH_PLUGINS" ]; then
    OLD_IFS="$IFS"
    set -f
    IFS='
'
    for plugin_id in $WITH_PLUGINS; do
      IFS="$OLD_IFS"
      set +f
      [ -n "$plugin_id" ] || continue
      if [ "$FORCE" != "true" ] && is_plugin_ready "$TARGET_BIN" "$plugin_id"; then
        echo "==> Plugin '${plugin_id}' is already installed/bundled; skipping (use --force to reinstall)."
        continue
      fi
      echo "==> Installing plugin '${plugin_id}'..."
      "$TARGET_BIN" plugin install "$plugin_id" || die "failed to install plugin '${plugin_id}'"
    done
    IFS="$OLD_IFS"
    set +f
  fi

  if [ "$NO_PATH_HINT" != "true" ]; then
    case ":${PATH:-}:" in
      *":${INSTALL_DIR}:"*) ;;
      *)
        echo ""
        echo "Note: '${INSTALL_DIR}' is not in your PATH."
        echo "Add it to your shell profile (~/.bashrc or ~/.zshrc):"
        echo "  export PATH=\"${INSTALL_DIR}:\$PATH\""
        ;;
    esac
  fi
}

print_usage() {
  cat <<'EOF'
Usage: install.sh [options]

Options:
  --version <ver>       Dotrack release version without leading 'v' (default: latest GitHub release)
  --install-dir <dir>   Target installation directory (default: ${DOTRACK_INSTALL_DIR:-$HOME/.local/bin})
  --base-url <url>      Custom download base URL containing archives and checksums.txt
  --repo <owner/repo>   GitHub repository (default: leoninew/dotrack)
  --with <pluginId>     Plugin package ID to install via 'dotrack plugin install' (repeatable)
  --force               Force re-downloading and reinstalling even if the target version/plugin is already present
  --no-path-hint        Suppress PATH export instructions
  -h, --help            Show this help message
EOF
}

die() {
  echo "Error: $*" >&2
  exit 1
}

get_installed_version() {
  bin_path="$1"
  out="$("$bin_path" --version 2>/dev/null | head -n 1 | tr -d '\r' || true)"
  [ -n "$out" ] || return 0
  ver="$(printf '%s' "$out" | awk '{print $NF}')"
  ver="${ver#v}"
  ver="${ver%%+*}"
  printf '%s' "$ver"
}

is_plugin_ready() {
  bin_path="$1"
  plugin_id="$2"
  list_out="$("$bin_path" plugin list 2>/dev/null | tr -d '\r' || true)"
  [ -n "$list_out" ] || return 1
  printf '%s\n' "$list_out" | awk -v target="$plugin_id" '
    BEGIN { t = tolower(target); found = 0 }
    tolower($1) == t && (index($0, "[enabled]") > 0 || index($0, "[bundled]") > 0) {
      found = 1
      exit
    }
    END { exit(found ? 0 : 1) }
  '
}

detect_rid() {
  OS_RAW="$(uname -s)"
  ARCH_RAW="$(uname -m)"

  case "$OS_RAW" in
    Linux)  OS_RID="linux" ;;
    Darwin) OS_RID="osx" ;;
    *)      die "unsupported operating system '${OS_RAW}'. Use install.ps1 on Windows." ;;
  esac

  case "$ARCH_RAW" in
    x86_64|amd64)  ARCH_RID="x64" ;;
    aarch64|arm64) ARCH_RID="arm64" ;;
    *)             die "unsupported CPU architecture '${ARCH_RAW}' (supported: x86_64/amd64, arm64/aarch64)." ;;
  esac

  printf '%s-%s' "$OS_RID" "$ARCH_RID"
}

download_file() {
  url="$1"
  dest="$2"
  if command -v curl >/dev/null 2>&1; then
    curl -fsSL --retry 3 --retry-delay 1 -o "$dest" "$url"
  elif command -v wget >/dev/null 2>&1; then
    wget -q -O "$dest" "$url"
  else
    die "either 'curl' or 'wget' is required to download Dotrack"
  fi
}

fetch_latest_version() {
  repo="$1"
  api_url="https://api.github.com/repos/${repo}/releases/latest"
  if command -v curl >/dev/null 2>&1; then
    payload="$(curl -fsSL -H "Accept: application/vnd.github+json" -H "User-Agent: dotrack-installer" "$api_url")"
  elif command -v wget >/dev/null 2>&1; then
    payload="$(wget -qO- --header="Accept: application/vnd.github+json" --header="User-Agent: dotrack-installer" "$api_url")"
  else
    die "either 'curl' or 'wget' is required to query latest Dotrack release"
  fi

  tag="$(printf '%s' "$payload" | sed -n 's/.*"tag_name"[[:space:]]*:[[:space:]]*"\([^"]*\)".*/\1/p' | head -n 1)"
  [ -n "$tag" ] || die "could not determine latest release tag from ${api_url}"
  printf '%s' "${tag#v}"
}

compute_sha256() {
  file="$1"
  if command -v sha256sum >/dev/null 2>&1; then
    sha256sum "$file" | awk '{print tolower($1)}'
  elif command -v shasum >/dev/null 2>&1; then
    shasum -a 256 "$file" | awk '{print tolower($1)}'
  elif command -v openssl >/dev/null 2>&1; then
    openssl dgst -sha256 "$file" | awk '{print tolower($NF)}'
  else
    die "no SHA-256 tool found (expected sha256sum, shasum, or openssl)"
  fi
}

main "$@"

#!/usr/bin/env bash
set -euo pipefail

METHOD="release"
REPO=""
VERSION="latest"
INSTALL_DIR="${HOME}/.local/bin"

while [[ $# -gt 0 ]]; do
  case "$1" in
    --method) METHOD="$2"; shift 2 ;;
    --repo) REPO="$2"; shift 2 ;;
    --version) VERSION="$2"; shift 2 ;;
    --install-dir) INSTALL_DIR="$2"; shift 2 ;;
    *) echo "Unknown argument: $1" >&2; exit 2 ;;
  esac
done

if [[ "$METHOD" == "local-source" ]]; then
  SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
  ROOT_DIR="$(dirname "$SCRIPT_DIR")"
  NUPKG_DIR="${ROOT_DIR}/.artifacts/nupkg"
  dotnet pack "${ROOT_DIR}/runner/AutoTest.Runner/AutoTest.Runner.csproj" -c Release -o "$NUPKG_DIR"
  dotnet tool update --global --add-source "$NUPKG_DIR" ToolQc.Cli || dotnet tool install --global --add-source "$NUPKG_DIR" ToolQc.Cli
  echo "Installed global dotnet tool: toolqc"
  exit 0
fi

if [[ "$METHOD" == "dotnet-tool" ]]; then
  if [[ "$VERSION" == "latest" ]]; then
    dotnet tool update --global ToolQc.Cli || dotnet tool install --global ToolQc.Cli
  else
    dotnet tool update --global ToolQc.Cli --version "$VERSION" || dotnet tool install --global ToolQc.Cli --version "$VERSION"
  fi
  echo "Installed global dotnet tool: toolqc"
  exit 0
fi

if [[ -z "$REPO" ]]; then
  echo "Pass --repo <owner>/<repo> for GitHub Release installation, or use --method local-source|dotnet-tool." >&2
  exit 2
fi

ASSET="toolqc-linux-x64.tar.gz"
if [[ "$VERSION" == "latest" ]]; then
  BASE_URL="https://github.com/${REPO}/releases/latest/download"
else
  BASE_URL="https://github.com/${REPO}/releases/download/${VERSION}"
fi

TMP_DIR="$(mktemp -d)"
trap 'rm -rf "$TMP_DIR"' EXIT

curl -fsSL "${BASE_URL}/${ASSET}" -o "${TMP_DIR}/${ASSET}"
curl -fsSL "${BASE_URL}/SHA256SUMS.txt" -o "${TMP_DIR}/SHA256SUMS.txt"

EXPECTED_HASH="$(grep -E "[[:space:]]${ASSET}$" "${TMP_DIR}/SHA256SUMS.txt" | awk '{print tolower($1)}' | head -n 1)"
if [[ -z "$EXPECTED_HASH" ]]; then
  echo "Checksum entry for ${ASSET} not found in SHA256SUMS.txt." >&2
  exit 1
fi
ACTUAL_HASH="$(sha256sum "${TMP_DIR}/${ASSET}" | awk '{print tolower($1)}')"
if [[ "$ACTUAL_HASH" != "$EXPECTED_HASH" ]]; then
  echo "SHA256 mismatch for ${ASSET} (expected ${EXPECTED_HASH}, actual ${ACTUAL_HASH})." >&2
  exit 1
fi

mkdir -p "$INSTALL_DIR"
tar -xzf "${TMP_DIR}/${ASSET}" -C "$INSTALL_DIR"
chmod +x "${INSTALL_DIR}/toolqc"
echo "Installed toolqc binary to '${INSTALL_DIR}/toolqc'."

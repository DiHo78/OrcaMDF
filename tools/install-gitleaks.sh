#!/bin/sh
# Installs the pinned gitleaks release into $AGENTOS_TOOLS/gitleaks.
# The SHA-256 is copied from gitleaks_8.30.1_checksums.txt of the release.
set -eu

VERSION=8.30.1
ARCHIVE=gitleaks_${VERSION}_linux_x64.tar.gz
SHA256=551f6fc83ea457d62a0d98237cbad105af8d557003051f41f3e7ca7b3f2470eb
URL=https://github.com/gitleaks/gitleaks/releases/download/v$VERSION/$ARCHIVE

: "${AGENTOS_TOOLS:?AGENTOS_TOOLS is not set}"

work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT

curl -fsSL -A agentos-install -o "$work/$ARCHIVE" "$URL"
if ! echo "$SHA256  $work/$ARCHIVE" | sha256sum -c - >/dev/null 2>&1; then
	echo "install-gitleaks: SHA-256 mismatch for $ARCHIVE" >&2
	exit 1
fi

tar -xzf "$work/$ARCHIVE" -C "$work" gitleaks
mkdir -p "$AGENTOS_TOOLS/gitleaks"
cp "$work/gitleaks" "$AGENTOS_TOOLS/gitleaks/gitleaks"
chmod +x "$AGENTOS_TOOLS/gitleaks/gitleaks"
"$AGENTOS_TOOLS/gitleaks/gitleaks" version

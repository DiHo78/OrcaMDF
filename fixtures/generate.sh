#!/usr/bin/env bash
# Regenerates the SQL Server test fixtures in fixtures/<version>/.
# Usage: fixtures/generate.sh [--version 2017|2019|2022|2025]
# Needs Docker. Each version runs in its own container, which is removed afterwards.
set -euo pipefail

here="$(cd "$(dirname "$0")" && pwd)"

declare -A images=(
	[2017]="mcr.microsoft.com/mssql/server@sha256:27ee001f3e69900afbdd438310afbac29bf7cd9476b6875630c4c19ac199e177"
	[2019]="mcr.microsoft.com/mssql/server@sha256:e3c2c8911e8f28802fc739927755be889bb28576442a639275f2cf6c4a3dce5e"
	[2022]="mcr.microsoft.com/mssql/server@sha256:aa8b3d8c1fcfbc2613c30c9f47df4cdb83cca7d1af3793809be23d9268dc8aff"
	[2025]="mcr.microsoft.com/mssql/server@sha256:8b39805405ae65bd6342cc9e848ee8fe33f7af819b85899654610c368ebfb901"
)
versions=(2017 2019 2022 2025)

usage() {
	echo "Usage: $0 [--version 2017|2019|2022|2025]" >&2
	exit 2
}

case $# in
	0) ;;
	2)
		[ "$1" = "--version" ] && [ -n "${images[$2]:-}" ] || usage
		versions=("$2")
		;;
	*) usage ;;
esac

# The SA password exists only in this process's environment and the container's.
# Docker and sqlcmd read it from there, so it never appears on a command line or in a file.
MSSQL_SA_PASSWORD="Aa1!$(head -c 48 /dev/urandom | base64 | tr -dc 'A-Za-z0-9' | head -c 28)"
SQLCMDPASSWORD="$MSSQL_SA_PASSWORD"
export MSSQL_SA_PASSWORD SQLCMDPASSWORD

container=""
cleanup() {
	if [ -n "$container" ]; then
		docker rm -f "$container" >/dev/null 2>&1 || true
		container=""
	fi
}
trap cleanup EXIT
trap 'exit 1' INT TERM

sqlcmd() {
	docker exec -e SQLCMDPASSWORD "$container" "$sqlcmd_path" $sqlcmd_flags -S localhost -U sa -b -f 65001 "$@"
}

generate() {
	local version="$1"
	local out="$here/$version"
	echo "== SQL Server $version"

	# A digest names one image, so a local copy is the pinned image.
	if ! docker image inspect "${images[$version]}" >/dev/null 2>&1; then
		local attempt
		for attempt in 1 2 3; do
			docker pull -q "${images[$version]}" >/dev/null && break
			[ "$attempt" -lt 3 ] || return 1
			echo "   pull failed, retrying" >&2
			sleep 10
		done
	fi

	container="orcamdf-fixture-$version-$$"
	docker run -d --name "$container" -e ACCEPT_EULA=Y -e MSSQL_SA_PASSWORD "${images[$version]}" >/dev/null

	if docker exec "$container" test -x /opt/mssql-tools18/bin/sqlcmd; then
		sqlcmd_path=/opt/mssql-tools18/bin/sqlcmd
		sqlcmd_flags="-C"
	else
		sqlcmd_path=/opt/mssql-tools/bin/sqlcmd
		sqlcmd_flags=""
	fi

	local waited=0
	until sqlcmd -Q "SELECT 1" >/dev/null 2>&1; do
		if [ "$waited" -ge 180 ]; then
			echo "SQL Server $version did not start within 180 s. Last log lines:" >&2
			docker logs --tail 30 "$container" >&2
			return 1
		fi
		sleep 2
		waited=$((waited + 2))
	done

	# Written by the container's own user, so that sqlcmd can read them.
	docker exec -i "$container" sh -c 'cat >/tmp/create.sql' <"$here/create.sql"
	docker exec -i "$container" sh -c 'cat >/tmp/metadata.sql' <"$here/metadata.sql"

	sqlcmd -i /tmp/create.sql
	sqlcmd -d OrcaFixture -Q "CHECKPOINT"
	local metadata
	# sqlcmd pads the value to the -y width.
	metadata="$(sqlcmd -d OrcaFixture -h -1 -y 8000 -i /tmp/metadata.sql | sed 's/[[:space:]]*$//')"
	case "$metadata" in
		'{'*'}') ;;
		*)
			echo "Metadata is not one JSON object, or longer than 8000 characters." >&2
			return 1
			;;
	esac
	sqlcmd -Q "ALTER DATABASE OrcaFixture SET OFFLINE WITH ROLLBACK IMMEDIATE"

	mkdir -p "$out"
	docker cp "$container:/var/opt/mssql/data/OrcaFixture.mdf" "$out/OrcaFixture.mdf.tmp"
	mv "$out/OrcaFixture.mdf.tmp" "$out/OrcaFixture.mdf"
	printf '%s\n' "$metadata" >"$out/metadata.json"

	cleanup
	echo "   wrote $out/OrcaFixture.mdf ($(wc -c <"$out/OrcaFixture.mdf") bytes) and metadata.json"
}

for version in "${versions[@]}"; do
	generate "$version"
done

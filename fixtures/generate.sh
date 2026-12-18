#!/usr/bin/env bash
# Regenerates the SQL Server test fixtures in fixtures/<version>/.
# Usage: fixtures/generate.sh [--version 2017|2019|2022|2025]
# Needs Docker and jq. Each version runs in its own container, which is removed afterwards.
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
# The same for the password of the throwaway master key that encrypted.sql creates and drops in the container;
# sqlcmd reads it as the scripting variable $(ORCA_KEY_PASSWORD).
ORCA_KEY_PASSWORD="Aa1!$(head -c 48 /dev/urandom | base64 | tr -dc 'A-Za-z0-9' | head -c 28)"
export MSSQL_SA_PASSWORD SQLCMDPASSWORD ORCA_KEY_PASSWORD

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
	docker exec -e SQLCMDPASSWORD -e ORCA_KEY_PASSWORD "$container" "$sqlcmd_path" $sqlcmd_flags -S localhost -U sa -b -f 65001 "$@"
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

	start_container "orcamdf-fixture-$version-$$" "$version"

	mkdir -p "$out"
	database OrcaFixture create.sql metadata.sql metadata.json OrcaFixture.bak OrcaFixture.mdf
	database OrcaMultiFile create-multifile.sql metadata-multifile.sql multifile.json "" \
		OrcaMultiFile.mdf OrcaMultiFile_second.ndf OrcaMultiFile_spread1.ndf OrcaMultiFile_spread2.ndf
	encrypted_backups
	backup_sets

	cleanup
	verify_backup "$version" OrcaFixture.bak OrcaSets.bak metadata.json
}

# Starts a container from the image of <version> and waits until SQL Server answers.
# Usage: start_container <name> <version>
start_container() {
	container="$1"
	local version="$2"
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
}

# Runs one RESTORE ... ONLY statement and prints its result set as a JSON array of objects,
# one per row, with every value a string and NULL as null.
restore_json() {
	sqlcmd -W -s "$(printf '\t')" -Q "SET NOCOUNT ON; $1" | jq -R -s '
		split("\n") | map(select(length > 0))
		| (.[0] | split("\t")) as $names
		| .[2:] | map(split("\t") as $values
			| [range($names | length)] | map({($names[.]): ($values[.] | if . == "NULL" then null else . end)}) | add)'
}

# Checks the backup and both sets of the two-set backup in $here/<version>/ with RESTORE VERIFYONLY in a
# container of its own. Adds the output of RESTORE HEADERONLY and RESTORE FILELISTONLY of the backup to the
# metadata file as "backup", and the output of RESTORE HEADERONLY of the two-set backup, one row per set, as
# "backupSets". The two-set backup is committed gzipped, as <file>.gz: its sets are mostly empty pages, and
# gzip makes the file about a tenth of its size. -n keeps the file name and time out of the gzip header.
# Usage: verify_backup <version> <backup file> <two-set backup file> <metadata file>
verify_backup() {
	local version="$1" backup="$2" sets="$3" metadataFile="$4"
	local out="$here/$version" disk="/tmp/$backup" setsDisk="/tmp/$sets"

	start_container "orcamdf-fixture-$version-verify-$$" "$version"
	docker exec -i "$container" sh -c "cat >$disk" <"$out/$backup.tmp"
	docker exec -i "$container" sh -c "cat >$setsDisk" <"$out/$sets.tmp"
	sqlcmd -Q "RESTORE VERIFYONLY FROM DISK = N'$disk'"
	sqlcmd -Q "RESTORE VERIFYONLY FROM DISK = N'$setsDisk' WITH FILE = 1"
	sqlcmd -Q "RESTORE VERIFYONLY FROM DISK = N'$setsDisk' WITH FILE = 2"
	local header fileList setsHeader
	header="$(restore_json "RESTORE HEADERONLY FROM DISK = N'$disk'")"
	fileList="$(restore_json "RESTORE FILELISTONLY FROM DISK = N'$disk'")"
	setsHeader="$(restore_json "RESTORE HEADERONLY FROM DISK = N'$setsDisk'")"
	cleanup

	jq -c --argjson header "$header" --argjson fileList "$fileList" --argjson setsHeader "$setsHeader" \
		'. + {backup: {headerOnly: $header, fileListOnly: $fileList}, backupSets: {headerOnly: $setsHeader}}' \
		"$out/$metadataFile" >"$out/$metadataFile.tmp"
	mv "$out/$metadataFile.tmp" "$out/$metadataFile"
	mv "$out/$backup.tmp" "$out/$backup"
	echo "   verified $out/$backup ($(wc -c <"$out/$backup") bytes)"
	gzip -n -9 -c "$out/$sets.tmp" >"$out/$sets.gz.tmp"
	mv "$out/$sets.gz.tmp" "$out/$sets.gz"
	rm "$out/$sets.tmp"
	echo "   verified $out/$sets, wrote $out/$sets.gz ($(wc -c <"$out/$sets.gz") bytes)"
}

# Creates one database in the container, writes its metadata and copies its data files to $out.
# With a backup file name, it also writes an uncompressed full backup to $out/<backup file>.tmp,
# which verify_backup checks and renames.
# Usage: database <name> <create script> <metadata script> <metadata file> <backup file or ""> <data file>...
database() {
	local name="$1" create="$2" metadataScript="$3" metadataFile="$4" backup="$5"
	shift 5

	# Written by the container's own user, so that sqlcmd can read them.
	docker exec -i "$container" sh -c "cat >/tmp/$create" <"$here/$create"
	docker exec -i "$container" sh -c "cat >/tmp/$metadataScript" <"$here/$metadataScript"

	sqlcmd -i "/tmp/$create"
	sqlcmd -d "$name" -Q "CHECKPOINT"
	local metadata
	# sqlcmd pads the value to the -y width.
	metadata="$(sqlcmd -d "$name" -h -1 -y 8000 -i "/tmp/$metadataScript" | sed 's/[[:space:]]*$//')"
	case "$metadata" in
		'{'*'}') ;;
		*)
			echo "Metadata of $name is not one JSON object, or longer than 8000 characters." >&2
			return 1
			;;
	esac
	if [ -n "$backup" ]; then
		sqlcmd -Q "BACKUP DATABASE $name TO DISK = N'/var/opt/mssql/data/$backup' WITH FORMAT, INIT, NO_COMPRESSION"
		docker cp "$container:/var/opt/mssql/data/$backup" "$out/$backup.tmp"
		refused_backups "$name"
	fi
	sqlcmd -Q "ALTER DATABASE $name SET OFFLINE WITH ROLLBACK IMMEDIATE"

	copy_out "$@"
	printf '%s\n' "$metadata" >"$out/$metadataFile"
	echo "   wrote $out/$metadataFile"
}

# Writes the backups of <name> that the reader refuses: a compressed full backup, a differential backup and a
# log backup. The log backup needs the full recovery model and a full backup after the switch, which goes to a
# file that is not kept; the database returns to the simple recovery model afterwards.
# Usage: refused_backups <name>
refused_backups() {
	local name="$1" data=/var/opt/mssql/data
	sqlcmd -Q "BACKUP DATABASE $name TO DISK = N'$data/${name}_compressed.bak' WITH FORMAT, INIT, COPY_ONLY, COMPRESSION"
	sqlcmd -Q "BACKUP DATABASE $name TO DISK = N'$data/${name}_differential.bak' WITH FORMAT, INIT, NO_COMPRESSION, DIFFERENTIAL"
	sqlcmd -Q "ALTER DATABASE $name SET RECOVERY FULL"
	sqlcmd -Q "BACKUP DATABASE $name TO DISK = N'/tmp/${name}_logbase.bak' WITH FORMAT, INIT, NO_COMPRESSION"
	sqlcmd -Q "BACKUP LOG $name TO DISK = N'$data/${name}_log.bak' WITH FORMAT, INIT, NO_COMPRESSION"
	sqlcmd -Q "ALTER DATABASE $name SET RECOVERY SIMPLE"
	copy_out "${name}_compressed.bak" "${name}_differential.bak" "${name}_log.bak"
}

# Writes an encrypted backup and a backup of a TDE database of the small database OrcaCrypt, with a master
# key and a certificate that encrypted.sql creates and drops in the container. Neither leaves the container.
encrypted_backups() {
	docker exec -i "$container" sh -c "cat >/tmp/encrypted.sql" <"$here/encrypted.sql"
	sqlcmd -i /tmp/encrypted.sql
	copy_out OrcaCrypt_encrypted.bak OrcaCrypt_tde.bak
}

# Writes OrcaSets.bak, two full backup sets of the small database OrcaSets, to $out/OrcaSets.bak.tmp.
backup_sets() {
	docker exec -i "$container" sh -c "cat >/tmp/sets.sql" <"$here/sets.sql"
	sqlcmd -i /tmp/sets.sql
	docker cp "$container:/var/opt/mssql/data/OrcaSets.bak" "$out/OrcaSets.bak.tmp"
}

# Copies files from the container's data folder to $out.
copy_out() {
	local file
	for file in "$@"; do
		docker cp "$container:/var/opt/mssql/data/$file" "$out/$file.tmp"
		mv "$out/$file.tmp" "$out/$file"
		echo "   wrote $out/$file ($(wc -c <"$out/$file") bytes)"
	done
}

for version in "${versions[@]}"; do
	generate "$version"
done

# Test fixtures

Data files written by a real SQL Server, one folder per version: `2017`, `2019`, `2022`, `2025`.
Each holds two databases, taken offline after a `CHECKPOINT`: `OrcaFixture.mdf` with `metadata.json`, and the
multi-file database `OrcaMultiFile` (see below) with `multifile.json`. `OrcaFixture.bak` is an uncompressed,
unencrypted full backup of `OrcaFixture`, taken after the `CHECKPOINT` and before the database goes offline.
The backups the reader refuses lie beside it: `OrcaFixture_compressed.bak` (`WITH COMPRESSION`, `COPY_ONLY`),
`OrcaFixture_differential.bak` and `OrcaFixture_log.bak` of `OrcaFixture`, and `OrcaCrypt_encrypted.bak`
(`WITH ENCRYPTION`) and `OrcaCrypt_tde.bak` (a TDE database) of `OrcaCrypt`, a small database of 100 rows
that `encrypted.sql` creates, so that `OrcaFixture` stays unencrypted.
`OrcaSets.bak.gz` holds two full backup sets of `OrcaSets`, a small database of its own that `sets.sql`
creates: set 1 with the rows n = 1 to 100 of `dbo.SetTable`, set 2 after the rows n = 101 to 150 are added.
It is committed gzipped (`gzip -n -9`, without file name and time in the header): even a small database fills
about 2.5 to 3.5 MB per set with its system tables, mostly empty pages, and gzip makes the file about a tenth
of that, 0.6 to 0.8 MB per version. The tests unpack it to a temporary file.
The tests in `src/OrcaMDF.RawCore.Tests` and `src/OrcaMDF.Read.Tests` read them; they need no Docker.

## Regenerate

```sh
fixtures/generate.sh                  # all four versions
fixtures/generate.sh --version 2022   # one version
```

Needs Linux, `jq` and Docker with access to `mcr.microsoft.com` and its blob domain `*.data.mcr.microsoft.com`.
Each version runs in its own `mcr.microsoft.com/mssql/server` container from the image digest pinned in
`generate.sh`, which the script removes afterwards, also when a step fails. The script talks only to that
container, through `docker exec`. The SA password is generated per run and stays in the environment of the
script and the container.

`create.sql` creates the database with an 8 MB data file, the smallest the `model` database allows.
`create-multifile.sql` creates `OrcaMultiFile` with an 8 MB primary file and three secondary files of 1 MB.

The log backup needs the full recovery model and a full backup after the switch: the script switches
`OrcaFixture` to it after the other backups, writes that full backup to a file in the container that is not
kept, then the log backup, and switches back to the simple recovery model before the database goes offline.
`encrypted.sql` creates a master key, whose password is generated per run like the SA password, and a
certificate in the container's `master` database, and drops both and `OrcaCrypt` at its end. No key or
certificate leaves the container.

The script checks `OrcaFixture.bak` with `RESTORE VERIFYONLY` in a second container of the same image, started
for this alone, and adds the output of `RESTORE HEADERONLY` and `RESTORE FILELISTONLY` to `metadata.json`.

## metadata.json

- `sqlServerVersion`: `@@VERSION`.
- `productVersion`: `SERVERPROPERTY('ProductVersion')`.
- `databaseVersion`: the internal database version, `DATABASEPROPERTYEX('OrcaFixture', 'Version')`.
  The boot page (page 9) stores it in bytes 0-1 of its record.
- `ghostRecords`: the ghost records of dbo.GhostTable, `ghost_record_count` from
  `sys.dm_db_index_physical_stats` at the leaf level. The test `GhostTable_HoldsTheGhostRecordsTheMetadataNames`
  counts the ghost data records on the table's pages in the `.mdf` file against it.
- `forwardedRecords`: the forwarded records of dbo.ForwardedTable, `forwarded_record_count` from
  `sys.dm_db_index_physical_stats`. The test `ForwardedTable_HoldsTheForwardedRecordsSqlServerCounted` counts
  the forwarding stubs and forwarded records in the `.mdf` file against it.
- `allocationUnits`: one entry per allocation unit of each table, from `sys.allocation_units`, with
  `allocationUnitId`, `type`, `objectId`, `indexId`, `rows` and the page counts. A page belongs to an
  allocation unit when `m_indexId << 48 | m_objId << 16` from its header equals the `allocationUnitId`.
- `backup`: the output of `RESTORE HEADERONLY` (`headerOnly`) and `RESTORE FILELISTONLY` (`fileListOnly`) on
  `OrcaFixture.bak`, one object per result row with the column names as keys. Every value is a string as
  `sqlcmd` prints it, NULL is `null`. `BackupType` `"1"` is a full database backup, `Compressed` `"0"` an
  uncompressed one. The test `Header_NamesAnUncompressedFullBackupOfTheFixtureDatabase` checks both, the
  `DatabaseName` and the `DatabaseVersion` against `databaseVersion`.
- `backupSets`: the output of `RESTORE HEADERONLY` on `OrcaSets.bak` (`headerOnly`), one object per backup set,
  as in `backup`. The script checks each set with `RESTORE VERIFYONLY ... WITH FILE = <position>`.

## Tables and formulas

`dbo.HeapTable` (no index) and `dbo.ClusteredTable` (clustered primary key on `id`) have the same columns
and the same 1000 rows, `n` = 1 to 1000. Integer arithmetic below is exact (no overflow).

| Column | Type | n = 1 | n = 2 | other n |
| --- | --- | --- | --- | --- |
| `id` | `int` | 1 | 2 | n |
| `c_int` | `int` | -2147483648 | 2147483647 | n × 2000003 − 1000000000 |
| `c_bigint` | `bigint` | -9223372036854775808 | 9223372036854775807 | n × 9000000000000007 − 4500000000000000000 |
| `c_bit` | `bit` | 0 | 0 | 1 when n mod 3 = 0, else 0 |
| `c_decimal` | `decimal(18,4)` | -99999999999999.9999 | 99999999999999.9999 | n × 1234.5678 − 500000 |
| `c_datetime` | `datetime` | 1753-01-01 00:00:00.000 | 9999-12-31 23:59:59.997 | see below |
| `c_guid` | `uniqueidentifier` | all bytes 0x00 | all bytes 0xFF | see below |
| `c_nullable` | `int NULL` | 3 | 6 | NULL when n mod 5 = 0, else n × 3 |
| `c_datetime2` | `datetime2(7)` | see below | see below | see below |
| `c_varchar` | `varchar(60)` | empty string | 60 × `z` | `row ` + n + (n mod 40) × `x` |
| `c_nvarchar` | `nvarchar(60)` | empty string | 60 × `€` | `äöü€ ` + n + (n mod 40) × `ß` |

`c_bit` and `c_nullable` follow their formula for n = 1 and 2 as well.

**`c_datetime`** is built from its storage: `days` since 1900-01-01 and `ticks` of 1/300 s since midnight.
n = 1: days = −53690, ticks = 0. n = 2: days = 2958463, ticks = 25919999.
Other n: days = n × 37 + 30000, ticks = (n × 7777777) mod 25920000.
The value is 1900-01-01 + days + ticks / 300 s; SQL Server shows it rounded to milliseconds.

**`c_guid`**: the 16 bytes, in storage order, are the big-endian 32-bit integers n, n × 31, n × 257 and
n × 65537. .NET's `new Guid(bytes)` takes the same order.

**`c_datetime2`**: 2000-01-01 00:00:00 + n × 17 days + n × 37 seconds + ((n × 1234567) mod 10000000) × 100 ns,
for every n. The RawCore tests skip this column, as RawCore has no `datetime2` type; the read API tests check it.

## dbo.DateTimeTable

A clustered table (primary key `id`) with 1000 rows, n = 1 to 1000: `c_date date`, and `c_time_p time(p)`,
`c_datetime2_p datetime2(p)` and `c_datetimeoffset_p datetimeoffset(p)` for every precision p = 0 to 7.
Every value is built from these parts:

| Part | n = 1 | n = 2 | other n |
| --- | --- | --- | --- |
| days since 0001-01-01 | 0 | 3652058 (9999-12-31) | n × 2909 + 693595 |
| seconds since midnight | 0 | 86399 | (n × 7919) mod 86400 |
| fraction, in units of 10^-p s | 0 | 10^p − 1 | (n × 1234567) mod 10^p |
| offset in minutes | −840 (−14:00) | +840 (+14:00) | (n × 37) mod 1681 − 840 |

- `c_date`: 0001-01-01 + days.
- `c_time_p`: seconds + fraction × 10^-p s.
- `c_datetime2_p`: 0001-01-01 + days + seconds + fraction × 10^-p s.
- `c_datetimeoffset_p`: the `c_datetime2_p` value as local time at the offset.

n = 1 holds the minimum of each type, n = 2 the maximum, e.g. `23:59:59.9999999` for `time(7)`.

## dbo.LobTable

A clustered table (primary key `id`) with 100 rows, n = 1 to 100: `c_varcharmax varchar(max)`,
`c_nvarcharmax nvarchar(max)`, `c_varbinarymax varbinary(max)`, `c_text text`, `c_ntext ntext` and
`c_image image`, all NULL-able. `text in row` is on, so short `text`, `ntext` and `image` values are stored in
the row, like short values of the (max) types.

Every value of row n has the same length L in bytes, but `c_nvarcharmax` of row 1:

| n | L |
| --- | --- |
| 1 | 100000; `c_nvarcharmax`: 1100000 |
| n mod 5 = 0 | NULL |
| n mod 5 = 1 | 0 (empty) |
| n mod 5 = 2 | 2 × (n mod 30) + 2 (in row) |
| n mod 5 = 3 | 8000 |
| n mod 5 = 4 | 8002 + 2 × ((n × 53) mod 4000) |

- `c_varcharmax`, `c_text`: L characters of `ABCDEFGHIJKLMNOPQRSTUVWXYZ` repeated, from letter n mod 26 (0 = `A`).
- `c_nvarcharmax`, `c_ntext`: L / 2 characters of `äöü€ßÆØÅabcdefg` repeated, from character n mod 15.
- `c_varbinarymax`, `c_image`: L bytes of 0x00 to 0xFF repeated, from byte n mod 256.

## dbo.LobTextPointerTable

The `id`, `c_text`, `c_ntext` and `c_image` columns of dbo.LobTable, with `text in row` off: every non-NULL
value is stored off-row behind a 16-byte text pointer.

## dbo.OverflowTable

A clustered table (primary key `id`) with 100 rows, n = 1 to 100: `c_varchar_1 varchar(8000)`,
`c_varchar_2 varchar(8000)`, `c_varbinary_1 varbinary(8000)` and `c_varbinary_2 varbinary(8000)`, all NOT NULL.
Rows with an even n fit in 8060 bytes; rows with an odd n exceed them, so SQL Server pushes some of their
values to row-overflow pages. Column k = 1 to 4, in that order, of row n has the length L in bytes:

| n | L |
| --- | --- |
| 1 | 8000 |
| 2 | 0 (empty) |
| other even n | (n × 7 + k × 131) mod 1900 |
| other odd n | 3000 + (n × 389 × k) mod 5001 |

- `c_varchar_1`, `c_varchar_2`: L characters of `ABCDEFGHIJKLMNOPQRSTUVWXYZ` repeated, from letter (n + k) mod 26
  (0 = `A`).
- `c_varbinary_1`, `c_varbinary_2`: L bytes of 0x00 to 0xFF repeated, from byte (n × k) mod 256.

In each fixture, 35, 34, 36 and 31 values of the four columns, in that order, are row-overflow values; the
others are in the row. The test `OverflowTable_HasInRowAndRowOverflowValuesInEveryColumn` counts them.

## dbo.ForwardedTable

A heap with 500 rows, n = 1 to 500: `id int`, `c_int int` and `c_varchar varchar(1000)`, all NOT NULL, and
`c_tail varchar(100) NULL`. The rows are inserted with `c_varchar` = `short ` + n; then the rows with n mod 5 = 0
are updated to the longer value. The
full pages leave no room for most of them, so SQL Server moves those rows to other pages and leaves a forwarding
stub in their place: 98 of the 100 in each fixture.

| Column | Value |
| --- | --- |
| `id` | n |
| `c_int` | n × 7 |
| `c_varchar` | n mod 5 = 0: `long ` + n + ` ` + (500 + n mod 100) × `f`; else `short ` + n |
| `c_tail` | NULL when n mod 3 = 0; else empty when n mod 2 = 0; else `tail ` + n |

`c_tail` is the last variable-length column. A forwarded record leaves out trailing empty variable-length
columns, so its back pointer to the forwarding stub takes their place.

## dbo.GhostTable

A clustered table (primary key `id`) with 1000 rows, n = 1 to 1000: `id int`, `c_int int` = n × 11 and
`c_varchar varchar(100)` = `ghost ` + n, all NOT NULL. The rows with n mod 4 = 0 are deleted with trace flag 661
on, which turns off the ghost cleanup task, so they stay on their pages as 250 ghost records until the database
goes offline. The other 750 rows are live.

## dbo.PartitionHeapTable and dbo.PartitionClusteredTable

A heap and a clustered table (primary key `id`) with the same 400 rows, n = 1 to 400: `id int`,
`c_int int` = n × 19 and `c_varchar varchar(100)` = `partition ` + n, all NOT NULL. Both lie on the partition
scheme `OrcaPartitionScheme`, `ALL TO ([PRIMARY])`, of the function `OrcaPartitionFunction`,
`RANGE RIGHT FOR VALUES (0, 100, 200, 300)` on `id`: five partitions, holding id < 0 (empty), 1-99, 100-199,
200-299 and 300-400. Each partition has its own rowset and IN_ROW_DATA allocation unit; the empty one has no
pages.

## dbo.TypesTable

A clustered table (primary key `id`) with 200 rows, n = 1 to 200. Every column but `id` is NULL-able and NULL when
n mod 10 = 0. Row 1 holds the minimum of each type, row 2 the maximum; `sign` is 1 for even n and −1 for odd n.

| Column | Type | n = 1 | n = 2 | other n |
| --- | --- | --- | --- | --- |
| `id` | `int` | 1 | 2 | n |
| `c_char` | `char(10)` | empty | 10 × `~` | `c` + n |
| `c_nchar` | `nchar(10)` | empty | 10 × `€` | `ä` + n |
| `c_binary` | `binary(8)` | 8 × 0x00 | 8 × 0xFF | n × 2654435761 as a big-endian 64-bit integer |
| `c_varbinary` | `varbinary(20)` | empty | 20 × 0xFF | n × 1000003 as a big-endian 32-bit integer |
| `c_tinyint` | `tinyint` | 0 | 255 | n |
| `c_smallint` | `smallint` | −32768 | 32767 | n × 157 − 16000 |
| `c_money` | `money` | −922337203685477.5808 | 922337203685477.5807 | n × 12345.6789 − 1000000 |
| `c_smallmoney` | `smallmoney` | −214748.3648 | 214748.3647 | n × 123.4567 − 10000 |
| `c_float` | `float` | −1.7976931348623157E+308 | 1.7976931348623157E+308 | sign × n / 7 × 2^(n mod 40 − 20) |
| `c_real` | `real` | −3.4028235E+38 | 3.4028235E+38 | sign × n / 7 as `float`, rounded to `real` |
| `c_numeric_5_2` | `numeric(5,2)` | −999.99 | 999.99 | (n × 37 − 99999) / 100 |
| `c_numeric_15_5` | `numeric(15,5)` | −9999999999.99999 | 9999999999.99999 | n × 123456.78901 − 5000000 |
| `c_numeric_28_10` | `numeric(28,10)` | −999999999999999999.9999999999 | 999999999999999999.9999999999 | n × 1234567890123.4567890123 |
| `c_numeric_38_0` | `numeric(38,0)` | −(10^38 − 1) | 10^38 − 1 | n × 10^30 + n |
| `c_smalldatetime` | `smalldatetime` | 1900-01-01 00:00 | 2079-06-06 23:59 | 1900-01-01 + n × 211 days + (n × 997 mod 1440) minutes |

`char(10)` and `nchar(10)` values are padded with spaces to 10 characters, and the expected values include the
padding. The `float` and `real` values are computed in IEEE 754 arithmetic, so a test can compare them bit for bit.

## dbo.XmlVariantTable

A clustered table (primary key `id`) with 100 rows, n = 1 to 100: `c_xml xml NULL` and `c_variant sql_variant NULL`.

`c_xml`, in the first case that applies:

| n | XML text |
| --- | --- |
| n mod 10 = 0 | NULL |
| n mod 25 = 1 | `<big n="`n`">` + `<item i="`i`">Æ text `i`</item>` for i = 1 to 400 + `</big>`, stored off-row |
| n mod 3 = 0 | `<p:row xmlns:p="urn:orcamdf:`(n mod 4)`" xmlns="urn:default" n="`n`"><p:name>ß `n`</p:name><value>`n`</value></p:row>` |
| other n | `<row n="`n`"><name>äöü€ `n`</name><value>`(n × 7)`</value></row>` |

The read API gives an xml value as text, which may declare the namespaces with other prefixes; a test parses both
sides, removes the namespace declarations and compares them with `XNode.DeepEquals`.

`c_variant`, by n mod 8:

| n mod 8 | Base type | Value |
| --- | --- | --- |
| 0 | | NULL |
| 1 | `int` | n × 1000003 − 50000000 |
| 2 | `bigint` | n × 9000000000000007 − 450000000000000000 |
| 3 | `decimal(18,4)` | n × 1234.5678 − 50000 |
| 4 | `datetime` | 2000-01-01 + n × 37 days + n × 7919 seconds |
| 5 | `nvarchar(50)` | `äöü€ variant ` + n |
| 6 | `varbinary(16)` | n × 1000003 as a big-endian 32-bit integer, then 0xC0 0xFF 0xEE |
| 7 | `varchar(50)` | `variant ` + n |

## dbo.SparseTable

A clustered table (primary key `id`) with 200 rows, n = 1 to 200. `c_dense`, `c_label` and `c_note` are not
sparse; the other columns are `SPARSE NULL`, and their values live in the record's sparse vector, the last
variable-length entry. SQL Server leaves out a NULL at the end of the variable-length columns before the vector,
so in the odd rows, where `c_note` is NULL, the vector follows `c_label`. Row 1 has no sparse value at all.

| Column | Type | Value |
| --- | --- | --- |
| `id` | `int` | n |
| `c_dense` | `int` | n × 11 |
| `c_int` | `int SPARSE` | n × 1000003 − 50000000 when n mod 5 = 0, else NULL |
| `c_bigint` | `bigint SPARSE` | n × 9000000000000007 − 450000000000000000 when n mod 7 = 0, else NULL |
| `c_bit` | `bit SPARSE` | when n mod 4 = 0: 1 when n mod 8 = 0, else 0; else NULL |
| `c_decimal` | `decimal(18,4) SPARSE` | n × 1234.5678 − 50000 when n mod 6 = 0, else NULL |
| `c_datetime2` | `datetime2(7) SPARSE` | `c_datetime2` of dbo.ClusteredTable when n mod 9 = 0, else NULL |
| `c_varchar` | `varchar(50) SPARSE` | empty string when n = 3; `sparse ` + n when n mod 3 = 0; else NULL |
| `c_nvarchar` | `nvarchar(50) SPARSE` | `äöü€ ` + n when n mod 8 = 0, else NULL |
| `c_varbinary` | `varbinary(16) SPARSE` | n × 1000003 as a big-endian 32-bit integer when n mod 10 = 0, else NULL |
| `c_label` | `varchar(20)` | `dense ` + n |
| `c_note` | `varchar(20) NULL` | `note ` + n when n mod 2 = 0, else NULL |

## dbo.ColumnSetTable

A clustered table (primary key `id`) with 100 rows, n = 1 to 100: four sparse columns and the column set
`c_set xml COLUMN_SET FOR ALL_SPARSE_COLUMNS` over them. SQL Server computes the column set from the non-NULL
sparse values and does not store it.

| Column | Type | Value |
| --- | --- | --- |
| `id` | `int` | n |
| `c_int` | `int SPARSE` | n × 7 − 300 when n mod 3 = 0, else NULL |
| `c_varchar` | `varchar(50) SPARSE` | `set <` + n + `> & more` when n mod 4 = 0, else NULL |
| `c_date` | `date SPARSE` | 2000-01-01 + n × 37 days when n mod 5 = 0, else NULL |
| `c_decimal` | `decimal(9,2) SPARSE` | n × 12.5 when n mod 6 = 0, else NULL |
| `c_set` | `xml` | see below |

`c_set` is the XML text `SELECT` gives: for each non-NULL sparse column, in column order, `<`name`>`value`</`name`>`,
with the value as XML text: an integer, the decimal with its 2 decimal places, the date as `yyyy-MM-dd`, the
`varchar` with `&`, `<` and `>` escaped as `&amp;`, `&lt;` and `&gt;`. NULL when all four are NULL. Row 12, for
example: `<c_int>-216</c_int><c_varchar>set &lt;12&gt; &amp; more</c_varchar><c_decimal>150.00</c_decimal>`.

## dbo.AlterClusteredTable and dbo.AlterHeapTable

A clustered table (primary key `id`) and a heap with the same 100 rows, n = 1 to 100, changed by `ALTER TABLE`
after the insert:

1. Created with `id int`, `c_int int` = n × 23, `c_dropped bigint NULL` = n × 1000000007 and
   `c_varchar varchar(50)` = `alter ` + n, then the rows inserted.
2. `ADD c_added bigint NULL`, then `c_added` = n × 3000000019 for even n.
3. `DROP COLUMN c_dropped`, `ADD c_later varchar(30) NULL`, then `c_later` = `later ` + n for n mod 5 = 0.
4. Rebuilt: the clustered table with `ALTER TABLE … REBUILD`, the heap with
   `REBUILD WITH (DATA_COMPRESSION = PAGE)`.

| Column | Type | Value |
| --- | --- | --- |
| `id` | `int` | n |
| `c_int` | `int` | n × 23 |
| `c_varchar` | `varchar(50)` | `alter ` + n |
| `c_added` | `bigint NULL` | n × 3000000019 when n mod 2 = 0, else NULL |
| `c_later` | `varchar(30) NULL` | `later ` + n when n mod 5 = 0, else NULL |

The columns keep their column ids 1, 2, 4, 5 and 6; the rebuild gives them the positions 1 to 5 in the record,
`hbcolid` in `sys.sysrscols`, whose `rscolid` is the column id.

## dbo.AddClusteredTable and dbo.AddHeapTable

A clustered table (primary key `id`) and a heap with the same 120 rows, changed by `ALTER TABLE` and not rebuilt,
so that the records written before a column was added lack it:

1. Created with `id int`, `c_int int` = n × 29, `c_dropped bigint NULL` = n × 1000000007 and
   `c_varchar varchar(50)` = `add ` + n, then rows 1 to 100 inserted.
2. `ADD c_added bigint NULL`, then `c_added` = n × 3000000019 for even n.
3. `DROP COLUMN c_dropped`, `ADD c_later varchar(30) NULL` and
   `ADD c_default int NOT NULL CONSTRAINT … DEFAULT 4242`.
4. Rows 101 to 120 inserted with every column given.

| Column | Type | n ≤ 100 | n > 100 |
| --- | --- | --- | --- |
| `id` | `int` | n | n |
| `c_int` | `int` | n × 29 | n × 29 |
| `c_varchar` | `varchar(50)` | `add ` + n | `add ` + n |
| `c_added` | `bigint NULL` | n × 3000000019 when n mod 2 = 0, else NULL | n × 3000000019 |
| `c_later` | `varchar(30) NULL` | NULL | `later ` + n |
| `c_default` | `int` | 4242, the default | n × 7 |

The records of rows 1 to 100 lack `c_later` and `c_default`: their column count, in the null bitmap, is below
the null bit of those columns. SQL Server adds
`c_default` as a metadata-only change and keeps its default as a `sql_variant` in `sys.sysseobjvalues`, in the
row with `valclass` = 1, `id` = the rowset id, `subid` = the column's `hbcolid` and `valnum` = 0; the dropped column
`c_dropped` keeps its place in the records. The test `AddTables_OldRecordsLackTheColumnAddedWithADefault` counts
the 100 records without `c_default`.

## dbo.PageTypesClusteredTable and dbo.PageTypesHeapTable

A clustered table (primary key `id`) and a heap with `DATA_COMPRESSION = PAGE` and the same 600 rows, n = 1 to
600, rebuilt after the insert. Their columns are of types the engine does not decode compressed; the tests
check that each such value comes back `UnsupportedType`, or `Null`, and that `id` reads. Column k is NULL when
(n + k) mod 9 = 0:

| k | Column | Type | Value |
| --- | --- | --- | --- |
| | `id` | `int` | n |
| 1 | `c_char` | `char(10) NULL` | `c` + n |
| 2 | `c_nchar` | `nchar(5) NULL` | `n` + (n mod 1000) |
| 3 | `c_binary` | `binary(4) NULL` | n × 1000003 as a big-endian 32-bit integer |
| 4 | `c_tinyint` | `tinyint NULL` | n mod 256 |
| 5 | `c_smallint` | `smallint NULL` | n × 3 |
| 6 | `c_money` | `money NULL` | n × 1.5 |
| 7 | `c_smallmoney` | `smallmoney NULL` | n × 0.25 |
| 8 | `c_float` | `float NULL` | n / 7 |
| 9 | `c_real` | `real NULL` | n / 3 as `float`, rounded to `real` |
| 10 | `c_smalldatetime` | `smalldatetime NULL` | 2000-01-01 + n minutes |

Each table has 4 data pages. One of them has compression info with an anchor record and no dictionary, flags
0x02, whose header holds no dictionary offset; the test `PageTypesTables_HaveAPageWithAnAnchorAndNoDictionary`
checks that such a page exists.

## dbo.PageDictionaryTable

A clustered table with `DATA_COMPRESSION = PAGE` and 1000 rows, n = 1 to 1000, rebuilt after the insert:
`c_guid uniqueidentifier` (primary key) and `c_int int`, both NOT NULL.

- `c_guid`: the MD5 hash of the ASCII text of n, `CAST(HASHBYTES('MD5', …) AS uniqueidentifier)`; its 16 bytes,
  in storage order, are the hash. .NET's `new Guid(bytes)` takes the same order.
- `c_int`: (n mod 20) × 1000003.

The keys share no prefix and `c_int` repeats 20 values, so SQL Server gives the pages a dictionary and no
anchor record: compression info flags 0x04. Such a header, like one with flags 0x02, holds no dictionary offset;
only flags 0x06 add it. The test `PageDictionaryTable_HasAPageWithADictionaryAndNoAnchor` checks that a page with
flags 0x04 exists.

## dbo.ComputedClusteredTable and dbo.ComputedHeapTable

A clustered table (primary key `id`) and a heap with the same 100 rows, n = 1 to 100:

| Column | Type | Value |
| --- | --- | --- |
| `id` | `int` | n |
| `v` | `int` | n × 31 |
| `c_comp` | `AS v * 2` | not stored |
| `c_pers` | `AS v + 1 PERSISTED` | n × 31 + 1 |
| `c_varchar` | `varchar(20)` | `computed ` + n |

`sys.syscolpars.status` marks both computed columns with 0x10, and the persisted one also with 0x40. `c_pers` has a
row in `sys.sysrscols` and is stored like any other column; `c_comp` has none, and the read API gives it as
`UnsupportedType`. `create.sql` sets `QUOTED_IDENTIFIER` on before these tables, which a persisted computed
column needs and sqlcmd turns off.

## dbo.RcsiTable and dbo.AdrTable

Clustered tables (primary key `id`) with 500 rows, n = 1 to 500: `id int`, `c_int int` and `c_varchar varchar(100)`,
all NOT NULL. The rows are inserted with `c_int` = n × 13 and `c_varchar` = `before ` + n; then the rows with
n mod 2 = 0 are updated:

| Column | n mod 2 = 0 | else |
| --- | --- | --- |
| `id` | n | n |
| `c_int` | n × 17 | n × 13 |
| `c_varchar` | `updated ` + n | `before ` + n |

dbo.RcsiTable is written with `READ_COMMITTED_SNAPSHOT` on, dbo.AdrTable with `ACCELERATED_DATABASE_RECOVERY` on.
Either setting gives every record the database writes a 14-byte versioning tag, marked by bit 6 of status byte A.
Both settings are switched on only after all other tables are written, so that those tables' records stay as they
are: `READ_COMMITTED_SNAPSHOT` for dbo.RcsiTable and off again, then `ACCELERATED_DATABASE_RECOVERY` for dbo.AdrTable,
which stays on until the database goes offline. dbo.AdrTable exists only from SQL Server 2019 on, which brought
accelerated database recovery. In each fixture, all 500 records of each table carry the tag; the test
`VersionedTables_EveryRecordCarriesAVersioningTag` counts them.

## dbo.RowHeapTable and dbo.RowClusteredTable

A heap and a clustered table (primary key `id`) with `DATA_COMPRESSION = ROW`. Both hold the columns and the
1000 rows of dbo.ClusteredTable, then 24 NULL-able bit columns `c_bit_1` to `c_bit_24`, so that a record
has 35 columns, i.e. two clusters of up to 30 columns:

- `c_bit_k`: NULL when (n + k) mod 7 = 0, else bit (k − 1) mod 10 of n, i.e. (n / 2^((k − 1) mod 10)) mod 2.

ROW compression stores a value of up to 8 bytes in the record's short data region and a longer one in its
long data region. `c_decimal`, `c_varchar` and `c_nvarchar` have values in both; `c_guid`, always 16 bytes,
only in the long one. `c_nvarchar` is stored with Unicode compression.

## dbo.PageHeapTable and dbo.PageClusteredTable

A heap and a clustered table (primary key `id`) with `DATA_COMPRESSION = PAGE`, rebuilt after the insert, as
SQL Server writes the anchor record and the dictionary of a page when it rebuilds it. Both hold the columns and
the 1000 rows of dbo.ClusteredTable, then:

| Column | Type | n ≤ 500 | n > 500 |
| --- | --- | --- | --- |
| `c_prefix` | `varchar(80) NULL` | `orcamdf-common-prefix-` + 30 × `p` + `-` + n | NULL |
| `c_repeat` | `varchar(40) NULL` | `repeat-` + the letter (n mod 4) from `A` + 20 × `r` | NULL |
| `c_repeat_int` | `int NULL` | (n mod 3) × 1000000 | NULL |
| `c_noise` | `varchar(256) NULL` | NULL | SHA-512 of the ASCII text of n, then of −n, as 256 upper-case hex digits |

The shared prefix and the repeated values give the pages of rows 1 to 500 an anchor record and a dictionary;
the pages of rows 501 to 1000, filled with `c_noise`, have none. In each fixture, each table has 8 pages
with both and 25 (clustered) or 26 (heap) pages without.

## OrcaMultiFile

A second database of four data files: `OrcaMultiFile.mdf` (file id 1, filegroup PRIMARY, 8 MB),
`OrcaMultiFile_second.ndf` (file id 3, filegroup SecondGroup, 1 MB), and `OrcaMultiFile_spread1.ndf` and
`OrcaMultiFile_spread2.ndf` (file ids 4 and 5, filegroup SpreadGroup, 1 MB each). File id 2 is the log, which is
not kept. `create-multifile.sql` creates it, `metadata-multifile.sql` writes `multifile.json`:

- `files`: the data files, with `fileId`, `name` and `filegroup`, from `sys.database_files`.
- `dataPages`: per table and file, the data pages SQL Server allocated, from `sys.dm_db_database_page_allocations`.

Three clustered tables (primary key `id`), n = 1 to the row count:

| Table | Filegroup | Rows | Columns |
| --- | --- | --- | --- |
| `dbo.PrimaryTable` | PRIMARY | 100 | `c_varchar varchar(100)` = `primary ` + n |
| `dbo.SecondTable` | SecondGroup | 300 | `c_int int` = n × 3, `c_varchar varchar(100)` = `second ` + n |
| `dbo.SpreadTable` | SpreadGroup | 2000 | `c_int int` = n × 5, `c_varchar varchar(200)` = `spread ` + n + ` ` + 150 × `s` |

SQL Server gives the extents of dbo.SpreadTable to the two files of SpreadGroup in turn: in each fixture, 24 of its
data pages lie in file 4 and 22 in file 5.

## dbo.SetTable of OrcaSets

`dbo.SetTable` (clustered primary key on `id`) has the rows `n` = 1 to 100 in set 1 of `OrcaSets.bak` and
`n` = 1 to 150 in set 2:

| Column | Type | n |
| --- | --- | --- |
| `id` | `int` | n |
| `c_int` | `int` | n × 7 − 500 |
| `c_nullable` | `int NULL` | NULL when n mod 4 = 0, else n × 2 |
| `c_varchar` | `varchar(60)` | `set row ` + n + (n mod 20) × `s` |

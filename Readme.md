**Fork notice:** this repository is a modified version of [OrcaMDF](https://github.com/improvedk/OrcaMDF) by Mark S. Rasmussen, changed since 2026-12-15. The git history lists every change. Statements in the first person below are the original author's. Like the original, this fork is licensed under the GNU General Public License v3.0, see `License.txt`.

**Status:** not maintained since 2026-12-18. Work on this fork has stopped, and the repository is archived. The sections below describe what is built; the issues closed as not planned list what was planned and not built.

This is the repository for the C# MDF file parser that I originally demoed at Miracle Open World 2011.

Please note that this code is highly experimental. Lots of stuff and special cases are either not supported or outright ignored at this point. While the code is under development, it's current state is purely prototypical.

The ```Database``` class targets SQL Server 2008 R2. The read API (```DataFileReader```) reads data files and full backups from SQL Server 2017 to 2025; the compatibility matrix below lists what is verified.

If you have any comments, suggestions or fixes, please let me know.

OrcaMDF
=======
OrcaMDF is a parser for Microsoft SQL Server data files. It allows you to read SQL Server data files without the use of SQL Server.

There are three ways in which you can use OrcaMDF to parse data files - through the read API (```DataFileReader```), the ```Database``` or the ```RawDatabase``` class.

Build and test
--------------
OrcaMDF builds with the .NET 8 SDK (on Debian: `apt install dotnet-sdk-8`).

* Build: `dotnet build`
* Test: `dotnet test`, with NUnit 3. The system tests that need a live SQL Server carry the NUnit category `SqlServer` and are left out by default; run them with `dotnet test src/OrcaMDF.Core.Tests -- 'NUnit.Where=cat == SqlServer'`.
* Lint: `dotnet format --verify-no-changes`
* Fixtures: `fixtures/generate.sh [--version 2017|2019|2022|2025]` regenerates the data files and backups from SQL Server 2017 to 2025 that the tests read; it needs Docker and `jq`. See `fixtures/README.md`.

Restore runs in locked mode: a changed dependency fails the restore until its `packages.lock.json` is updated with `dotnet restore --force-evaluate`.

Read API
--------
```DataFileReader``` in ```OrcaMDF.Read``` opens the data files of one database read-only, lists its user tables with their columns and types, and reads a table as rows:

```csharp
using (var reader = DataFileReader.Open("Sales.mdf"))
{
	var read = reader.ReadTable("Orders");

	foreach (var row in read.Rows)
		Console.WriteLine(row["OrderID"].Status + " " + row["OrderID"].Value);

	Console.WriteLine(read.Report.RowsRead + " rows, " + read.Report.RowsFailed + " failed");
}
```

Every value carries a status: ```Ok```, ```Null```, ```Unreadable``` (the bytes cannot be decoded with certainty), ```UnsupportedType```, ```LobMissing``` or ```Suspect```. A value is given only with ```Ok``` and ```Suspect```. Data, IAM and catalog pages are checked against their page checksum; LOB and row-overflow pages are not. The ```Ok``` and ```Null``` values of a data page whose checksum does not match become ```Suspect```, with the decoded value or null; a page written without a checksum, or with torn-page detection, counts as not verifiable and its values stay as they are. A matching checksum does not prove a page intact. An ```xml``` value is given as its XML text, a ```sql_variant``` value as a ```VariantValue``` with its base type, e.g. ```decimal(18,4)```, and its value. A sparse column set, which SQL Server computes and does not store, is given as the XML text ```SELECT``` gives: an element per non-NULL sparse value, in column order. ```LobMissing``` marks an off-row value whose LOB or row-overflow pages are missing, belong to another table or allocation unit, or link in a loop. The report of a table counts pages read, verified, failed and not verifiable, rows read, rows failed and the values per status per column, and names the pages that failed their checksum and, in ```UnreadablePages```, the data pages that cannot be parsed, once the rows have been enumerated. A data page whose slot array does not fit the page gives no rows; a slot that points outside the page's records counts its row as failed, and the page's other rows are read. A table whose catalog entry cannot be read, e.g. a column without a record layout, is listed in ```Tables``` with ```IsReadable``` false and the reason in ```Error```; it has no columns, ```ReadTable``` gives no rows for it, and the other tables are read. ```DataFileReader.CatalogPagesFailed``` lists the pages that failed their checksum while the catalog was read. The transaction log is not applied, so the rows can be transactionally inconsistent. The engine reads its pages through ```IPageSource```; ```DataFilePageSource``` reads them from data files.

```DataFileReader.Open``` takes all data files of a database, the primary ```.mdf``` and the ```.ndf``` files, in any order. ```DataFileIDs``` lists the data files the database's catalog names, ```MissingFileIDs``` those that were not opened. A table with data pages in a missing file gives the rows on its pages in the files present; its report counts the data pages in missing files in ```PagesMissing```, which may hold rows. An IAM page in a missing file is different: the next link of the IAM chain is on that page, so it ends the chain, and the pages that it and every later IAM page list, also in files that are present, are neither read nor counted; ```PagesMissing``` counts only that IAM page. This happens in any filegroup of two or more files when the missing file holds an IAM page of the table that is not the last in its chain, e.g. the first: then the table may give no rows at all. The primary file is always needed.

```DataFileReader.OpenBackup``` opens one full backup file (```BACKUP DATABASE … TO DISK```, uncompressed and unencrypted) read-only, shared for reading, and reads it like the data files: ```BackupPageSource``` walks the backup's Microsoft Tape Format (MTF) blocks and indexes the pages of its SQL Server data streams by the file and page id in each page's header; a page copied twice is read from its later copy. A page of a data file in the backup that the backup has no copy of reads as zeros, as an unwritten page does in the data file. The backup does not give the size of its data files, so a page past the end of a data file reads as zeros from the backup too, where reading it from the data file fails with an ```EndOfStreamException```. LOB, row-overflow and forwarding pointers past the end give the same result from both sources, ```LobMissing``` or a failed row. A next-page link of the catalog or an IAM chain link past the end does not: from the data file the read fails with the ```EndOfStreamException```, while from the backup the zero page has no records, so the catalog chain just ends there and an IAM page fails on its missing records instead. Nor does a data page that an IAM page lists past the end of the file: from the data file it stops the read of the table with the ```EndOfStreamException```, while from the backup it is a zero page, no data page, and is skipped without being counted in the report. A file that is not such a backup, e.g. a data file, a text file or a cut-off backup, fails at open with an ```InvalidDataException``` that gives the reason. A backup the reader cannot read fails at open with a ```NotSupportedException``` that names its kind, e.g. ```Sales.bak: compressed backup, not supported.```: a compressed or an encrypted (```WITH ENCRYPTION```) backup, which starts with the magic ```MSSQLBAK``` and a flag field instead of an MTF tape header, a differential backup, which the MTF data set header marks, a log backup, which holds log and no data pages, and a backup of a TDE database, whose pages carry the encrypted flag. The log part of the backup is not applied, so the rows reflect the pages as the backup copied them, which can be transactionally inconsistent; the report's ```Notice``` says so. A backup file can hold several backup sets appended to each other. ```DataFileReader.ListBackupSets``` lists them with their position, database name, backup type (```Full```, ```Differential``` or ```Log```), start and finish time and SQL Server version, and ```DataFileReader.OpenBackup(path, set)``` reads the set at that position, counted from 1 as ```RESTORE ... WITH FILE``` counts them. A file with one set opens it without a position; a file with several fails without one, with an ```ArgumentException``` that lists the sets. The start time comes from the MTF data set block; the finish time, the database name and the version come from the SQL Server configuration record at the end of each set, whose layout is read from the backups of SQL Server 2017 to 2025 and is not documented. Striped backups and backups of databases with more than one data file are not supported yet.

### Compatibility matrix

Based on the tests against the files in ```fixtures/```, which SQL Server wrote. **verified**: a test reads it and compares every value with its formula. **unsupported**: the read API does not decode it; a column of an unsupported type comes back as ```UnsupportedType```. **untested**: the code may handle it, but no test proves it. **not applicable**: the version does not have the feature. SQL Server 2016 is untested, as Microsoft publishes no Linux image for it.

| Feature | 2016 | 2017 | 2019 | 2022 | 2025 |
| --- | --- | --- | --- | --- | --- |
| ```int```, ```bigint```, ```bit```, ```decimal```, ```datetime```, ```uniqueidentifier```, ```nvarchar``` | untested | verified | verified | verified | verified |
| ```varchar``` (ASCII; other bytes come back ```Unreadable```, as the code page is not read yet) | untested | verified | verified | verified | verified |
| NULL values | untested | verified | verified | verified | verified |
| ```char(n)``` (ASCII, as ```varchar```), ```nchar(n)```, both with their padding, ```binary(n)```, ```varbinary(n)```, ```tinyint```, ```smallint```, ```money```, ```smallmoney```, ```float``` and ```real``` (bit for bit), ```numeric(p,s)``` up to precision 38 (beyond ```System.Decimal``` as ```SqlDecimal```), ```smalldatetime```, with NULLs and min/max values, uncompressed | untested | verified | verified | verified | verified |
| ```date```, and ```time```, ```datetime2```, ```datetimeoffset``` at every precision 0 to 7 | untested | verified | verified | verified | verified |
| ```xml``` (untyped: elements, attributes, namespaces, text, CDATA, comments, processing instructions), in row and off-row, given as XML text | untested | verified | verified | verified | verified |
| damaged binary XML (bad token, name index, length, nesting deeper than 128 levels), which comes back ```Unreadable``` | untested | verified | verified | verified | verified |
| typed ```xml``` values (XSD atomic values), DOCTYPE, nested binary XML documents, which come back ```Unreadable``` | untested | untested | untested | untested | untested |
| ```sql_variant``` with base types ```int```, ```bigint```, ```decimal```, ```datetime```, ```nvarchar```, ```varbinary```, ```varchar``` (ASCII), and NULL, given as ```VariantValue``` with the base type | untested | verified | verified | verified | verified |
| ```sql_variant``` with a base type the engine cannot decode, which comes back ```UnsupportedType``` | untested | verified | verified | verified | verified |
| ```sql_variant``` with other base types the engine decodes as columns, e.g. ```tinyint```, ```smallint```, ```money```, ```float```, ```real```, ```date```, ```time```, ```datetime2```, ```uniqueidentifier``` | untested | untested | untested | untested | untested |
| other types, e.g. ```timestamp```, ```hierarchyid```, ```geometry```, CLR types | unsupported | unsupported | unsupported | unsupported | unsupported |
| no compression | untested | verified | verified | verified | verified |
| ROW compression of ```int```, ```bigint```, ```bit```, ```decimal```, ```datetime```, ```uniqueidentifier```, ```datetime2```, ```varchar``` (ASCII), ```nvarchar``` (Unicode compression), with NULL values, in heaps and clustered indexes, in records of more than 30 columns | untested | verified | verified | verified | verified |
| PAGE compression of the same types, in heaps and clustered indexes, on pages with an anchor record and a dictionary, with only one of them (```int``` and ```uniqueidentifier``` with a dictionary and no anchor record), and on pages without | untested | verified | verified | verified | verified |
| PAGE compression of ```char```, ```nchar```, ```binary```, ```tinyint```, ```smallint```, ```money```, ```smallmoney```, ```float```, ```real``` and ```smalldatetime```, in heaps and clustered indexes: the values come back ```UnsupportedType``` and the rows keep their other values | untested | verified | verified | verified | verified |
| ROW and PAGE compression of other types, which come back ```UnsupportedType```; compressed records with more than 127 columns, ghost and forwarded records, which count as failed rows; anchor prefixes of 128 bytes and more, which come back ```Unreadable``` | unsupported | unsupported | unsupported | unsupported | unsupported |
| heap, clustered index | untested | verified | verified | verified | verified |
| ```varchar(max)```, ```nvarchar(max)```, ```varbinary(max)```, ```text```, ```ntext```, ```image```, in row and off-row up to 1.1 MB, ```text in row``` on and off (```varchar(max)``` and ```text``` ASCII, as ```varchar```) | untested | verified | verified | verified | verified |
| off-row LOB values with more than one level of INTERNAL LOB pages (over about 4 MB) | untested | untested | untested | untested | untested |
| damaged LOB pointers and overwritten LOB pages, which come back ```LobMissing``` | untested | verified | verified | verified | verified |
| row overflow of ```varchar``` (ASCII) and ```varbinary``` values up to 8000 bytes in an uncompressed clustered index, mixed with rows that fit in-row | untested | verified | verified | verified | verified |
| damaged row-overflow pointers (past the end of the file, into another allocation unit, to a record that is no row-overflow value), which come back ```LobMissing``` | untested | verified | verified | verified | verified |
| row overflow of ```nvarchar```, and in heaps | untested | untested | untested | untested | untested |
| row overflow in ROW- and PAGE-compressed tables, which comes back ```UnsupportedType``` | unsupported | unsupported | unsupported | unsupported | unsupported |
| forwarded records in uncompressed heaps, each row read once through its forwarding stub | untested | verified | verified | verified | verified |
| damaged forwarding stubs (pointing to themselves, to another stub, to the forwarded record of another stub, past the end of the file, into another table) and forwarded records without a stub, which count as failed rows | untested | verified | verified | verified | verified |
| ghost records (deleted rows) in uncompressed tables, which are left out | untested | verified | verified | verified | verified |
| records with the 14-byte versioning tag written under read committed snapshot isolation (RCSI), in an uncompressed clustered index | untested | verified | verified | verified | verified |
| records with the versioning tag written under accelerated database recovery (ADR), in an uncompressed clustered index | not applicable | not applicable | verified | verified | verified |
| versioning tags under snapshot isolation, in heaps and in compressed tables | untested | untested | untested | untested | untested |
| several data files in several filegroups: a table in a secondary filegroup, a table spread over two files | untested | verified | verified | verified | verified |
| a database opened without one of its secondary files: the reader names the missing file and tables in the other files are read in full | untested | verified | verified | verified | verified |
| a table in a filegroup of two files, without the file whose IAM page comes last in the table's IAM chain: the rows in the file present are read | untested | verified | verified | verified | verified |
| a table in a filegroup of two files, without the file of its first IAM page: the IAM chain ends there, the table gives no rows, and its report counts that one IAM page as missing | untested | verified | verified | verified | verified |
| a table in a filegroup of three or more files with one of them missing | untested | untested | untested | untested | untested |
| a database opened without its primary file, which holds the catalog | unsupported | unsupported | unsupported | unsupported | unsupported |
| partitioned uncompressed heaps and clustered tables (range function, five partitions, one of them empty, in one filegroup), every partition read through its own IAM chain | untested | verified | verified | verified | verified |
| partitioned tables with compressed partitions or partitions in several filegroups | untested | untested | untested | untested | untested |
| page checksums: no mismatch on any page of the fixtures; a flipped bit on a data page gives its values as ```Suspect``` and the report names the page; a data page without the checksum flag counts as not verifiable; a catalog page that fails is listed | untested | verified | verified | verified | verified |
| a data page that cannot be parsed: every slot pointing past the page, where the report names the page, its slots count as failed rows and every other row equals its formula; a slot count larger than the page, where the report names the page and the other pages are read | untested | verified | verified | verified | verified |
| a table whose catalog entry is damaged (a column in ```sys.syscolpars``` without a ```sys.sysrscols``` row): the table is listed as unreadable, the other tables are listed and read | untested | verified | verified | verified | verified |
| damaged IAM pages, catalog pages that fail their checksum but still parse, a data page whose type or allocation unit in its header is damaged (skipped without a trace) | untested | untested | untested | untested | untested |
| torn-page detection, which counts as not verifiable; checksums of LOB and row-overflow pages, which are not checked | unsupported | unsupported | unsupported | unsupported | unsupported |
| persisted computed columns (```AS … PERSISTED```), stored like any other column, in uncompressed clustered tables and heaps | untested | verified | verified | verified | verified |
| computed columns that are not persisted, which SQL Server does not store: the column is listed and comes back ```UnsupportedType``` | unsupported | unsupported | unsupported | unsupported | unsupported |
| ```ALTER TABLE``` ADD and DROP COLUMN followed by a rebuild, in a clustered table (```REBUILD```) and a heap (```REBUILD WITH (DATA_COMPRESSION = PAGE)```): the dropped column is not returned | untested | verified | verified | verified | verified |
| rows written before ```ALTER TABLE``` ADD COLUMN, not rebuilt, in a clustered table and a heap: a column missing from the record is NULL, or the default from the catalog for a column added ```NOT NULL``` with a ```DEFAULT``` (```int```); a dropped column still in the records is not returned | untested | verified | verified | verified | verified |
| a missing ```NOT NULL``` value without a default in the catalog, or whose default is not of the column's type, which comes back ```Unreadable```; missing columns in ROW- and PAGE-compressed records, which come back ```Unreadable```; defaults of other types | untested | untested | untested | untested | untested |
| sparse columns of ```int```, ```bigint```, ```bit```, ```decimal```, ```date```, ```datetime2```, ```varchar``` (ASCII), ```nvarchar``` and ```varbinary```, mostly NULL, with empty values and records without any sparse value, beside columns that are not sparse, also when the last of their variable-length columns is NULL, in uncompressed clustered tables; the column set, which SQL Server does not store, given as the XML text ```SELECT``` gives, built from sparse ```int```, ```decimal```, ```date``` and ```varchar``` (ASCII, with ```&```, ```<``` and ```>``` escaped) values | untested | verified | verified | verified | verified |
| sparse columns of other types and of the ```(max)``` types, and a column set over values of other types, values with control characters or a column whose name is no XML name, which come back ```UnsupportedType```; sparse columns in heaps, which are untested. SQL Server does not compress tables with sparse columns | unsupported | unsupported | unsupported | unsupported | unsupported |
| full backup of a database with one data file (```BACKUP DATABASE … TO DISK```, uncompressed, unencrypted, one backup in one file), read through ```DataFileReader.OpenBackup```: the same tables, rows, values and statuses as the data file | untested | verified | verified | verified | verified |
| compressed (```WITH COMPRESSION```), encrypted (```WITH ENCRYPTION```), differential and log backups and backups of a TDE database, each refused at open with its reason | unsupported | unsupported | unsupported | unsupported | unsupported |
| several full backup sets in one file: listed with position, database name, type, start and finish time and SQL Server version as ```RESTORE HEADERONLY``` gives them, each set read by its position; a file of several sets opened without a position fails and lists them | untested | verified | verified | verified | verified |
| striped backups, backups of databases with several data files | untested | untested | untested | untested | untested |

Database
--------
```Database``` is intended as a complete replacement for SQL Server when it comes to reading data files. It will automatically parse multiple data files, ensure they belong to the same database, read the boot page, read the metadata, expose DMVs are you're used to and allow you to scan both heaps and indexes (clustered & nonclustered).

While this results in a very powerful interface on top of a raw database file, it's also somewhat brittle as the database *must* be a SQL Server 2008 R2 database, and it must be absolutely corruption-free.

RawDatabase
-----------

Recommended reading
-------------------
Until I get the readme up to date, here's a series of blog posts detailing what OrcaMDF can do as well as how to use it:

* 2011-05-03 - http://improve.dk/introducing-orcamdf/
* 2011-05-05 - http://improve.dk/implementing-data-types-in-orcamdf/
* 2011-05-10 - http://improve.dk/parsing-dates-in-orcamdf/
* 2011-05-12 - http://improve.dk/reading-bits-in-orcamdf/
* 2011-06-14 - http://improve.dk/avoiding-regressions-in-orcamdf-by-system-testing/
* 2011-09-10 - http://improve.dk/orcamdf-feature-recap/
* 2011-10-24 - http://improve.dk/orcamdf-now-supports-databases-with-multiple-data-files/
* 2011-11-10 - http://improve.dk/orcamdf-now-exposes-metadata-through-system-dmvs/
* 2011-11-25 - http://improve.dk/orcamdf-studio-release-feature-recap/
* 2011-11-28 - http://improve.dk/automated-testing-of-orcamdf-against-multiple-sql-server-versions/
* 2012-02-07 - http://improve.dk/orcamdf-row-compression-support/
* 2012-08-27 - http://improve.dk/where-does-sql-server-store-the-source-for-stored-procedures/
* 2013-05-13 - http://improve.dk/orcamdf-is-now-available-on-nuget/
* 2013-11-04 - http://improve.dk/orcamdf-rawdatabase-a-swiss-army-knife-for-mdf-files/
* 2013-11-05 - http://improve.dk/corrupting-databases-purpose-using-orcamdf-corruptor/

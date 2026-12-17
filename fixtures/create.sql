-- Creates the fixture database. The value formulas are documented in fixtures/README.md.
SET NOCOUNT ON;

CREATE DATABASE OrcaFixture
ON PRIMARY (NAME = OrcaFixture, FILENAME = '/var/opt/mssql/data/OrcaFixture.mdf', SIZE = 8MB, FILEGROWTH = 1MB)
LOG ON (NAME = OrcaFixture_log, FILENAME = '/var/opt/mssql/data/OrcaFixture_log.ldf', SIZE = 8MB, FILEGROWTH = 1MB)
COLLATE SQL_Latin1_General_CP1_CI_AS;
GO

ALTER DATABASE OrcaFixture SET RECOVERY SIMPLE;
GO

USE OrcaFixture;
GO

CREATE TABLE dbo.ClusteredTable (
	id int NOT NULL PRIMARY KEY CLUSTERED,
	c_int int NOT NULL,
	c_bigint bigint NOT NULL,
	c_bit bit NOT NULL,
	c_decimal decimal(18, 4) NOT NULL,
	c_datetime datetime NOT NULL,
	c_guid uniqueidentifier NOT NULL,
	c_nullable int NULL,
	c_datetime2 datetime2(7) NOT NULL,
	c_varchar varchar(60) NOT NULL,
	c_nvarchar nvarchar(60) NOT NULL
);

CREATE TABLE dbo.HeapTable (
	id int NOT NULL,
	c_int int NOT NULL,
	c_bigint bigint NOT NULL,
	c_bit bit NOT NULL,
	c_decimal decimal(18, 4) NOT NULL,
	c_datetime datetime NOT NULL,
	c_guid uniqueidentifier NOT NULL,
	c_nullable int NULL,
	c_datetime2 datetime2(7) NOT NULL,
	c_varchar varchar(60) NOT NULL,
	c_nvarchar nvarchar(60) NOT NULL
);
GO

WITH numbers AS (
	SELECT TOP (1000) CAST(ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS int) AS n
	FROM sys.all_columns a CROSS JOIN sys.all_columns b
),
parts AS (
	SELECT
		n,
		CASE n WHEN 1 THEN -53690 WHEN 2 THEN 2958463 ELSE n * 37 + 30000 END AS dt_days,
		CASE n WHEN 1 THEN 0 WHEN 2 THEN 25919999 ELSE CAST(CAST(n AS bigint) * 7777777 % 25920000 AS int) END AS dt_ticks
	FROM numbers
)
INSERT INTO dbo.ClusteredTable
SELECT
	n,
	CASE n WHEN 1 THEN -2147483648 WHEN 2 THEN 2147483647 ELSE n * 2000003 - 1000000000 END,
	CASE n WHEN 1 THEN CAST(-9223372036854775808 AS bigint) WHEN 2 THEN CAST(9223372036854775807 AS bigint)
		ELSE CAST(n AS bigint) * 9000000000000007 - 4500000000000000000 END,
	CASE WHEN n % 3 = 0 THEN 1 ELSE 0 END,
	CASE n WHEN 1 THEN -99999999999999.9999 WHEN 2 THEN 99999999999999.9999 ELSE CAST(n * 1234.5678 - 500000 AS decimal(18, 4)) END,
	CAST(CAST(dt_days AS binary(4)) + CAST(dt_ticks AS binary(4)) AS datetime),
	CASE n WHEN 1 THEN CAST(0x00000000000000000000000000000000 AS uniqueidentifier)
		WHEN 2 THEN CAST(0xFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFF AS uniqueidentifier)
		ELSE CAST(CAST(n AS binary(4)) + CAST(n * 31 AS binary(4)) + CAST(n * 257 AS binary(4)) + CAST(n * 65537 AS binary(4)) AS uniqueidentifier) END,
	CASE WHEN n % 5 = 0 THEN NULL ELSE n * 3 END,
	DATEADD(nanosecond, (n * 1234567 % 10000000) * 100, DATEADD(second, n * 37, DATEADD(day, n * 17, CAST('2000-01-01' AS datetime2(7))))),
	CASE n WHEN 1 THEN '' WHEN 2 THEN REPLICATE('z', 60) ELSE 'row ' + CAST(n AS varchar(10)) + REPLICATE('x', n % 40) END,
	CASE n WHEN 1 THEN N'' WHEN 2 THEN REPLICATE(N'€', 60) ELSE N'äöü€ ' + CAST(n AS nvarchar(10)) + REPLICATE(N'ß', n % 40) END
FROM parts;

INSERT INTO dbo.HeapTable
SELECT * FROM dbo.ClusteredTable ORDER BY id;
GO

CREATE TABLE dbo.DateTimeTable (
	id int NOT NULL PRIMARY KEY CLUSTERED,
	c_date date NOT NULL,
	c_time_0 time(0) NOT NULL,
	c_time_1 time(1) NOT NULL,
	c_time_2 time(2) NOT NULL,
	c_time_3 time(3) NOT NULL,
	c_time_4 time(4) NOT NULL,
	c_time_5 time(5) NOT NULL,
	c_time_6 time(6) NOT NULL,
	c_time_7 time(7) NOT NULL,
	c_datetime2_0 datetime2(0) NOT NULL,
	c_datetime2_1 datetime2(1) NOT NULL,
	c_datetime2_2 datetime2(2) NOT NULL,
	c_datetime2_3 datetime2(3) NOT NULL,
	c_datetime2_4 datetime2(4) NOT NULL,
	c_datetime2_5 datetime2(5) NOT NULL,
	c_datetime2_6 datetime2(6) NOT NULL,
	c_datetime2_7 datetime2(7) NOT NULL,
	c_datetimeoffset_0 datetimeoffset(0) NOT NULL,
	c_datetimeoffset_1 datetimeoffset(1) NOT NULL,
	c_datetimeoffset_2 datetimeoffset(2) NOT NULL,
	c_datetimeoffset_3 datetimeoffset(3) NOT NULL,
	c_datetimeoffset_4 datetimeoffset(4) NOT NULL,
	c_datetimeoffset_5 datetimeoffset(5) NOT NULL,
	c_datetimeoffset_6 datetimeoffset(6) NOT NULL,
	c_datetimeoffset_7 datetimeoffset(7) NOT NULL
);
GO

-- dbo.DateTimeTable: date, and time, datetime2 and datetimeoffset at precisions 0 to 7.
WITH numbers AS (
	SELECT TOP (1000) CAST(ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS int) AS n
	FROM sys.all_columns a CROSS JOIN sys.all_columns b
),
parts AS (
	SELECT
		n,
		CASE n WHEN 1 THEN 0 WHEN 2 THEN 3652058 ELSE n * 2909 + 693595 END AS days,
		CASE n WHEN 1 THEN 0 WHEN 2 THEN 86399 ELSE n * 7919 % 86400 END AS secs,
		CASE n WHEN 1 THEN -840 WHEN 2 THEN 840 ELSE n * 37 % 1681 - 840 END AS offset,
		CASE n WHEN 1 THEN 0 WHEN 2 THEN 0 ELSE n * 1234567 % 1 END AS frac0,
		CASE n WHEN 1 THEN 0 WHEN 2 THEN 9 ELSE n * 1234567 % 10 END AS frac1,
		CASE n WHEN 1 THEN 0 WHEN 2 THEN 99 ELSE n * 1234567 % 100 END AS frac2,
		CASE n WHEN 1 THEN 0 WHEN 2 THEN 999 ELSE n * 1234567 % 1000 END AS frac3,
		CASE n WHEN 1 THEN 0 WHEN 2 THEN 9999 ELSE n * 1234567 % 10000 END AS frac4,
		CASE n WHEN 1 THEN 0 WHEN 2 THEN 99999 ELSE n * 1234567 % 100000 END AS frac5,
		CASE n WHEN 1 THEN 0 WHEN 2 THEN 999999 ELSE n * 1234567 % 1000000 END AS frac6,
		CASE n WHEN 1 THEN 0 WHEN 2 THEN 9999999 ELSE n * 1234567 % 10000000 END AS frac7
	FROM numbers
)
INSERT INTO dbo.DateTimeTable
SELECT
	n,
	CAST(DATEADD(day, days, CAST('0001-01-01' AS date)) AS date),
	CAST(CAST(DATEADD(nanosecond, frac0 * 1000000000, DATEADD(second, secs, DATEADD(day, days, CAST('0001-01-01' AS datetime2(7))))) AS datetime2(0)) AS time(0)),
	CAST(CAST(DATEADD(nanosecond, frac1 * 100000000, DATEADD(second, secs, DATEADD(day, days, CAST('0001-01-01' AS datetime2(7))))) AS datetime2(1)) AS time(1)),
	CAST(CAST(DATEADD(nanosecond, frac2 * 10000000, DATEADD(second, secs, DATEADD(day, days, CAST('0001-01-01' AS datetime2(7))))) AS datetime2(2)) AS time(2)),
	CAST(CAST(DATEADD(nanosecond, frac3 * 1000000, DATEADD(second, secs, DATEADD(day, days, CAST('0001-01-01' AS datetime2(7))))) AS datetime2(3)) AS time(3)),
	CAST(CAST(DATEADD(nanosecond, frac4 * 100000, DATEADD(second, secs, DATEADD(day, days, CAST('0001-01-01' AS datetime2(7))))) AS datetime2(4)) AS time(4)),
	CAST(CAST(DATEADD(nanosecond, frac5 * 10000, DATEADD(second, secs, DATEADD(day, days, CAST('0001-01-01' AS datetime2(7))))) AS datetime2(5)) AS time(5)),
	CAST(CAST(DATEADD(nanosecond, frac6 * 1000, DATEADD(second, secs, DATEADD(day, days, CAST('0001-01-01' AS datetime2(7))))) AS datetime2(6)) AS time(6)),
	CAST(CAST(DATEADD(nanosecond, frac7 * 100, DATEADD(second, secs, DATEADD(day, days, CAST('0001-01-01' AS datetime2(7))))) AS datetime2(7)) AS time(7)),
	CAST(DATEADD(nanosecond, frac0 * 1000000000, DATEADD(second, secs, DATEADD(day, days, CAST('0001-01-01' AS datetime2(7))))) AS datetime2(0)),
	CAST(DATEADD(nanosecond, frac1 * 100000000, DATEADD(second, secs, DATEADD(day, days, CAST('0001-01-01' AS datetime2(7))))) AS datetime2(1)),
	CAST(DATEADD(nanosecond, frac2 * 10000000, DATEADD(second, secs, DATEADD(day, days, CAST('0001-01-01' AS datetime2(7))))) AS datetime2(2)),
	CAST(DATEADD(nanosecond, frac3 * 1000000, DATEADD(second, secs, DATEADD(day, days, CAST('0001-01-01' AS datetime2(7))))) AS datetime2(3)),
	CAST(DATEADD(nanosecond, frac4 * 100000, DATEADD(second, secs, DATEADD(day, days, CAST('0001-01-01' AS datetime2(7))))) AS datetime2(4)),
	CAST(DATEADD(nanosecond, frac5 * 10000, DATEADD(second, secs, DATEADD(day, days, CAST('0001-01-01' AS datetime2(7))))) AS datetime2(5)),
	CAST(DATEADD(nanosecond, frac6 * 1000, DATEADD(second, secs, DATEADD(day, days, CAST('0001-01-01' AS datetime2(7))))) AS datetime2(6)),
	CAST(DATEADD(nanosecond, frac7 * 100, DATEADD(second, secs, DATEADD(day, days, CAST('0001-01-01' AS datetime2(7))))) AS datetime2(7)),
	TODATETIMEOFFSET(CAST(DATEADD(nanosecond, frac0 * 1000000000, DATEADD(second, secs, DATEADD(day, days, CAST('0001-01-01' AS datetime2(7))))) AS datetime2(0)), offset),
	TODATETIMEOFFSET(CAST(DATEADD(nanosecond, frac1 * 100000000, DATEADD(second, secs, DATEADD(day, days, CAST('0001-01-01' AS datetime2(7))))) AS datetime2(1)), offset),
	TODATETIMEOFFSET(CAST(DATEADD(nanosecond, frac2 * 10000000, DATEADD(second, secs, DATEADD(day, days, CAST('0001-01-01' AS datetime2(7))))) AS datetime2(2)), offset),
	TODATETIMEOFFSET(CAST(DATEADD(nanosecond, frac3 * 1000000, DATEADD(second, secs, DATEADD(day, days, CAST('0001-01-01' AS datetime2(7))))) AS datetime2(3)), offset),
	TODATETIMEOFFSET(CAST(DATEADD(nanosecond, frac4 * 100000, DATEADD(second, secs, DATEADD(day, days, CAST('0001-01-01' AS datetime2(7))))) AS datetime2(4)), offset),
	TODATETIMEOFFSET(CAST(DATEADD(nanosecond, frac5 * 10000, DATEADD(second, secs, DATEADD(day, days, CAST('0001-01-01' AS datetime2(7))))) AS datetime2(5)), offset),
	TODATETIMEOFFSET(CAST(DATEADD(nanosecond, frac6 * 1000, DATEADD(second, secs, DATEADD(day, days, CAST('0001-01-01' AS datetime2(7))))) AS datetime2(6)), offset),
	TODATETIMEOFFSET(CAST(DATEADD(nanosecond, frac7 * 100, DATEADD(second, secs, DATEADD(day, days, CAST('0001-01-01' AS datetime2(7))))) AS datetime2(7)), offset)
FROM parts;
GO

-- dbo.LobTable: the six LOB types, with NULL, empty, short, exactly 8000 bytes and longer values.
CREATE TABLE dbo.LobTable (
	id int NOT NULL PRIMARY KEY CLUSTERED,
	c_varcharmax varchar(max) NULL,
	c_nvarcharmax nvarchar(max) NULL,
	c_varbinarymax varbinary(max) NULL,
	c_text text NULL,
	c_ntext ntext NULL,
	c_image image NULL
);

-- Short text, ntext and image values are stored in the row, as for the (max) types.
EXEC sp_tableoption 'dbo.LobTable', 'text in row', 'ON';
GO

DECLARE @chars varchar(max) = REPLICATE(CAST('ABCDEFGHIJKLMNOPQRSTUVWXYZ' AS varchar(max)), 42400);
DECLARE @nchars nvarchar(max) = REPLICATE(CAST(N'äöü€ßÆØÅabcdefg' AS nvarchar(max)), 36700);
DECLARE @bytes varbinary(max) = 0x;
DECLARE @i int = 0;
WHILE @i < 256
BEGIN
	SET @bytes = @bytes + CAST(@i AS binary(1));
	SET @i = @i + 1;
END;
SET @bytes = CAST(REPLICATE(CAST(@bytes AS varchar(max)), 400) AS varbinary(max));

WITH numbers AS (
	SELECT TOP (100) CAST(ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS int) AS n
	FROM sys.all_columns
),
lengths AS (
	SELECT
		n,
		CASE
			WHEN n = 1 THEN 100000
			WHEN n % 5 = 0 THEN NULL
			WHEN n % 5 = 1 THEN 0
			WHEN n % 5 = 2 THEN 2 * (n % 30) + 2
			WHEN n % 5 = 3 THEN 8000
			ELSE 8002 + 2 * (n * 53 % 4000)
		END AS len
	FROM numbers
)
INSERT INTO dbo.LobTable
SELECT
	n,
	SUBSTRING(@chars, n % 26 + 1, len),
	SUBSTRING(@nchars, n % 15 + 1, CASE WHEN n = 1 THEN 1100000 ELSE len END / 2),
	SUBSTRING(@bytes, n % 256 + 1, len),
	CAST(SUBSTRING(@chars, n % 26 + 1, len) AS text),
	CAST(SUBSTRING(@nchars, n % 15 + 1, len / 2) AS ntext),
	CAST(SUBSTRING(@bytes, n % 256 + 1, len) AS image)
FROM lengths;
GO

-- dbo.LobTextPointerTable: the text, ntext and image values of dbo.LobTable with the default storage,
-- where every non-NULL value is stored off-row behind a 16-byte text pointer.
CREATE TABLE dbo.LobTextPointerTable (
	id int NOT NULL PRIMARY KEY CLUSTERED,
	c_text text NULL,
	c_ntext ntext NULL,
	c_image image NULL
);

INSERT INTO dbo.LobTextPointerTable
SELECT id, c_text, c_ntext, c_image
FROM dbo.LobTable;
GO

-- dbo.RowHeapTable and dbo.RowClusteredTable: the rows of dbo.ClusteredTable with ROW compression, plus
-- 24 NULL-able bit columns, so that a record has more than 30 columns, i.e. two column clusters.
CREATE TABLE dbo.RowClusteredTable (
	id int NOT NULL PRIMARY KEY CLUSTERED,
	c_int int NOT NULL,
	c_bigint bigint NOT NULL,
	c_bit bit NOT NULL,
	c_decimal decimal(18, 4) NOT NULL,
	c_datetime datetime NOT NULL,
	c_guid uniqueidentifier NOT NULL,
	c_nullable int NULL,
	c_datetime2 datetime2(7) NOT NULL,
	c_varchar varchar(60) NOT NULL,
	c_nvarchar nvarchar(60) NOT NULL,
	c_bit_1 bit NULL, c_bit_2 bit NULL, c_bit_3 bit NULL, c_bit_4 bit NULL, c_bit_5 bit NULL, c_bit_6 bit NULL,
	c_bit_7 bit NULL, c_bit_8 bit NULL, c_bit_9 bit NULL, c_bit_10 bit NULL, c_bit_11 bit NULL, c_bit_12 bit NULL,
	c_bit_13 bit NULL, c_bit_14 bit NULL, c_bit_15 bit NULL, c_bit_16 bit NULL, c_bit_17 bit NULL, c_bit_18 bit NULL,
	c_bit_19 bit NULL, c_bit_20 bit NULL, c_bit_21 bit NULL, c_bit_22 bit NULL, c_bit_23 bit NULL, c_bit_24 bit NULL
) WITH (DATA_COMPRESSION = ROW);

CREATE TABLE dbo.RowHeapTable (
	id int NOT NULL,
	c_int int NOT NULL,
	c_bigint bigint NOT NULL,
	c_bit bit NOT NULL,
	c_decimal decimal(18, 4) NOT NULL,
	c_datetime datetime NOT NULL,
	c_guid uniqueidentifier NOT NULL,
	c_nullable int NULL,
	c_datetime2 datetime2(7) NOT NULL,
	c_varchar varchar(60) NOT NULL,
	c_nvarchar nvarchar(60) NOT NULL,
	c_bit_1 bit NULL, c_bit_2 bit NULL, c_bit_3 bit NULL, c_bit_4 bit NULL, c_bit_5 bit NULL, c_bit_6 bit NULL,
	c_bit_7 bit NULL, c_bit_8 bit NULL, c_bit_9 bit NULL, c_bit_10 bit NULL, c_bit_11 bit NULL, c_bit_12 bit NULL,
	c_bit_13 bit NULL, c_bit_14 bit NULL, c_bit_15 bit NULL, c_bit_16 bit NULL, c_bit_17 bit NULL, c_bit_18 bit NULL,
	c_bit_19 bit NULL, c_bit_20 bit NULL, c_bit_21 bit NULL, c_bit_22 bit NULL, c_bit_23 bit NULL, c_bit_24 bit NULL
) WITH (DATA_COMPRESSION = ROW);
GO

-- c_bit_k: NULL when (n + k) mod 7 = 0, else bit (k - 1) mod 10 of n.
INSERT INTO dbo.RowClusteredTable
SELECT *,
	CASE WHEN (id + 1) % 7 = 0 THEN NULL ELSE CAST(id / 1 % 2 AS bit) END,
	CASE WHEN (id + 2) % 7 = 0 THEN NULL ELSE CAST(id / 2 % 2 AS bit) END,
	CASE WHEN (id + 3) % 7 = 0 THEN NULL ELSE CAST(id / 4 % 2 AS bit) END,
	CASE WHEN (id + 4) % 7 = 0 THEN NULL ELSE CAST(id / 8 % 2 AS bit) END,
	CASE WHEN (id + 5) % 7 = 0 THEN NULL ELSE CAST(id / 16 % 2 AS bit) END,
	CASE WHEN (id + 6) % 7 = 0 THEN NULL ELSE CAST(id / 32 % 2 AS bit) END,
	CASE WHEN (id + 7) % 7 = 0 THEN NULL ELSE CAST(id / 64 % 2 AS bit) END,
	CASE WHEN (id + 8) % 7 = 0 THEN NULL ELSE CAST(id / 128 % 2 AS bit) END,
	CASE WHEN (id + 9) % 7 = 0 THEN NULL ELSE CAST(id / 256 % 2 AS bit) END,
	CASE WHEN (id + 10) % 7 = 0 THEN NULL ELSE CAST(id / 512 % 2 AS bit) END,
	CASE WHEN (id + 11) % 7 = 0 THEN NULL ELSE CAST(id / 1 % 2 AS bit) END,
	CASE WHEN (id + 12) % 7 = 0 THEN NULL ELSE CAST(id / 2 % 2 AS bit) END,
	CASE WHEN (id + 13) % 7 = 0 THEN NULL ELSE CAST(id / 4 % 2 AS bit) END,
	CASE WHEN (id + 14) % 7 = 0 THEN NULL ELSE CAST(id / 8 % 2 AS bit) END,
	CASE WHEN (id + 15) % 7 = 0 THEN NULL ELSE CAST(id / 16 % 2 AS bit) END,
	CASE WHEN (id + 16) % 7 = 0 THEN NULL ELSE CAST(id / 32 % 2 AS bit) END,
	CASE WHEN (id + 17) % 7 = 0 THEN NULL ELSE CAST(id / 64 % 2 AS bit) END,
	CASE WHEN (id + 18) % 7 = 0 THEN NULL ELSE CAST(id / 128 % 2 AS bit) END,
	CASE WHEN (id + 19) % 7 = 0 THEN NULL ELSE CAST(id / 256 % 2 AS bit) END,
	CASE WHEN (id + 20) % 7 = 0 THEN NULL ELSE CAST(id / 512 % 2 AS bit) END,
	CASE WHEN (id + 21) % 7 = 0 THEN NULL ELSE CAST(id / 1 % 2 AS bit) END,
	CASE WHEN (id + 22) % 7 = 0 THEN NULL ELSE CAST(id / 2 % 2 AS bit) END,
	CASE WHEN (id + 23) % 7 = 0 THEN NULL ELSE CAST(id / 4 % 2 AS bit) END,
	CASE WHEN (id + 24) % 7 = 0 THEN NULL ELSE CAST(id / 8 % 2 AS bit) END
FROM dbo.ClusteredTable;

INSERT INTO dbo.RowHeapTable
SELECT * FROM dbo.RowClusteredTable ORDER BY id;
GO

-- dbo.PageHeapTable and dbo.PageClusteredTable: the rows of dbo.ClusteredTable with PAGE compression, plus
-- columns with a common prefix and repeating values for n <= 500, and incompressible text for n > 500, so that
-- some pages carry an anchor record and a dictionary and some do not.
CREATE TABLE dbo.PageClusteredTable (
	id int NOT NULL PRIMARY KEY CLUSTERED,
	c_int int NOT NULL,
	c_bigint bigint NOT NULL,
	c_bit bit NOT NULL,
	c_decimal decimal(18, 4) NOT NULL,
	c_datetime datetime NOT NULL,
	c_guid uniqueidentifier NOT NULL,
	c_nullable int NULL,
	c_datetime2 datetime2(7) NOT NULL,
	c_varchar varchar(60) NOT NULL,
	c_nvarchar nvarchar(60) NOT NULL,
	c_prefix varchar(80) NULL,
	c_repeat varchar(40) NULL,
	c_repeat_int int NULL,
	c_noise varchar(256) NULL
) WITH (DATA_COMPRESSION = PAGE);

CREATE TABLE dbo.PageHeapTable (
	id int NOT NULL,
	c_int int NOT NULL,
	c_bigint bigint NOT NULL,
	c_bit bit NOT NULL,
	c_decimal decimal(18, 4) NOT NULL,
	c_datetime datetime NOT NULL,
	c_guid uniqueidentifier NOT NULL,
	c_nullable int NULL,
	c_datetime2 datetime2(7) NOT NULL,
	c_varchar varchar(60) NOT NULL,
	c_nvarchar nvarchar(60) NOT NULL,
	c_prefix varchar(80) NULL,
	c_repeat varchar(40) NULL,
	c_repeat_int int NULL,
	c_noise varchar(256) NULL
) WITH (DATA_COMPRESSION = PAGE);
GO

INSERT INTO dbo.PageClusteredTable
SELECT *,
	CASE WHEN id <= 500 THEN 'orcamdf-common-prefix-' + REPLICATE('p', 30) + '-' + CAST(id AS varchar(10)) END,
	CASE WHEN id <= 500 THEN 'repeat-' + CHAR(65 + id % 4) + REPLICATE('r', 20) END,
	CASE WHEN id <= 500 THEN id % 3 * 1000000 END,
	CASE WHEN id > 500 THEN CONVERT(varchar(128), HASHBYTES('SHA2_512', CAST(id AS varchar(10))), 2)
		+ CONVERT(varchar(128), HASHBYTES('SHA2_512', CAST(-id AS varchar(10))), 2) END
FROM dbo.ClusteredTable;

INSERT INTO dbo.PageHeapTable
SELECT * FROM dbo.PageClusteredTable ORDER BY id;
GO

-- SQL Server writes the anchor record and the dictionary of a page when it rebuilds it.
ALTER TABLE dbo.PageClusteredTable REBUILD;
ALTER TABLE dbo.PageHeapTable REBUILD;
GO

-- dbo.OverflowTable: varchar(n) and varbinary(n) values in rows that fit in 8060 bytes (even n) and in rows
-- that exceed them (odd n), where SQL Server pushes values to row-overflow pages.
CREATE TABLE dbo.OverflowTable (
	id int NOT NULL PRIMARY KEY CLUSTERED,
	c_varchar_1 varchar(8000) NOT NULL,
	c_varchar_2 varchar(8000) NOT NULL,
	c_varbinary_1 varbinary(8000) NOT NULL,
	c_varbinary_2 varbinary(8000) NOT NULL
);
GO

DECLARE @chars varchar(max) = REPLICATE(CAST('ABCDEFGHIJKLMNOPQRSTUVWXYZ' AS varchar(max)), 400);
DECLARE @bytes varbinary(max) = 0x;
DECLARE @i int = 0;
WHILE @i < 256
BEGIN
	SET @bytes = @bytes + CAST(@i AS binary(1));
	SET @i = @i + 1;
END;
SET @bytes = CAST(REPLICATE(CAST(@bytes AS varchar(max)), 40) AS varbinary(max));

-- len(k): the length of column k (1 to 4, in column order) of row n.
WITH numbers AS (
	SELECT TOP (100) CAST(ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS int) AS n
	FROM sys.all_columns
),
lengths AS (
	SELECT n, len1, len2, len3, len4
	FROM numbers
	CROSS APPLY (
		SELECT
			MAX(CASE WHEN k = 1 THEN len ELSE 0 END),
			MAX(CASE WHEN k = 2 THEN len ELSE 0 END),
			MAX(CASE WHEN k = 3 THEN len ELSE 0 END),
			MAX(CASE WHEN k = 4 THEN len ELSE 0 END)
		FROM (VALUES (1), (2), (3), (4)) AS c(k)
		CROSS APPLY (
			SELECT CASE
				WHEN n = 1 THEN 8000
				WHEN n = 2 THEN 0
				WHEN n % 2 = 0 THEN (n * 7 + k * 131) % 1900
				ELSE 3000 + n * 389 * k % 5001
			END
		) AS l(len)
	) AS c(len1, len2, len3, len4)
)
INSERT INTO dbo.OverflowTable
SELECT
	n,
	SUBSTRING(@chars, (n + 1) % 26 + 1, len1),
	SUBSTRING(@chars, (n + 2) % 26 + 1, len2),
	SUBSTRING(@bytes, n * 3 % 256 + 1, len3),
	SUBSTRING(@bytes, n * 4 % 256 + 1, len4)
FROM lengths;
GO

-- dbo.ForwardedTable: a heap whose rows with n mod 5 = 0 are updated to longer values after the insert. The
-- pages are full, so SQL Server moves most of these rows to other pages and leaves a forwarding stub behind.
CREATE TABLE dbo.ForwardedTable (
	id int NOT NULL,
	c_int int NOT NULL,
	c_varchar varchar(1000) NOT NULL,
	c_tail varchar(100) NULL
);
GO

-- c_tail is the last variable-length column, NULL or empty in some rows: a forwarded record leaves out
-- trailing empty variable-length columns, and its back pointer takes their place.
WITH numbers AS (
	SELECT TOP (500) CAST(ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS int) AS n
	FROM sys.all_columns
)
INSERT INTO dbo.ForwardedTable
SELECT n, n * 7, 'short ' + CAST(n AS varchar(10)),
	CASE WHEN n % 3 = 0 THEN NULL WHEN n % 2 = 0 THEN '' ELSE 'tail ' + CAST(n AS varchar(10)) END
FROM numbers
ORDER BY n;

UPDATE dbo.ForwardedTable
SET c_varchar = 'long ' + CAST(id AS varchar(10)) + ' ' + REPLICATE('f', 500 + id % 100)
WHERE id % 5 = 0;
GO

-- dbo.GhostTable: rows with n mod 4 = 0 are deleted, and stay on their pages as ghost records, as trace flag
-- 661 turns off the ghost cleanup task until the database is taken offline. It is the last table, so that
-- the trace flag does not touch the others.
CREATE TABLE dbo.GhostTable (
	id int NOT NULL PRIMARY KEY CLUSTERED,
	c_int int NOT NULL,
	c_varchar varchar(100) NOT NULL
);
GO

WITH numbers AS (
	SELECT TOP (1000) CAST(ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS int) AS n
	FROM sys.all_columns
)
INSERT INTO dbo.GhostTable
SELECT n, n * 11, 'ghost ' + CAST(n AS varchar(10))
FROM numbers;
GO

DBCC TRACEON (661, -1) WITH NO_INFOMSGS;
DELETE FROM dbo.GhostTable WHERE id % 4 = 0;
GO

-- dbo.TypesTable: the remaining fixed and short types, with the minimum in row 1, the maximum in row 2 and
-- NULL in every column but id when n mod 10 = 0.
CREATE TABLE dbo.TypesTable (
	id int NOT NULL PRIMARY KEY CLUSTERED,
	c_char char(10) NULL,
	c_nchar nchar(10) NULL,
	c_binary binary(8) NULL,
	c_varbinary varbinary(20) NULL,
	c_tinyint tinyint NULL,
	c_smallint smallint NULL,
	c_money money NULL,
	c_smallmoney smallmoney NULL,
	c_float float NULL,
	c_real real NULL,
	c_numeric_5_2 numeric(5, 2) NULL,
	c_numeric_15_5 numeric(15, 5) NULL,
	c_numeric_28_10 numeric(28, 10) NULL,
	c_numeric_38_0 numeric(38, 0) NULL,
	c_smalldatetime smalldatetime NULL
);
GO

WITH numbers AS (
	SELECT TOP (200) CAST(ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS int) AS n
	FROM sys.all_columns
)
INSERT INTO dbo.TypesTable
SELECT
	n,
	CASE n WHEN 1 THEN '' WHEN 2 THEN REPLICATE('~', 10) ELSE 'c' + CAST(n AS varchar(10)) END,
	CASE n WHEN 1 THEN N'' WHEN 2 THEN REPLICATE(N'€', 10) ELSE N'ä' + CAST(n AS nvarchar(10)) END,
	CASE n WHEN 1 THEN 0x0000000000000000 WHEN 2 THEN 0xFFFFFFFFFFFFFFFF ELSE CAST(CAST(n AS bigint) * CAST(2654435761 AS bigint) AS binary(8)) END,
	CASE n WHEN 1 THEN 0x WHEN 2 THEN CAST(REPLICATE(CAST(0xFF AS varchar(max)), 20) AS varbinary(20))
		ELSE CAST(n * 1000003 AS varbinary(4)) END,
	CASE n WHEN 1 THEN 0 WHEN 2 THEN 255 ELSE n END,
	CASE n WHEN 1 THEN -32768 WHEN 2 THEN 32767 ELSE n * 157 - 16000 END,
	CASE n WHEN 1 THEN CAST(-922337203685477.5808 AS money) WHEN 2 THEN CAST(922337203685477.5807 AS money)
		ELSE n * CAST(12345.6789 AS money) - 1000000 END,
	CASE n WHEN 1 THEN CAST(-214748.3648 AS smallmoney) WHEN 2 THEN CAST(214748.3647 AS smallmoney)
		ELSE CAST(n * 123.4567 - 10000 AS smallmoney) END,
	CASE n WHEN 1 THEN -1.7976931348623157E+308 WHEN 2 THEN 1.7976931348623157E+308
		ELSE (1 - 2 * (n % 2)) * CAST(n AS float) / 7 * POWER(CAST(2 AS float), n % 40 - 20) END,
	CASE n WHEN 1 THEN CAST(-3.4028234663852886E+38 AS real) WHEN 2 THEN CAST(3.4028234663852886E+38 AS real)
		ELSE CAST((1 - 2 * (n % 2)) * CAST(n AS float) / 7 AS real) END,
	-- Each branch is cast to the column's type, as CASE would otherwise round to a common type.
	CAST(CASE n WHEN 1 THEN -999.99 WHEN 2 THEN 999.99 ELSE CAST((n * 37 - 99999) / 100.0 AS numeric(5, 2)) END AS numeric(5, 2)),
	CASE n WHEN 1 THEN CAST(-9999999999.99999 AS numeric(15, 5)) WHEN 2 THEN CAST(9999999999.99999 AS numeric(15, 5))
		ELSE CAST(CAST(n AS numeric(3, 0)) * CAST(123456.78901 AS numeric(15, 5)) - 5000000 AS numeric(15, 5)) END,
	CASE n WHEN 1 THEN CAST('-999999999999999999.9999999999' AS numeric(28, 10)) WHEN 2 THEN CAST('999999999999999999.9999999999' AS numeric(28, 10))
		ELSE CAST(CAST(n AS numeric(3, 0)) * CAST('1234567890123.4567890123' AS numeric(28, 10)) AS numeric(28, 10)) END,
	CASE n WHEN 1 THEN CAST('-' + REPLICATE('9', 38) AS numeric(38, 0)) WHEN 2 THEN CAST(REPLICATE('9', 38) AS numeric(38, 0))
		ELSE CAST(CAST(n AS numeric(3, 0)) * CAST('1000000000000000000000000000000' AS numeric(38, 0)) + n AS numeric(38, 0)) END,
	CASE n WHEN 1 THEN CAST('1900-01-01T00:00:00' AS smalldatetime) WHEN 2 THEN CAST('2079-06-06T23:59:00' AS smalldatetime)
		ELSE DATEADD(minute, n * 997 % 1440, DATEADD(day, n * 211, CAST('1900-01-01T00:00:00' AS smalldatetime))) END
FROM numbers;

UPDATE dbo.TypesTable
SET c_char = NULL, c_nchar = NULL, c_binary = NULL, c_varbinary = NULL, c_tinyint = NULL, c_smallint = NULL,
	c_money = NULL, c_smallmoney = NULL, c_float = NULL, c_real = NULL, c_numeric_5_2 = NULL, c_numeric_15_5 = NULL,
	c_numeric_28_10 = NULL, c_numeric_38_0 = NULL, c_smalldatetime = NULL
WHERE id % 10 = 0;
GO

-- dbo.XmlVariantTable: xml values of three shapes, one of them stored off-row, and sql_variant values of
-- seven base types.
CREATE TABLE dbo.XmlVariantTable (
	id int NOT NULL PRIMARY KEY CLUSTERED,
	c_xml xml NULL,
	c_variant sql_variant NULL
);
GO

DECLARE @items nvarchar(max) = (
	SELECT STRING_AGG(CAST(N'<item i="' + CAST(n AS nvarchar(10)) + N'">Æ text ' + CAST(n AS nvarchar(10)) + N'</item>' AS nvarchar(max)), N'')
		WITHIN GROUP (ORDER BY n)
	FROM (SELECT TOP (400) CAST(ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS int) AS n FROM sys.all_columns) AS numbers
);

WITH numbers AS (
	SELECT TOP (100) CAST(ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS int) AS n
	FROM sys.all_columns
)
INSERT INTO dbo.XmlVariantTable
SELECT
	n,
	CAST(CASE
		WHEN n % 10 = 0 THEN NULL
		WHEN n % 25 = 1 THEN N'<big n="' + CAST(n AS nvarchar(10)) + N'">' + @items + N'</big>'
		WHEN n % 3 = 0 THEN N'<p:row xmlns:p="urn:orcamdf:' + CAST(n % 4 AS nvarchar(10)) + N'" xmlns="urn:default" n="'
			+ CAST(n AS nvarchar(10)) + N'"><p:name>ß ' + CAST(n AS nvarchar(10)) + N'</p:name><value>' + CAST(n AS nvarchar(10))
			+ N'</value></p:row>'
		ELSE N'<row n="' + CAST(n AS nvarchar(10)) + N'"><name>äöü€ ' + CAST(n AS nvarchar(10)) + N'</name><value>'
			+ CAST(n * 7 AS nvarchar(10)) + N'</value></row>'
	END AS xml),
	CASE n % 8
		WHEN 1 THEN CAST(CAST(n * 1000003 - 50000000 AS int) AS sql_variant)
		WHEN 2 THEN CAST(CAST(n AS bigint) * CAST(9000000000000007 AS bigint) - CAST(450000000000000000 AS bigint) AS sql_variant)
		WHEN 3 THEN CAST(CAST(n * 1234.5678 - 50000 AS decimal(18, 4)) AS sql_variant)
		WHEN 4 THEN CAST(DATEADD(second, n * 7919, DATEADD(day, n * 37, CAST('2000-01-01' AS datetime))) AS sql_variant)
		WHEN 5 THEN CAST(CAST(N'äöü€ variant ' + CAST(n AS nvarchar(10)) AS nvarchar(50)) AS sql_variant)
		WHEN 6 THEN CAST(CAST(CAST(n * 1000003 AS binary(4)) + 0xC0FFEE AS varbinary(16)) AS sql_variant)
		WHEN 7 THEN CAST(CAST('variant ' + CAST(n AS varchar(10)) AS varchar(50)) AS sql_variant)
	END
FROM numbers;
GO

-- dbo.PartitionHeapTable and dbo.PartitionClusteredTable: partitioned by id into five partitions, the first
-- of them, id < 0, empty.
CREATE PARTITION FUNCTION OrcaPartitionFunction (int) AS RANGE RIGHT FOR VALUES (0, 100, 200, 300);
CREATE PARTITION SCHEME OrcaPartitionScheme AS PARTITION OrcaPartitionFunction ALL TO ([PRIMARY]);
GO

CREATE TABLE dbo.PartitionHeapTable (
	id int NOT NULL,
	c_int int NOT NULL,
	c_varchar varchar(100) NOT NULL
) ON OrcaPartitionScheme (id);

CREATE TABLE dbo.PartitionClusteredTable (
	id int NOT NULL PRIMARY KEY CLUSTERED,
	c_int int NOT NULL,
	c_varchar varchar(100) NOT NULL
) ON OrcaPartitionScheme (id);
GO

WITH numbers AS (
	SELECT TOP (400) CAST(ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS int) AS n
	FROM sys.all_columns
)
INSERT INTO dbo.PartitionClusteredTable
SELECT n, n * 19, 'partition ' + CAST(n AS varchar(10))
FROM numbers;

INSERT INTO dbo.PartitionHeapTable
SELECT * FROM dbo.PartitionClusteredTable ORDER BY id;
GO

-- dbo.SparseTable: sparse columns of eight types, each NULL in most rows, between columns that are not sparse.
-- The sparse values live in the record's sparse vector, after c_label's value and c_note's, if c_note is not NULL;
-- a NULL at the end of the variable-length columns is left out before the vector. Row 1 has no sparse value at all.
CREATE TABLE dbo.SparseTable (
	id int NOT NULL PRIMARY KEY CLUSTERED,
	c_dense int NOT NULL,
	c_int int SPARSE NULL,
	c_bigint bigint SPARSE NULL,
	c_bit bit SPARSE NULL,
	c_decimal decimal(18, 4) SPARSE NULL,
	c_datetime2 datetime2(7) SPARSE NULL,
	c_varchar varchar(50) SPARSE NULL,
	c_nvarchar nvarchar(50) SPARSE NULL,
	c_varbinary varbinary(16) SPARSE NULL,
	c_label varchar(20) NOT NULL,
	c_note varchar(20) NULL
);
GO

WITH numbers AS (
	SELECT TOP (200) CAST(ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS int) AS n
	FROM sys.all_columns
)
INSERT INTO dbo.SparseTable
SELECT
	n,
	n * 11,
	CASE WHEN n % 5 = 0 THEN n * 1000003 - 50000000 END,
	CASE WHEN n % 7 = 0 THEN CAST(n AS bigint) * CAST(9000000000000007 AS bigint) - CAST(450000000000000000 AS bigint) END,
	CASE WHEN n % 4 = 0 THEN CAST(CASE WHEN n % 8 = 0 THEN 1 ELSE 0 END AS bit) END,
	CASE WHEN n % 6 = 0 THEN CAST(n * 1234.5678 - 50000 AS decimal(18, 4)) END,
	CASE WHEN n % 9 = 0 THEN DATEADD(nanosecond, n * 1234567 % 10000000 * 100,
		DATEADD(second, n * 37, DATEADD(day, n * 17, CAST('2000-01-01' AS datetime2(7))))) END,
	CASE WHEN n = 3 THEN '' WHEN n % 3 = 0 THEN 'sparse ' + CAST(n AS varchar(10)) END,
	CASE WHEN n % 8 = 0 THEN N'äöü€ ' + CAST(n AS nvarchar(10)) END,
	CASE WHEN n % 10 = 0 THEN CAST(n * 1000003 AS varbinary(4)) END,
	'dense ' + CAST(n AS varchar(10)),
	CASE WHEN n % 2 = 0 THEN 'note ' + CAST(n AS varchar(10)) END
FROM numbers;
GO

-- dbo.ColumnSetTable: sparse columns and the column set over them, which SQL Server computes from the
-- non-NULL sparse values and does not store.
CREATE TABLE dbo.ColumnSetTable (
	id int NOT NULL PRIMARY KEY CLUSTERED,
	c_int int SPARSE NULL,
	c_varchar varchar(50) SPARSE NULL,
	c_date date SPARSE NULL,
	c_decimal decimal(9, 2) SPARSE NULL,
	c_set xml COLUMN_SET FOR ALL_SPARSE_COLUMNS
);
GO

WITH numbers AS (
	SELECT TOP (100) CAST(ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS int) AS n
	FROM sys.all_columns
)
INSERT INTO dbo.ColumnSetTable (id, c_int, c_varchar, c_date, c_decimal)
SELECT
	n,
	CASE WHEN n % 3 = 0 THEN n * 7 - 300 END,
	CASE WHEN n % 4 = 0 THEN 'set <' + CAST(n AS varchar(10)) + '> & more' END,
	CASE WHEN n % 5 = 0 THEN DATEADD(day, n * 37, CAST('2000-01-01' AS date)) END,
	CASE WHEN n % 6 = 0 THEN CAST(n * 12.5 AS decimal(9, 2)) END
FROM numbers;
GO

-- dbo.AlterClusteredTable and dbo.AlterHeapTable: after the insert, a column added, one dropped and another added,
-- with updates in between, then rebuilt; the heap with PAGE compression. The rebuild renumbers the columns'
-- positions in the record, sysrscols.hbcolid, but not their column ids.
CREATE TABLE dbo.AlterClusteredTable (
	id int NOT NULL PRIMARY KEY CLUSTERED,
	c_int int NOT NULL,
	c_dropped bigint NULL,
	c_varchar varchar(50) NOT NULL
);

CREATE TABLE dbo.AlterHeapTable (
	id int NOT NULL,
	c_int int NOT NULL,
	c_dropped bigint NULL,
	c_varchar varchar(50) NOT NULL
);
GO

WITH numbers AS (
	SELECT TOP (100) CAST(ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS int) AS n
	FROM sys.all_columns
)
INSERT INTO dbo.AlterClusteredTable
SELECT n, n * 23, CAST(n AS bigint) * 1000000007, 'alter ' + CAST(n AS varchar(10))
FROM numbers;

INSERT INTO dbo.AlterHeapTable
SELECT * FROM dbo.AlterClusteredTable ORDER BY id;
GO

ALTER TABLE dbo.AlterClusteredTable ADD c_added bigint NULL;
ALTER TABLE dbo.AlterHeapTable ADD c_added bigint NULL;
GO

UPDATE dbo.AlterClusteredTable SET c_added = CAST(id AS bigint) * 3000000019 WHERE id % 2 = 0;
UPDATE dbo.AlterHeapTable SET c_added = CAST(id AS bigint) * 3000000019 WHERE id % 2 = 0;

ALTER TABLE dbo.AlterClusteredTable DROP COLUMN c_dropped;
ALTER TABLE dbo.AlterHeapTable DROP COLUMN c_dropped;

ALTER TABLE dbo.AlterClusteredTable ADD c_later varchar(30) NULL;
ALTER TABLE dbo.AlterHeapTable ADD c_later varchar(30) NULL;
GO

UPDATE dbo.AlterClusteredTable SET c_later = 'later ' + CAST(id AS varchar(10)) WHERE id % 5 = 0;
UPDATE dbo.AlterHeapTable SET c_later = 'later ' + CAST(id AS varchar(10)) WHERE id % 5 = 0;
GO

ALTER TABLE dbo.AlterClusteredTable REBUILD;
ALTER TABLE dbo.AlterHeapTable REBUILD WITH (DATA_COMPRESSION = PAGE);
GO

-- dbo.AddClusteredTable and dbo.AddHeapTable: changed by ALTER TABLE after the insert and not rebuilt, so that the
-- records of rows 1 to 100 lack the columns added after them; the updated rows hold c_added. c_default is added
-- as a metadata-only change, its default kept in sys.sysseobjvalues. Rows 101 to 120 are inserted afterwards.
CREATE TABLE dbo.AddClusteredTable (
	id int NOT NULL PRIMARY KEY CLUSTERED,
	c_int int NOT NULL,
	c_dropped bigint NULL,
	c_varchar varchar(50) NOT NULL
);

CREATE TABLE dbo.AddHeapTable (
	id int NOT NULL,
	c_int int NOT NULL,
	c_dropped bigint NULL,
	c_varchar varchar(50) NOT NULL
);
GO

WITH numbers AS (
	SELECT TOP (100) CAST(ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS int) AS n
	FROM sys.all_columns
)
INSERT INTO dbo.AddClusteredTable
SELECT n, n * 29, CAST(n AS bigint) * 1000000007, 'add ' + CAST(n AS varchar(10))
FROM numbers;

INSERT INTO dbo.AddHeapTable
SELECT * FROM dbo.AddClusteredTable ORDER BY id;
GO

ALTER TABLE dbo.AddClusteredTable ADD c_added bigint NULL;
ALTER TABLE dbo.AddHeapTable ADD c_added bigint NULL;
GO

UPDATE dbo.AddClusteredTable SET c_added = CAST(id AS bigint) * 3000000019 WHERE id % 2 = 0;
UPDATE dbo.AddHeapTable SET c_added = CAST(id AS bigint) * 3000000019 WHERE id % 2 = 0;

ALTER TABLE dbo.AddClusteredTable DROP COLUMN c_dropped;
ALTER TABLE dbo.AddHeapTable DROP COLUMN c_dropped;

ALTER TABLE dbo.AddClusteredTable ADD c_later varchar(30) NULL;
ALTER TABLE dbo.AddHeapTable ADD c_later varchar(30) NULL;

ALTER TABLE dbo.AddClusteredTable ADD c_default int NOT NULL CONSTRAINT AddClusteredTableDefault DEFAULT 4242;
ALTER TABLE dbo.AddHeapTable ADD c_default int NOT NULL CONSTRAINT AddHeapTableDefault DEFAULT 4242;
GO

WITH numbers AS (
	SELECT TOP (20) CAST(ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS int) + 100 AS n
	FROM sys.all_columns
)
INSERT INTO dbo.AddClusteredTable (id, c_int, c_varchar, c_added, c_later, c_default)
SELECT n, n * 29, 'add ' + CAST(n AS varchar(10)), CAST(n AS bigint) * 3000000019, 'later ' + CAST(n AS varchar(10)), n * 7
FROM numbers;

INSERT INTO dbo.AddHeapTable (id, c_int, c_varchar, c_added, c_later, c_default)
SELECT id, c_int, c_varchar, c_added, c_later, c_default FROM dbo.AddClusteredTable WHERE id > 100 ORDER BY id;
GO

-- dbo.PageTypesClusteredTable and dbo.PageTypesHeapTable: PAGE-compressed, rebuilt after the insert, with columns of
-- types the engine does not decode compressed. Column k (1 to 10) is NULL when (n + k) mod 9 = 0.
CREATE TABLE dbo.PageTypesClusteredTable (
	id int NOT NULL PRIMARY KEY CLUSTERED,
	c_char char(10) NULL,
	c_nchar nchar(5) NULL,
	c_binary binary(4) NULL,
	c_tinyint tinyint NULL,
	c_smallint smallint NULL,
	c_money money NULL,
	c_smallmoney smallmoney NULL,
	c_float float NULL,
	c_real real NULL,
	c_smalldatetime smalldatetime NULL
) WITH (DATA_COMPRESSION = PAGE);

CREATE TABLE dbo.PageTypesHeapTable (
	id int NOT NULL,
	c_char char(10) NULL,
	c_nchar nchar(5) NULL,
	c_binary binary(4) NULL,
	c_tinyint tinyint NULL,
	c_smallint smallint NULL,
	c_money money NULL,
	c_smallmoney smallmoney NULL,
	c_float float NULL,
	c_real real NULL,
	c_smalldatetime smalldatetime NULL
) WITH (DATA_COMPRESSION = PAGE);
GO

WITH numbers AS (
	SELECT TOP (600) CAST(ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS int) AS n
	FROM sys.all_columns
)
INSERT INTO dbo.PageTypesClusteredTable
SELECT
	n,
	CASE WHEN (n + 1) % 9 <> 0 THEN 'c' + CAST(n AS varchar(9)) END,
	CASE WHEN (n + 2) % 9 <> 0 THEN N'n' + CAST(n % 1000 AS nvarchar(3)) END,
	CASE WHEN (n + 3) % 9 <> 0 THEN CAST(n * 1000003 AS binary(4)) END,
	CASE WHEN (n + 4) % 9 <> 0 THEN n % 256 END,
	CASE WHEN (n + 5) % 9 <> 0 THEN n * 3 END,
	CASE WHEN (n + 6) % 9 <> 0 THEN n * CAST(1.5 AS money) END,
	CASE WHEN (n + 7) % 9 <> 0 THEN n * CAST(0.25 AS smallmoney) END,
	CASE WHEN (n + 8) % 9 <> 0 THEN n / 7.0E0 END,
	CASE WHEN (n + 9) % 9 <> 0 THEN CAST(n / 3.0E0 AS real) END,
	CASE WHEN (n + 10) % 9 <> 0 THEN DATEADD(minute, n, CAST('2000-01-01' AS smalldatetime)) END
FROM numbers;

INSERT INTO dbo.PageTypesHeapTable
SELECT * FROM dbo.PageTypesClusteredTable ORDER BY id;

ALTER TABLE dbo.PageTypesClusteredTable REBUILD WITH (DATA_COMPRESSION = PAGE);
ALTER TABLE dbo.PageTypesHeapTable REBUILD WITH (DATA_COMPRESSION = PAGE);
GO

-- dbo.PageDictionaryTable: PAGE-compressed, rebuilt after the insert. The key is the MD5 hash of n, so its values
-- share no prefix, and c_int repeats 20 values, so that SQL Server gives the pages a dictionary and no anchor record.
CREATE TABLE dbo.PageDictionaryTable (
	c_guid uniqueidentifier NOT NULL PRIMARY KEY CLUSTERED,
	c_int int NOT NULL
) WITH (DATA_COMPRESSION = PAGE);
GO

WITH numbers AS (
	SELECT TOP (1000) CAST(ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS int) AS n
	FROM sys.all_columns
)
INSERT INTO dbo.PageDictionaryTable
SELECT CAST(HASHBYTES('MD5', CAST(n AS varchar(10))) AS uniqueidentifier), n % 20 * 1000003
FROM numbers;

ALTER TABLE dbo.PageDictionaryTable REBUILD WITH (DATA_COMPRESSION = PAGE);
GO

-- dbo.ComputedClusteredTable and dbo.ComputedHeapTable: a computed column that is not stored, c_comp, and one that
-- is, c_pers, between stored columns. A persisted computed column needs QUOTED_IDENTIFIER on, which sqlcmd
-- turns off.
SET QUOTED_IDENTIFIER ON;

CREATE TABLE dbo.ComputedClusteredTable (
	id int NOT NULL PRIMARY KEY CLUSTERED,
	v int NOT NULL,
	c_comp AS v * 2,
	c_pers AS v + 1 PERSISTED,
	c_varchar varchar(20) NOT NULL
);

CREATE TABLE dbo.ComputedHeapTable (
	id int NOT NULL,
	v int NOT NULL,
	c_comp AS v * 2,
	c_pers AS v + 1 PERSISTED,
	c_varchar varchar(20) NOT NULL
);
GO

WITH numbers AS (
	SELECT TOP (100) CAST(ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS int) AS n
	FROM sys.all_columns
)
INSERT INTO dbo.ComputedClusteredTable (id, v, c_varchar)
SELECT n, n * 31, 'computed ' + CAST(n AS varchar(10))
FROM numbers;

INSERT INTO dbo.ComputedHeapTable (id, v, c_varchar)
SELECT id, v, c_varchar FROM dbo.ComputedClusteredTable ORDER BY id;
GO

-- dbo.RcsiTable: written with READ_COMMITTED_SNAPSHOT on, so that every record carries the 14-byte
-- versioning tag. The setting is switched on after all other tables are written, so that their records
-- stay as they are, and off again afterwards; the records keep their tags.
USE master;
ALTER DATABASE OrcaFixture SET READ_COMMITTED_SNAPSHOT ON WITH ROLLBACK IMMEDIATE;
GO

USE OrcaFixture;
GO

CREATE TABLE dbo.RcsiTable (
	id int NOT NULL PRIMARY KEY CLUSTERED,
	c_int int NOT NULL,
	c_varchar varchar(100) NOT NULL
);
GO

WITH numbers AS (
	SELECT TOP (500) CAST(ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS int) AS n
	FROM sys.all_columns
)
INSERT INTO dbo.RcsiTable
SELECT n, n * 13, 'before ' + CAST(n AS varchar(10))
FROM numbers;

UPDATE dbo.RcsiTable
SET c_int = id * 17, c_varchar = 'updated ' + CAST(id AS varchar(10))
WHERE id % 2 = 0;
GO

USE master;
ALTER DATABASE OrcaFixture SET READ_COMMITTED_SNAPSHOT OFF WITH ROLLBACK IMMEDIATE;
GO

-- dbo.AdrTable, from SQL Server 2019 on: the rows of dbo.RcsiTable, written with accelerated database
-- recovery on, which tags every record it writes as well.
IF CAST(SERVERPROPERTY('ProductMajorVersion') AS int) >= 15
	EXEC ('ALTER DATABASE OrcaFixture SET ACCELERATED_DATABASE_RECOVERY = ON WITH ROLLBACK IMMEDIATE');
GO

USE OrcaFixture;
GO

IF CAST(SERVERPROPERTY('ProductMajorVersion') AS int) >= 15
BEGIN
	CREATE TABLE dbo.AdrTable (
		id int NOT NULL PRIMARY KEY CLUSTERED,
		c_int int NOT NULL,
		c_varchar varchar(100) NOT NULL
	);

	EXEC ('
		WITH numbers AS (
			SELECT TOP (500) CAST(ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS int) AS n
			FROM sys.all_columns
		)
		INSERT INTO dbo.AdrTable
		SELECT n, n * 13, ''before '' + CAST(n AS varchar(10))
		FROM numbers;

		UPDATE dbo.AdrTable
		SET c_int = id * 17, c_varchar = ''updated '' + CAST(id AS varchar(10))
		WHERE id % 2 = 0;
	');
END;
GO

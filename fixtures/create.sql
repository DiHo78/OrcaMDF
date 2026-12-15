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

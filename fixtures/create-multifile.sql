-- Creates the multi-file fixture database: a primary file and three secondary files in two filegroups.
-- The value formulas are documented in fixtures/README.md.
SET NOCOUNT ON;

CREATE DATABASE OrcaMultiFile
ON PRIMARY (NAME = OrcaMultiFile, FILENAME = '/var/opt/mssql/data/OrcaMultiFile.mdf', SIZE = 8MB, FILEGROWTH = 1MB),
FILEGROUP SecondGroup
	(NAME = OrcaMultiFile_second, FILENAME = '/var/opt/mssql/data/OrcaMultiFile_second.ndf', SIZE = 1MB, FILEGROWTH = 1MB),
FILEGROUP SpreadGroup
	(NAME = OrcaMultiFile_spread1, FILENAME = '/var/opt/mssql/data/OrcaMultiFile_spread1.ndf', SIZE = 1MB, FILEGROWTH = 1MB),
	(NAME = OrcaMultiFile_spread2, FILENAME = '/var/opt/mssql/data/OrcaMultiFile_spread2.ndf', SIZE = 1MB, FILEGROWTH = 1MB)
LOG ON (NAME = OrcaMultiFile_log, FILENAME = '/var/opt/mssql/data/OrcaMultiFile_log.ldf', SIZE = 8MB, FILEGROWTH = 1MB)
COLLATE SQL_Latin1_General_CP1_CI_AS;
GO

ALTER DATABASE OrcaMultiFile SET RECOVERY SIMPLE;
GO

USE OrcaMultiFile;
GO

-- dbo.PrimaryTable in the primary filegroup, dbo.SecondTable in SecondGroup, which has one file, and
-- dbo.SpreadTable in SpreadGroup, whose two files of the same size get its extents in turn.
CREATE TABLE dbo.PrimaryTable (
	id int NOT NULL PRIMARY KEY CLUSTERED,
	c_varchar varchar(100) NOT NULL
) ON [PRIMARY];

CREATE TABLE dbo.SecondTable (
	id int NOT NULL PRIMARY KEY CLUSTERED,
	c_int int NOT NULL,
	c_varchar varchar(100) NOT NULL
) ON SecondGroup;

CREATE TABLE dbo.SpreadTable (
	id int NOT NULL PRIMARY KEY CLUSTERED,
	c_int int NOT NULL,
	c_varchar varchar(200) NOT NULL
) ON SpreadGroup;
GO

WITH numbers AS (
	SELECT TOP (2000) CAST(ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS int) AS n
	FROM sys.all_columns a CROSS JOIN sys.all_columns b
)
SELECT n INTO #numbers FROM numbers;

INSERT INTO dbo.PrimaryTable
SELECT n, 'primary ' + CAST(n AS varchar(10)) FROM #numbers WHERE n <= 100;

INSERT INTO dbo.SecondTable
SELECT n, n * 3, 'second ' + CAST(n AS varchar(10)) FROM #numbers WHERE n <= 300;

INSERT INTO dbo.SpreadTable
SELECT n, n * 5, 'spread ' + CAST(n AS varchar(10)) + ' ' + REPLICATE('s', 150) FROM #numbers;
GO

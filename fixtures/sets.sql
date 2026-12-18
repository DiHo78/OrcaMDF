-- Writes OrcaSets.bak: two full backup sets of OrcaSets, a small database of its own, with rows added between
-- them. dbo.SetTable holds the rows n = 1 to 100 in set 1 and n = 1 to 150 in set 2, by the formulas of
-- fixtures/README.md.
SET NOCOUNT ON;
USE master;

CREATE DATABASE OrcaSets;
ALTER DATABASE OrcaSets SET RECOVERY SIMPLE;
GO

USE OrcaSets;
CREATE TABLE dbo.SetTable (
	id int NOT NULL PRIMARY KEY CLUSTERED,
	c_int int NOT NULL,
	c_nullable int NULL,
	c_varchar varchar(60) NOT NULL
);
GO

-- Inserts the rows n = @first to @last.
CREATE PROCEDURE dbo.AddRows @first int, @last int
AS
	WITH numbers AS (
		SELECT TOP (@last - @first + 1) CAST(@first - 1 + ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS int) AS n
		FROM sys.all_columns
	)
	INSERT INTO dbo.SetTable (id, c_int, c_nullable, c_varchar)
	SELECT n, n * 7 - 500, CASE WHEN n % 4 = 0 THEN NULL ELSE n * 2 END, 'set row ' + CAST(n AS varchar(10)) + REPLICATE('s', n % 20)
	FROM numbers;
GO

EXEC dbo.AddRows 1, 100;
CHECKPOINT;
BACKUP DATABASE OrcaSets TO DISK = N'/var/opt/mssql/data/OrcaSets.bak' WITH FORMAT, INIT, NO_COMPRESSION;
GO

EXEC OrcaSets.dbo.AddRows 101, 150;
CHECKPOINT;
BACKUP DATABASE OrcaSets TO DISK = N'/var/opt/mssql/data/OrcaSets.bak' WITH NOINIT, NO_COMPRESSION;
GO

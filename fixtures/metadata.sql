-- Prints the fixture metadata as one line of JSON. Runs before the database goes offline.
SET NOCOUNT ON;

DECLARE @json nvarchar(max) = (
	SELECT
		@@VERSION AS sqlServerVersion,
		CAST(SERVERPROPERTY('ProductVersion') AS nvarchar(128)) AS productVersion,
		CAST(DATABASEPROPERTYEX('OrcaFixture', 'Version') AS int) AS databaseVersion,
		(
			SELECT SUM(ghost_record_count)
			FROM sys.dm_db_index_physical_stats(DB_ID(), OBJECT_ID('dbo.GhostTable'), 1, NULL, 'DETAILED')
			WHERE index_level = 0
		) AS ghostRecords,
		(
			SELECT SUM(forwarded_record_count)
			FROM sys.dm_db_index_physical_stats(DB_ID(), OBJECT_ID('dbo.ForwardedTable'), 0, NULL, 'DETAILED')
		) AS forwardedRecords,
		(
			SELECT
				t.name AS [table],
				t.object_id AS objectId,
				p.index_id AS indexId,
				p.rows AS [rows],
				au.allocation_unit_id AS allocationUnitId,
				au.type_desc AS [type],
				au.total_pages AS totalPages,
				au.used_pages AS usedPages,
				au.data_pages AS dataPages
			FROM sys.tables t
			JOIN sys.partitions p ON p.object_id = t.object_id
			JOIN sys.allocation_units au ON au.container_id = p.partition_id
			ORDER BY t.name, au.type
			FOR JSON PATH
		) AS allocationUnits
	FOR JSON PATH, WITHOUT_ARRAY_WRAPPER
);

SELECT @json;

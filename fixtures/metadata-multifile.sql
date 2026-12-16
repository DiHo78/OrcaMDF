-- Prints the metadata of the multi-file fixture database as one line of JSON. Runs before it goes offline.
SET NOCOUNT ON;

DECLARE @json nvarchar(max) = (
	SELECT
		(
			SELECT f.file_id AS fileId, f.name, fg.name AS filegroup
			FROM sys.database_files f
			LEFT JOIN sys.filegroups fg ON fg.data_space_id = f.data_space_id
			WHERE f.type = 0
			ORDER BY f.file_id
			FOR JSON PATH
		) AS files,
		(
			SELECT OBJECT_NAME(a.object_id) AS [table], a.allocated_page_file_id AS fileId, COUNT(*) AS dataPages
			FROM sys.dm_db_database_page_allocations(DB_ID(), NULL, NULL, NULL, 'DETAILED') a
			WHERE a.page_type = 1 AND a.object_id IN (OBJECT_ID('dbo.PrimaryTable'), OBJECT_ID('dbo.SecondTable'), OBJECT_ID('dbo.SpreadTable'))
			GROUP BY a.object_id, a.allocated_page_file_id
			ORDER BY [table], fileId
			FOR JSON PATH
		) AS dataPages
	FOR JSON PATH, WITHOUT_ARRAY_WRAPPER
);

SELECT @json;

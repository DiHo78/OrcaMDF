-- Writes an encrypted backup and a backup of a TDE database of OrcaCrypt, a small database of its own, so that
-- OrcaFixture stays unencrypted. The master key and the certificate are throwaway: they are created here and
-- dropped at the end, and never leave the container. $(ORCA_KEY_PASSWORD) comes from the environment.
SET NOCOUNT ON;
USE master;

CREATE MASTER KEY ENCRYPTION BY PASSWORD = '$(ORCA_KEY_PASSWORD)';
CREATE CERTIFICATE OrcaCryptCertificate WITH SUBJECT = 'OrcaMDF throwaway fixture certificate';

CREATE DATABASE OrcaCrypt;
ALTER DATABASE OrcaCrypt SET RECOVERY SIMPLE;
GO

USE OrcaCrypt;
CREATE TABLE dbo.CryptTable (id int PRIMARY KEY, c_varchar varchar(60) NOT NULL);
INSERT INTO dbo.CryptTable (id, c_varchar)
SELECT TOP (100) ROW_NUMBER() OVER (ORDER BY (SELECT NULL)), 'row ' + CAST(ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS varchar(10))
FROM sys.all_objects;
CHECKPOINT;
GO

USE master;
-- The backup warns that the certificate has not been backed up, which a throwaway certificate never is.
BACKUP DATABASE OrcaCrypt TO DISK = N'/var/opt/mssql/data/OrcaCrypt_encrypted.bak'
	WITH FORMAT, INIT, NO_COMPRESSION, ENCRYPTION (ALGORITHM = AES_256, SERVER CERTIFICATE = OrcaCryptCertificate);
GO

USE OrcaCrypt;
CREATE DATABASE ENCRYPTION KEY WITH ALGORITHM = AES_256 ENCRYPTION BY SERVER CERTIFICATE OrcaCryptCertificate;
ALTER DATABASE OrcaCrypt SET ENCRYPTION ON;
GO

USE master;
-- Encryption runs in the background; state 3 means every page is encrypted.
WHILE NOT EXISTS (SELECT 1 FROM sys.dm_database_encryption_keys WHERE database_id = DB_ID('OrcaCrypt') AND encryption_state = 3)
	WAITFOR DELAY '00:00:01';

BACKUP DATABASE OrcaCrypt TO DISK = N'/var/opt/mssql/data/OrcaCrypt_tde.bak' WITH FORMAT, INIT, NO_COMPRESSION;

DROP DATABASE OrcaCrypt;
DROP CERTIFICATE OrcaCryptCertificate;
DROP MASTER KEY;
GO

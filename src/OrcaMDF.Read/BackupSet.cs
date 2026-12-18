using System;
using System.Globalization;

namespace OrcaMDF.Read
{
	public enum BackupType
	{
		Full,
		Differential,
		Log
	}

	/// <summary>
	/// One backup set of a backup file, as <see cref="DataFileReader.ListBackupSets"/> lists it. Position counts
	/// the sets of the file from 1, as RESTORE ... WITH FILE does. The times are the server's local times, to the
	/// second; FinishTime is null when the backup does not give it.
	/// </summary>
	public sealed record BackupSet(int Position, string DatabaseName, BackupType Type, DateTime StartTime, DateTime? FinishTime, Version SqlServerVersion)
	{
		public override string ToString()
		{
			return Position + ": " + Type.ToString().ToLowerInvariant() + " backup of " + DatabaseName
				+ ", started " + StartTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)
				+ ", SQL Server " + SqlServerVersion;
		}
	}
}

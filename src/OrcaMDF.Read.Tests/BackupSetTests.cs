using NUnit.Framework;
using OrcaMDF.Tests;
using System;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;

namespace OrcaMDF.Read.Tests
{
	// OrcaSets.bak holds two full backup sets of the small database OrcaSets: dbo.SetTable has the rows n = 1 to 100
	// in set 1 and n = 1 to 150 in set 2 (fixtures/README.md). It is committed gzipped as OrcaSets.bak.gz; each test
	// unpacks it to a temporary file and deletes that afterwards. metadata.json holds the RESTORE HEADERONLY output
	// of OrcaSets.bak under "backupSets" and of OrcaFixture.bak under "backup".
	public class BackupSetTests
	{
		private static readonly string[] Versions = FixtureFormulas.Versions;

		// The unpacked OrcaSets.bak of a version, deleted on dispose.
		private sealed class SetsFile : IDisposable
		{
			public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "orcamdf-" + Guid.NewGuid() + ".bak");

			public SetsFile(string version)
			{
				using (var gzip = new GZipStream(File.OpenRead(FixturePath(version, "OrcaSets.bak.gz")), CompressionMode.Decompress))
				using (var file = File.Create(Path))
					gzip.CopyTo(file);
			}

			public void Dispose()
			{
				File.Delete(Path);
			}
		}

		private static string FixturePath(string version, string file)
		{
			return Path.Combine("fixtures", version, file);
		}

		private static JsonElement[] HeaderOnly(string version, string key)
		{
			return JsonDocument.Parse(File.ReadAllText(FixturePath(version, "metadata.json"))).RootElement
				.GetProperty(key).GetProperty("headerOnly").EnumerateArray().ToArray();
		}

		private static void AssertMatchesHeaderOnly(JsonElement expected, BackupSet actual)
		{
			Assert.AreEqual(int.Parse(expected.GetProperty("Position").GetString()), actual.Position);
			Assert.AreEqual(expected.GetProperty("DatabaseName").GetString(), actual.DatabaseName);
			// BackupType 1 is a full database backup.
			Assert.AreEqual("1", expected.GetProperty("BackupType").GetString());
			Assert.AreEqual(BackupType.Full, actual.Type);
			Assert.AreEqual(Date(expected, "BackupStartDate"), actual.StartTime);
			Assert.AreEqual(Date(expected, "BackupFinishDate"), actual.FinishTime);
			Assert.AreEqual(
				new Version(
					int.Parse(expected.GetProperty("SoftwareVersionMajor").GetString()),
					int.Parse(expected.GetProperty("SoftwareVersionMinor").GetString()),
					int.Parse(expected.GetProperty("SoftwareVersionBuild").GetString())),
				actual.SqlServerVersion);
		}

		private static DateTime Date(JsonElement header, string name)
		{
			return DateTime.ParseExact(header.GetProperty(name).GetString(), "yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture);
		}

		[Test]
		public void SetsFiles_OfAllVersionsAreTogetherUnder20MB()
		{
			Assert.Less(Versions.Sum(x => new FileInfo(FixturePath(x, "OrcaSets.bak.gz")).Length), 20L * 1024 * 1024);
		}

		[TestCaseSource(nameof(Versions))]
		public void ListBackupSets_OfTheTwoSetFile_MatchesHeaderOnly(string version)
		{
			using (var file = new SetsFile(version))
			{
				var sets = DataFileReader.ListBackupSets(file.Path);
				var expected = HeaderOnly(version, "backupSets");

				Assert.AreEqual(2, expected.Length);
				Assert.AreEqual(2, sets.Count);
				for (int i = 0; i < sets.Count; i++)
					AssertMatchesHeaderOnly(expected[i], sets[i]);
			}
		}

		[TestCaseSource(nameof(Versions))]
		public void ListBackupSets_OfASingleSetBackup_MatchesHeaderOnly(string version)
		{
			var sets = DataFileReader.ListBackupSets(FixturePath(version, "OrcaFixture.bak"));

			Assert.AreEqual(1, sets.Count);
			AssertMatchesHeaderOnly(HeaderOnly(version, "backup").Single(), sets[0]);
		}

		[TestCase("OrcaFixture_differential.bak", BackupType.Differential)]
		[TestCase("OrcaFixture_log.bak", BackupType.Log)]
		public void ListBackupSets_GivesTheTypeOfABackupItDoesNotRead(string file, BackupType type)
		{
			var set = DataFileReader.ListBackupSets(FixturePath("2022", file)).Single();

			Assert.AreEqual(type, set.Type);
			Assert.AreEqual("OrcaFixture", set.DatabaseName);
		}

		[Test]
		public void OpenBackup_ASetOfTheTwoSetFile_GivesItsOwnRowsWithTheirFormulas(
			[ValueSource(nameof(Versions))] string version,
			[Values(1, 2)] int set)
		{
			using (var file = new SetsFile(version))
			using (var reader = DataFileReader.OpenBackup(file.Path, set))
			{
				int rowCount = FixtureFormulas.SetTableRowCounts[set - 1];
				var rows = reader.ReadTable("SetTable").Rows.ToDictionary(x => (int)x["id"].Value);

				Assert.AreEqual(rowCount, rows.Count);

				for (int n = 1; n <= rowCount; n++)
				{
					foreach (var expected in FixtureFormulas.ExpectedSetTable(n))
					{
						var status = expected.Value == null ? ValueStatus.Null : ValueStatus.Ok;
						Assert.AreEqual(new ColumnValue(expected.Value, status), rows[n][expected.Key], "row " + n + ", " + expected.Key);
					}
				}
			}
		}

		[TestCaseSource(nameof(Versions))]
		public void OpenBackup_ASingleSetBackup_OpensItsSetWithOrWithoutAChoice(string version)
		{
			using (var reader = DataFileReader.OpenBackup(FixturePath(version, "OrcaFixture.bak"), 1))
				Assert.AreEqual(FixtureFormulas.RowCount, reader.ReadTable("HeapTable").Rows.Count());
		}

		[TestCaseSource(nameof(Versions))]
		public void OpenBackup_SeveralSetsWithoutAChoice_FailsAndListsTheSets(string version)
		{
			using (var file = new SetsFile(version))
			{
				var sets = DataFileReader.ListBackupSets(file.Path);

				var e = Assert.Throws<ArgumentException>(() => DataFileReader.OpenBackup(file.Path));

				StringAssert.StartsWith(file.Path + " holds 2 backup sets; choose one by its position:", e.Message);
				foreach (var set in sets)
					StringAssert.Contains(set.ToString(), e.Message);
				StringAssert.Contains("1: full backup of OrcaSets, started " + sets[0].StartTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture), e.Message);
			}
		}

		[TestCase(0)]
		[TestCase(3)]
		public void OpenBackup_APositionNotInTheFile_FailsAndListsTheSets(int set)
		{
			using (var file = new SetsFile("2022"))
			{
				var e = Assert.Throws<ArgumentOutOfRangeException>(() => DataFileReader.OpenBackup(file.Path, set));

				StringAssert.Contains("holds no backup set " + set + "; its sets are:", e.Message);
				StringAssert.Contains("2: full backup of OrcaSets", e.Message);
			}
		}
	}
}

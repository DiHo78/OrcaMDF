using NUnit.Framework;
using OrcaMDF.Tests;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace OrcaMDF.RawCore.Tests
{
	/// <summary>
	/// Checks the full backups that fixtures/generate.sh writes beside each data file, against the
	/// RESTORE HEADERONLY and RESTORE FILELISTONLY output it stores in metadata.json.
	/// </summary>
	public class BackupFixtureTests
	{
		private static readonly string[] Versions = FixtureFormulas.Versions;

		private static string FixturePath(string version, string file)
		{
			return Path.Combine("fixtures", version, file);
		}

		private static JsonElement Backup(string version)
		{
			return JsonDocument.Parse(File.ReadAllText(FixturePath(version, "metadata.json"))).RootElement.GetProperty("backup");
		}

		[TestCaseSource(nameof(Versions))]
		public void Backup_LiesNextToTheDataFileAndIsUnder20MB(string version)
		{
			Assert.IsTrue(File.Exists(FixturePath(version, "OrcaFixture.mdf")));
			var backup = new FileInfo(FixturePath(version, "OrcaFixture.bak"));

			Assert.IsTrue(backup.Exists);
			Assert.Less(backup.Length, 20L * 1024 * 1024);
		}

		[TestCaseSource(nameof(Versions))]
		public void Header_NamesAnUncompressedFullBackupOfTheFixtureDatabase(string version)
		{
			var metadata = JsonDocument.Parse(File.ReadAllText(FixturePath(version, "metadata.json"))).RootElement;
			var header = Backup(version).GetProperty("headerOnly").EnumerateArray().Single();

			// BackupType 1 is a full database backup.
			Assert.AreEqual("1", header.GetProperty("BackupType").GetString());
			Assert.AreEqual("0", header.GetProperty("Compressed").GetString());
			Assert.AreEqual("OrcaFixture", header.GetProperty("DatabaseName").GetString());
			Assert.AreEqual(metadata.GetProperty("databaseVersion").GetInt32().ToString(), header.GetProperty("DatabaseVersion").GetString());
		}

		[TestCaseSource(nameof(Versions))]
		public void FileList_NamesTheDataFileFixture(string version)
		{
			var dataFiles = Backup(version).GetProperty("fileListOnly").EnumerateArray()
				.Where(x => x.GetProperty("Type").GetString() == "D")
				.Select(x => Path.GetFileName(x.GetProperty("PhysicalName").GetString()));

			CollectionAssert.AreEqual(new[] { "OrcaFixture.mdf" }, dataFiles);
		}
	}
}

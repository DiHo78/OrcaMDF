using NUnit.Framework;
using OrcaMDF.Tests;
using System;
using System.IO;
using System.Linq;

namespace OrcaMDF.Read.Tests
{
	// OrcaFixture.bak is a full backup of the database whose data file is OrcaFixture.mdf. The backup must give
	// what the data file gives; the tests in DataFileReaderTests check the data file against the formulas.
	public class BackupReaderTests
	{
		private static readonly string[] Versions = FixtureFormulas.Versions;

		private static string FixturePath(string version, string file)
		{
			return Path.Combine("fixtures", version, file);
		}

		private static DataFileReader OpenBackup(string version)
		{
			return DataFileReader.OpenBackup(FixturePath(version, "OrcaFixture.bak"));
		}

		[TestCaseSource(nameof(Versions))]
		public void OpenBackup_ReadsAFileMarkedReadOnlyAndSharesIt(string version)
		{
			string directory = Path.Combine(Path.GetTempPath(), "orcamdf-" + Guid.NewGuid());
			Directory.CreateDirectory(directory);
			string path = Path.Combine(directory, "OrcaFixture.bak");

			try
			{
				File.Copy(FixturePath(version, "OrcaFixture.bak"), path);
				File.SetAttributes(path, FileAttributes.ReadOnly);

				using (var reader = DataFileReader.OpenBackup(path))
				{
					using (var second = DataFileReader.OpenBackup(path))
						Assert.AreEqual(reader.Tables.Count, second.Tables.Count);

					Assert.AreEqual(FixtureFormulas.RowCount, reader.ReadTable("HeapTable").Rows.Count());
				}
			}
			finally
			{
				File.SetAttributes(path, FileAttributes.Normal);
				Directory.Delete(directory, true);
			}
		}

		[TestCaseSource(nameof(Versions))]
		public void Tables_AreTheTablesOfTheDataFile(string version)
		{
			using (var dataFile = DataFileReader.Open(FixturePath(version, "OrcaFixture.mdf")))
			using (var backup = OpenBackup(version))
			{
				Assert.AreEqual(dataFile.Tables.Count, backup.Tables.Count);

				foreach (var (expected, actual) in dataFile.Tables.Zip(backup.Tables))
				{
					Assert.AreEqual(expected.Name, actual.Name);
					Assert.AreEqual(expected.ObjectID, actual.ObjectID, expected.Name);
					Assert.AreEqual(expected.Error, actual.Error, expected.Name);
					CollectionAssert.AreEqual(expected.Columns.Select(x => x.ToString()), actual.Columns.Select(x => x.ToString()), expected.Name);
					CollectionAssert.AreEqual(expected.Columns.Select(x => x.IsNullable), actual.Columns.Select(x => x.IsNullable), expected.Name);
				}

				CollectionAssert.AreEqual(dataFile.DataFileIDs, backup.DataFileIDs);
				CollectionAssert.IsEmpty(backup.MissingFileIDs);
				CollectionAssert.IsEmpty(backup.CatalogPagesFailed);
			}
		}

		[TestCaseSource(nameof(Versions))]
		public void ReadTable_EveryTableGivesTheRowsValuesAndStatusesOfTheDataFile(string version)
		{
			using (var dataFile = DataFileReader.Open(FixturePath(version, "OrcaFixture.mdf")))
			using (var backup = OpenBackup(version))
			{
				foreach (var table in dataFile.Tables)
				{
					var expectedRead = dataFile.ReadTable(table.Name);
					var actualRead = backup.ReadTable(table.Name);
					var expected = expectedRead.Rows.ToList();
					var actual = actualRead.Rows.ToList();

					Assert.AreEqual(expected.Count, actual.Count, table.Name);

					for (int row = 0; row < expected.Count; row++)
					{
						for (int column = 0; column < table.Columns.Count; column++)
						{
							var message = table.Name + ", row " + row + ", " + table.Columns[column].Name;
							Assert.AreEqual(expected[row].Values[column].Status, actual[row].Values[column].Status, message);
							// NUnit compares arrays, e.g. binary values, by their elements.
							Assert.AreEqual(expected[row].Values[column].Value, actual[row].Values[column].Value, message);
						}
					}

					var expectedReport = expectedRead.Report;
					var actualReport = actualRead.Report;
					Assert.AreEqual(expectedReport.PagesRead, actualReport.PagesRead, table.Name);
					Assert.AreEqual(expectedReport.RowsRead, actualReport.RowsRead, table.Name);
					Assert.AreEqual(expectedReport.RowsFailed, actualReport.RowsFailed, table.Name);
					Assert.AreEqual(expectedReport.PagesMissing, actualReport.PagesMissing, table.Name);
					Assert.AreEqual(expectedReport.PagesFailed, actualReport.PagesFailed, table.Name);
					Assert.AreEqual(expectedReport.UnreadablePages.Count, actualReport.UnreadablePages.Count, table.Name);
					CollectionAssert.AreEquivalent(expectedReport.ValuesPerStatus, actualReport.ValuesPerStatus, table.Name);
				}
			}
		}

		[Test]
		public void ReadTable_EveryValueMatchesItsFormula(
			[ValueSource(nameof(Versions))] string version,
			[ValueSource(typeof(FixtureFormulas), nameof(FixtureFormulas.Tables))] string tableName)
		{
			using (var reader = OpenBackup(version))
			{
				var rows = reader.ReadTable(tableName).Rows.ToDictionary(x => (int)x["id"].Value);

				Assert.AreEqual(FixtureFormulas.RowCount, rows.Count);

				for (int n = 1; n <= FixtureFormulas.RowCount; n++)
				{
					foreach (var expected in FixtureFormulas.Expected(n))
					{
						var status = expected.Value == null ? ValueStatus.Null : ValueStatus.Ok;
						Assert.AreEqual(new ColumnValue(expected.Value, status), rows[n][expected.Key], "row " + n + ", " + expected.Key);
					}

					Assert.AreEqual(new ColumnValue(FixtureFormulas.ExpectedDateTime2(n), ValueStatus.Ok), rows[n]["c_datetime2"], "row " + n);
				}
			}
		}

		[TestCaseSource(nameof(Versions))]
		public void ReadTable_ReportStatesThatTheLogPartOfTheBackupWasNotApplied(string version)
		{
			using (var reader = OpenBackup(version))
			{
				var read = reader.ReadTable("HeapTable");
				read.Rows.Count();

				Assert.IsFalse(read.Report.TransactionLogApplied);
				Assert.AreEqual(TableReport.BackupLogNotApplied, read.Report.Notice);
				StringAssert.Contains("log part of the backup was not applied", read.Report.Notice);
				StringAssert.Contains("as the backup copied them", read.Report.Notice);
			}
		}

		[TestCaseSource(nameof(Versions))]
		public void OpenBackup_FailsForADataFile(string version)
		{
			var e = Assert.Throws<InvalidDataException>(() => DataFileReader.OpenBackup(FixturePath(version, "OrcaFixture.mdf")));

			StringAssert.Contains("not a SQL Server backup", e.Message);
		}

		[TestCase("")]
		[TestCase("This is a text file, not a backup.\n")]
		[TestCase("TAPE")]
		public void OpenBackup_FailsForAFileThatIsNotABackup(string content)
		{
			AssertNotABackup(System.Text.Encoding.ASCII.GetBytes(content), "does not start with an MTF tape header");
		}

		// The fixture's MTF layout, the same in every version: the SSET block at 0x2000 and the first data
		// stream's header at 0x3FE8, with its pages from 0x4000. A block header is 52 bytes, a stream header 22;
		// each ends with a checksum, the XOR of its other 16-bit words.
		private const int SsetBlock = 0x2000;
		private const int BlockHeaderSize = 52;
		private const int FirstDataStream = 0x3FE8;
		private const int StreamHeaderSize = 22;

		[TestCaseSource(nameof(Versions))]
		public void OpenBackup_FailsForABackupCutBeforeItsData(string version)
		{
			AssertNotABackup(File.ReadAllBytes(FixturePath(version, "OrcaFixture.bak"))[..0x3000], "ends past the end of the file");
		}

		[TestCaseSource(nameof(Versions))]
		public void OpenBackup_FailsForABackupCutInsideItsData(string version)
		{
			AssertNotABackup(File.ReadAllBytes(FixturePath(version, "OrcaFixture.bak"))[..0x100000], "the stream at 16360 ends past the end of the file");
		}

		[TestCaseSource(nameof(Versions))]
		public void OpenBackup_FailsForABlockWhoseStreamsStartInsideItsHeader(string version)
		{
			var bytes = File.ReadAllBytes(FixturePath(version, "OrcaFixture.bak"));
			BitConverter.TryWriteBytes(bytes.AsSpan(SsetBlock + 8), (ushort)0);
			SetChecksum(bytes, SsetBlock, BlockHeaderSize);

			AssertNotABackup(bytes, "has its first stream inside its header");
		}

		[TestCase(0x7FFFFFFFFFFFFFFFUL)]
		[TestCase(0xFFFFFFFFFFFFFFFFUL)]
		public void OpenBackup_FailsForAStreamLongerThanTheFile(ulong length)
		{
			var bytes = File.ReadAllBytes(FixturePath("2022", "OrcaFixture.bak"));
			BitConverter.TryWriteBytes(bytes.AsSpan(FirstDataStream + 8), length);
			SetChecksum(bytes, FirstDataStream, StreamHeaderSize);

			AssertNotABackup(bytes, "the stream at 16360 ends past the end of the file");
		}

		[TestCase(SsetBlock)]
		[TestCase(FirstDataStream)]
		public void OpenBackup_FailsForAHeaderThatFailsItsChecksum(int header)
		{
			var bytes = File.ReadAllBytes(FixturePath("2022", "OrcaFixture.bak"));
			bytes[header + 4] ^= 1;

			AssertNotABackup(bytes, "at " + header + " fails its checksum");
		}

		private static void SetChecksum(byte[] bytes, int header, int size)
		{
			ushort checksum = 0;
			for (int i = header; i < header + size - 2; i += 2)
				checksum ^= BitConverter.ToUInt16(bytes, i);

			BitConverter.TryWriteBytes(bytes.AsSpan(header + size - 2), checksum);
		}

		private static void AssertNotABackup(byte[] bytes, string reason)
		{
			string path = Path.Combine(Path.GetTempPath(), "orcamdf-" + Guid.NewGuid() + ".bak");
			File.WriteAllBytes(path, bytes);

			try
			{
				var e = Assert.Throws<InvalidDataException>(() => DataFileReader.OpenBackup(path));

				StringAssert.Contains("is not a SQL Server backup: ", e.Message);
				StringAssert.Contains(reason, e.Message);
			}
			finally
			{
				File.Delete(path);
			}
		}
	}
}

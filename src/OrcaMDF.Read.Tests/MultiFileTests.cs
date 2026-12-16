using NUnit.Framework;
using OrcaMDF.Tests;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace OrcaMDF.Read.Tests
{
	// The fixture database OrcaMultiFile: PrimaryTable in the primary file, SecondTable in the one file of
	// SecondGroup, SpreadTable over the two files of SpreadGroup.
	public class MultiFileTests
	{
		private static readonly string[] Versions = FixtureFormulas.Versions;
		private static readonly string[] Tables = FixtureFormulas.MultiFileTables.Keys.ToArray();

		private static readonly Dictionary<string, short> FileIDs = new()
		{
			["OrcaMultiFile.mdf"] = 1,
			["OrcaMultiFile_second.ndf"] = 3,
			["OrcaMultiFile_spread1.ndf"] = 4,
			["OrcaMultiFile_spread2.ndf"] = 5
		};

		private static string[] Paths(string version, string without = null)
		{
			return FileIDs.Keys.Where(x => x != without).Select(x => Path.Combine("fixtures", version, x)).ToArray();
		}

		private static JsonElement Metadata(string version)
		{
			return JsonDocument.Parse(File.ReadAllText(Path.Combine("fixtures", version, "multifile.json"))).RootElement;
		}

		// The data pages of the table per file id, as SQL Server counted them.
		private static Dictionary<short, long> DataPages(string version, string table)
		{
			return Metadata(version).GetProperty("dataPages").EnumerateArray()
				.Where(x => x.GetProperty("table").GetString() == table)
				.ToDictionary(x => x.GetProperty("fileId").GetInt16(), x => x.GetProperty("dataPages").GetInt64());
		}

		[TestCaseSource(nameof(Versions))]
		public void Fixture_HasTheFilesAndPagesTheTestsNeed(string version)
		{
			CollectionAssert.AreEqual(
				FileIDs.Select(x => (x.Value, Path.GetFileNameWithoutExtension(x.Key))),
				Metadata(version).GetProperty("files").EnumerateArray().Select(x => (x.GetProperty("fileId").GetInt16(), x.GetProperty("name").GetString())));

			CollectionAssert.AreEquivalent(new short[] { 1 }, DataPages(version, "PrimaryTable").Keys);
			CollectionAssert.AreEquivalent(new short[] { 3 }, DataPages(version, "SecondTable").Keys);
			CollectionAssert.AreEquivalent(new short[] { 4, 5 }, DataPages(version, "SpreadTable").Keys);

			foreach (var file in FileIDs.Keys)
				TestContext.Out.WriteLine(version + " " + file + ": " + new FileInfo(Path.Combine("fixtures", version, file)).Length + " bytes");
		}

		[TestCaseSource(nameof(Versions))]
		public void Open_AllFiles_ListsEveryTableAndNoMissingFile(string version)
		{
			using (var reader = DataFileReader.Open(Paths(version)))
			{
				CollectionAssert.AreEqual(Tables.OrderBy(x => x, System.StringComparer.Ordinal), reader.Tables.Select(x => x.Name));
				CollectionAssert.AreEqual(FileIDs.Values, reader.DataFileIDs);
				CollectionAssert.IsEmpty(reader.MissingFileIDs);
			}
		}

		[Test]
		public void ReadTable_AllFiles_EveryValueMatchesItsFormula(
			[ValueSource(nameof(Versions))] string version,
			[ValueSource(nameof(Tables))] string table)
		{
			using (var reader = DataFileReader.Open(Paths(version)))
			{
				var read = reader.ReadTable(table);
				var ids = AssertRowsMatchTheirFormulas(table, read.Rows);

				CollectionAssert.AreEquivalent(Enumerable.Range(1, FixtureFormulas.MultiFileTables[table]), ids);
				Assert.AreEqual(DataPages(version, table).Values.Sum(), read.Report.PagesRead);
				Assert.AreEqual(0, read.Report.PagesMissing);
				Assert.AreEqual(0, read.Report.RowsFailed);
			}
		}

		// Without one file of SpreadGroup, SpreadTable gives the rows on the pages of the other, and counts the
		// pages it cannot read; the other tables are read in full.
		[TestCaseSource(nameof(Versions))]
		public void ReadTable_WithoutASpreadFile_ReadsTheRowsInTheFilesPresent(string version)
		{
			using (var reader = DataFileReader.Open(Paths(version, without: "OrcaMultiFile_spread2.ndf")))
			{
				CollectionAssert.AreEqual(new short[] { 5 }, reader.MissingFileIDs);
				CollectionAssert.AreEqual(Tables.OrderBy(x => x, System.StringComparer.Ordinal), reader.Tables.Select(x => x.Name));

				AssertReadInFull(reader, version, "PrimaryTable");
				AssertReadInFull(reader, version, "SecondTable");

				var read = reader.ReadTable("SpreadTable");
				var ids = AssertRowsMatchTheirFormulas("SpreadTable", read.Rows);

				TestContext.Out.WriteLine(version + " SpreadTable without file 5: " + ids.Count + " rows, " + read.Report.PagesRead + " pages read, "
					+ read.Report.PagesMissing + " pages missing");
				Assert.That(ids.Count, Is.GreaterThan(0).And.LessThan(FixtureFormulas.MultiFileTables["SpreadTable"]));
				Assert.AreEqual(DataPages(version, "SpreadTable")[4], read.Report.PagesRead);
				Assert.GreaterOrEqual(read.Report.PagesMissing, DataPages(version, "SpreadTable")[5]);
				Assert.AreEqual(0, read.Report.RowsFailed);
			}
		}

		// The first IAM page of SpreadTable is in file 4; the link to the IAM page in file 5 is on it, so
		// without file 4 the chain ends there: the rows in file 5 are neither read nor counted.
		[TestCaseSource(nameof(Versions))]
		public void ReadTable_WithoutTheSpreadFileOfTheFirstIam_EndsTheIamChain(string version)
		{
			using (var reader = DataFileReader.Open(Paths(version, without: "OrcaMultiFile_spread1.ndf")))
			{
				CollectionAssert.AreEqual(new short[] { 4 }, reader.MissingFileIDs);

				AssertReadInFull(reader, version, "PrimaryTable");
				AssertReadInFull(reader, version, "SecondTable");

				var read = reader.ReadTable("SpreadTable");
				CollectionAssert.IsEmpty(read.Rows.ToList());
				Assert.AreEqual(0, read.Report.PagesRead);
				Assert.AreEqual(1, read.Report.PagesMissing);
				Assert.AreEqual(0, read.Report.RowsFailed);
			}
		}

		[TestCaseSource(nameof(Versions))]
		public void ReadTable_WithoutTheFileOfAFilegroup_ReadsNoRowsOfItsTable(string version)
		{
			using (var reader = DataFileReader.Open(Paths(version, without: "OrcaMultiFile_second.ndf")))
			{
				CollectionAssert.AreEqual(new short[] { 3 }, reader.MissingFileIDs);

				AssertReadInFull(reader, version, "PrimaryTable");
				AssertReadInFull(reader, version, "SpreadTable");

				var read = reader.ReadTable("SecondTable");
				CollectionAssert.IsEmpty(read.Rows.ToList());
				TestContext.Out.WriteLine(version + " SecondTable without file 3: " + read.Report.PagesMissing + " pages missing");
				Assert.AreEqual(0, read.Report.PagesRead);
				Assert.Greater(read.Report.PagesMissing, 0);
			}
		}

		private static void AssertReadInFull(DataFileReader reader, string version, string table)
		{
			var read = reader.ReadTable(table);
			var ids = AssertRowsMatchTheirFormulas(table, read.Rows);

			CollectionAssert.AreEquivalent(Enumerable.Range(1, FixtureFormulas.MultiFileTables[table]), ids, table);
			Assert.AreEqual(DataPages(version, table).Values.Sum(), read.Report.PagesRead, table);
			Assert.AreEqual(0, read.Report.PagesMissing, table);
		}

		// Checks every value of the rows against its formula and returns their ids, each once.
		private static List<int> AssertRowsMatchTheirFormulas(string table, IEnumerable<Row> rows)
		{
			var ids = new List<int>();

			foreach (var row in rows)
			{
				int n = (int)row["id"].Value;
				ids.Add(n);

				foreach (var expected in FixtureFormulas.ExpectedMultiFile(table, n))
					Assert.AreEqual(new ColumnValue(expected.Value, ValueStatus.Ok), row[expected.Key], table + " row " + n + ", " + expected.Key);
			}

			CollectionAssert.AllItemsAreUnique(ids, table);
			return ids;
		}
	}
}

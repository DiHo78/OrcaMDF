using NUnit.Framework;
using OrcaMDF.Framework;
using OrcaMDF.Tests;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Xml.Linq;

namespace OrcaMDF.Read.Tests
{
	public class DataFileReaderTests
	{
		private static readonly string[] Versions = FixtureFormulas.Versions;
		private static readonly string[] Tables = FixtureFormulas.Tables;
		private static readonly string[] RowTables = FixtureFormulas.RowTables;
		private static readonly string[] PageTables = FixtureFormulas.PageTables;

		private static string FixturePath(string version)
		{
			return Path.Combine("fixtures", version, "OrcaFixture.mdf");
		}

		private static JsonElement Metadata(string version)
		{
			return JsonDocument.Parse(File.ReadAllText(Path.Combine("fixtures", version, "metadata.json"))).RootElement;
		}

		private static JsonElement AllocationUnit(string version, string table)
		{
			return Metadata(version).GetProperty("allocationUnits").EnumerateArray()
				.Single(x => x.GetProperty("table").GetString() == table && x.GetProperty("type").GetString() == "IN_ROW_DATA");
		}

		[TestCaseSource(nameof(Versions))]
		public void Open_ReadsAFileMarkedReadOnly(string version)
		{
			string directory = Path.Combine(Path.GetTempPath(), "orcamdf-" + Guid.NewGuid());
			Directory.CreateDirectory(directory);
			string path = Path.Combine(directory, "OrcaFixture.mdf");

			try
			{
				File.Copy(FixturePath(version), path);
				File.SetAttributes(path, FileAttributes.ReadOnly);

				using (var reader = DataFileReader.Open(path))
				{
					// A second reader shares the file.
					using (var second = DataFileReader.Open(path))
						Assert.AreEqual(27 + FixtureFormulas.VersionedTables(version).Length, second.Tables.Count);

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
		public void Engine_ReadsPagesOnlyThroughThePageSource(string version)
		{
			var source = new MemoryPageSource(File.ReadAllBytes(FixturePath(version)));
			var reader = new DataFileReader(source);

			Assert.AreEqual(FixtureFormulas.RowCount, reader.ReadTable("ClusteredTable").Rows.Count());
			Assert.Greater(source.PagesRead, 0);
		}

		[TestCaseSource(nameof(Versions))]
		public void Tables_ListsTheUserTablesWithTheirColumns(string version)
		{
			using (var reader = DataFileReader.Open(FixturePath(version)))
			{
				CollectionAssert.AreEqual(
					new[] { "AddClusteredTable", "AddHeapTable", "AlterClusteredTable", "AlterHeapTable", "ClusteredTable", "ColumnSetTable", "ComputedClusteredTable", "ComputedHeapTable", "DateTimeTable", "ForwardedTable", "GhostTable", "HeapTable", "LobTable", "LobTextPointerTable",
						"OverflowTable", "PageClusteredTable", "PageDictionaryTable", "PageHeapTable", "PageTypesClusteredTable", "PageTypesHeapTable", "PartitionClusteredTable", "PartitionHeapTable", "RowClusteredTable",
						"RowHeapTable", "SparseTable", "TypesTable", "XmlVariantTable" }
						.Concat(FixtureFormulas.VersionedTables(version)).OrderBy(x => x, StringComparer.Ordinal),
					reader.Tables.Select(x => x.Name));

				foreach (var table in reader.Tables.Where(x => Tables.Contains(x.Name)))
				{
					Assert.AreEqual(AllocationUnit(version, table.Name).GetProperty("objectId").GetInt32(), table.ObjectID);

					CollectionAssert.AreEqual(
						new[] {
							"id int", "c_int int", "c_bigint bigint", "c_bit bit", "c_decimal decimal(18,4)", "c_datetime datetime",
							"c_guid uniqueidentifier", "c_nullable int", "c_datetime2 datetime2(7)", "c_varchar varchar(60)",
							"c_nvarchar nvarchar(60)"
						},
						table.Columns.Select(x => x.ToString()));

					CollectionAssert.AreEqual(new[] { "c_nullable" }, table.Columns.Where(x => x.IsNullable).Select(x => x.Name));
				}
			}
		}

		[Test]
		public void ReadTable_EveryValueMatchesItsFormula(
			[ValueSource(nameof(Versions))] string version,
			[ValueSource(nameof(Tables))] string tableName)
		{
			using (var reader = DataFileReader.Open(FixturePath(version)))
			{
				var rows = reader.ReadTable(tableName).Rows.ToDictionary(x => (int)x["id"].Value);

				Assert.AreEqual(FixtureFormulas.RowCount, rows.Count);

				for (int n = 1; n <= FixtureFormulas.RowCount; n++)
				{
					foreach (var expected in FixtureFormulas.Expected(n))
					{
						var actual = rows[n][expected.Key];
						var message = "row " + n + ", " + expected.Key;

						if (expected.Value == null)
							Assert.AreEqual(new ColumnValue(null, ValueStatus.Null), actual, message);
						else
							Assert.AreEqual(new ColumnValue(expected.Value, ValueStatus.Ok), actual, message);
					}

					Assert.AreEqual(new ColumnValue(FixtureFormulas.ExpectedDateTime2(n), ValueStatus.Ok), rows[n]["c_datetime2"], "row " + n);
				}
			}
		}

		[Test]
		public void ReadTable_RowCompressedTables_EveryValueMatchesItsFormula(
			[ValueSource(nameof(Versions))] string version,
			[ValueSource(nameof(RowTables))] string tableName)
		{
			using (var reader = DataFileReader.Open(FixturePath(version)))
			{
				var columns = reader.Tables.Single(x => x.Name == tableName).Columns;
				Assert.AreEqual(11 + FixtureFormulas.RowTableBitColumns, columns.Count);
				CollectionAssert.AreEqual(
					Enumerable.Range(1, FixtureFormulas.RowTableBitColumns).Select(k => "c_bit_" + k + " bit"),
					columns.Skip(11).Select(x => x.ToString()));

				var read = reader.ReadTable(tableName);
				var rows = read.Rows.ToDictionary(x => (int)x["id"].Value);

				Assert.AreEqual(FixtureFormulas.RowCount, rows.Count);

				for (int n = 1; n <= FixtureFormulas.RowCount; n++)
					foreach (var expected in FixtureFormulas.ExpectedRowTable(n))
						AssertValue(expected.Value, rows[n][expected.Key], "row " + n + ", " + expected.Key);

				Assert.AreEqual(AllocationUnit(version, tableName).GetProperty("dataPages").GetInt64(), read.Report.PagesRead);
				Assert.AreEqual(FixtureFormulas.RowCount, read.Report.RowsRead);
				Assert.AreEqual(0, read.Report.RowsFailed);
			}
		}

		[Test]
		public void ReadTable_PageCompressedTables_EveryValueMatchesItsFormula(
			[ValueSource(nameof(Versions))] string version,
			[ValueSource(nameof(PageTables))] string tableName)
		{
			using (var reader = DataFileReader.Open(FixturePath(version)))
			{
				var read = reader.ReadTable(tableName);
				var rows = read.Rows.ToDictionary(x => (int)x["id"].Value);

				Assert.AreEqual(FixtureFormulas.RowCount, rows.Count);

				for (int n = 1; n <= FixtureFormulas.RowCount; n++)
					foreach (var expected in FixtureFormulas.ExpectedPageTable(n))
						AssertValue(expected.Value, rows[n][expected.Key], "row " + n + ", " + expected.Key);

				Assert.AreEqual(AllocationUnit(version, tableName).GetProperty("dataPages").GetInt64(), read.Report.PagesRead);
				Assert.AreEqual(FixtureFormulas.RowCount, read.Report.RowsRead);
				Assert.AreEqual(0, read.Report.RowsFailed);
			}
		}

		[Test]
		public void PageCompressedTables_HavePagesWithAndWithoutAnchorAndDictionary(
			[ValueSource(nameof(Versions))] string version,
			[ValueSource(nameof(PageTables))] string tableName)
		{
			var source = new MemoryPageSource(File.ReadAllBytes(FixturePath(version)));
			var table = new DataFileReader(source).Tables.Single(x => x.Name == tableName);

			// Page header byte 2, m_typeFlagBits, has 0x80 when the compression info follows the header at 96;
			// its first byte has 0x02 for an anchor record and 0x04 for a dictionary.
			var withInfo = new Pages(source).DataPages(table.Partitions[0].FirstIam, table.Partitions[0].InRowAllocationUnitID)
				.Select(x => (x.Bytes[2] & 0x80) != 0 ? x.Bytes[96] : -1)
				.ToList();

			Assert.Greater(withInfo.Count(x => x == 0x06), 0);
			Assert.Greater(withInfo.Count(x => x == -1), 0);
		}

		[Test]
		public void ReadTable_PageCompressedTables_CountTheRowsOfAPageWithDamagedCompressionInfoAsFailed(
			[ValueSource(nameof(Versions))] string version,
			[Values(3, 5)] int field)
		{
			var file = File.ReadAllBytes(FixturePath(version));
			var source = new MemoryPageSource(file);
			var table = new DataFileReader(source).Tables.Single(x => x.Name == "PageClusteredTable");
			var page = new Pages(source).DataPages(table.Partitions[0].FirstIam, table.Partitions[0].InRowAllocationUnitID).First(x => (x.Bytes[2] & 0x80) != 0);

			// The dictionary offset (bytes 3-4) or the size (bytes 5-6) of the compression info points past the page.
			BitConverter.GetBytes((ushort)0xFFF0).CopyTo(file, page.PageID * 8192 + 96 + field);

			var read = new DataFileReader(new MemoryPageSource(file)).ReadTable("PageClusteredTable");
			var rows = read.Rows.ToList();

			Assert.AreEqual(page.Header.SlotCnt, read.Report.RowsFailed);
			Assert.AreEqual(FixtureFormulas.RowCount - page.Header.SlotCnt, rows.Count);

			foreach (var row in rows)
			{
				int n = (int)row["id"].Value;
				foreach (var expected in FixtureFormulas.ExpectedPageTable(n))
					AssertValue(expected.Value, row[expected.Key], "row " + n + ", " + expected.Key);
			}
		}

		[TestCaseSource(nameof(Versions))]
		public void ReadTable_DateTimeTable_EveryValueMatchesItsFormula(string version)
		{
			using (var reader = DataFileReader.Open(FixturePath(version)))
			{
				var table = reader.Tables.Single(x => x.Name == "DateTimeTable");
				var types = table.Columns.Skip(1).Select(x => x.TypeName).ToList();

				Assert.AreEqual("date", types[0]);
				CollectionAssert.AreEqual(Enumerable.Range(0, 8).Select(p => "time(" + p + ")"), types.Skip(1).Take(8));
				CollectionAssert.AreEqual(Enumerable.Range(0, 8).Select(p => "datetime2(" + p + ")"), types.Skip(9).Take(8));
				CollectionAssert.AreEqual(Enumerable.Range(0, 8).Select(p => "datetimeoffset(" + p + ")"), types.Skip(17).Take(8));

				var read = reader.ReadTable("DateTimeTable");
				var rows = read.Rows.ToDictionary(x => (int)x["id"].Value);

				Assert.AreEqual(FixtureFormulas.RowCount, rows.Count);

				for (int n = 1; n <= FixtureFormulas.RowCount; n++)
					foreach (var expected in FixtureFormulas.ExpectedDateTimeTable(n))
						Assert.AreEqual(new ColumnValue(expected.Value, ValueStatus.Ok), rows[n][expected.Key], "row " + n + ", " + expected.Key);

				Assert.AreEqual(0, read.Report.RowsFailed);
			}
		}

		private static readonly string[] LobTables = { "LobTable", "LobTextPointerTable" };

		[Test]
		public void ReadTable_LobTables_EveryValueMatchesItsFormula(
			[ValueSource(nameof(Versions))] string version,
			[ValueSource(nameof(LobTables))] string tableName)
		{
			using (var reader = DataFileReader.Open(FixturePath(version)))
			{
				var types = reader.Tables.Single(x => x.Name == tableName).Columns.ToDictionary(x => x.Name, x => x.TypeName);
				var expectedTypes = new Dictionary<string, string>
				{
					["id"] = "int",
					["c_varcharmax"] = "varchar(max)",
					["c_nvarcharmax"] = "nvarchar(max)",
					["c_varbinarymax"] = "varbinary(max)",
					["c_text"] = "text",
					["c_ntext"] = "ntext",
					["c_image"] = "image"
				};
				CollectionAssert.AreEquivalent(expectedTypes.Where(x => types.ContainsKey(x.Key)), types);

				var read = reader.ReadTable(tableName);
				var rows = read.Rows.ToDictionary(x => (int)x["id"].Value);

				Assert.AreEqual(FixtureFormulas.LobRowCount, rows.Count);

				for (int n = 1; n <= FixtureFormulas.LobRowCount; n++)
					foreach (var column in types.Keys)
						AssertValue(FixtureFormulas.ExpectedLobTable(n)[column], rows[n][column], "row " + n + ", " + column);

				Assert.AreEqual(0, read.Report.RowsFailed);
			}
		}

		[TestCaseSource(nameof(Versions))]
		public void ReadTable_LobTable_GivesLobMissingForTheValueOnAnOverwrittenLobPage(string version)
		{
			WithFixtureCopy(version, path =>
			{
				// The page holds one record: a DATA structure (4-byte record header, blob id, type) with the
				// 8000 bytes of row 3. c_varcharmax and c_text hold the same bytes.
				var file = File.ReadAllBytes(path);
				var value = System.Text.Encoding.ASCII.GetBytes((string)FixtureFormulas.ExpectedLobTable(3)["c_varcharmax"]);
				int pageID = LobPages(file, "LobTable").First(p =>
					BitConverter.ToInt16(file, p * 8192 + 22) == 1
					&& BitConverter.ToInt16(file, p * 8192 + 96 + 2) == 4 + 10 + value.Length
					&& file.AsSpan(p * 8192 + 96 + 14, value.Length).SequenceEqual(value));

				Array.Clear(file, pageID * 8192, 8192);
				File.WriteAllBytes(path, RestoreChecksums(file));

				var missing = ReadLobTableExpectingOkElse(path, ValueStatus.LobMissing);

				Assert.AreEqual(1, missing.Count);
				CollectionAssert.IsSubsetOf(missing, new[] { "row 3, c_varcharmax", "row 3, c_text" });
			});
		}

		[TestCaseSource(nameof(Versions))]
		public void ReadTable_LobTable_GivesLobMissingForALobPointerToItself(string version)
		{
			WithFixtureCopy(version, path => PatchFirstInternalLobLink(path, (pageID, slot) => (pageID, slot)));
		}

		[TestCaseSource(nameof(Versions))]
		public void ReadTable_LobTable_GivesLobMissingForALobPointerPastTheEndOfTheFile(string version)
		{
			WithFixtureCopy(version, path => PatchFirstInternalLobLink(path, (pageID, slot) => ((int)(new FileInfo(path).Length / 8192) + 10, 0)));
		}

		// Points the first link of the first INTERNAL LOB record of dbo.LobTable elsewhere, then expects
		// the values below it to read as LobMissing and all other values to match their formulas.
		private static void PatchFirstInternalLobLink(string path, Func<int, short, (int PageID, short Slot)> target)
		{
			var file = File.ReadAllBytes(path);
			int pageID = LobPages(file, "LobTable").First(p => file[p * 8192 + 1] == 4);
			int record = pageID * 8192 + BitConverter.ToInt16(file, pageID * 8192 + 8190);

			// The LOB structure starts after the 4-byte record header: blob id, type 2 (INTERNAL), then
			// links of 16 bytes from byte 16: offset, page id, file id, slot.
			Assert.AreEqual(2, BitConverter.ToInt16(file, record + 4 + 8));
			var (newPage, newSlot) = target(pageID, 0);
			BitConverter.GetBytes(newPage).CopyTo(file, record + 4 + 16 + 8);
			BitConverter.GetBytes(newSlot).CopyTo(file, record + 4 + 16 + 14);
			File.WriteAllBytes(path, RestoreChecksums(file));

			var missing = ReadLobTableExpectingOkElse(path, ValueStatus.LobMissing);

			Assert.IsNotEmpty(missing);
		}

		// Reads dbo.LobTable and checks every value against its formula, but values with the given status.
		// Returns those values as "row n, column".
		private static List<string> ReadLobTableExpectingOkElse(string path, ValueStatus status)
		{
			var withStatus = new List<string>();

			using (var reader = DataFileReader.Open(path))
			{
				var read = reader.ReadTable("LobTable");
				var rows = read.Rows.ToList();

				Assert.AreEqual(FixtureFormulas.LobRowCount, rows.Count);
				Assert.AreEqual(0, read.Report.RowsFailed);

				foreach (var row in rows)
				{
					int n = (int)row["id"].Value;

					foreach (var expected in FixtureFormulas.ExpectedLobTable(n))
					{
						string name = "row " + n + ", " + expected.Key;

						if (row[expected.Key].Status == status)
						{
							Assert.IsNull(row[expected.Key].Value, name);
							withStatus.Add(name);
						}
						else
							AssertValue(expected.Value, row[expected.Key], name);
					}
				}
			}

			return withStatus;
		}

		private static void AssertValue(object expected, ColumnValue actual, string name)
		{
			Assert.AreEqual(expected == null ? ValueStatus.Null : ValueStatus.Ok, actual.Status, name);
			Assert.AreEqual(expected, actual.Value, name);
		}

		// The pages of the table's LOB_DATA allocation unit.
		private static IEnumerable<int> LobPages(byte[] file, string table)
		{
			long allocationUnitID = new DataFileReader(new MemoryPageSource(file)).Tables.Single(x => x.Name == table).Partitions[0].LobAllocationUnitID;

			return Enumerable.Range(0, file.Length / 8192)
				.Where(p => Pages.AllocationUnitID(new RawCore.RawPage(p, file.AsSpan(p * 8192, 8192).ToArray()).Header) == allocationUnitID);
		}

		private static void WithFixtureCopy(string version, Action<string> test)
		{
			string directory = Path.Combine(Path.GetTempPath(), "orcamdf-" + Guid.NewGuid());
			Directory.CreateDirectory(directory);

			try
			{
				string path = Path.Combine(directory, "OrcaFixture.mdf");
				File.Copy(FixturePath(version), path);
				test(path);
			}
			finally
			{
				Directory.Delete(directory, true);
			}
		}

		[TestCaseSource(nameof(Versions))]
		public void ReadTable_OverflowTable_EveryValueMatchesItsFormula(string version)
		{
			using (var reader = DataFileReader.Open(FixturePath(version)))
			{
				CollectionAssert.AreEqual(
					new[] { "id int", "c_varchar_1 varchar(8000)", "c_varchar_2 varchar(8000)", "c_varbinary_1 varbinary(8000)", "c_varbinary_2 varbinary(8000)" },
					reader.Tables.Single(x => x.Name == "OverflowTable").Columns.Select(x => x.ToString()));

				var read = reader.ReadTable("OverflowTable");
				var rows = read.Rows.ToDictionary(x => (int)x["id"].Value);

				Assert.AreEqual(FixtureFormulas.OverflowRowCount, rows.Count);

				for (int n = 1; n <= FixtureFormulas.OverflowRowCount; n++)
					foreach (var expected in FixtureFormulas.ExpectedOverflowTable(n))
						AssertValue(expected.Value, rows[n][expected.Key], "row " + n + ", " + expected.Key);

				Assert.AreEqual(0, read.Report.RowsFailed);
			}
		}

		// The fixture is only a test of row overflow if every variable-length column has values in the row
		// and values on row-overflow pages.
		[TestCaseSource(nameof(Versions))]
		public void OverflowTable_HasInRowAndRowOverflowValuesInEveryColumn(string version)
		{
			var file = File.ReadAllBytes(FixturePath(version));
			var pointers = RowOverflowPointers(file);

			foreach (string column in new[] { "c_varchar_1", "c_varchar_2", "c_varbinary_1", "c_varbinary_2" })
			{
				int overflow = pointers.Count(x => x.Column == column);
				TestContext.Out.WriteLine(version + " " + column + ": " + (FixtureFormulas.OverflowRowCount - overflow) + " in row, " + overflow + " row-overflow");

				Assert.Greater(overflow, 0, column);
				Assert.Less(overflow, FixtureFormulas.OverflowRowCount / 2, column);
			}
		}

		[TestCaseSource(nameof(Versions))]
		public void ReadTable_OverflowTable_GivesLobMissingForARowOverflowPointerPastTheEndOfTheFile(string version)
		{
			WithFixtureCopy(version, path => PatchFirstRowOverflowPointer(path, (file, pointer) => ((int)(file.Length / 8192) + 10, 0)));
		}

		[TestCaseSource(nameof(Versions))]
		public void ReadTable_OverflowTable_GivesLobMissingForARowOverflowPointerToItsOwnRecord(string version)
		{
			WithFixtureCopy(version, path => PatchFirstRowOverflowPointer(path, (file, pointer) => (pointer.PageID, pointer.Slot)));
		}

		// A LOB page of dbo.LobTable holds BLOB fragments, as a row-overflow page does, but of another
		// allocation unit.
		[TestCaseSource(nameof(Versions))]
		public void ReadTable_OverflowTable_GivesLobMissingForARowOverflowPointerIntoAnotherAllocationUnit(string version)
		{
			WithFixtureCopy(version, path => PatchFirstRowOverflowPointer(path, (file, pointer) => (LobPages(file, "LobTable").First(p => file[p * 8192 + 1] == 3), 0)));
		}

		// Points the first row-overflow pointer of dbo.OverflowTable elsewhere, then expects exactly its value
		// to read as LobMissing and all other values to match their formulas.
		private static void PatchFirstRowOverflowPointer(string path, Func<byte[], RowOverflowPointer, (int PageID, short Slot)> target)
		{
			var file = File.ReadAllBytes(path);
			var pointer = RowOverflowPointers(file).First();

			// The 12-byte header, then the link: length (int), page id (int), file id (short), slot (short).
			var (newPage, newSlot) = target(file, pointer);
			BitConverter.GetBytes(newPage).CopyTo(file, pointer.FileOffset + 16);
			BitConverter.GetBytes(newSlot).CopyTo(file, pointer.FileOffset + 22);
			File.WriteAllBytes(path, RestoreChecksums(file));

			using (var reader = DataFileReader.Open(path))
			{
				var read = reader.ReadTable("OverflowTable");
				var rows = read.Rows.ToList();

				Assert.AreEqual(FixtureFormulas.OverflowRowCount, rows.Count);
				Assert.AreEqual(0, read.Report.RowsFailed);

				foreach (var row in rows)
					foreach (var expected in FixtureFormulas.ExpectedOverflowTable((int)row["id"].Value))
					{
						if (row == rows[pointer.Row] && expected.Key == pointer.Column)
							Assert.AreEqual(new ColumnValue(null, ValueStatus.LobMissing), row[expected.Key]);
						else
							AssertValue(expected.Value, row[expected.Key], "row " + row["id"].Value + ", " + expected.Key);
					}
			}
		}

		// Row is the index of the row in the order the table is read; FileOffset is where the pointer starts in the file.
		private record RowOverflowPointer(int Row, string Column, int FileOffset, int PageID, short Slot);

		// The row-overflow pointers of dbo.OverflowTable: complex columns of type 2.
		private static List<RowOverflowPointer> RowOverflowPointers(byte[] file)
		{
			var source = new MemoryPageSource(file);
			var table = new DataFileReader(source).Tables.Single(x => x.Name == "OverflowTable");
			var pointers = new List<RowOverflowPointer>();
			int row = 0;

			foreach (var page in new Pages(source).DataPages(table.Partitions[0].FirstIam, table.Partitions[0].InRowAllocationUnitID))
			{
				var records = page.Records.OfType<RawCore.Records.RawPrimaryRecord>().ToList();

				for (short slot = 0; slot < records.Count; slot++, row++)
				{
					var record = records[slot];

					foreach (var column in table.Columns.Where(x => x.LeafOffset < 0))
					{
						// A record without variable-length columns, or without trailing ones, holds empty values there.
						int index = -column.LeafOffset - 1;
						if (record.VariableLengthOffsetValues == null || index >= record.VariableLengthOffsetValues.Count)
							continue;

						var value = record.VariableLengthOffsetValues[index];
						if (record.VariableLengthOffsetArray[index] < 0 && value[0] == 2)
							pointers.Add(new RowOverflowPointer(row, column.Name, page.PageID * 8192 + value.Offset, page.PageID, slot));
					}
				}
			}

			return pointers;
		}

		[Test]
		public void ReadTable_Report(
			[ValueSource(nameof(Versions))] string version,
			[ValueSource(nameof(Tables))] string tableName)
		{
			using (var reader = DataFileReader.Open(FixturePath(version)))
			{
				var read = reader.ReadTable(tableName);
				read.Rows.Count();
				var report = read.Report;

				Assert.AreEqual(AllocationUnit(version, tableName).GetProperty("dataPages").GetInt64(), report.PagesRead);
				Assert.AreEqual(FixtureFormulas.RowCount, report.RowsRead);
				Assert.AreEqual(0, report.RowsFailed);
				Assert.IsFalse(report.TransactionLogApplied);
				StringAssert.Contains("transaction log was not applied", report.Notice);
				StringAssert.Contains("inconsistent", report.Notice);

				Assert.AreEqual(11, report.ValuesPerStatus.Count);
				Assert.AreEqual(Counts(ok: 800, nul: 200), report.ValuesPerStatus["c_nullable"]);
				Assert.AreEqual(Counts(ok: 1000), report.ValuesPerStatus["c_datetime2"]);
				Assert.AreEqual(Counts(ok: 1000), report.ValuesPerStatus["c_nvarchar"]);
			}
		}

		[TestCaseSource(nameof(Versions))]
		public void ReadTable_TypesTable_EveryValueMatchesItsFormula(string version)
		{
			using (var reader = DataFileReader.Open(FixturePath(version)))
			{
				CollectionAssert.AreEqual(
					new[] { "id int", "c_char char(10)", "c_nchar nchar(10)", "c_binary binary(8)", "c_varbinary varbinary(20)", "c_tinyint tinyint",
						"c_smallint smallint", "c_money money", "c_smallmoney smallmoney", "c_float float", "c_real real",
						"c_numeric_5_2 numeric(5,2)", "c_numeric_15_5 numeric(15,5)", "c_numeric_28_10 numeric(28,10)", "c_numeric_38_0 numeric(38,0)",
						"c_smalldatetime smalldatetime" },
					reader.Tables.Single(x => x.Name == "TypesTable").Columns.Select(x => x.ToString()));

				var read = reader.ReadTable("TypesTable");
				var rows = read.Rows.ToDictionary(x => (int)x["id"].Value);

				Assert.AreEqual(FixtureFormulas.TypesRowCount, rows.Count);

				for (int n = 1; n <= FixtureFormulas.TypesRowCount; n++)
					foreach (var expected in FixtureFormulas.ExpectedTypesTable(n))
					{
						string name = "row " + n + ", " + expected.Key;
						var actual = rows[n][expected.Key];
						AssertValue(expected.Value, actual, name);

						// float and real compare bit for bit.
						if (expected.Value is double d)
							Assert.AreEqual(BitConverter.DoubleToInt64Bits(d), BitConverter.DoubleToInt64Bits((double)actual.Value), name);
						else if (expected.Value is float f)
							Assert.AreEqual(BitConverter.SingleToInt32Bits(f), BitConverter.SingleToInt32Bits((float)actual.Value), name);
					}

				Assert.AreEqual(0, read.Report.RowsFailed);
			}
		}

		[TestCaseSource(nameof(Versions))]
		public void ReadTable_XmlVariantTable_EveryValueMatchesItsFormula(string version)
		{
			ReadXmlVariantTableExpectingOkElse(FixturePath(version), null, ValueStatus.Ok);
		}

		// No sql_variant value in the fixtures has a base type the engine cannot decode, so the test gives one
		// the type id 240, a CLR type, which a sql_variant cannot hold.
		[TestCaseSource(nameof(Versions))]
		public void ReadTable_XmlVariantTable_GivesUnsupportedTypeForAnUndecodableVariantBaseType(string version)
		{
			WithFixtureCopy(version, path =>
			{
				var file = File.ReadAllBytes(path);
				int offset = XmlVariantTableValueOffset(file, 1, "c_variant");
				Assert.AreEqual(56, file[offset], "row 1 holds an int");
				file[offset] = 240;
				File.WriteAllBytes(path, RestoreChecksums(file));

				ReadXmlVariantTableExpectingOkElse(path, "row 1, c_variant", ValueStatus.UnsupportedType);
			});
		}

		// Row 2 holds an in-row xml value: header (5 bytes), NAMEDEF "row" (8), QNAMEDEF 0 0 1 (4), ELEMENT 1
		// at byte 17, NAMEDEF "n" (4), QNAMEDEF 0 0 2 (4), ATTRIBUTE 2 at byte 27, SQL-NVARCHAR of 1 character at
		// byte 29, ...
		[TestCase("2017", 18, (byte)0x7F, TestName = "{m}(qname index out of range, 2017)")]
		[TestCase("2022", 18, (byte)0x7F, TestName = "{m}(qname index out of range, 2022)")]
		[TestCase("2019", 30, (byte)0x7F, TestName = "{m}(text past the end, 2019)")]
		[TestCase("2025", 30, (byte)0x7F, TestName = "{m}(text past the end, 2025)")]
		[TestCase("2022", 17, (byte)0xED, TestName = "{m}(unknown token, 2022)")]
		[TestCase("2022", 2, (byte)0x03, TestName = "{m}(unknown version, 2022)")]
		[TestCase("2022", 5, (byte)0xF7, TestName = "{m}(end element without element, 2022)")]
		[TestCase("2022", 27, (byte)0xF7, TestName = "{m}(end element in place of an attribute, 2022)")]
		public void ReadTable_XmlVariantTable_GivesUnreadableForADamagedXmlValue(string version, int index, byte value)
		{
			WithFixtureCopy(version, path =>
			{
				var file = File.ReadAllBytes(path);
				int offset = XmlVariantTableValueOffset(file, 2, "c_xml");
				Assert.AreEqual(0xDF, file[offset]);
				file[offset + index] = value;
				File.WriteAllBytes(path, RestoreChecksums(file));

				ReadXmlVariantTableExpectingOkElse(path, "row 2, c_xml", ValueStatus.Unreadable);
			});
		}

		// Reads dbo.XmlVariantTable and checks every value against its formula, but the named one, which must
		// have the given status.
		private static void ReadXmlVariantTableExpectingOkElse(string path, string exception, ValueStatus status)
		{
			using (var reader = DataFileReader.Open(path))
			{
				CollectionAssert.AreEqual(
					new[] { "id int", "c_xml xml", "c_variant sql_variant" },
					reader.Tables.Single(x => x.Name == "XmlVariantTable").Columns.Select(x => x.ToString()));

				var read = reader.ReadTable("XmlVariantTable");
				var rows = read.Rows.ToDictionary(x => (int)x["id"].Value);

				Assert.AreEqual(FixtureFormulas.XmlVariantRowCount, rows.Count);
				Assert.AreEqual(0, read.Report.RowsFailed);

				for (int n = 1; n <= FixtureFormulas.XmlVariantRowCount; n++)
				{
					foreach (string column in new[] { "c_xml", "c_variant" })
					{
						string name = "row " + n + ", " + column;
						var actual = rows[n][column];

						if (name == exception)
							Assert.AreEqual(new ColumnValue(null, status), actual, name);
						else if (column == "c_xml")
							AssertXml(FixtureFormulas.ExpectedXml(n), actual, name);
						else
						{
							var expected = FixtureFormulas.ExpectedVariant(n);
							AssertValue(expected == null ? null : new VariantValue(expected.Value.BaseType, expected.Value.Value), actual, name);
						}
					}
				}
			}
		}

		// Equivalent as XML: both sides parsed, namespace declarations removed, as the names hold their
		// namespace and a writer may declare it with other prefixes, then compared with XNode.DeepEquals.
		private static void AssertXml(string expected, ColumnValue actual, string name)
		{
			if (expected == null)
			{
				Assert.AreEqual(new ColumnValue(null, ValueStatus.Null), actual, name);
				return;
			}

			Assert.AreEqual(ValueStatus.Ok, actual.Status, name);

			static XElement normalized(string xml)
			{
				var element = XElement.Parse(xml);
				element.DescendantsAndSelf().Attributes().Where(x => x.IsNamespaceDeclaration).Remove();
				return element;
			}

			Assert.IsTrue(XNode.DeepEquals(normalized(expected), normalized((string)actual.Value)), name + ": " + actual.Value);
		}

		// Where the value of the column in row n of dbo.XmlVariantTable starts in the file; it must be in the row.
		private static int XmlVariantTableValueOffset(byte[] file, int n, string columnName)
		{
			var source = new MemoryPageSource(file);
			var table = new DataFileReader(source).Tables.Single(x => x.Name == "XmlVariantTable");
			int index = -table.Columns.Single(x => x.Name == columnName).LeafOffset - 1;

			foreach (var page in new Pages(source).DataPages(table.Partitions[0].FirstIam, table.Partitions[0].InRowAllocationUnitID))
				foreach (var record in page.Records.OfType<RawCore.Records.RawPrimaryRecord>())
					if (BitConverter.ToInt32(record.FixedLengthData.ToArray(), 0) == n)
					{
						Assert.GreaterOrEqual(record.VariableLengthOffsetArray[index], 0, "in-row value");
						return page.PageID * 8192 + record.VariableLengthOffsetValues[index].Offset;
					}

			throw new InvalidOperationException("No row " + n);
		}

		private static IEnumerable<TestCaseData> VersionedTableCases()
		{
			return Versions.SelectMany(version => FixtureFormulas.VersionedTables(version).Select(table => new TestCaseData(version, table)));
		}

		[TestCaseSource(nameof(VersionedTableCases))]
		public void ReadTable_VersionedTables_EveryValueMatchesItsFormula(string version, string tableName)
		{
			using (var reader = DataFileReader.Open(FixturePath(version)))
			{
				var read = reader.ReadTable(tableName);
				var rows = read.Rows.ToList();

				CollectionAssert.AreEquivalent(Enumerable.Range(1, FixtureFormulas.VersionedRowCount), rows.Select(x => (int)x["id"].Value));

				foreach (var row in rows)
					foreach (var expected in FixtureFormulas.ExpectedVersionedTable((int)row["id"].Value))
						Assert.AreEqual(new ColumnValue(expected.Value, ValueStatus.Ok), row[expected.Key], "row " + row["id"].Value + ", " + expected.Key);

				Assert.AreEqual(0, read.Report.RowsFailed);
			}
		}

		[TestCaseSource(nameof(Versions))]
		public void ReadTable_SparseTable_EveryValueMatchesItsFormula(string version)
		{
			using (var reader = DataFileReader.Open(FixturePath(version)))
			{
				CollectionAssert.AreEqual(
					new[] { "id int", "c_dense int", "c_int int", "c_bigint bigint", "c_bit bit", "c_decimal decimal(18,4)", "c_datetime2 datetime2(7)",
						"c_varchar varchar(50)", "c_nvarchar nvarchar(50)", "c_varbinary varbinary(16)", "c_label varchar(20)", "c_note varchar(20)" },
					reader.Tables.Single(x => x.Name == "SparseTable").Columns.Select(x => x.ToString()));

				var read = reader.ReadTable("SparseTable");
				var rows = read.Rows.ToDictionary(x => (int)x["id"].Value);

				Assert.AreEqual(FixtureFormulas.SparseRowCount, rows.Count);

				for (int n = 1; n <= FixtureFormulas.SparseRowCount; n++)
					foreach (var expected in FixtureFormulas.ExpectedSparseTable(n))
						AssertValue(expected.Value, rows[n][expected.Key], "row " + n + ", " + expected.Key);

				Assert.AreEqual(0, read.Report.RowsFailed);
				Assert.AreEqual(Counts(ok: 40, nul: 160), read.Report.ValuesPerStatus["c_int"]);
				Assert.AreEqual(Counts(ok: 50, nul: 150), read.Report.ValuesPerStatus["c_bit"]);
			}
		}

		// The column set is not stored; the read API builds it from the sparse values.
		[TestCaseSource(nameof(Versions))]
		public void ReadTable_ColumnSetTable_EveryValueMatchesItsFormula(string version)
		{
			using (var reader = DataFileReader.Open(FixturePath(version)))
			{
				CollectionAssert.AreEqual(
					new[] { "id int", "c_int int", "c_varchar varchar(50)", "c_date date", "c_decimal decimal(9,2)", "c_set xml" },
					reader.Tables.Single(x => x.Name == "ColumnSetTable").Columns.Select(x => x.ToString()));

				var read = reader.ReadTable("ColumnSetTable");
				var rows = read.Rows.ToDictionary(x => (int)x["id"].Value);

				Assert.AreEqual(FixtureFormulas.ColumnSetRowCount, rows.Count);

				for (int n = 1; n <= FixtureFormulas.ColumnSetRowCount; n++)
					foreach (var expected in FixtureFormulas.ExpectedColumnSetTable(n))
						AssertValue(expected.Value, rows[n][expected.Key], "row " + n + ", " + expected.Key);

				Assert.AreEqual(0, read.Report.RowsFailed);
			}
		}

		private static readonly object[] AlterTableCases = FixtureFormulas.Versions
			.SelectMany(v => FixtureFormulas.AlterTables.Select(t => new object[] { v, t })).ToArray();

		// A rebuild after ALTER TABLE renumbers the columns' positions in the record but not their column ids.
		[TestCaseSource(nameof(AlterTableCases))]
		public void ReadTable_AlterTables_EveryValueMatchesItsFormulaWithoutTheDroppedColumn(string version, string tableName)
		{
			using (var reader = DataFileReader.Open(FixturePath(version)))
			{
				var table = reader.Tables.Single(x => x.Name == tableName);

				CollectionAssert.AreEqual(
					new[] { "id int", "c_int int", "c_varchar varchar(50)", "c_added bigint", "c_later varchar(30)" },
					table.Columns.Select(x => x.ToString()));
				Assert.AreEqual(tableName == "AlterHeapTable" ? Compression.Page : Compression.None, table.Partitions[0].Compression);

				var read = reader.ReadTable(tableName);
				var rows = read.Rows.ToList();

				CollectionAssert.AreEquivalent(Enumerable.Range(1, FixtureFormulas.AlterRowCount), rows.Select(x => (int)x["id"].Value));

				foreach (var row in rows)
				{
					int n = (int)row["id"].Value;

					foreach (var expected in FixtureFormulas.ExpectedAlterTable(n))
						AssertValue(expected.Value, row[expected.Key], "row " + n + ", " + expected.Key);
				}

				Assert.AreEqual(0, read.Report.RowsFailed);
			}
		}

		private static readonly object[] AddTableCases = FixtureFormulas.Versions
			.SelectMany(v => FixtureFormulas.AddTables.Select(t => new object[] { v, t })).ToArray();

		// The records of rows 1 to 100 lack the columns added after them: NULL for a nullable column, the default
		// from the catalog for c_default, added NOT NULL with a default.
		[TestCaseSource(nameof(AddTableCases))]
		public void ReadTable_AddTables_AColumnMissingFromARecordIsNullOrItsDefault(string version, string tableName)
		{
			using (var reader = DataFileReader.Open(FixturePath(version)))
			{
				CollectionAssert.AreEqual(
					new[] { "id int", "c_int int", "c_varchar varchar(50)", "c_added bigint", "c_later varchar(30)", "c_default int" },
					reader.Tables.Single(x => x.Name == tableName).Columns.Select(x => x.ToString()));

				var read = reader.ReadTable(tableName);
				var rows = read.Rows.ToList();

				CollectionAssert.AreEquivalent(Enumerable.Range(1, FixtureFormulas.AddRowCount), rows.Select(x => (int)x["id"].Value));

				foreach (var row in rows)
				{
					int n = (int)row["id"].Value;

					foreach (var expected in FixtureFormulas.ExpectedAddTable(n))
						AssertValue(expected.Value, row[expected.Key], "row " + n + ", " + expected.Key);
				}

				Assert.AreEqual(0, read.Report.RowsFailed);
			}
		}

		// The fixture is only a test of missing columns if the records of rows 1 to 100 lack c_default, which
		// SQL Server added as a metadata-only change with its default in the catalog.
		[TestCaseSource(nameof(AddTableCases))]
		public void AddTables_OldRecordsLackTheColumnAddedWithADefault(string version, string tableName)
		{
			var source = new MemoryPageSource(File.ReadAllBytes(FixturePath(version)));
			var table = new DataFileReader(source).Tables.Single(x => x.Name == tableName);
			var column = table.Columns.Single(x => x.Name == "c_default");

			int lacking = new Pages(source).DataPages(table.Partitions[0].FirstIam, table.Partitions[0].InRowAllocationUnitID)
				.SelectMany(page => page.Records.OfType<RawCore.Records.RawPrimaryRecord>())
				.Count(x => x.NullBitmapColumnCount < column.LeafNullBit);

			Assert.AreEqual(100, lacking);
			Assert.IsNotNull(column.Default);
		}

		private static readonly object[] PageTypesTableCases = FixtureFormulas.Versions
			.SelectMany(v => FixtureFormulas.PageTypesTables.Select(t => new object[] { v, t })).ToArray();

		// The fixture is only a test of compression info without an anchor record, whose header has no dictionary
		// offset, if a page has a dictionary and no anchor record: flags 0x04.
		[TestCaseSource(nameof(Versions))]
		public void PageDictionaryTable_HasAPageWithADictionaryAndNoAnchor(string version)
		{
			var source = new MemoryPageSource(File.ReadAllBytes(FixturePath(version)));
			var table = new DataFileReader(source).Tables.Single(x => x.Name == "PageDictionaryTable");

			var withInfo = new Pages(source).DataPages(table.Partitions[0].FirstIam, table.Partitions[0].InRowAllocationUnitID)
				.Select(x => (x.Bytes[2] & 0x80) != 0 ? x.Bytes[96] : -1)
				.ToList();

			Assert.Greater(withInfo.Count(x => x == 0x04), 0);
		}

		[TestCaseSource(nameof(Versions))]
		public void ReadTable_PageDictionaryTable_EveryValueMatchesItsFormula(string version)
		{
			using (var reader = DataFileReader.Open(FixturePath(version)))
			{
				var read = reader.ReadTable("PageDictionaryTable");
				var rows = read.Rows.ToList();

				Assert.AreEqual(0, read.Report.RowsFailed);

				var expected = Enumerable.Range(1, FixtureFormulas.PageDictionaryRowCount).Select(FixtureFormulas.ExpectedPageDictionaryTable).ToList();
				var actual = rows.Select(x => ((Guid)x["c_guid"].Value, (int)x["c_int"].Value)).ToList();

				CollectionAssert.AreEquivalent(expected, actual);
			}
		}

		// The fixture is only a test of compression info without a dictionary, whose header has no dictionary
		// offset, if a page has an anchor record and no dictionary: flags 0x02.
		[TestCaseSource(nameof(PageTypesTableCases))]
		public void PageTypesTables_HaveAPageWithAnAnchorAndNoDictionary(string version, string tableName)
		{
			var source = new MemoryPageSource(File.ReadAllBytes(FixturePath(version)));
			var table = new DataFileReader(source).Tables.Single(x => x.Name == tableName);

			var withInfo = new Pages(source).DataPages(table.Partitions[0].FirstIam, table.Partitions[0].InRowAllocationUnitID)
				.Select(x => (x.Bytes[2] & 0x80) != 0 ? x.Bytes[96] : -1)
				.ToList();

			Assert.Greater(withInfo.Count, 1);
			Assert.Greater(withInfo.Count(x => x == 0x02), 0);
		}

		// Values of types the engine does not decode compressed come back UnsupportedType; the rows keep their
		// other values.
		[TestCaseSource(nameof(PageTypesTableCases))]
		public void ReadTable_PageTypesTables_KeepTheRowsOfValuesOfUnsupportedTypes(string version, string tableName)
		{
			using (var reader = DataFileReader.Open(FixturePath(version)))
			{
				Assert.AreEqual(Compression.Page, reader.Tables.Single(x => x.Name == tableName).Partitions[0].Compression);

				var read = reader.ReadTable(tableName);
				var rows = read.Rows.ToList();

				Assert.AreEqual(0, read.Report.RowsFailed);
				CollectionAssert.AreEquivalent(Enumerable.Range(1, FixtureFormulas.PageTypesRowCount), rows.Select(x => (int)x["id"].Value));

				foreach (var row in rows)
				{
					int n = (int)row["id"].Value;

					for (int k = 1; k <= FixtureFormulas.PageTypesColumns.Length; k++)
					{
						var status = FixtureFormulas.PageTypesIsNull(n, k) ? ValueStatus.Null : ValueStatus.UnsupportedType;
						Assert.AreEqual(new ColumnValue(null, status), row[FixtureFormulas.PageTypesColumns[k - 1]], "row " + n + ", column " + k);
					}
				}
			}
		}

		[TestCaseSource(nameof(Versions))]
		public void ReadTable_EveryTableOfTheFixture_PassesItsChecksums(string version)
		{
			using (var reader = DataFileReader.Open(FixturePath(version)))
			{
				CollectionAssert.IsEmpty(reader.CatalogPagesFailed);

				foreach (var table in reader.Tables)
				{
					var read = reader.ReadTable(table.Name);
					var rows = read.Rows.ToList();

					Assert.AreEqual(0, read.Report.PagesFailed, table.Name);
					CollectionAssert.IsEmpty(read.Report.FailedPages, table.Name);
					Assert.AreEqual(read.Report.PagesRead, read.Report.PagesVerified + read.Report.PagesNotVerifiable, table.Name);
					Assert.IsFalse(rows.SelectMany(x => x.Values).Any(x => x.Status == ValueStatus.Suspect), table.Name);
				}
			}
		}

		// Flips the lowest bit of c_int in the record of row n of dbo.ClusteredTable; returns the record's page.
		private static PagePointer FlipClusteredTableBit(string path, int n)
		{
			var file = File.ReadAllBytes(path);
			var source = new MemoryPageSource(file);
			var table = new DataFileReader(source).Tables.Single(x => x.Name == "ClusteredTable");

			foreach (var page in new Pages(source).DataPages(table.Partitions[0].FirstIam, table.Partitions[0].InRowAllocationUnitID))
				foreach (short offset in page.SlotArray)
					if (BitConverter.ToInt32(page.Bytes, offset + 4) == n)
					{
						// id at record offset 4, c_int at 8.
						file[page.PageID * 8192 + offset + 8] ^= 1;
						File.WriteAllBytes(path, file);
						return page.Pointer;
					}

			throw new InvalidOperationException("No record of row " + n);
		}

		[TestCaseSource(nameof(Versions))]
		public void ReadTable_APageWithAFlippedBit_GivesItsValuesAsSuspectAndNamesThePage(string version)
		{
			WithFixtureCopy(version, path =>
			{
				const int flipped = 500;
				var damaged = FlipClusteredTableBit(path, flipped);

				using (var reader = DataFileReader.Open(path))
				{
					var page = new Pages(new MemoryPageSource(File.ReadAllBytes(path))).Get(damaged);
					var onPage = page.SlotArray.Select(offset => BitConverter.ToInt32(page.Bytes, offset + 4)).ToHashSet();

					var read = reader.ReadTable("ClusteredTable");
					var rows = read.Rows.ToList();

					Assert.AreEqual(FixtureFormulas.RowCount, rows.Count);
					Assert.AreEqual(0, read.Report.RowsFailed);
					Assert.AreEqual(1, read.Report.PagesFailed);
					CollectionAssert.AreEqual(new[] { damaged }, read.Report.FailedPages);
					Assert.AreEqual(read.Report.PagesRead - 1, read.Report.PagesVerified);

					foreach (var row in rows)
					{
						int n = (int)row["id"].Value;
						var expectedRow = FixtureFormulas.Expected(n);
						expectedRow["c_datetime2"] = FixtureFormulas.ExpectedDateTime2(n);
						if (n == flipped)
							expectedRow["c_int"] = (int)expectedRow["c_int"] ^ 1;

						foreach (var expected in expectedRow)
						{
							string name = "row " + n + ", " + expected.Key;

							if (onPage.Contains(n))
								Assert.AreEqual(new ColumnValue(expected.Value, ValueStatus.Suspect), row[expected.Key], name);
							else
								AssertValue(expected.Value, row[expected.Key], name);
						}
					}

					Assert.Greater(read.Report.ValuesPerStatus["c_nullable"][ValueStatus.Suspect], 0);
				}
			});
		}

		// The page's own header is damaged: the report names the page by the pointer it was read through.
		[TestCaseSource(nameof(Versions))]
		public void ReadTable_APageWithAFlippedBitInItsFileID_NamesThePageItWasReadAs(string version)
		{
			WithFixtureCopy(version, path =>
			{
				var file = File.ReadAllBytes(path);
				var source = new MemoryPageSource(file);
				var table = new DataFileReader(source).Tables.Single(x => x.Name == "ClusteredTable");
				var page = new Pages(source).DataPages(table.Partitions[0].FirstIam, table.Partitions[0].InRowAllocationUnitID).First();

				// m_fileId at header offset 36.
				file[page.PageID * 8192 + 36] ^= 0x04;
				File.WriteAllBytes(path, file);

				using (var reader = DataFileReader.Open(path))
				{
					var read = reader.ReadTable("ClusteredTable");
					read.Rows.ToList();

					CollectionAssert.AreEqual(new[] { new PagePointer(1, page.PageID) }, read.Report.FailedPages);
				}
			});
		}

		// Every slot of the page points past its end, and the page passes its checksum: it cannot be parsed.
		[TestCaseSource(nameof(Versions))]
		public void ReadTable_APageThatCannotBeParsed_GivesTheOtherRowsAndNamesThePage(string version)
		{
			WithFixtureCopy(version, path =>
			{
				var file = File.ReadAllBytes(path);
				var source = new MemoryPageSource(file);
				var table = new DataFileReader(source).Tables.Single(x => x.Name == "ClusteredTable");
				var page = new Pages(source).DataPages(table.Partitions[0].FirstIam, table.Partitions[0].InRowAllocationUnitID)
					.First(x => x.SlotArray.Any(offset => BitConverter.ToInt32(x.Bytes, offset + 4) == 500));
				var onPage = page.SlotArray.Select(offset => BitConverter.ToInt32(page.Bytes, offset + 4)).ToHashSet();

				for (int slot = 1; slot <= page.Header.SlotCnt; slot++)
					BitConverter.GetBytes((short)8192).CopyTo(file, page.PageID * 8192 + 8192 - slot * 2);
				File.WriteAllBytes(path, RestoreChecksums(file));

				using (var reader = DataFileReader.Open(path))
				{
					var read = reader.ReadTable("ClusteredTable");
					var rows = read.Rows.ToList();

					CollectionAssert.AreEqual(new[] { page.Pointer }, read.Report.UnreadablePages);
					CollectionAssert.IsEmpty(read.Report.FailedPages);
					Assert.AreEqual(onPage.Count, read.Report.RowsFailed);
					CollectionAssert.AreEquivalent(Enumerable.Range(1, FixtureFormulas.RowCount).Where(n => !onPage.Contains(n)),
						rows.Select(x => (int)x["id"].Value));

					foreach (var row in rows)
					{
						int n = (int)row["id"].Value;
						var expectedRow = FixtureFormulas.Expected(n);
						expectedRow["c_datetime2"] = FixtureFormulas.ExpectedDateTime2(n);
						foreach (var expected in expectedRow)
							AssertValue(expected.Value, row[expected.Key], "row " + n + ", " + expected.Key);
					}
				}
			});
		}

		// A column of dbo.HeapTable in sys.syscolpars gets a column id that no sys.sysrscols row has.
		[TestCaseSource(nameof(Versions))]
		public void Open_ATableWithADamagedCatalogEntry_IsListedAsUnreadableAndTheOthersAreRead(string version)
		{
			WithFixtureCopy(version, path =>
			{
				var file = File.ReadAllBytes(path);
				Dictionary<string, int> rowCounts;
				int objectID;

				using (var intact = new DataFileReader(new MemoryPageSource(file)))
				{
					rowCounts = intact.Tables.ToDictionary(x => x.Name, x => intact.ReadTable(x.Name).Rows.Count());
					objectID = intact.Tables.Single(x => x.Name == "HeapTable").ObjectID;
				}

				// The in-row allocation unit of sys.syscolpars (object id 41, index id 1). A row starts with its
				// status bytes and fixed-length size, then id (int), number (smallint) and colid (int).
				const long sysColParsAllocationUnitID = (1L << 48) | (41L << 16);
				int damaged = 0;

				for (int p = 0; p < file.Length / 8192; p++)
				{
					var page = new RawCore.RawPage(p, file.AsSpan(p * 8192, 8192).ToArray());
					if (page.Header.Type != PageType.Data || Pages.AllocationUnitID(page.Header) != sysColParsAllocationUnitID)
						continue;

					foreach (short offset in page.SlotArray)
					{
						int at = p * 8192 + offset;
						if (BitConverter.ToInt32(file, at + 4) == objectID && BitConverter.ToInt16(file, at + 8) == 0 && BitConverter.ToInt32(file, at + 10) == 2)
						{
							BitConverter.GetBytes(999).CopyTo(file, at + 10);
							damaged++;
						}
					}
				}

				Assert.AreEqual(1, damaged);
				File.WriteAllBytes(path, RestoreChecksums(file));

				using (var reader = DataFileReader.Open(path))
				{
					CollectionAssert.AreEqual(rowCounts.Keys, reader.Tables.Select(x => x.Name));

					foreach (var table in reader.Tables)
					{
						if (table.Name == "HeapTable")
						{
							Assert.IsFalse(table.IsReadable);
							StringAssert.Contains("column", table.Error);
							continue;
						}

						Assert.IsTrue(table.IsReadable, table.Name);
						Assert.IsNull(table.Error, table.Name);
						Assert.AreEqual(rowCounts[table.Name], reader.ReadTable(table.Name).Rows.Count(), table.Name);
					}

					var heap = reader.ReadTable("HeapTable");
					CollectionAssert.IsEmpty(heap.Rows.ToList());
					CollectionAssert.IsEmpty(reader.Tables.Single(x => x.Name == "HeapTable").Columns);
				}
			});
		}

		// The page's slot count runs the slot array past the page header.
		[TestCaseSource(nameof(Versions))]
		public void ReadTable_APageWithABrokenSlotCount_NamesThePageAndGoesOn(string version)
		{
			WithFixtureCopy(version, path =>
			{
				var file = File.ReadAllBytes(path);
				var source = new MemoryPageSource(file);
				var table = new DataFileReader(source).Tables.Single(x => x.Name == "ClusteredTable");
				var page = new Pages(source).DataPages(table.Partitions[0].FirstIam, table.Partitions[0].InRowAllocationUnitID).First();

				// m_slotCnt at header offset 22.
				BitConverter.GetBytes((short)0x7FFF).CopyTo(file, page.PageID * 8192 + 22);
				File.WriteAllBytes(path, RestoreChecksums(file));

				using (var reader = DataFileReader.Open(path))
				{
					var read = reader.ReadTable("ClusteredTable");
					var rows = read.Rows.ToList();

					CollectionAssert.AreEqual(new[] { page.Pointer }, read.Report.UnreadablePages);
					Assert.AreEqual(FixtureFormulas.RowCount - page.SlotArray.Count(), rows.Count);
				}
			});
		}

		[TestCaseSource(nameof(Versions))]
		public void ReadTable_APageWithoutTheChecksumFlag_CountsAsNotVerifiableAndKeepsItsValuesOk(string version)
		{
			WithFixtureCopy(version, path =>
			{
				var file = File.ReadAllBytes(path);
				var source = new MemoryPageSource(file);
				var table = new DataFileReader(source).Tables.Single(x => x.Name == "ClusteredTable");
				var page = new Pages(source).DataPages(table.Partitions[0].FirstIam, table.Partitions[0].InRowAllocationUnitID).First();

				// m_flagBits at header offset 4: 0x0200 marks a page with a checksum.
				Assert.AreNotEqual(0, file[page.PageID * 8192 + 5] & 0x02);
				file[page.PageID * 8192 + 5] &= unchecked((byte)~0x02);
				File.WriteAllBytes(path, file);

				using (var reader = DataFileReader.Open(path))
				{
					var read = reader.ReadTable("ClusteredTable");
					var rows = read.Rows.ToList();

					Assert.AreEqual(1, read.Report.PagesNotVerifiable);
					Assert.AreEqual(0, read.Report.PagesFailed);
					Assert.AreEqual(read.Report.PagesRead - 1, read.Report.PagesVerified);

					foreach (var row in rows)
					{
						int n = (int)row["id"].Value;
						foreach (var expected in FixtureFormulas.Expected(n))
							AssertValue(expected.Value, row[expected.Key], "row " + n + ", " + expected.Key);
					}
				}
			});
		}

		// A bit in the free space of the first page of sys.sysallocunits, which changes no record.
		[TestCaseSource(nameof(Versions))]
		public void Open_ListsACatalogPageThatFailsItsChecksum(string version)
		{
			WithFixtureCopy(version, path =>
			{
				var file = File.ReadAllBytes(path);
				var pages = new Pages(new MemoryPageSource(file));
				var boot = new RawCore.RawBootPage(pages.Get(new PagePointer(1, 9)));
				var catalogPage = new PagePointer(boot.FirstSysIndexesFileID, boot.FirstSysIndexesPageID);
				var header = pages.Get(catalogPage).Header;

				Assert.Less(header.FreeData, 8192 - 2 * header.SlotCnt, "the page has free space");
				file[catalogPage.PageID * 8192 + header.FreeData] ^= 0x10;
				File.WriteAllBytes(path, file);

				using (var reader = DataFileReader.Open(path))
				{
					CollectionAssert.Contains(reader.CatalogPagesFailed, catalogPage);
					Assert.AreEqual(FixtureFormulas.RowCount, reader.ReadTable("HeapTable").Rows.Count());
				}
			});
		}

		private static readonly object[] ComputedTableCases = FixtureFormulas.Versions
			.SelectMany(v => FixtureFormulas.ComputedTables.Select(t => new object[] { v, t })).ToArray();

		// A computed column that is not stored has no value in the record; a persisted one is stored like any other.
		[TestCaseSource(nameof(ComputedTableCases))]
		public void ReadTable_ComputedTables_GiveTheStoredValuesAndTheUnstoredColumnAsUnsupportedType(string version, string tableName)
		{
			using (var reader = DataFileReader.Open(FixturePath(version)))
			{
				CollectionAssert.AreEqual(
					new[] { "id int", "v int", "c_comp int", "c_pers int", "c_varchar varchar(20)" },
					reader.Tables.Single(x => x.Name == tableName).Columns.Select(x => x.ToString()));

				var read = reader.ReadTable(tableName);
				var rows = read.Rows.ToList();

				Assert.AreEqual(0, read.Report.RowsFailed);
				CollectionAssert.AreEquivalent(Enumerable.Range(1, FixtureFormulas.ComputedRowCount), rows.Select(x => (int)x["id"].Value));

				foreach (var row in rows)
				{
					int n = (int)row["id"].Value;

					foreach (var expected in FixtureFormulas.ExpectedComputedTable(n))
						AssertValue(expected.Value, row[expected.Key], "row " + n + ", " + expected.Key);

					Assert.AreEqual(new ColumnValue(null, ValueStatus.UnsupportedType), row["c_comp"], "row " + n + ", c_comp");
				}
			}
		}

		private static readonly object[] PartitionTableCases = FixtureFormulas.Versions
			.SelectMany(v => FixtureFormulas.PartitionTables.Select(t => new object[] { v, t })).ToArray();

		// The tables are partitioned into five partitions, the first of them empty; every partition has its
		// own rowset and IAM chain.
		[TestCaseSource(nameof(PartitionTableCases))]
		public void ReadTable_PartitionTables_EveryRowOnceWithItsFormula(string version, string tableName)
		{
			using (var reader = DataFileReader.Open(FixturePath(version)))
			{
				var read = reader.ReadTable(tableName);
				var rows = read.Rows.ToList();
				var ids = rows.Select(x => (int)x["id"].Value).ToList();

				CollectionAssert.AllItemsAreUnique(ids);
				CollectionAssert.AreEquivalent(Enumerable.Range(1, FixtureFormulas.PartitionRowCount), ids);

				foreach (var row in rows)
					foreach (var expected in FixtureFormulas.ExpectedPartitionTable((int)row["id"].Value))
						Assert.AreEqual(new ColumnValue(expected.Value, ValueStatus.Ok), row[expected.Key], "row " + row["id"].Value + ", " + expected.Key);

				Assert.AreEqual(0, read.Report.RowsFailed);
			}
		}

		[TestCaseSource(nameof(PartitionTableCases))]
		public void PartitionTables_HaveFivePartitionsOneOfThemEmpty(string version, string tableName)
		{
			using (var reader = DataFileReader.Open(FixturePath(version)))
			{
				var partitions = reader.Tables.Single(x => x.Name == tableName).Partitions;

				Assert.AreEqual(FixtureFormulas.PartitionCount, partitions.Count);
				Assert.AreEqual(1, partitions.Count(x => x.FirstIam.IsNull));
				Assert.AreEqual(FixtureFormulas.PartitionCount, partitions.Select(x => x.InRowAllocationUnitID).Distinct().Count());
			}
		}

		// The fixture is only a test of versioning tags if the records in the file carry them: status byte A,
		// bit 6. Every row was written with the setting on.
		[TestCaseSource(nameof(VersionedTableCases))]
		public void VersionedTables_EveryRecordCarriesAVersioningTag(string version, string tableName)
		{
			var file = File.ReadAllBytes(FixturePath(version));
			var source = new MemoryPageSource(file);
			var table = new DataFileReader(source).Tables.Single(x => x.Name == tableName);
			var statusBytes = new Pages(source).DataPages(table.Partitions[0].FirstIam, table.Partitions[0].InRowAllocationUnitID)
				.SelectMany(page => page.SlotArray.Select(offset => page.Bytes[offset]))
				.ToList();

			int tagged = statusBytes.Count(x => (x & 0x40) != 0);
			TestContext.Out.WriteLine(version + " " + tableName + ": " + tagged + " of " + statusBytes.Count + " records tagged");

			Assert.AreEqual(FixtureFormulas.VersionedRowCount, statusBytes.Count);
			Assert.AreEqual(FixtureFormulas.VersionedRowCount, tagged);
		}

		// A forwarded record is read through the forwarding stub that points to it; one that no stub points
		// to has lost its stub.
		[TestCaseSource(nameof(Versions))]
		public void ReadTable_CountsAForwardedRecordWithoutStubAsFailed(string version)
		{
			var file = File.ReadAllBytes(FixturePath(version));
			var source = new MemoryPageSource(file);
			var heap = new DataFileReader(source).Tables.Single(x => x.Name == "HeapTable");
			int pageStart = new Pages(source).DataPages(heap.Partitions[0].FirstIam, heap.Partitions[0].InRowAllocationUnitID).First().PageID * 8192;

			// Status byte A of the first record, bits 1-3: record type 1 is a forwarded record.
			int record = pageStart + BitConverter.ToInt16(file, pageStart + 8190);
			file[record] = (byte)((file[record] & ~0x0E) | (1 << 1));

			var read = new DataFileReader(new MemoryPageSource(file)).ReadTable("HeapTable");

			Assert.AreEqual(FixtureFormulas.RowCount - 1, read.Rows.Count());
			Assert.AreEqual(FixtureFormulas.RowCount - 1, read.Report.RowsRead);
			Assert.AreEqual(1, read.Report.RowsFailed);
		}

		[TestCaseSource(nameof(Versions))]
		public void ReadTable_ForwardedTable_ReturnsEveryRowOnceWithItsFormula(string version)
		{
			using (var reader = DataFileReader.Open(FixturePath(version)))
			{
				var read = reader.ReadTable("ForwardedTable");
				var rows = read.Rows.ToList();

				CollectionAssert.AreEquivalent(Enumerable.Range(1, FixtureFormulas.ForwardedRowCount), rows.Select(x => (int)x["id"].Value));

				foreach (var row in rows)
					foreach (var expected in FixtureFormulas.ExpectedForwardedTable((int)row["id"].Value))
						AssertValue(expected.Value, row[expected.Key], "row " + row["id"].Value + ", " + expected.Key);

				Assert.AreEqual(0, read.Report.RowsFailed);
			}
		}

		// The fixture is only a test of forwarded records if the file holds them: as many forwarding stubs and
		// forwarded records as SQL Server counted, and rows that were not forwarded.
		[TestCaseSource(nameof(Versions))]
		public void ForwardedTable_HoldsTheForwardedRecordsSqlServerCounted(string version)
		{
			var records = HeapRecords(File.ReadAllBytes(FixturePath(version)), "ForwardedTable");
			long expected = Metadata(version).GetProperty("forwardedRecords").GetInt64();

			TestContext.Out.WriteLine(version + ": " + expected + " forwarded records");
			Assert.Greater(expected, 0);
			Assert.AreEqual(expected, records.Count(x => x.Type == RecordType.ForwardingStub));
			Assert.AreEqual(expected, records.Count(x => x.Type == RecordType.Forwarded));
			Assert.AreEqual(FixtureFormulas.ForwardedRowCount - expected, records.Count(x => x.Type == RecordType.Primary));
		}

		[TestCaseSource(nameof(Versions))]
		public void ReadTable_GhostTable_ReturnsOnlyTheLiveRows(string version)
		{
			using (var reader = DataFileReader.Open(FixturePath(version)))
			{
				var read = reader.ReadTable("GhostTable");
				var rows = read.Rows.ToList();

				CollectionAssert.AreEqual(
					Enumerable.Range(1, FixtureFormulas.GhostRowCount).Where(n => !FixtureFormulas.IsGhost(n)),
					rows.Select(x => (int)x["id"].Value));

				foreach (var row in rows)
					foreach (var expected in FixtureFormulas.ExpectedGhostTable((int)row["id"].Value))
						AssertValue(expected.Value, row[expected.Key], "row " + row["id"].Value + ", " + expected.Key);

				Assert.AreEqual(0, read.Report.RowsFailed);
			}
		}

		// The ghost records must be in the committed file, not only in SQL Server before it went offline.
		[TestCaseSource(nameof(Versions))]
		public void GhostTable_HoldsTheGhostRecordsTheMetadataNames(string version)
		{
			var file = File.ReadAllBytes(FixturePath(version));
			var source = new MemoryPageSource(file);
			var table = new DataFileReader(source).Tables.Single(x => x.Name == "GhostTable");
			var types = new Pages(source).DataPages(table.Partitions[0].FirstIam, table.Partitions[0].InRowAllocationUnitID)
				.SelectMany(page => page.SlotArray.Select(offset => (RecordType)((page.Bytes[offset] & 0x0E) >> 1)))
				.ToList();

			Assert.AreEqual(Enumerable.Range(1, FixtureFormulas.GhostRowCount).Count(FixtureFormulas.IsGhost),
				Metadata(version).GetProperty("ghostRecords").GetInt64());
			Assert.AreEqual(Metadata(version).GetProperty("ghostRecords").GetInt64(), types.Count(x => x == RecordType.GhostData));
		}

		[TestCaseSource(nameof(Versions))]
		public void ReadTable_ForwardedTable_FailsTheRowOfAStubPointingToItself(string version)
		{
			WithFixtureCopy(version, path => PatchFirstForwardingStub(path, (file, stubs) => (stubs[0].PageID, stubs[0].Slot)));
		}

		[TestCaseSource(nameof(Versions))]
		public void ReadTable_ForwardedTable_FailsTheRowOfAStubPointingToAnotherStub(string version)
		{
			WithFixtureCopy(version, path => PatchFirstForwardingStub(path, (file, stubs) => (stubs[1].PageID, stubs[1].Slot)));
		}

		[TestCaseSource(nameof(Versions))]
		public void ReadTable_ForwardedTable_FailsTheRowOfAStubPointingToTheForwardedRecordOfAnotherStub(string version)
		{
			WithFixtureCopy(version, path => PatchFirstForwardingStub(path, (file, stubs) => (stubs[1].TargetPageID, stubs[1].TargetSlot)));
		}

		[TestCaseSource(nameof(Versions))]
		public void ReadTable_ForwardedTable_FailsTheRowOfAStubPointingPastTheEndOfTheFile(string version)
		{
			WithFixtureCopy(version, path => PatchFirstForwardingStub(path, (file, stubs) => ((int)(file.Length / 8192) + 10, 0)));
		}

		[TestCaseSource(nameof(Versions))]
		public void ReadTable_ForwardedTable_FailsTheRowOfAStubPointingIntoAnotherTable(string version)
		{
			WithFixtureCopy(version, path => PatchFirstForwardingStub(path, (file, stubs) => (HeapRecords(file, "HeapTable")[0].PageID, 0)));
		}

		// Points the first forwarding stub of dbo.ForwardedTable elsewhere. Its row is lost: the stub and the
		// forwarded record no stub points to count as failed, and every other row is read once with its formula.
		private static void PatchFirstForwardingStub(string path, Func<byte[], List<HeapRecord>, (int PageID, short Slot)> target)
		{
			var file = File.ReadAllBytes(path);
			var stubs = HeapRecords(file, "ForwardedTable").Where(x => x.Type == RecordType.ForwardingStub).ToList();
			int lost = int.Parse(System.Text.RegularExpressions.Regex.Match(
				(string)ReadRecord(file, stubs[0].TargetPageID, stubs[0].TargetSlot, "ForwardedTable")["c_varchar"].Value, @"\d+").Value);

			// The stub: status byte A, then page id (int), file id (short) and slot (short) of the forwarded record.
			var (newPage, newSlot) = target(file, stubs);
			BitConverter.GetBytes(newPage).CopyTo(file, stubs[0].FileOffset + 1);
			BitConverter.GetBytes(newSlot).CopyTo(file, stubs[0].FileOffset + 7);
			File.WriteAllBytes(path, RestoreChecksums(file));

			var read = new DataFileReader(new MemoryPageSource(file)).ReadTable("ForwardedTable");
			var rows = read.Rows.ToList();

			CollectionAssert.AreEquivalent(Enumerable.Range(1, FixtureFormulas.ForwardedRowCount).Where(n => n != lost), rows.Select(x => (int)x["id"].Value));

			foreach (var row in rows)
				foreach (var expected in FixtureFormulas.ExpectedForwardedTable((int)row["id"].Value))
					AssertValue(expected.Value, row[expected.Key], "row " + row["id"].Value + ", " + expected.Key);

			Assert.AreEqual(2, read.Report.RowsFailed);
		}

		// The values of the forwarded record in the given slot, decoded as a row of the table.
		private static Row ReadRecord(byte[] file, int pageID, short slot, string tableName)
		{
			var source = new MemoryPageSource(file);
			var table = new DataFileReader(source).Tables.Single(x => x.Name == tableName);
			var page = new Pages(source).Get(new PagePointer(1, pageID));
			short offset = page.SlotArray.ElementAt(slot);
			var record = new RawCore.Records.RawPrimaryRecord(new ArrayDelimiter<byte>(page.Bytes, offset, page.Bytes.Length - offset));

			return new Row(table.Columns, RecordDecoder.Decode(record, table.Columns, null, null, forwarded: true));
		}

		// A record of a heap; for a forwarding stub, Target is the slot it points to. FileOffset is where it starts in the file.
		private record HeapRecord(RecordType Type, int PageID, short Slot, int FileOffset, int TargetPageID, short TargetSlot);

		// The records of the table's data pages, in the order the table is read.
		private static List<HeapRecord> HeapRecords(byte[] file, string tableName)
		{
			var source = new MemoryPageSource(file);
			var table = new DataFileReader(source).Tables.Single(x => x.Name == tableName);
			var records = new List<HeapRecord>();

			foreach (var page in new Pages(source).DataPages(table.Partitions[0].FirstIam, table.Partitions[0].InRowAllocationUnitID))
			{
				short slot = 0;

				foreach (short offset in page.SlotArray)
				{
					var type = (RecordType)((page.Bytes[offset] & 0x0E) >> 1);
					records.Add(new HeapRecord(type, page.PageID, slot++, page.PageID * 8192 + offset,
						BitConverter.ToInt32(page.Bytes, offset + 1), BitConverter.ToInt16(page.Bytes, offset + 7)));
				}
			}

			return records;
		}

		[TestCaseSource(nameof(Versions))]
		public void Open_StopsAtACyclicPageChain(string version)
		{
			var file = File.ReadAllBytes(FixturePath(version));
			var boot = new RawCore.RawBootPage(new RawCore.RawPage(9, file.AsSpan(9 * 8192, 8192).ToArray()));

			// The first sys.sysallocunits page links to itself.
			LinkToItself(file, boot.FirstSysIndexesPageID);

			Assert.Throws<InvalidDataException>(() => new DataFileReader(new MemoryPageSource(file)));
		}

		[TestCaseSource(nameof(Versions))]
		public void ReadTable_StopsAtACyclicIamChain(string version)
		{
			var file = File.ReadAllBytes(FixturePath(version));
			var heap = new DataFileReader(new MemoryPageSource(file)).Tables.Single(x => x.Name == "HeapTable");

			// The table's IAM page links to itself.
			LinkToItself(file, heap.Partitions[0].FirstIam.PageID);

			var read = new DataFileReader(new MemoryPageSource(file)).ReadTable("HeapTable");

			Assert.Throws<InvalidDataException>(() => read.Rows.Count());
		}

		// Writes the page's own pointer into its header's m_nextPage (bytes 16-21).
		private static void LinkToItself(byte[] file, int pageID)
		{
			BitConverter.GetBytes(pageID).CopyTo(file, pageID * 8192 + 16);
			BitConverter.GetBytes((short)1).CopyTo(file, pageID * 8192 + 20);
		}

		private static Dictionary<ValueStatus, long> Counts(long ok = 0, long nul = 0, long unsupported = 0)
		{
			return new Dictionary<ValueStatus, long>
			{
				[ValueStatus.Ok] = ok,
				[ValueStatus.Null] = nul,
				[ValueStatus.Unreadable] = 0,
				[ValueStatus.UnsupportedType] = unsupported,
				[ValueStatus.LobMissing] = 0,
				[ValueStatus.Suspect] = 0
			};
		}

		// Gives every page with a checksum the checksum of its bytes, so that a test of a damaged value is not a
		// test of a damaged page as well.
		private static byte[] RestoreChecksums(byte[] file)
		{
			for (int page = 0; page < file.Length / 8192; page++)
			{
				var bytes = file.AsSpan(page * 8192, 8192).ToArray();

				if (PageChecksum.Verify(bytes) == PageVerification.Failed)
					BitConverter.GetBytes(PageChecksum.Compute(bytes)).CopyTo(file, page * 8192 + 60);
			}

			return file;
		}

		private class MemoryPageSource : IPageSource
		{
			private readonly byte[] file;

			public int PagesRead { get; private set; }

			public MemoryPageSource(byte[] file)
			{
				this.file = file;
			}

			public byte[] GetPage(short fileID, int pageID)
			{
				Assert.AreEqual(1, fileID);
				PagesRead++;

				// Far more than any fixture needs; a test that gets here loops.
				if (PagesRead > 20000)
					Assert.Fail("Read more than 20000 pages.");

				return file.AsSpan(pageID * 8192, 8192).ToArray();
			}
		}
	}
}

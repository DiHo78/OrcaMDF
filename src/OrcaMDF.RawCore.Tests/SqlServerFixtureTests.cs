using NUnit.Framework;
using OrcaMDF.Tests;
using OrcaMDF.Framework;
using OrcaMDF.RawCore.Types;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace OrcaMDF.RawCore.Tests
{
	/// <summary>
	/// Reads the fixtures written by fixtures/generate.sh and checks every value against the
	/// formulas in fixtures/README.md.
	/// </summary>
	public class SqlServerFixtureTests
	{
		private static readonly string[] Versions = FixtureFormulas.Versions;
		private static readonly string[] Tables = FixtureFormulas.Tables;

		private static readonly IRawType[] Schema = {
			RawType.Int("id"),
			RawType.Int("c_int"),
			RawType.BigInt("c_bigint"),
			RawType.Bit("c_bit"),
			RawType.Decimal("c_decimal", 18, 4),
			RawType.DateTime("c_datetime"),
			RawType.UniqueIdentifier("c_guid"),
			RawType.Int("c_nullable"),
			// datetime2(7) has no raw type yet; its 8 bytes are skipped.
			RawType.Binary("c_datetime2", 8),
			RawType.Varchar("c_varchar"),
			RawType.NVarchar("c_nvarchar")
		};

		private static string FixturePath(string version, string file)
		{
			return Path.Combine("fixtures", version, file);
		}

		private static JsonElement Metadata(string version)
		{
			return JsonDocument.Parse(File.ReadAllText(FixturePath(version, "metadata.json"))).RootElement;
		}

		[TestCaseSource(nameof(Versions))]
		public void BootPage_HoldsDatabaseVersionFromMetadata(string version)
		{
			var expected = Metadata(version).GetProperty("databaseVersion").GetInt16();

			using (var file = new RawDataFile(FixturePath(version, "OrcaFixture.mdf")))
			{
				var bootRecord = file.GetPage(9).Records.First().FixedLengthData.ToArray();

				Assert.AreEqual(expected, BitConverter.ToInt16(bootRecord, 0));
			}
		}

		[Test]
		public void Fixture_IsUnder20MB([ValueSource(nameof(Versions))] string version)
		{
			Assert.Less(new FileInfo(FixturePath(version, "OrcaFixture.mdf")).Length, 20L * 1024 * 1024);
		}

		[Test]
		public void Table_EveryRowMatchesItsFormula(
			[ValueSource(nameof(Versions))] string version,
			[ValueSource(nameof(Tables))] string table)
		{
			long allocationUnitId = Metadata(version).GetProperty("allocationUnits").EnumerateArray()
				.Single(x => x.GetProperty("table").GetString() == table && x.GetProperty("type").GetString() == "IN_ROW_DATA")
				.GetProperty("allocationUnitId").GetInt64();

			var rows = new Dictionary<int, Dictionary<string, object>>();

			using (var file = new RawDataFile(FixturePath(version, "OrcaFixture.mdf")))
			{
				var pages = file.Pages.Where(x => x.Header.Type == PageType.Data && AllocationUnitId(x.Header) == allocationUnitId);

				foreach (var parsed in RawColumnParser.Parse(pages, Schema))
				{
					var row = (Dictionary<string, object>)parsed;
					rows.Add((int)row["id"], row);
				}
			}

			Assert.AreEqual(FixtureFormulas.RowCount, rows.Count);

			for (int n = 1; n <= FixtureFormulas.RowCount; n++)
				foreach (var expected in FixtureFormulas.Expected(n))
					Assert.AreEqual(expected.Value, rows[n][expected.Key], "row " + n + ", " + expected.Key);
		}

		// Since SQL Server 2005 the page header holds the allocation unit id split into m_objId and m_indexId.
		private static long AllocationUnitId(RawPageHeader header)
		{
			return ((long)(ushort)header.IndexID << 48) | ((long)(uint)header.ObjectID << 16);
		}
	}
}

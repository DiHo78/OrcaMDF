using NUnit.Framework;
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
		private const int RowCount = 1000;

		private static readonly string[] Versions = { "2017", "2019", "2022", "2025" };
		private static readonly string[] Tables = { "HeapTable", "ClusteredTable" };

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

			Assert.AreEqual(RowCount, rows.Count);

			for (int n = 1; n <= RowCount; n++)
			{
				var row = rows[n];
				var message = "row " + n;

				Assert.AreEqual(ExpectedInt(n), row["c_int"], message);
				Assert.AreEqual(ExpectedBigInt(n), row["c_bigint"], message);
				Assert.AreEqual(n % 3 == 0, row["c_bit"], message);
				Assert.AreEqual(ExpectedDecimal(n), row["c_decimal"], message);
				Assert.AreEqual(ExpectedDateTime(n), row["c_datetime"], message);
				Assert.AreEqual(ExpectedGuid(n), row["c_guid"], message);
				Assert.AreEqual(n % 5 == 0 ? null : (object)(n * 3), row["c_nullable"], message);
				Assert.AreEqual(ExpectedVarchar(n), row["c_varchar"], message);
				Assert.AreEqual(ExpectedNVarchar(n), row["c_nvarchar"], message);
			}
		}

		// Since SQL Server 2005 the page header holds the allocation unit id split into m_objId and m_indexId.
		private static long AllocationUnitId(RawPageHeader header)
		{
			return ((long)(ushort)header.IndexID << 48) | ((long)(uint)header.ObjectID << 16);
		}

		private static int ExpectedInt(int n)
		{
			switch (n)
			{
				case 1: return int.MinValue;
				case 2: return int.MaxValue;
				default: return n * 2000003 - 1000000000;
			}
		}

		private static long ExpectedBigInt(int n)
		{
			switch (n)
			{
				case 1: return long.MinValue;
				case 2: return long.MaxValue;
				default: return n * 9000000000000007L - 4500000000000000000L;
			}
		}

		private static decimal ExpectedDecimal(int n)
		{
			switch (n)
			{
				case 1: return -99999999999999.9999m;
				case 2: return 99999999999999.9999m;
				default: return n * 1234.5678m - 500000m;
			}
		}

		// datetime stores days since 1900-01-01 and ticks of 1/300 s since midnight;
		// SQL Server shows the ticks rounded to milliseconds.
		private static DateTime ExpectedDateTime(int n)
		{
			int days, ticks;

			switch (n)
			{
				case 1: days = -53690; ticks = 0; break;
				case 2: days = 2958463; ticks = 25919999; break;
				default: days = n * 37 + 30000; ticks = (int)(n * 7777777L % 25920000); break;
			}

			long milliseconds = (ticks * 10L + 1) / 3;

			return new DateTime(1900, 1, 1).AddDays(days).AddMilliseconds(milliseconds);
		}

		private static Guid ExpectedGuid(int n)
		{
			switch (n)
			{
				case 1: return Guid.Empty;
				case 2: return new Guid(Enumerable.Repeat((byte)0xFF, 16).ToArray());
				default:
					var bytes = new[] { n, n * 31, n * 257, n * 65537 }
						.SelectMany(x => BitConverter.GetBytes(x).Reverse())
						.ToArray();

					return new Guid(bytes);
			}
		}

		private static string ExpectedVarchar(int n)
		{
			switch (n)
			{
				case 1: return "";
				case 2: return new string('z', 60);
				default: return "row " + n + new string('x', n % 40);
			}
		}

		private static string ExpectedNVarchar(int n)
		{
			switch (n)
			{
				case 1: return "";
				case 2: return new string('€', 60);
				default: return "äöü€ " + n + new string('ß', n % 40);
			}
		}
	}
}

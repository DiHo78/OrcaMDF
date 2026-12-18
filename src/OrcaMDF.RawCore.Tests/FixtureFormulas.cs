using System;
using System.Collections.Generic;
using System.Data.SqlTypes;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;

namespace OrcaMDF.Tests
{
	/// <summary>
	/// The values of the fixture tables, by the formulas in fixtures/README.md. Shared by the test projects.
	/// </summary>
	public static class FixtureFormulas
	{
		public const int RowCount = 1000;

		public static readonly string[] Versions = { "2017", "2019", "2022", "2025" };
		public static readonly string[] Tables = { "HeapTable", "ClusteredTable" };

		/// <summary>The ROW-compressed tables, with the columns of Tables and c_bit_1 to c_bit_24.</summary>
		public static readonly string[] RowTables = { "RowHeapTable", "RowClusteredTable" };

		public const int RowTableBitColumns = 24;

		/// <summary>The PAGE-compressed tables, with the columns of Tables and c_prefix, c_repeat, c_repeat_int and c_noise.</summary>
		public static readonly string[] PageTables = { "PageHeapTable", "PageClusteredTable" };

		/// <summary>
		/// The expected value of every column of row n but c_datetime2; null for NULL.
		/// </summary>
		public static Dictionary<string, object> Expected(int n)
		{
			return new Dictionary<string, object>
			{
				["id"] = n,
				["c_int"] = ExpectedInt(n),
				["c_bigint"] = ExpectedBigInt(n),
				["c_bit"] = n % 3 == 0,
				["c_decimal"] = ExpectedDecimal(n),
				["c_datetime"] = ExpectedDateTime(n),
				["c_guid"] = ExpectedGuid(n),
				["c_nullable"] = n % 5 == 0 ? null : n * 3,
				["c_varchar"] = ExpectedVarchar(n),
				["c_nvarchar"] = ExpectedNVarchar(n)
			};
		}

		/// <summary>
		/// c_datetime2 of the basic tables: 2000-01-01 + n × 17 days + n × 37 s + ((n × 1234567) mod 10^7) × 100 ns.
		/// </summary>
		public static DateTime ExpectedDateTime2(int n)
		{
			return new DateTime(2000, 1, 1).AddDays(n * 17).AddSeconds(n * 37).AddTicks(n * 1234567L % 10000000);
		}

		/// <summary>
		/// Every column of row n of dbo.RowHeapTable and dbo.RowClusteredTable; null for NULL.
		/// c_bit_k is NULL when (n + k) mod 7 = 0, else bit (k − 1) mod 10 of n.
		/// </summary>
		public static Dictionary<string, object> ExpectedRowTable(int n)
		{
			var expected = Expected(n);
			expected["c_datetime2"] = ExpectedDateTime2(n);

			for (int k = 1; k <= RowTableBitColumns; k++)
				expected["c_bit_" + k] = (n + k) % 7 == 0 ? null : ((n >> (k - 1) % 10) & 1) == 1;

			return expected;
		}

		/// <summary>
		/// Every column of row n of dbo.PageHeapTable and dbo.PageClusteredTable; null for NULL.
		/// </summary>
		public static Dictionary<string, object> ExpectedPageTable(int n)
		{
			var expected = Expected(n);
			expected["c_datetime2"] = ExpectedDateTime2(n);
			expected["c_prefix"] = n <= 500 ? "orcamdf-common-prefix-" + new string('p', 30) + "-" + n : null;
			expected["c_repeat"] = n <= 500 ? "repeat-" + (char)('A' + n % 4) + new string('r', 20) : null;
			expected["c_repeat_int"] = n <= 500 ? n % 3 * 1000000 : null;
			expected["c_noise"] = n > 500 ? Sha512Hex(n.ToString()) + Sha512Hex((-n).ToString()) : null;

			return expected;
		}

		// The SHA-512 hash of the ASCII text, as 128 upper-case hex digits.
		private static string Sha512Hex(string text)
		{
			return Convert.ToHexString(System.Security.Cryptography.SHA512.HashData(System.Text.Encoding.ASCII.GetBytes(text)));
		}

		/// <summary>
		/// Every column of row n of dbo.DateTimeTable.
		/// </summary>
		public static Dictionary<string, object> ExpectedDateTimeTable(int n)
		{
			int days = n == 1 ? 0 : n == 2 ? 3652058 : n * 2909 + 693595;
			int seconds = n == 1 ? 0 : n == 2 ? 86399 : n * 7919 % 86400;
			int offsetMinutes = n == 1 ? -840 : n == 2 ? 840 : n * 37 % 1681 - 840;

			var expected = new Dictionary<string, object>
			{
				["id"] = n,
				["c_date"] = DateTime.MinValue.AddDays(days)
			};

			for (int p = 0; p <= 7; p++)
			{
				long unit = (long)Math.Pow(10, p);
				long fraction = n == 1 ? 0 : n == 2 ? unit - 1 : n * 1234567L % unit;
				var time = TimeSpan.FromSeconds(seconds) + TimeSpan.FromTicks(fraction * (10000000 / unit));
				var local = DateTime.MinValue.AddDays(days) + time;

				expected["c_time_" + p] = time;
				expected["c_datetime2_" + p] = local;
				expected["c_datetimeoffset_" + p] = new DateTimeOffset(local, TimeSpan.FromMinutes(offsetMinutes));
			}

			return expected;
		}

		public const int LobRowCount = 100;

		/// <summary>
		/// The length in bytes of the values of row n of dbo.LobTable, but c_nvarcharmax of row 1; null for NULL.
		/// </summary>
		private static int? LobLength(int n)
		{
			if (n == 1)
				return 100000;

			switch (n % 5)
			{
				case 0: return null;
				case 1: return 0;
				case 2: return 2 * (n % 30) + 2;
				case 3: return 8000;
				default: return 8002 + 2 * (n * 53 % 4000);
			}
		}

		/// <summary>
		/// Every column of row n of dbo.LobTable; null for NULL. dbo.LobTextPointerTable holds the text,
		/// ntext and image columns of the same rows.
		/// </summary>
		public static Dictionary<string, object> ExpectedLobTable(int n)
		{
			int? length = LobLength(n);
			string chars = length == null ? null : LobChars(n, length.Value);
			string nchars = length == null ? null : LobNChars(n, length.Value / 2);
			byte[] bytes = length == null ? null : LobBytes(n, length.Value);

			return new Dictionary<string, object>
			{
				["id"] = n,
				["c_varcharmax"] = chars,
				["c_nvarcharmax"] = n == 1 ? LobNChars(n, 550000) : nchars,
				["c_varbinarymax"] = bytes,
				["c_text"] = chars,
				["c_ntext"] = nchars,
				["c_image"] = bytes
			};
		}

		public const int OverflowRowCount = 100;

		/// <summary>
		/// The length in bytes of column k (1 to 4, in column order) of row n of dbo.OverflowTable.
		/// </summary>
		private static int OverflowLength(int n, int k)
		{
			if (n == 1)
				return 8000;

			if (n == 2)
				return 0;

			return n % 2 == 0 ? (n * 7 + k * 131) % 1900 : 3000 + n * 389 * k % 5001;
		}

		/// <summary>
		/// Every column of row n of dbo.OverflowTable.
		/// </summary>
		public static Dictionary<string, object> ExpectedOverflowTable(int n)
		{
			return new Dictionary<string, object>
			{
				["id"] = n,
				["c_varchar_1"] = LobChars(n + 1, OverflowLength(n, 1)),
				["c_varchar_2"] = LobChars(n + 2, OverflowLength(n, 2)),
				["c_varbinary_1"] = LobBytes(n * 3, OverflowLength(n, 3)),
				["c_varbinary_2"] = LobBytes(n * 4, OverflowLength(n, 4))
			};
		}

		public const int ForwardedRowCount = 500;

		/// <summary>
		/// Every column of row n of dbo.ForwardedTable, after the update.
		/// </summary>
		public static Dictionary<string, object> ExpectedForwardedTable(int n)
		{
			return new Dictionary<string, object>
			{
				["id"] = n,
				["c_int"] = n * 7,
				["c_varchar"] = n % 5 == 0 ? "long " + n + " " + new string('f', 500 + n % 100) : "short " + n,
				["c_tail"] = n % 3 == 0 ? null : n % 2 == 0 ? "" : "tail " + n
			};
		}

		public const int GhostRowCount = 1000;

		/// <summary>Row n of dbo.GhostTable was deleted.</summary>
		public static bool IsGhost(int n)
		{
			return n % 4 == 0;
		}

		/// <summary>
		/// Every column of row n of dbo.GhostTable.
		/// </summary>
		public static Dictionary<string, object> ExpectedGhostTable(int n)
		{
			return new Dictionary<string, object>
			{
				["id"] = n,
				["c_int"] = n * 11,
				["c_varchar"] = "ghost " + n
			};
		}

		public const int VersionedRowCount = 500;

		/// <summary>
		/// The tables whose records carry a versioning tag in the fixture of the given version: dbo.AdrTable
		/// exists from SQL Server 2019 on, which brought accelerated database recovery.
		/// </summary>
		public static string[] VersionedTables(string version)
		{
			return version == "2017" ? new[] { "RcsiTable" } : new[] { "AdrTable", "RcsiTable" };
		}

		/// <summary>
		/// Every column of row n of dbo.RcsiTable and dbo.AdrTable, after the update.
		/// </summary>
		public static Dictionary<string, object> ExpectedVersionedTable(int n)
		{
			return new Dictionary<string, object>
			{
				["id"] = n,
				["c_int"] = n % 2 == 0 ? n * 17 : n * 13,
				["c_varchar"] = (n % 2 == 0 ? "updated " : "before ") + n
			};
		}

		/// <summary>dbo.PartitionHeapTable and dbo.PartitionClusteredTable, partitioned by id.</summary>
		public static readonly string[] PartitionTables = { "PartitionHeapTable", "PartitionClusteredTable" };

		public const int PartitionRowCount = 400;

		/// <summary>The partitions of the partitioned tables: the first, id &lt; 0, is empty.</summary>
		public const int PartitionCount = 5;

		/// <summary>
		/// Every column of row n of dbo.PartitionHeapTable and dbo.PartitionClusteredTable.
		/// </summary>
		public static Dictionary<string, object> ExpectedPartitionTable(int n)
		{
			return new Dictionary<string, object>
			{
				["id"] = n,
				["c_int"] = n * 19,
				["c_varchar"] = "partition " + n
			};
		}

		public const int TypesRowCount = 200;

		/// <summary>
		/// Every column of row n of dbo.TypesTable; null for NULL. char and nchar values include their padding.
		/// </summary>
		public static Dictionary<string, object> ExpectedTypesTable(int n)
		{
			var expected = new Dictionary<string, object> { ["id"] = n };
			bool isNull = n % 10 == 0;
			int sign = 1 - 2 * (n % 2);
			string maxNumeric38 = new string('9', 38);

			expected["c_char"] = (n switch { 1 => "", 2 => new string('~', 10), _ => "c" + n }).PadRight(10);
			expected["c_nchar"] = (n switch { 1 => "", 2 => new string('€', 10), _ => "ä" + n }).PadRight(10);
			expected["c_binary"] = n switch { 1 => new byte[8], 2 => Enumerable.Repeat((byte)0xFF, 8).ToArray(), _ => BigEndian(n * 2654435761L) };
			expected["c_varbinary"] = n switch { 1 => new byte[0], 2 => Enumerable.Repeat((byte)0xFF, 20).ToArray(), _ => BigEndian(n * 1000003) };
			expected["c_tinyint"] = n switch { 1 => (byte)0, 2 => (byte)255, _ => (byte)n };
			expected["c_smallint"] = n switch { 1 => short.MinValue, 2 => short.MaxValue, _ => (short)(n * 157 - 16000) };
			expected["c_money"] = n switch { 1 => -922337203685477.5808m, 2 => 922337203685477.5807m, _ => n * 12345.6789m - 1000000 };
			expected["c_smallmoney"] = n switch { 1 => -214748.3648m, 2 => 214748.3647m, _ => n * 123.4567m - 10000 };
			expected["c_float"] = n switch { 1 => -double.MaxValue, 2 => double.MaxValue, _ => sign * (double)n / 7 * Math.Pow(2, n % 40 - 20) };
			expected["c_real"] = n switch { 1 => -float.MaxValue, 2 => float.MaxValue, _ => (float)(sign * (double)n / 7) };
			expected["c_numeric_5_2"] = n switch { 1 => -999.99m, 2 => 999.99m, _ => (n * 37 - 99999) / 100m };
			expected["c_numeric_15_5"] = n switch { 1 => -9999999999.99999m, 2 => 9999999999.99999m, _ => n * 123456.78901m - 5000000 };
			expected["c_numeric_28_10"] = n switch
			{
				1 => -999999999999999999.9999999999m,
				2 => 999999999999999999.9999999999m,
				_ => n * 1234567890123.4567890123m
			};
			// numeric(38,0) values exceed System.Decimal; the read API gives them as SqlDecimal.
			expected["c_numeric_38_0"] = SqlDecimal.Parse(n switch { 1 => "-" + maxNumeric38, 2 => maxNumeric38, _ => (n * BigInteger.Pow(10, 30) + n).ToString() });
			expected["c_smalldatetime"] = n switch
			{
				1 => new DateTime(1900, 1, 1),
				2 => new DateTime(2079, 6, 6, 23, 59, 0),
				_ => new DateTime(1900, 1, 1).AddDays(n * 211).AddMinutes(n * 997 % 1440)
			};

			if (isNull)
				foreach (var column in expected.Keys.Where(x => x != "id").ToList())
					expected[column] = null;

			return expected;
		}

		public const int XmlVariantRowCount = 100;

		/// <summary>
		/// The XML text of c_xml in row n of dbo.XmlVariantTable; null for NULL.
		/// </summary>
		public static string ExpectedXml(int n)
		{
			if (n % 10 == 0)
				return null;

			if (n % 25 == 1)
				return "<big n=\"" + n + "\">" + string.Concat(Enumerable.Range(1, 400).Select(i => "<item i=\"" + i + "\">Æ text " + i + "</item>")) + "</big>";

			if (n % 3 == 0)
				return "<p:row xmlns:p=\"urn:orcamdf:" + n % 4 + "\" xmlns=\"urn:default\" n=\"" + n + "\"><p:name>ß " + n + "</p:name><value>" + n + "</value></p:row>";

			return "<row n=\"" + n + "\"><name>äöü€ " + n + "</name><value>" + n * 7 + "</value></row>";
		}

		/// <summary>
		/// The base type and value of c_variant in row n of dbo.XmlVariantTable; null for NULL.
		/// </summary>
		public static (string BaseType, object Value)? ExpectedVariant(int n)
		{
			return (n % 8) switch
			{
				1 => ("int", n * 1000003 - 50000000),
				2 => ("bigint", n * 9000000000000007L - 450000000000000000L),
				3 => ("decimal(18,4)", n * 1234.5678m - 50000),
				4 => ("datetime", new DateTime(2000, 1, 1).AddDays(n * 37).AddSeconds(n * 7919)),
				5 => ("nvarchar(50)", "äöü€ variant " + n),
				6 => ("varbinary(16)", BigEndian(n * 1000003).Concat(new byte[] { 0xC0, 0xFF, 0xEE }).ToArray()),
				7 => ("varchar(50)", "variant " + n),
				_ => null
			};
		}

		public const int SparseRowCount = 200;

		/// <summary>
		/// Every column of row n of dbo.SparseTable; null for NULL.
		/// </summary>
		public static Dictionary<string, object> ExpectedSparseTable(int n)
		{
			return new Dictionary<string, object>
			{
				["id"] = n,
				["c_dense"] = n * 11,
				["c_int"] = n % 5 == 0 ? n * 1000003 - 50000000 : null,
				["c_bigint"] = n % 7 == 0 ? n * 9000000000000007L - 450000000000000000L : null,
				["c_bit"] = n % 4 == 0 ? n % 8 == 0 : null,
				["c_decimal"] = n % 6 == 0 ? n * 1234.5678m - 50000 : null,
				["c_datetime2"] = n % 9 == 0 ? ExpectedDateTime2(n) : null,
				["c_varchar"] = n == 3 ? "" : n % 3 == 0 ? "sparse " + n : null,
				["c_nvarchar"] = n % 8 == 0 ? "äöü€ " + n : null,
				["c_varbinary"] = n % 10 == 0 ? BigEndian(n * 1000003) : null,
				["c_label"] = "dense " + n,
				["c_note"] = n % 2 == 0 ? "note " + n : null
			};
		}

		public const int ColumnSetRowCount = 100;

		/// <summary>
		/// Every column of row n of dbo.ColumnSetTable; null for NULL. c_set is the XML text SELECT gives: an
		/// element per non-NULL sparse column, in column order, NULL if there is none.
		/// </summary>
		public static Dictionary<string, object> ExpectedColumnSetTable(int n)
		{
			var expected = new Dictionary<string, object>
			{
				["id"] = n,
				["c_int"] = n % 3 == 0 ? n * 7 - 300 : null,
				["c_varchar"] = n % 4 == 0 ? "set <" + n + "> & more" : null,
				["c_date"] = n % 5 == 0 ? new DateTime(2000, 1, 1).AddDays(n * 37) : null,
				["c_decimal"] = n % 6 == 0 ? new decimal(n * 1250, 0, 0, false, 2) : null
			};

			var set = new StringBuilder();

			if (expected["c_int"] is int i)
				set.Append("<c_int>" + i + "</c_int>");
			if (expected["c_varchar"] is string s)
				set.Append("<c_varchar>" + s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;") + "</c_varchar>");
			if (expected["c_date"] is DateTime d)
				set.Append("<c_date>" + d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "</c_date>");
			if (expected["c_decimal"] is decimal m)
				set.Append("<c_decimal>" + m.ToString(CultureInfo.InvariantCulture) + "</c_decimal>");

			expected["c_set"] = set.Length == 0 ? null : set.ToString();

			return expected;
		}

		/// <summary>The tables changed by ALTER TABLE and rebuilt: the clustered table plainly, the heap with PAGE compression.</summary>
		public static readonly string[] AlterTables = { "AlterClusteredTable", "AlterHeapTable" };

		public const int AlterRowCount = 100;

		/// <summary>
		/// Every column of row n of dbo.AlterClusteredTable and dbo.AlterHeapTable; null for NULL.
		/// </summary>
		public static Dictionary<string, object> ExpectedAlterTable(int n)
		{
			return new Dictionary<string, object>
			{
				["id"] = n,
				["c_int"] = n * 23,
				["c_varchar"] = "alter " + n,
				["c_added"] = n % 2 == 0 ? n * 3000000019L : null,
				["c_later"] = n % 5 == 0 ? "later " + n : null
			};
		}

		/// <summary>The tables changed by ALTER TABLE ADD and not rebuilt, so that old records lack the added columns.</summary>
		public static readonly string[] AddTables = { "AddClusteredTable", "AddHeapTable" };

		public const int AddRowCount = 120;

		/// <summary>
		/// Every column of row n of dbo.AddClusteredTable and dbo.AddHeapTable; null for NULL. Rows 1 to 100 were
		/// written before the columns were added, rows 101 to 120 after.
		/// </summary>
		public static Dictionary<string, object> ExpectedAddTable(int n)
		{
			bool before = n <= 100;

			return new Dictionary<string, object>
			{
				["id"] = n,
				["c_int"] = n * 29,
				["c_varchar"] = "add " + n,
				["c_added"] = !before || n % 2 == 0 ? n * 3000000019L : null,
				["c_later"] = before ? null : "later " + n,
				["c_default"] = before ? 4242 : n * 7
			};
		}

		/// <summary>The PAGE-compressed tables with columns of types the engine does not decode compressed.</summary>
		public static readonly string[] PageTypesTables = { "PageTypesClusteredTable", "PageTypesHeapTable" };

		public const int PageTypesRowCount = 600;

		/// <summary>The columns of dbo.PageTypesClusteredTable and dbo.PageTypesHeapTable but id, column k at index k − 1.</summary>
		public static readonly string[] PageTypesColumns =
		{
			"c_char", "c_nchar", "c_binary", "c_tinyint", "c_smallint", "c_money", "c_smallmoney", "c_float", "c_real", "c_smalldatetime"
		};

		/// <summary>Whether column k (1 to 10) of row n of the PageTypes tables is NULL.</summary>
		public static bool PageTypesIsNull(int n, int k)
		{
			return (n + k) % 9 == 0;
		}

		public const int PageDictionaryRowCount = 1000;

		/// <summary>
		/// Row n of dbo.PageDictionaryTable: c_guid is the MD5 hash of the ASCII text of n, its 16 bytes in storage
		/// order; c_int is (n mod 20) × 1000003.
		/// </summary>
		public static (Guid Guid, int Int) ExpectedPageDictionaryTable(int n)
		{
			return (new Guid(MD5.HashData(Encoding.ASCII.GetBytes(n.ToString(CultureInfo.InvariantCulture)))), n % 20 * 1000003);
		}

		/// <summary>The tables with a computed column that is not stored, c_comp, and one that is, c_pers.</summary>
		public static readonly string[] ComputedTables = { "ComputedClusteredTable", "ComputedHeapTable" };

		public const int ComputedRowCount = 100;

		/// <summary>
		/// The stored columns of row n of dbo.ComputedClusteredTable and dbo.ComputedHeapTable; c_comp is not stored.
		/// </summary>
		public static Dictionary<string, object> ExpectedComputedTable(int n)
		{
			return new Dictionary<string, object>
			{
				["id"] = n,
				["v"] = n * 31,
				["c_pers"] = n * 31 + 1,
				["c_varchar"] = "computed " + n
			};
		}

		/// <summary>The rows of dbo.SetTable of OrcaSets in backup set 1 and in backup set 2 of OrcaSets.bak.</summary>
		public static readonly int[] SetTableRowCounts = { 100, 150 };

		/// <summary>
		/// Every column of row n of dbo.SetTable of OrcaSets; null for NULL.
		/// </summary>
		public static Dictionary<string, object> ExpectedSetTable(int n)
		{
			return new Dictionary<string, object>
			{
				["id"] = n,
				["c_int"] = n * 7 - 500,
				["c_nullable"] = n % 4 == 0 ? null : n * 2,
				["c_varchar"] = "set row " + n + new string('s', n % 20)
			};
		}

		/// <summary>The tables of the multi-file fixture database OrcaMultiFile and their row counts.</summary>
		public static readonly Dictionary<string, int> MultiFileTables = new()
		{
			["PrimaryTable"] = 100,
			["SecondTable"] = 300,
			["SpreadTable"] = 2000
		};

		/// <summary>
		/// Every column of row n of the given table of OrcaMultiFile.
		/// </summary>
		public static Dictionary<string, object> ExpectedMultiFile(string table, int n)
		{
			return table switch
			{
				"PrimaryTable" => new Dictionary<string, object> { ["id"] = n, ["c_varchar"] = "primary " + n },
				"SecondTable" => new Dictionary<string, object> { ["id"] = n, ["c_int"] = n * 3, ["c_varchar"] = "second " + n },
				"SpreadTable" => new Dictionary<string, object> { ["id"] = n, ["c_int"] = n * 5, ["c_varchar"] = "spread " + n + " " + new string('s', 150) },
				_ => throw new ArgumentException("No table " + table)
			};
		}

		private static byte[] BigEndian(long value)
		{
			return BitConverter.GetBytes(value).Reverse().ToArray();
		}

		private static byte[] BigEndian(int value)
		{
			return BitConverter.GetBytes(value).Reverse().ToArray();
		}

		// "ABC...Z" repeated, from letter n mod 26.
		private static string LobChars(int n, int length)
		{
			return new string(Enumerable.Range(0, length).Select(i => (char)('A' + (n % 26 + i) % 26)).ToArray());
		}

		// "äöü€ßÆØÅabcdefg" repeated, from character n mod 15.
		private static string LobNChars(int n, int length)
		{
			const string pattern = "äöü€ßÆØÅabcdefg";
			return new string(Enumerable.Range(0, length).Select(i => pattern[(n % 15 + i) % 15]).ToArray());
		}

		// The bytes 0 to 255 repeated, from byte n mod 256.
		private static byte[] LobBytes(int n, int length)
		{
			return Enumerable.Range(0, length).Select(i => (byte)(n % 256 + i)).ToArray();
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

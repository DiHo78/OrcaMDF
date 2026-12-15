using System;
using System.Collections.Generic;
using System.Linq;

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

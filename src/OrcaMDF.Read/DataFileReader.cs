using OrcaMDF.Framework;
using OrcaMDF.RawCore.Records;
using System;
using System.Collections.Generic;
using System.Linq;

namespace OrcaMDF.Read
{
	/// <summary>
	/// Reads the tables of a database from its data files, without SQL Server. The files are never written.
	/// </summary>
	public class DataFileReader : IDisposable
	{
		private readonly Pages pages;
		private readonly IDisposable owned;

		public IReadOnlyList<TableInfo> Tables { get; }

		/// <summary>
		/// Opens the data files of one database read-only, shared for reading.
		/// </summary>
		public static DataFileReader Open(params string[] paths)
		{
			var source = new DataFilePageSource(paths);

			try
			{
				return new DataFileReader(source, source);
			}
			catch
			{
				source.Dispose();
				throw;
			}
		}

		public DataFileReader(IPageSource source)
			: this(source, null)
		{ }

		private DataFileReader(IPageSource source, IDisposable owned)
		{
			this.owned = owned;
			pages = new Pages(source);
			Tables = Catalog.ReadTables(pages);
		}

		public TableRead ReadTable(string name)
		{
			var table = Tables.SingleOrDefault(x => x.Name == name);
			if (table == null)
				throw new ArgumentException("No user table " + name);

			return new TableRead(table, pages);
		}

		public void Dispose()
		{
			owned?.Dispose();
		}
	}

	/// <summary>
	/// The rows of one table and the report on them. The rows are read as they are enumerated, once;
	/// the report is complete when the enumeration has ended.
	/// </summary>
	public class TableRead
	{
		private readonly TableInfo table;
		private readonly Pages pages;
		private bool started;

		public TableReport Report { get; }

		internal TableRead(TableInfo table, Pages pages)
		{
			this.table = table;
			this.pages = pages;
			Report = new TableReport(table.Columns.Select(x => x.Name));
		}

		public IEnumerable<Row> Rows
		{
			get
			{
				if (started)
					throw new InvalidOperationException("The rows of a TableRead can be enumerated once.");

				started = true;
				return ReadRows();
			}
		}

		private IEnumerable<Row> ReadRows()
		{
			var lobs = new LobReader(pages, table.LobAllocationUnitID);
			var rowOverflow = new LobReader(pages, table.RowOverflowAllocationUnitID);

			foreach (var page in pages.DataPages(table.FirstIam, table.InRowAllocationUnitID))
			{
				Report.PagesRead++;

				var records = table.Compression switch
				{
					Compression.Row => DecodeCompressed(page, null),
					Compression.Page => DecodePageCompressed(page),
					_ => Decode(page, lobs, rowOverflow)
				};

				// A record that cannot be read is null.
				foreach (var values in records)
				{
					if (values == null)
					{
						Report.RowsFailed++;
						continue;
					}

					Report.RowsRead++;
					for (int i = 0; i < values.Length; i++)
						Report.Count(table.Columns[i].Name, values[i].Status);

					yield return new Row(table.Columns, values);
				}
			}
		}

		private IEnumerable<ColumnValue[]> Decode(DataPage page, LobReader lobs, LobReader rowOverflow)
		{
			foreach (var record in page.Records)
			{
				// Ghost records are deleted rows. A forwarding stub points to a forwarded record,
				// which holds the row but is not read yet.
				if (record.Type == RecordType.Forwarded)
					yield return null;

				if (record is not RawPrimaryRecord primary)
					continue;

				yield return TryDecode(() => RecordDecoder.Decode(primary, table, lobs, rowOverflow));
			}
		}

		// Compression info that cannot be read fails every record of its page.
		private IEnumerable<ColumnValue[]> DecodePageCompressed(DataPage page)
		{
			CompressionInfo info;

			try
			{
				info = CompressionInfo.Parse(page.Bytes);
			}
			catch (Exception)
			{
				return page.SlotArray.Select(x => (ColumnValue[])null);
			}

			return DecodeCompressed(page, info);
		}

		// Only primary records are verified in the CD format; any other record, e.g. a ghost or forwarded
		// record, counts as failed.
		private IEnumerable<ColumnValue[]> DecodeCompressed(DataPage page, CompressionInfo info)
		{
			foreach (short offset in page.SlotArray)
				yield return TryDecode(() => RecordDecoder.Decode(CompressedRecord.Parse(page.Bytes, offset), table, info));
		}

		private static ColumnValue[] TryDecode(Func<ColumnValue[]> decode)
		{
			try
			{
				return decode();
			}
			catch (Exception)
			{
				return null;
			}
		}
	}

	public class TableReport
	{
		public const string LogNotApplied =
			"The transaction log was not applied: the rows are read as the data file holds them, which can be transactionally inconsistent.";

		private readonly Dictionary<string, Dictionary<ValueStatus, long>> values;

		public long PagesRead { get; internal set; }
		public long RowsRead { get; internal set; }
		public long RowsFailed { get; internal set; }

		/// <summary>Always false: the engine does not apply the transaction log.</summary>
		public bool TransactionLogApplied => false;

		public string Notice => LogNotApplied;

		/// <summary>Per column, the number of values per status.</summary>
		public IReadOnlyDictionary<string, Dictionary<ValueStatus, long>> ValuesPerStatus => values;

		internal TableReport(IEnumerable<string> columnNames)
		{
			values = columnNames.ToDictionary(x => x, x => Enum.GetValues<ValueStatus>().ToDictionary(s => s, s => 0L));
		}

		internal void Count(string columnName, ValueStatus status)
		{
			values[columnName][status]++;
		}
	}
}

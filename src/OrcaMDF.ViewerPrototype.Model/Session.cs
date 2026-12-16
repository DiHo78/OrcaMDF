// PROTOTYPE (branch prototype/wpf-viewer): throwaway code, never merges.
// Every use of an internal member of OrcaMDF.Read or OrcaMDF.RawCore below marks a gap in the
// public API that a real viewer needs closed. They are tagged "API GAP".
using OrcaMDF.Framework;
using OrcaMDF.RawCore;
using OrcaMDF.RawCore.Records;
using OrcaMDF.Read;
using System;
using System.Collections.Generic;
using System.Linq;

namespace OrcaMDF.ViewerPrototype.Model
{
	/// <summary>Where a row is stored: file, page and slot.</summary>
	public record RowLocation(short FileID, int PageID, int Slot)
	{
		public override string ToString() => $"{FileID}:{PageID}:{Slot}";
	}

	public record LocatedRow(RowLocation Location, IReadOnlyList<ColumnValue> Values);

	public class TableScan
	{
		public TableInfo Table { get; init; }
		public List<LocatedRow> Rows { get; } = new();
		public bool Truncated { get; set; }
		public long PagesRead { get; set; }
		public long RowsRead { get; set; }
		public long RowsFailed { get; set; }
		public Dictionary<string, Dictionary<ValueStatus, long>> ValuesPerStatus { get; init; }
	}

	public class Session : IDisposable
	{
		private readonly DataFilePageSource source;
		private readonly Pages pages; // API GAP: Pages is internal.

		public IReadOnlyList<TableInfo> Tables { get; }
		public string[] Paths { get; }

		private Session(string[] paths)
		{
			Paths = paths;
			source = new DataFilePageSource(paths);
			pages = new Pages(source);
			Tables = new DataFileReader(source).Tables;
		}

		public static Session Open(params string[] paths) => new Session(paths);

		/// <summary>
		/// Reads a table like TableRead does, but keeps each row's location. The report covers every row;
		/// only the first maxRows rows are kept.
		/// </summary>
		public TableScan Scan(TableInfo table, int maxRows = 20000)
		{
			var scan = new TableScan
			{
				Table = table,
				ValuesPerStatus = table.Columns.ToDictionary(c => c.Name, c => Enum.GetValues<ValueStatus>().ToDictionary(s => s, s => 0L)),
			};

			// API GAP: FirstIam, InRowAllocationUnitID and Pages.DataPages are internal; TableRead.Rows
			// drops the page and slot of each row.
			foreach (var page in pages.DataPages(table.FirstIam, table.InRowAllocationUnitID))
			{
				scan.PagesRead++;
				int slot = -1;
				foreach (var record in page.Records)
				{
					slot++;
					if (record.Type == RecordType.Forwarded)
						scan.RowsFailed++;
					if (record is not RawPrimaryRecord primary)
						continue;

					ColumnValue[] values;
					try
					{
						values = RecordDecoder.Decode(primary, table); // API GAP: RecordDecoder is internal.
					}
					catch (Exception)
					{
						scan.RowsFailed++;
						continue;
					}

					scan.RowsRead++;
					for (int i = 0; i < values.Length; i++)
						scan.ValuesPerStatus[table.Columns[i].Name][values[i].Status]++;

					if (scan.Rows.Count < maxRows)
						scan.Rows.Add(new LocatedRow(new RowLocation(page.Header.FileID, page.PageID, slot), values));
					else
						scan.Truncated = true;
				}
			}

			return scan;
		}

		public PageView Page(short fileID, int pageID) => new PageView(fileID, pageID, source.GetPage(fileID, pageID));

		public void Dispose() => source.Dispose();
	}
}

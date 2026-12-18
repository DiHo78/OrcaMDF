using OrcaMDF.Framework;
using OrcaMDF.RawCore;
using OrcaMDF.RawCore.Records;
using System;
using System.Collections.Generic;
using System.Linq;

namespace OrcaMDF.Read
{
	/// <summary>
	/// Reads the tables of a database from its data files or from a full backup, without SQL Server. The files are never written.
	/// </summary>
	public class DataFileReader : IDisposable
	{
		private readonly Pages pages;
		private readonly IDisposable owned;
		private readonly string notice;

		public IReadOnlyList<TableInfo> Tables { get; }

		/// <summary>The file ids of the database's data files, from its catalog.</summary>
		public IReadOnlyList<short> DataFileIDs { get; }

		/// <summary>
		/// The file ids of the database's data files that were not opened. A table with pages in them is read
		/// in part: see <see cref="TableReport.PagesMissing"/>.
		/// </summary>
		public IReadOnlyList<short> MissingFileIDs { get; }

		/// <summary>The pages that failed their checksum while the catalog was read.</summary>
		public IReadOnlyList<PagePointer> CatalogPagesFailed { get; }

		/// <summary>
		/// Opens the data files of one database read-only, shared for reading.
		/// </summary>
		public static DataFileReader Open(params string[] paths)
		{
			var source = new DataFilePageSource(paths);

			try
			{
				return new DataFileReader(source, source, TableReport.LogNotApplied);
			}
			catch
			{
				source.Dispose();
				throw;
			}
		}

		/// <summary>
		/// Lists the backup sets of a backup file, which it opens read-only, shared for reading. A file that is not a
		/// backup fails as in <see cref="OpenBackup"/>; so do compressed and encrypted backups, whose sets cannot be read.
		/// </summary>
		public static IReadOnlyList<BackupSet> ListBackupSets(string path)
		{
			return BackupPageSource.ListSets(path);
		}

		/// <summary>
		/// Opens one backup set of an uncompressed, unencrypted full backup file read-only, shared for reading. The set
		/// is given by its position in <see cref="ListBackupSets"/>; a file with one set needs none, and a file with
		/// several fails without one, with an <see cref="ArgumentException"/> that lists them. A file that is not
		/// a backup fails here with an <see cref="System.IO.InvalidDataException"/> that gives the reason; a compressed,
		/// encrypted, differential or log backup, or a backup of a TDE database, with a <see cref="NotSupportedException"/>
		/// that names its kind.
		/// </summary>
		public static DataFileReader OpenBackup(string path, int? set = null)
		{
			var source = new BackupPageSource(path, set);

			try
			{
				return new DataFileReader(source, source, TableReport.BackupLogNotApplied);
			}
			catch
			{
				source.Dispose();
				throw;
			}
		}

		public DataFileReader(IPageSource source)
			: this(source, null, TableReport.LogNotApplied)
		{ }

		private DataFileReader(IPageSource source, IDisposable owned, string notice)
		{
			this.owned = owned;
			this.notice = notice;
			pages = new Pages(source);
			(Tables, DataFileIDs) = Catalog.Read(pages);
			CatalogPagesFailed = pages.Failed.ToList();
			MissingFileIDs = DataFileIDs.Where(x => !pages.HasFile(x)).ToList();
		}

		/// <summary>
		/// Reads a user table. A table whose catalog entry cannot be read (see <see cref="TableInfo.Error"/>) gives no rows.
		/// </summary>
		public TableRead ReadTable(string name)
		{
			var table = Tables.SingleOrDefault(x => x.Name == name);
			if (table == null)
				throw new ArgumentException("No user table " + name);

			return new TableRead(table, pages, notice);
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

		internal TableRead(TableInfo table, Pages pages, string notice)
		{
			this.table = table;
			this.pages = pages;
			Report = new TableReport(table.Columns.Select(x => x.Name), notice);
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
			foreach (var partition in table.Partitions)
				foreach (var row in ReadRows(partition))
					yield return row;
		}

		private IEnumerable<Row> ReadRows(Partition partition)
		{
			var lobs = new LobReader(pages, partition.LobAllocationUnitID);
			var rowOverflow = new LobReader(pages, partition.RowOverflowAllocationUnitID);
			var forwarded = new ForwardedRecords();

			foreach (var page in pages.DataPages(partition.FirstIam, partition.InRowAllocationUnitID, _ => Report.PagesMissing++))
			{
				Report.PagesRead++;
				Report.Verified(page.Pointer, page.Verification);

				// A slot array that does not fit the page fails the page, whose rows cannot be counted. A slot outside
				// the record area fails its row; the decoders skip it.
				if (!SlotArrayFits(page))
				{
					Report.Unreadable(page.Pointer);
					continue;
				}

				int outside = page.SlotArray.Count(x => !InRecordArea(page, x));
				if (outside > 0)
				{
					Report.Unreadable(page.Pointer);
					Report.RowsFailed += outside;
				}

				var records = partition.Compression switch
				{
					Compression.Row => DecodeCompressed(page, partition, null),
					Compression.Page => DecodePageCompressed(page, partition),
					_ => Decode(page, partition, lobs, rowOverflow, forwarded)
				};

				// A record that cannot be read is null.
				foreach (var values in records)
				{
					if (values == null)
					{
						Report.RowsFailed++;
						continue;
					}

					if (page.Verification == PageVerification.Failed)
						MarkSuspect(values);

					Report.RowsRead++;
					for (int i = 0; i < values.Length; i++)
						Report.Count(table.Columns[i].Name, values[i].Status);

					yield return new Row(table.Columns, values);
				}
			}

			// A forwarded record that no forwarding stub led to has lost its stub.
			Report.RowsFailed += forwarded.Unreached;
		}

		// Ok and NULL values of a page that failed its checksum keep their value as Suspect.
		private static void MarkSuspect(ColumnValue[] values)
		{
			for (int i = 0; i < values.Length; i++)
				if (values[i].Status is ValueStatus.Ok or ValueStatus.Null)
					values[i] = values[i] with { Status = ValueStatus.Suspect };
		}

		// The forwarded records of a heap, found on its pages and reached through forwarding stubs.
		private class ForwardedRecords
		{
			private readonly HashSet<(PagePointer, int)> found = new();
			private readonly HashSet<(PagePointer, int)> reached = new();

			public void Found(PagePointer page, int slot) => found.Add((page, slot));

			public bool Reach(PagePointer page, int slot) => reached.Add((page, slot));

			public int Unreached => found.Count(x => !reached.Contains(x));
		}

		private IEnumerable<ColumnValue[]> Decode(DataPage page, Partition partition, LobReader lobs, LobReader rowOverflow, ForwardedRecords forwarded)
		{
			var pointer = page.Pointer;
			int slot = 0;

			foreach (short offset in page.SlotArray)
			{
				if (!InRecordArea(page, offset))
				{
					slot++;
					continue;
				}

				// Ghost records are deleted rows. A forwarded record holds a heap row that SQL Server moved off
				// its page; it is read through the forwarding stub left in its place.
				switch (RecordTypeAt(page.Bytes, offset))
				{
					case RecordType.Primary:
						yield return TryDecode(() => RecordDecoder.Decode(PrimaryRecordAt(page.Bytes, offset), partition.Columns, lobs, rowOverflow));
						break;

					case RecordType.ForwardingStub:
						yield return TryDecode(() => DecodeForwarded(partition, pointer, slot, page.Bytes, offset, forwarded, lobs, rowOverflow));
						break;

					case RecordType.Forwarded:
						forwarded.Found(pointer, slot);
						break;
				}

				slot++;
			}
		}

		// A forwarding stub holds the page id (int), file id (short) and slot (short) of its forwarded record.
		// The forwarded record ends with a back pointer to the stub: a complex column of type 1024, then the
		// stub's page id, file id and slot. It is the last variable-length entry, also when trailing empty
		// columns are left out of the record and the back pointer takes their place. A stub that leads
		// elsewhere, e.g. to another stub, to another table or to the forwarded record of another stub, fails
		// its row, so that no row is read twice.
		private ColumnValue[] DecodeForwarded(Partition partition, PagePointer stubPage, int stubSlot, byte[] stubBytes, short stubOffset,
			ForwardedRecords forwarded, LobReader lobs, LobReader rowOverflow)
		{
			var target = PagePointer.FromBytes(stubBytes, stubOffset + 1);
			short targetSlot = BitConverter.ToInt16(stubBytes, stubOffset + 7);

			var page = pages.Get(target);
			if (page.Header.Type != PageType.Data || Pages.AllocationUnitID(page.Header) != partition.InRowAllocationUnitID
				|| targetSlot < 0 || targetSlot >= page.Header.SlotCnt)
				return null;

			short offset = page.SlotArray.ElementAt(targetSlot);
			if (RecordTypeAt(page.Bytes, offset) != RecordType.Forwarded)
				return null;

			var record = PrimaryRecordAt(page.Bytes, offset);
			var values = record.VariableLengthOffsetValues;
			byte[] back = values?.Count > 0 && record.VariableLengthOffsetArray[^1] < 0 ? values[^1].ToArray() : null;

			if (back == null || back.Length != 10 || BitConverter.ToInt16(back, 0) != 1024
				|| PagePointer.FromBytes(back, 2) != stubPage || BitConverter.ToInt16(back, 8) != stubSlot
				|| !forwarded.Reach(target, targetSlot))
				return null;

			var decoded = RecordDecoder.Decode(record, partition.Columns, lobs, rowOverflow, forwarded: true);

			// The row lies on the forwarded record's page, whose checksum counts too.
			if (page.Verification == PageVerification.Failed)
				MarkSuspect(decoded);

			return decoded;
		}

		// The page header takes the first 96 bytes of a page, the slot array 2 bytes per slot at its end.
		private const int PageHeaderSize = 96;

		private static bool SlotArrayFits(DataPage page)
		{
			return page.Header.SlotCnt >= 0 && PageHeaderSize + 2 * page.Header.SlotCnt <= page.Bytes.Length;
		}

		private static bool InRecordArea(DataPage page, short offset)
		{
			return offset >= PageHeaderSize && offset < page.Bytes.Length - 2 * page.Header.SlotCnt;
		}

		// Status byte A, bits 1-3.
		private static RecordType RecordTypeAt(byte[] page, short offset)
		{
			return (RecordType)((page[offset] & 0x0E) >> 1);
		}

		private static RawPrimaryRecord PrimaryRecordAt(byte[] page, short offset)
		{
			return new RawPrimaryRecord(new ArrayDelimiter<byte>(page, offset, page.Length - offset));
		}

		// Compression info that cannot be read fails every record of its page.
		private IEnumerable<ColumnValue[]> DecodePageCompressed(DataPage page, Partition partition)
		{
			CompressionInfo info;

			try
			{
				info = CompressionInfo.Parse(page.Bytes);
			}
			catch (Exception)
			{
				return page.SlotArray.Where(x => InRecordArea(page, x)).Select(x => (ColumnValue[])null);
			}

			return DecodeCompressed(page, partition, info);
		}

		// Only primary records are verified in the CD format; any other record, e.g. a ghost or forwarded
		// record, counts as failed.
		private IEnumerable<ColumnValue[]> DecodeCompressed(DataPage page, Partition partition, CompressionInfo info)
		{
			foreach (short offset in page.SlotArray.Where(x => InRecordArea(page, x)))
				yield return TryDecode(() => RecordDecoder.Decode(CompressedRecord.Parse(page.Bytes, offset), partition.Columns, info));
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

		public const string BackupLogNotApplied =
			"The log part of the backup was not applied: the rows are read from the pages as the backup copied them, which can be transactionally inconsistent.";

		private readonly Dictionary<string, Dictionary<ValueStatus, long>> values;
		private readonly List<PagePointer> failedPages = new();
		private readonly List<PagePointer> unreadablePages = new();

		public long PagesRead { get; internal set; }

		/// <summary>
		/// The pages the table's allocation lists in data files that were not opened, which may hold rows that
		/// are not read. An IAM page among them ends the IAM chain, whose next link is on it: the pages that it
		/// and every later IAM page list, also in files that were opened, are neither read nor counted.
		/// </summary>
		public long PagesMissing { get; internal set; }

		public long RowsRead { get; internal set; }
		public long RowsFailed { get; internal set; }

		/// <summary>The pages read whose checksum matched.</summary>
		public long PagesVerified { get; private set; }

		/// <summary>The pages read whose checksum did not match: see <see cref="FailedPages"/>. Their Ok and Null values are Suspect.</summary>
		public long PagesFailed => failedPages.Count;

		/// <summary>The pages read that were written without a checksum, e.g. with torn-page detection or none.</summary>
		public long PagesNotVerifiable { get; private set; }

		/// <summary>The pages read that failed their checksum.</summary>
		public IReadOnlyList<PagePointer> FailedPages => failedPages;

		/// <summary>
		/// The pages read that cannot be parsed: a slot array that does not fit the page, or a slot that points
		/// outside the page's records. Each such slot counts as a failed row; a page whose slot array does not
		/// fit gives no rows and counts none.
		/// </summary>
		public IReadOnlyList<PagePointer> UnreadablePages => unreadablePages;

		/// <summary>Always false: the engine does not apply the transaction log.</summary>
		public bool TransactionLogApplied => false;

		/// <summary><see cref="LogNotApplied"/> for data files, <see cref="BackupLogNotApplied"/> for a backup.</summary>
		public string Notice { get; }

		/// <summary>Per column, the number of values per status.</summary>
		public IReadOnlyDictionary<string, Dictionary<ValueStatus, long>> ValuesPerStatus => values;

		internal TableReport(IEnumerable<string> columnNames, string notice)
		{
			Notice = notice;
			values = columnNames.ToDictionary(x => x, x => Enum.GetValues<ValueStatus>().ToDictionary(s => s, s => 0L));
		}

		internal void Verified(PagePointer page, PageVerification verification)
		{
			switch (verification)
			{
				case PageVerification.Verified:
					PagesVerified++;
					break;

				case PageVerification.Failed:
					failedPages.Add(page);
					break;

				default:
					PagesNotVerifiable++;
					break;
			}
		}

		internal void Unreadable(PagePointer page)
		{
			unreadablePages.Add(page);
		}

		internal void Count(string columnName, ValueStatus status)
		{
			values[columnName][status]++;
		}
	}
}

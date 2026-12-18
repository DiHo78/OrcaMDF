using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace OrcaMDF.Read
{
	/// <summary>
	/// Reads pages from an uncompressed, unencrypted SQL Server full backup, a file in the Microsoft Tape Format
	/// (MTF). The file is opened read-only and shared for reading. Opening walks the MTF descriptor blocks and
	/// their streams. Each data set (SSET) block starts a backup set; the pages of its SQL Server data streams
	/// (MQDA) are indexed per set by the file and page id in each page's header. A file with one set opens it;
	/// a file with several needs the position of one. A later copy of a page replaces an earlier one, as the
	/// backup copies pages that change while it runs once more at its end. A page of a data file the backup holds that it has no copy of was never
	/// written: it reads as zeros, as it does in the data file. The backup does not give the size of the data
	/// file, so a page past its end reads as zeros too.
	/// A backup it cannot read fails at open with a <see cref="NotSupportedException"/> that names its kind:
	/// a compressed or encrypted backup, which is no MTF file but starts with the magic MSSQLBAK and its flags,
	/// a differential backup, which the MTF data set header marks, a log backup, which holds log streams and no
	/// data stream, and a backup of a TDE database, whose pages are encrypted.
	/// </summary>
	public class BackupPageSource : IPageSource, IDisposable
	{
		private const int PageSize = DataFilePageSource.PageSize;

		// The common header of a descriptor block: its type at 0, the offset of its first stream at 8.
		private const int BlockHeaderSize = 52;

		// A stream header: its id at 0, the length of its data at 8. Streams start at 4-byte boundaries.
		// Both headers end with a checksum, the XOR of their other 16-bit words.
		private const int StreamHeaderSize = 22;

		// The data of an MQDA stream holds 2 bytes before its first page.
		private const int DataStreamPrefix = 2;

		// The attributes of an MTF data set (SSET) block follow its common header; bit 3 marks a differential backup.
		private const int SsetAttributes = 52;
		private const uint SsetDifferential = 0x8;

		// A compressed or encrypted backup starts with the magic MSSQLBAK, a version and a flag field.
		private const uint MssqlbakCompressed = 0x2;
		private const uint MssqlbakEncrypted = 0x4;

		// The page header flag of a page that TDE encrypted, in m_flagBits at byte 4.
		private const ushort PageEncrypted = 0x800;

		// The SSET block gives the start of its set as an MTF date at byte 88.
		private const int SsetStartTime = 88;

		// A SQL Server configuration stream (MQCI) holds an SCIN record. Its fields, as read from the backups of
		// SQL Server 2017 to 2025: the build at byte 24 (u16), the minor version at 26 and the major version at 27
		// (one byte each), the length and the offset of the UTF-16 database name at 104 and 106 (u16 each), and
		// the start and the finish of the backup as MTF dates at 77 and 82. Each set holds one SCIN at its start
		// and one at its end; only the one at its end gives the finish.
		private const int ScinVersionBuild = 24;
		private const int ScinFinishTime = 82;
		private const int ScinDatabaseName = 104;
		private const int ScinMinimumLength = 108;
		private const int ScinMaximumLength = 65536;

		private readonly string path;
		private readonly FileStream stream;
		private readonly List<SetIndex> sets = new();
		private SetIndex chosen;

		/// <summary>The backup sets of the file, in file order.</summary>
		public IReadOnlyList<BackupSet> Sets { get; }

		/// <summary>
		/// Opens a backup file and the backup set at the given position, counted from 1. Without a position, the
		/// file must hold one set.
		/// </summary>
		public BackupPageSource(string path, int? set = null)
			: this(path)
		{
			try
			{
				Choose(set);
			}
			catch
			{
				stream.Dispose();
				throw;
			}
		}

		private BackupPageSource(string path)
		{
			this.path = path;
			stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);

			try
			{
				Index();
				Sets = sets.Select(Describe).ToList();
			}
			catch
			{
				stream.Dispose();
				throw;
			}
		}

		/// <summary>Lists the backup sets of a backup file, which it opens read-only, shared for reading.</summary>
		public static IReadOnlyList<BackupSet> ListSets(string path)
		{
			using (var source = new BackupPageSource(path))
				return source.Sets;
		}

		public byte[] GetPage(short fileID, int pageID)
		{
			var page = new byte[PageSize];

			if (!chosen.Offsets.TryGetValue(new PagePointer(fileID, pageID), out long offset))
			{
				if (chosen.FileIDs.Contains(fileID) && pageID >= 0)
					return page;

				throw new ArgumentException("The backup holds no page " + fileID + ":" + pageID + ".");
			}

			stream.Seek(offset, SeekOrigin.Begin);
			stream.ReadExactly(page);

			return page;
		}

		public void Dispose()
		{
			stream.Dispose();
		}

		private void Choose(int? set)
		{
			string list = string.Join("; ", Sets);

			if (set == null && sets.Count > 1)
				throw new ArgumentException(path + " holds " + sets.Count + " backup sets; choose one by its position: " + list + ".");
			if (set != null && (set < 1 || set > sets.Count))
				throw new ArgumentOutOfRangeException(nameof(set), path + " holds no backup set " + set + "; its sets are: " + list + ".");

			int index = (set ?? 1) - 1;
			chosen = sets[index];

			if (Sets[index].Type == BackupType.Differential)
				throw NotSupported("differential backup");
			if (Sets[index].Type == BackupType.Log)
				throw NotSupported("log backup");
			if (chosen.Encrypted)
				throw NotSupported("backup of a TDE database");
			if (chosen.Offsets.Count == 0)
				throw NotABackup("it holds no SQL Server data stream");
		}

		private BackupSet Describe(SetIndex set, int index)
		{
			if (set.Scin == null)
				throw NotABackup("the backup set at " + set.Block + " has no SQL Server configuration stream");

			var scin = set.Scin;
			var type = (set.Attributes & SsetDifferential) != 0 ? BackupType.Differential
				: set.Offsets.Count == 0 && set.HoldsLog ? BackupType.Log
				: BackupType.Full;
			int nameLength = BinaryPrimitives.ReadUInt16LittleEndian(scin.AsSpan(ScinDatabaseName));
			int nameOffset = BinaryPrimitives.ReadUInt16LittleEndian(scin.AsSpan(ScinDatabaseName + 2));
			if (nameOffset + nameLength > scin.Length || nameLength % 2 != 0)
				throw NotABackup("the database name of the backup set at " + set.Block + " lies outside its configuration record");

			return new BackupSet(
				index + 1,
				Encoding.Unicode.GetString(scin, nameOffset, nameLength),
				type,
				set.Start,
				MtfDate(scin.AsSpan(ScinFinishTime)),
				new Version(scin[ScinVersionBuild + 3], scin[ScinVersionBuild + 2], BinaryPrimitives.ReadUInt16LittleEndian(scin.AsSpan(ScinVersionBuild))));
		}

		// An MTF date packs, in 5 bytes, high bit first: the year in 14 bits, the month in 4, the day in 5, the hour
		// in 5, the minute and the second in 6 each. Null for a date that cannot be one, e.g. all zeros.
		private static DateTime? MtfDate(ReadOnlySpan<byte> bytes)
		{
			long packed = 0;
			for (int i = 0; i < 5; i++)
				packed = packed << 8 | bytes[i];

			int year = (int)(packed >> 26), month = (int)(packed >> 22) & 0xF, day = (int)(packed >> 17) & 0x1F;
			int hour = (int)(packed >> 12) & 0x1F, minute = (int)(packed >> 6) & 0x3F, second = (int)packed & 0x3F;

			if (year < 1 || month < 1 || month > 12 || day < 1 || day > DateTime.DaysInMonth(year, month) || hour > 23 || minute > 59 || second > 59)
				return null;

			return new DateTime(year, month, day, hour, minute, second);
		}

		private void Index()
		{
			long length = stream.Length;

			if (length >= 16 && Read(0, 8).AsSpan().SequenceEqual("MSSQLBAK"u8))
			{
				uint flags = BinaryPrimitives.ReadUInt32LittleEndian(Read(12, 4));
				if ((flags & MssqlbakEncrypted) != 0)
					throw NotSupported("encrypted backup");
				if ((flags & MssqlbakCompressed) != 0)
					throw NotSupported("compressed backup");

				throw NotSupported("backup of an unknown kind (MSSQLBAK flags " + flags + ")");
			}

			if (length < BlockHeaderSize || !Read(0, 4).AsSpan().SequenceEqual("TAPE"u8))
				throw NotABackup("it does not start with an MTF tape header");

			long block = 0;
			while (block < length)
			{
				if (block + BlockHeaderSize > length)
					throw NotABackup("it ends inside the descriptor block at " + block);

				byte[] header = Read(block, BlockHeaderSize);
				if (!ChecksumMatches(header))
					throw NotABackup("the descriptor block at " + block + " fails its checksum");

				ushort firstStream = BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(8));
				if (firstStream < BlockHeaderSize)
					throw NotABackup("the descriptor block at " + block + " has its first stream inside its header");

				// A soft filemark block has no streams.
				if (header.AsSpan(0, 4).SequenceEqual("SFMB"u8))
				{
					block += firstStream;
					continue;
				}

				if (header.AsSpan(0, 4).SequenceEqual("SSET"u8))
				{
					if (block + SsetStartTime + 5 > length)
						throw NotABackup("it ends inside the data set block at " + block);

					byte[] sset = Read(block, SsetStartTime + 5);
					sets.Add(new SetIndex
					{
						Block = block,
						Attributes = BinaryPrimitives.ReadUInt32LittleEndian(sset.AsSpan(SsetAttributes)),
						Start = MtfDate(sset.AsSpan(SsetStartTime))
							?? throw NotABackup("the data set block at " + block + " has no valid start time")
					});
				}

				block = IndexStreams(block + firstStream, length);
			}

			if (sets.Count == 0)
				throw NotABackup("it holds no backup set");
		}

		// Walks the streams of one descriptor block, up to its last, a SPAD stream; returns where the next block starts.
		private long IndexStreams(long position, long length)
		{
			while (true)
			{
				if (position + StreamHeaderSize > length)
					throw NotABackup("it ends inside the stream header at " + position);

				byte[] header = Read(position, StreamHeaderSize);
				if (!ChecksumMatches(header))
					throw NotABackup("the stream header at " + position + " fails its checksum");

				ulong dataLength = BinaryPrimitives.ReadUInt64LittleEndian(header.AsSpan(8));
				long data = position + StreamHeaderSize;

				if (dataLength > (ulong)(length - data))
					throw NotABackup("the stream at " + position + " ends past the end of the file");

				var id = header.AsSpan(0, 4);
				bool sqlServerStream = id.SequenceEqual("MQDA"u8) || id.SequenceEqual("MQTL"u8) || id.SequenceEqual("MQCI"u8);
				if (sqlServerStream && sets.Count == 0)
					throw NotABackup("the stream at " + position + " lies outside a backup set");

				if (id.SequenceEqual("MQDA"u8))
					IndexPages(sets[^1], data, (long)dataLength);
				if (id.SequenceEqual("MQTL"u8))
					sets[^1].HoldsLog = true;
				if (id.SequenceEqual("MQCI"u8))
					sets[^1].Scin = ReadScin(position, data, (long)dataLength);

				position = (data + (long)dataLength + 3) & ~3L;

				if (id.SequenceEqual("SPAD"u8))
					return position;
			}
		}

		private byte[] ReadScin(long position, long data, long dataLength)
		{
			if (dataLength < ScinMinimumLength || dataLength > ScinMaximumLength)
				throw NotABackup("the configuration stream at " + position + " has a length of " + dataLength);

			byte[] scin = Read(data, (int)dataLength);
			if (!scin.AsSpan(0, 4).SequenceEqual("SCIN"u8))
				throw NotABackup("the configuration stream at " + position + " holds no SCIN record");

			return scin;
		}

		private void IndexPages(SetIndex set, long data, long dataLength)
		{
			// An MQDA stream without data ends a run of pages.
			if (dataLength == 0)
				return;

			if (dataLength < DataStreamPrefix || (dataLength - DataStreamPrefix) % PageSize != 0)
				throw NotABackup("the data stream at " + data + " does not hold whole pages");

			for (long page = data + DataStreamPrefix; page < data + dataLength; page += PageSize)
			{
				byte[] header = Read(page, 38);
				int pageID = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(32));
				short fileID = BinaryPrimitives.ReadInt16LittleEndian(header.AsSpan(36));

				// Pages never written are all zeros, and the backup pads with pages of file id 0.
				if (fileID > 0)
				{
					if ((BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(4)) & PageEncrypted) != 0)
						set.Encrypted = true;

					set.Offsets[new PagePointer(fileID, pageID)] = page;
					set.FileIDs.Add(fileID);
				}
			}
		}

		private static bool ChecksumMatches(byte[] header)
		{
			ushort checksum = 0;
			for (int i = 0; i < header.Length - 2; i += 2)
				checksum ^= BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(i));

			return checksum == BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(header.Length - 2));
		}

		private byte[] Read(long offset, int count)
		{
			var bytes = new byte[count];
			stream.Seek(offset, SeekOrigin.Begin);
			stream.ReadExactly(bytes);

			return bytes;
		}

		private NotSupportedException NotSupported(string kind)
		{
			return new NotSupportedException(path + ": " + kind + ", not supported.");
		}

		private InvalidDataException NotABackup(string reason)
		{
			return new InvalidDataException(path + " is not a SQL Server backup: " + reason + ".");
		}

		// One backup set: its data set block and what its streams give.
		private sealed class SetIndex
		{
			public long Block;
			public uint Attributes;
			public DateTime Start;

			// The last SCIN record of the set, the one at its end.
			public byte[] Scin;

			public bool HoldsLog;
			public bool Encrypted;
			public readonly Dictionary<PagePointer, long> Offsets = new();
			public readonly HashSet<short> FileIDs = new();
		}
	}
}

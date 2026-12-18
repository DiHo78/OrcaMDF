using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;

namespace OrcaMDF.Read
{
	/// <summary>
	/// Reads pages from an uncompressed, unencrypted SQL Server full backup, a file in the Microsoft Tape Format
	/// (MTF). The file is opened read-only and shared for reading. Opening walks the MTF descriptor blocks and
	/// their streams and indexes the pages of the SQL Server data streams (MQDA) by the file and page id in each
	/// page's header. A later copy of a page replaces an earlier one, as the backup copies pages that change
	/// while it runs once more at its end. A page of a data file the backup holds that it has no copy of was never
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

		private readonly string path;
		private readonly FileStream stream;
		private readonly Dictionary<PagePointer, long> offsets = new();
		private readonly HashSet<short> fileIDs = new();
		private bool holdsLog;

		public BackupPageSource(string path)
		{
			this.path = path;
			stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);

			try
			{
				Index();
			}
			catch
			{
				stream.Dispose();
				throw;
			}
		}

		public byte[] GetPage(short fileID, int pageID)
		{
			var page = new byte[PageSize];

			if (!offsets.TryGetValue(new PagePointer(fileID, pageID), out long offset))
			{
				if (fileIDs.Contains(fileID) && pageID >= 0)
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
					if (block + SsetAttributes + 4 > length)
						throw NotABackup("it ends inside the data set block at " + block);
					if ((BinaryPrimitives.ReadUInt32LittleEndian(Read(block + SsetAttributes, 4)) & SsetDifferential) != 0)
						throw NotSupported("differential backup");
				}

				block = IndexStreams(block + firstStream, length);
			}

			if (offsets.Count == 0)
			{
				if (holdsLog)
					throw NotSupported("log backup");

				throw NotABackup("it holds no SQL Server data stream");
			}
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
				if (id.SequenceEqual("MQDA"u8))
					IndexPages(data, (long)dataLength);
				if (id.SequenceEqual("MQTL"u8))
					holdsLog = true;

				position = (data + (long)dataLength + 3) & ~3L;

				if (id.SequenceEqual("SPAD"u8))
					return position;
			}
		}

		private void IndexPages(long data, long dataLength)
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
						throw NotSupported("backup of a TDE database");

					offsets[new PagePointer(fileID, pageID)] = page;
					fileIDs.Add(fileID);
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
	}
}

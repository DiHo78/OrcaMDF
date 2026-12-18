using System;
using System.IO;

namespace OrcaMDF.Read
{
	/// <summary>
	/// A data record in the CD format of ROW and PAGE compression. Each column has a 4-bit description in the
	/// CD array: NULL, empty, 1 to 8 bytes in the short data region, long data, a true bit, or a 1-byte symbol
	/// of the page dictionary in the short data region. Columns form clusters of 30.
	/// </summary>
	internal class CompressedRecord
	{
		public const byte Null = 0x0;
		public const byte Empty = 0x1;
		public const byte Long = 0xA;
		public const byte TrueBit = 0xB;
		public const byte PageSymbol = 0xC;

		private const int ClusterSize = 30;

		// Header bits: 0x01 the CD format, 0x20 a long data region; bits 0x0E hold the record type,
		// where 0 is a primary record. Only this combination is verified against SQL Server.
		private const byte CDFormat = 0x01;
		private const byte HasLongData = 0x20;

		private readonly byte[] descriptions;
		private readonly byte[][] values;
		private readonly bool[] complex;

		public int ColumnCount => descriptions.Length;

		private CompressedRecord(byte[] descriptions, byte[][] values, bool[] complex)
		{
			this.descriptions = descriptions;
			this.values = values;
			this.complex = complex;
		}

		/// <summary>The 4-bit description of the column at the given index of the CD array.</summary>
		public byte Description(int index) => descriptions[index];

		/// <summary>The stored bytes of a column described as empty, short, long or a page symbol.</summary>
		public byte[] Value(int index) => values[index];

		/// <summary>True when the long data entry of the column is a complex column, e.g. a LOB pointer.</summary>
		public bool IsComplex(int index) => complex[index];

		/// <summary>
		/// Parses the record that starts at the given offset of the page. A record whose header is not a
		/// primary record in the CD format, or whose regions do not add up, throws.
		/// </summary>
		public static CompressedRecord Parse(byte[] page, int offset)
		{
			var record = page.AsSpan(offset);
			byte header = record[0];

			if ((header & ~HasLongData) != CDFormat)
				throw new InvalidDataException("Record header 0x" + header.ToString("X2") + " is not a primary record in the CD format.");

			// A column count with the high bit set takes two bytes, which is not verified yet.
			int count = record[1];
			if ((count & 0x80) != 0)
				throw new NotSupportedException("Records with more than 127 columns are not supported yet.");

			int position = 2;
			var descriptions = new byte[count];

			for (int i = 0; i < count; i++)
				descriptions[i] = (byte)((record[position + i / 2] >> (i % 2 * 4)) & 0xF);

			position += (count + 1) / 2;

			// Every cluster but the last stores its length in the short data region, then in the long
			// data region its number of long data entries.
			int clusters = count == 0 ? 0 : (count - 1) / ClusterSize + 1;
			var clusterLengths = record.Slice(position, Math.Max(clusters - 1, 0)).ToArray();
			position += clusterLengths.Length;

			var values = new byte[count][];
			var complex = new bool[count];

			for (int cluster = 0; cluster < clusters; cluster++)
			{
				int clusterStart = position;

				for (int i = cluster * ClusterSize; i < Math.Min(count, (cluster + 1) * ClusterSize); i++)
				{
					int length = ShortLength(descriptions[i]);

					if (length >= 0)
					{
						values[i] = record.Slice(position, length).ToArray();
						position += length;
					}
				}

				if (cluster < clusterLengths.Length && position - clusterStart != clusterLengths[cluster])
					throw new InvalidDataException("Short data cluster " + cluster + " does not match its stored length.");
			}

			int longCount = Array.FindAll(descriptions, x => x == Long).Length;

			if ((header & HasLongData) == 0)
			{
				if (longCount > 0)
					throw new InvalidDataException("Long data columns without a long data region.");

				return new CompressedRecord(descriptions, values, complex);
			}

			// The long data region: a header byte, the number of entries, their end offsets, where the high
			// bit marks a complex column, then per cluster but the last its number of entries.
			byte longHeader = record[position];
			if ((longHeader & ~0x02) != 0x01)
				throw new NotSupportedException("Long data region header 0x" + longHeader.ToString("X2") + " is not supported.");

			int entries = BitConverter.ToUInt16(record.Slice(position + 1));
			if (entries != longCount)
				throw new InvalidDataException("The long data region has " + entries + " entries for " + longCount + " long columns.");

			position += 3;
			var ends = new ushort[entries];

			for (int i = 0; i < entries; i++)
				ends[i] = BitConverter.ToUInt16(record.Slice(position + i * 2));

			position += entries * 2;

			for (int cluster = 0; cluster < clusters - 1; cluster++)
			{
				int inCluster = Array.FindAll(descriptions[(cluster * ClusterSize)..((cluster + 1) * ClusterSize)], x => x == Long).Length;
				if (record[position + cluster] != inCluster)
					throw new InvalidDataException("Long data cluster " + cluster + " does not match its stored count.");
			}

			position += clusters - 1;

			int entry = 0;
			int start = 0;

			for (int i = 0; i < count; i++)
			{
				if (descriptions[i] != Long)
					continue;

				int end = ends[entry] & 0x7FFF;
				if (end < start)
					throw new InvalidDataException("Long data entry " + entry + " ends before it starts.");

				values[i] = record.Slice(position + start, end - start).ToArray();
				complex[i] = (ends[entry] & 0x8000) != 0;
				start = end;
				entry++;
			}

			return new CompressedRecord(descriptions, values, complex);
		}

		// Bytes in the short data region: none for empty, 1 to 8 for the short descriptions, 1 for a page
		// symbol, -1 for the rest.
		private static int ShortLength(byte description)
		{
			if (description == PageSymbol)
				return 1;

			return description >= Empty && description <= 0x9 ? description - 1 : -1;
		}
	}
}

using System;
using System.IO;

namespace OrcaMDF.Read
{
	/// <summary>
	/// The compression info of a PAGE-compressed page: an anchor record, whose column values are the prefixes
	/// that the column values on the page refer to, and a dictionary of values that the records refer to by
	/// symbol. It follows the page header when the header's m_typeFlagBits has 0x80.
	/// </summary>
	internal class CompressionInfo
	{
		private const int PageHeaderLength = 96;
		private const byte HasCompressionInfo = 0x80;

		// The first byte has 0x02 for an anchor record and 0x04 for a dictionary. Then the page mod count, the
		// dictionary's offset if there are both, and the size of the compression info, 2 bytes each. The anchor
		// record follows, or the dictionary if there is no anchor record.
		private const byte HasAnchor = 0x02;
		private const byte HasDictionary = 0x04;

		private readonly CompressedRecord anchor;
		private readonly byte[][] dictionary;

		private CompressionInfo(CompressedRecord anchor, byte[][] dictionary)
		{
			this.anchor = anchor;
			this.dictionary = dictionary;
		}

		/// <summary>
		/// Returns the compression info of the page, or null if it has none. Info that does not add up throws.
		/// </summary>
		public static CompressionInfo Parse(byte[] page)
		{
			if ((page[2] & HasCompressionInfo) == 0)
				return null;

			byte flags = page[PageHeaderLength];

			if ((flags & ~(HasAnchor | HasDictionary)) != 0)
				throw new NotSupportedException("Compression info flags 0x" + flags.ToString("X2") + " are not supported.");

			bool hasAnchor = (flags & HasAnchor) != 0;
			bool hasDictionary = (flags & HasDictionary) != 0;
			bool hasOffset = hasAnchor && hasDictionary;
			int headerLength = hasOffset ? 7 : 5;
			var header = page.AsSpan(PageHeaderLength, headerLength);

			int dictionaryOffset = hasOffset ? BitConverter.ToUInt16(header.Slice(3)) : headerLength;
			int size = BitConverter.ToUInt16(header.Slice(headerLength - 2));

			if (size < headerLength || PageHeaderLength + size > page.Length)
				throw new InvalidDataException("The compression info size " + size + " does not fit the page.");

			// Copied, so that a damaged anchor or dictionary cannot reach the records after it.
			byte[] info = page.AsSpan(PageHeaderLength, size).ToArray();

			var anchor = hasAnchor ? CompressedRecord.Parse(info, headerLength) : null;
			var dictionary = hasDictionary ? ParseDictionary(info.AsSpan(dictionaryOffset)) : Array.Empty<byte[]>();

			return new CompressionInfo(anchor, dictionary);
		}

		// The number of entries, their end offsets from the dictionary's start, then the entries.
		private static byte[][] ParseDictionary(ReadOnlySpan<byte> data)
		{
			int count = BitConverter.ToUInt16(data);
			int start = 2 + count * 2;
			var entries = new byte[count][];

			for (int i = 0; i < count; i++)
			{
				int end = BitConverter.ToUInt16(data.Slice(2 + i * 2));

				if (end < start || end > data.Length)
					throw new InvalidDataException("Dictionary entry " + i + " does not fit the dictionary.");

				entries[i] = data.Slice(start, end - start).ToArray();
				start = end;
			}

			return entries;
		}

		/// <summary>The anchor value of the column at the given CD array index, or null if it has none.</summary>
		public byte[] Anchor(int index)
		{
			if (anchor == null || index >= anchor.ColumnCount || anchor.Description(index) == CompressedRecord.Null)
				return null;

			if (anchor.Description(index) > CompressedRecord.Long || anchor.IsComplex(index))
				throw new InvalidDataException("The anchor value of column " + index + " is not a stored value.");

			return anchor.Value(index);
		}

		/// <summary>The dictionary entry of the symbol, or null if the dictionary has no such entry.</summary>
		public byte[] Entry(int symbol)
		{
			return symbol < dictionary.Length ? dictionary[symbol] : null;
		}
	}
}

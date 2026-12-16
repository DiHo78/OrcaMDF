using OrcaMDF.Framework;
using OrcaMDF.RawCore;
using System;
using System.Collections.Generic;
using System.IO;

namespace OrcaMDF.Read
{
	/// <summary>
	/// Reads off-row values from the pages of one allocation unit of a table: text, ntext, image and the
	/// (max) types from its LOB_DATA pages, row-overflow values from its ROW_OVERFLOW_DATA pages.
	/// The pointers come from untrusted pages: a pointer that leads out of the file, out of the allocation
	/// unit, to a record that is no LOB structure or back to a record already read gives no value.
	/// </summary>
	internal class LobReader
	{
		// LOB structure types, at bytes 8-9 of every structure.
		private const short SmallRoot = 0;
		private const short Internal = 2;
		private const short Data = 3;
		private const short LargeRootYukon = 5;

		// SQL Server's LOB trees are a few levels deep; a deeper tree comes from a damaged file.
		private const int MaxDepth = 16;

		private readonly Pages pages;
		private readonly long allocationUnitID;

		private readonly record struct Link(long End, PagePointer Page, short Slot);

		/// <param name="allocationUnitID">The allocation unit to read from; 0 if the table has none, which reads no value.</param>
		public LobReader(Pages pages, long allocationUnitID)
		{
			this.pages = pages;
			this.allocationUnitID = allocationUnitID;
		}

		/// <summary>
		/// Reads the value behind an in-row BLOB inline root: a 12-byte header, then links of 12 bytes,
		/// each the end offset of its part (int), page id (int), file id (short) and slot (short).
		/// Returns null if the value cannot be read.
		/// </summary>
		public byte[] ReadInlineRoot(ReadOnlySpan<byte> root)
		{
			if (root.Length < 24 || root.Length % 12 != 0)
				return null;

			var links = new List<Link>();
			for (int i = 12; i < root.Length; i += 12)
				links.Add(new Link(BitConverter.ToInt32(root.Slice(i)), PointerAt(root, i + 4), BitConverter.ToInt16(root.Slice(i + 10))));

			var value = new MemoryStream();
			return AppendLinks(links, value, new HashSet<(PagePointer, short)>(), 0) ? value.ToArray() : null;
		}

		/// <summary>
		/// Reads the value behind a 16-byte text pointer: 8 bytes, then the page id (int), file id (short)
		/// and slot (short) of a SMALL_ROOT or LARGE_ROOT_YUKON structure. Returns null if the value cannot be read.
		/// </summary>
		public byte[] ReadTextPointer(ReadOnlySpan<byte> pointer)
		{
			var visited = new HashSet<(PagePointer, short)>();
			byte[] root = ReadStructure(PointerAt(pointer, 8), BitConverter.ToInt16(pointer.Slice(14)), visited);

			if (root == null)
				return null;

			switch (BitConverter.ToInt16(root, 8))
			{
				case SmallRoot:
					return ReadSmallRoot(root);

				case LargeRootYukon:
					return ReadLargeRoot(root, visited);

				default:
					return null;
			}
		}

		// Length (short) at 10, the data from 16.
		private static byte[] ReadSmallRoot(byte[] root)
		{
			if (root.Length < 16)
				return null;

			short length = BitConverter.ToInt16(root, 10);
			return length >= 0 && 16 + length <= root.Length ? root.AsSpan(16, length).ToArray() : null;
		}

		// Link count (short) at 12, links of 12 bytes from 20 as in the inline root.
		private byte[] ReadLargeRoot(byte[] root, HashSet<(PagePointer, short)> visited)
		{
			short count = root.Length >= 20 ? BitConverter.ToInt16(root, 12) : (short)0;
			if (count < 1 || 20 + count * 12 > root.Length)
				return null;

			var links = new List<Link>();
			for (int i = 20; i < 20 + count * 12; i += 12)
				links.Add(new Link(BitConverter.ToInt32(root, i), PointerAt(root, i + 4), BitConverter.ToInt16(root, i + 10)));

			var value = new MemoryStream();
			return AppendLinks(links, value, visited, 1) ? value.ToArray() : null;
		}

		// Appends the parts the links point to. Each link holds the end offset of its part, counted from
		// the start of the first part.
		private bool AppendLinks(IReadOnlyList<Link> links, MemoryStream value, HashSet<(PagePointer, short)> visited, int depth)
		{
			long start = 0;

			foreach (var link in links)
			{
				if (link.End <= start || !Append(link.Page, link.Slot, link.End - start, value, visited, depth))
					return false;

				start = link.End;
			}

			return true;
		}

		// Appends the length bytes stored in or below the given record. A DATA structure holds them from byte 10.
		private bool Append(PagePointer page, short slot, long length, MemoryStream value, HashSet<(PagePointer, short)> visited, int depth)
		{
			byte[] structure = ReadStructure(page, slot, visited);

			if (structure == null || depth > MaxDepth)
				return false;

			switch (BitConverter.ToInt16(structure, 8))
			{
				case Data:
					if (structure.Length - 10 != length)
						return false;

					value.Write(structure, 10, structure.Length - 10);
					return true;

				case Internal:
					return AppendInternal(structure, length, value, visited, depth);

				default:
					return false;
			}
		}

		// An INTERNAL structure has a link count (short) at 12 and links of 16 bytes from 16, each the end
		// offset (long), page id (int), file id (short) and slot (short) of a part.
		private bool AppendInternal(byte[] structure, long length, MemoryStream value, HashSet<(PagePointer, short)> visited, int depth)
		{
			short count = structure.Length >= 16 ? BitConverter.ToInt16(structure, 12) : (short)0;
			if (count < 1 || 16 + count * 16 > structure.Length)
				return false;

			var links = new List<Link>();
			for (int i = 16; i < 16 + count * 16; i += 16)
				links.Add(new Link(BitConverter.ToInt64(structure, i), PointerAt(structure, i + 8), BitConverter.ToInt16(structure, i + 14)));

			return links[^1].End == length && AppendLinks(links, value, visited, depth + 1);
		}

		// Returns the LOB structure in the given slot: the record after its 4-byte header, or null if the
		// slot was read before or holds no LOB record of this allocation unit.
		private byte[] ReadStructure(PagePointer pointer, short slot, HashSet<(PagePointer, short)> visited)
		{
			if (allocationUnitID == 0 || !visited.Add((pointer, slot)))
				return null;

			byte[] bytes;
			try
			{
				bytes = pages.GetBytes(pointer);
			}
			catch (Exception e) when (e is IOException || e is ArgumentException)
			{
				return null;
			}

			if (bytes.Length != DataFilePageSource.PageSize)
				return null;

			var header = new RawPage(pointer.PageID, bytes).Header;
			if ((header.Type != PageType.TextMix && header.Type != PageType.TextTree)
				|| Pages.AllocationUnitID(header) != allocationUnitID || slot < 0 || slot >= header.SlotCnt)
				return null;

			// The slot array grows backwards from the end of the page.
			int offset = BitConverter.ToInt16(bytes, bytes.Length - 2 - slot * 2);
			if (offset < 96 || offset + 4 > bytes.Length || (RecordType)((bytes[offset] & 0x0E) >> 1) != RecordType.BlobFragment)
				return null;

			// Bytes 2-3 hold the record length; a structure has at least the blob id and the type.
			int length = BitConverter.ToInt16(bytes, offset + 2);
			if (length < 4 + 10 || offset + length > bytes.Length)
				return null;

			return bytes.AsSpan(offset + 4, length - 4).ToArray();
		}

		private static PagePointer PointerAt(ReadOnlySpan<byte> bytes, int offset)
		{
			return new PagePointer(BitConverter.ToInt16(bytes.Slice(offset + 4)), BitConverter.ToInt32(bytes.Slice(offset)));
		}
	}
}

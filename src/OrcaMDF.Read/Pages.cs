using OrcaMDF.Framework;
using OrcaMDF.RawCore;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace OrcaMDF.Read
{
	/// <summary>A page, by its file id and page id.</summary>
	public readonly record struct PagePointer(short FileID, int PageID)
	{
		public bool IsNull => PageID == 0 && FileID == 0;

		internal static PagePointer FromBytes(byte[] bytes, int offset)
		{
			return new PagePointer(BitConverter.ToInt16(bytes, offset + 4), BitConverter.ToInt32(bytes, offset));
		}
	}

	/// <summary>
	/// A page with its bytes, which RawPage keeps internal.
	/// </summary>
	internal class DataPage : RawPage
	{
		public byte[] Bytes { get; }

		/// <summary>The pointer the page was read through, which a damaged header cannot change.</summary>
		public PagePointer Pointer { get; }

		public PageVerification Verification { get; }

		public DataPage(PagePointer pointer, byte[] bytes)
			: base(pointer.PageID, bytes)
		{
			Bytes = bytes;
			Pointer = pointer;
			Verification = PageChecksum.Verify(bytes);
		}
	}

	/// <summary>
	/// Finds the pages of an allocation unit.
	/// </summary>
	internal class Pages
	{
		// Pages per GAM interval; an IAM page maps the extents of one interval.
		private const int GamInterval = 511232;

		private readonly IPageSource source;
		private readonly Dictionary<short, bool> files = new();
		private readonly HashSet<PagePointer> failed = new();

		/// <summary>The pages read so far that failed their checksum.</summary>
		public IReadOnlyCollection<PagePointer> Failed => failed;

		public Pages(IPageSource source)
		{
			this.source = source;
		}

		/// <summary>
		/// Whether the page source holds the data file, i.e. can give its first page.
		/// </summary>
		public bool HasFile(short fileID)
		{
			if (!files.TryGetValue(fileID, out bool present))
			{
				try
				{
					source.GetPage(fileID, 0);
					present = true;
				}
				catch (Exception e) when (e is ArgumentException or IOException)
				{
					present = false;
				}

				files[fileID] = present;
			}

			return present;
		}

		public DataPage Get(PagePointer pointer)
		{
			var page = new DataPage(pointer, GetBytes(pointer));

			if (page.Verification == PageVerification.Failed)
				failed.Add(pointer);

			return page;
		}

		public byte[] GetBytes(PagePointer pointer)
		{
			return source.GetPage(pointer.FileID, pointer.PageID);
		}

		/// <summary>
		/// Follows the next-page links of one index level, starting at the given page.
		/// A link back to a page already read means the file is damaged. A link into a data file the page
		/// source does not hold ends the chain; missing, if given, gets the page.
		/// </summary>
		public IEnumerable<DataPage> Linked(PagePointer first, Action<PagePointer> missing = null)
		{
			var pointer = first;
			var visited = new HashSet<PagePointer>();

			while (!pointer.IsNull)
			{
				if (!visited.Add(pointer))
					throw new InvalidDataException("The page chain from " + first + " loops back to " + pointer + ".");

				if (missing != null && !HasFile(pointer.FileID))
				{
					missing(pointer);
					yield break;
				}

				var page = Get(pointer);
				yield return page;

				pointer = new PagePointer(page.Header.NextPageFileID, page.Header.NextPageID);
			}
		}

		/// <summary>
		/// Returns the data pages of an allocation unit, found through its IAM chain. The pages it allocates
		/// in data files the page source does not hold are passed to missing, if given, and are not read.
		/// An IAM page in such a file ends the chain: the pages that it and every later IAM page list are
		/// neither read nor passed to missing.
		/// </summary>
		public IEnumerable<DataPage> DataPages(PagePointer firstIam, long allocationUnitID, Action<PagePointer> missing = null)
		{
			foreach (var iam in Linked(firstIam, missing))
			{
				var records = iam.Records.ToList();
				byte[] header = records[0].FixedLengthData.ToArray();
				byte[] bitmap = records[1].FixedLengthData.ToArray();

				var startPage = PagePointer.FromBytes(header, 36);

				var pointers = Enumerable.Range(0, 8)
					.Select(i => PagePointer.FromBytes(header, 42 + i * 6))
					.Where(x => !x.IsNull)
					.ToList();

				for (int extent = 0; extent < bitmap.Length * 8; extent++)
				{
					if ((bitmap[extent / 8] & (1 << (extent % 8))) == 0)
						continue;

					int firstPageID = startPage.PageID / GamInterval * GamInterval + extent * 8;
					pointers.AddRange(Enumerable.Range(firstPageID, 8).Select(x => new PagePointer(startPage.FileID, x)));
				}

				foreach (var pointer in pointers)
				{
					if (missing != null && !HasFile(pointer.FileID))
					{
						missing(pointer);
						continue;
					}

					var page = Get(pointer);

					if (page.Header.Type == PageType.Data && AllocationUnitID(page.Header) == allocationUnitID)
						yield return page;
				}
			}
		}

		/// <summary>
		/// The page header stores the allocation unit id split into m_objId and m_indexId.
		/// </summary>
		public static long AllocationUnitID(RawPageHeader header)
		{
			return ((long)(ushort)header.IndexID << 48) | ((long)(uint)header.ObjectID << 16);
		}
	}
}

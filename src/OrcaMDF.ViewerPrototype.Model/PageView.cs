// PROTOTYPE (branch prototype/wpf-viewer): throwaway code, never merges.
using OrcaMDF.Framework;
using OrcaMDF.RawCore;
using OrcaMDF.RawCore.Records;
using OrcaMDF.Read;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace OrcaMDF.ViewerPrototype.Model
{
	public enum FieldKind
	{
		None,
		PageHeader,
		SlotArray,
		OtherRecord,
		RecordHeader,
		FixedData,
		NullBitmap,
		VarOffsets,
		VarValue,
		Column,
		ColumnProblem,
		Selected,
	}

	/// <summary>A marked byte range of a page, with offsets from the page start.</summary>
	public record Field(int Start, int Length, FieldKind Kind, string Label)
	{
		public int End => Start + Length;
		public override string ToString() => $"{Start,4}..{End - 1,4}  {Kind,-12} {Label}";
	}

	public record SlotInfo(int Slot, int Offset, string RecordType)
	{
		public override string ToString() => $"Slot {Slot,3} @ {Offset,4}  {RecordType}";
	}

	public record ByteCell(string Hex, FieldKind Kind, string Label);

	public record HexLine(string Offset, IReadOnlyList<ByteCell> Cells, string Ascii);

	public class PageView
	{
		private const int PageSize = 8192;
		private const int HeaderSize = 96;

		private readonly RawPage page;

		public short FileID { get; }
		public int PageID { get; }
		public byte[] Bytes { get; }
		public RawPageHeader Header => page.Header;
		public IReadOnlyList<SlotInfo> Slots { get; }

		public PageView(short fileID, int pageID, byte[] bytes)
		{
			FileID = fileID;
			PageID = pageID;
			Bytes = bytes;
			page = new RawPage(pageID, bytes);

			int slotCount = Math.Clamp((int)page.Header.SlotCnt, 0, (PageSize - HeaderSize) / 2);
			Slots = page.SlotArray.Take(slotCount)
				.Select((offset, i) => new SlotInfo(i, offset, offset >= HeaderSize && offset < PageSize ? ((RecordType)((bytes[offset] & 0x0E) >> 1)).ToString() : "bad offset"))
				.ToList();
		}

		/// <summary>The header fields RawCore parses, by name.</summary>
		public IReadOnlyList<KeyValuePair<string, string>> HeaderFields()
		{
			return typeof(RawPageHeader).GetProperties()
				.Where(p => p.Name != nameof(RawPageHeader.RawBytes))
				.Select(p =>
				{
					string text;
					try
					{
						var value = p.GetValue(page.Header);
						text = value is ArraySegment<byte> seg ? Convert.ToHexString(seg.ToArray()) : value?.ToString();
					}
					catch (Exception ex)
					{
						text = "error: " + ex.GetType().Name;
					}
					return new KeyValuePair<string, string>(p.Name, text);
				})
				.ToList();
		}

		/// <summary>
		/// The fields of the record in a slot. With a table, the fixed-length and variable-length
		/// parts are split per column and carry the decoded value and its status.
		/// </summary>
		public IReadOnlyList<Field> RecordFields(int slot, TableInfo table)
		{
			var fields = new List<Field>();
			if (slot < 0 || slot >= Slots.Count)
				return fields;

			var record = page.Records.ElementAt(slot);
			int start = Slots[slot].Offset;

			if (record is not RawPrimaryRecord primary)
			{
				fields.Add(new Field(start, 4, FieldKind.RecordHeader, $"{record.Type} record (not split further)"));
				return fields;
			}

			fields.Add(new Field(start, 1, FieldKind.RecordHeader, $"Status A: {record.Type}, null bitmap {record.HasNullBitmap}, var columns {record.HasVariableLengthColumns}, versioning {record.HasVersioningInformation}"));
			fields.Add(new Field(start + 1, 1, FieldKind.RecordHeader, "Status B"));
			fields.Add(new Field(start + 2, 2, FieldKind.RecordHeader, $"End of fixed-length data: {primary.FixedLengthSize + 4}"));
			fields.Add(new Field(primary.FixedLengthData.Offset, primary.FixedLengthData.Count, FieldKind.FixedData, $"Fixed-length data, {primary.FixedLengthData.Count} bytes"));

			var bitmap = primary.NullBitmapRawBytes; // API GAP: NullBitmapRawBytes is internal (derivable, though).
			fields.Add(new Field(bitmap.Offset - 2, 2, FieldKind.NullBitmap, $"Null bitmap column count: {primary.NullBitmapColumnCount}"));
			fields.Add(new Field(bitmap.Offset, bitmap.Count, FieldKind.NullBitmap, "Null bitmap"));

			if (primary.HasVariableLengthColumns && primary.VariableLengthOffsetArray != null)
			{
				int countOffset = bitmap.Offset + bitmap.Count;
				int n = primary.VariableLengthOffsetArray.Count;
				fields.Add(new Field(countOffset, 2, FieldKind.VarOffsets, $"Variable-length columns: {n}"));
				fields.Add(new Field(countOffset + 2, 2 * n, FieldKind.VarOffsets, "Offset array: " + string.Join(", ", primary.VariableLengthOffsetArray)));
				for (int i = 0; i < n; i++)
				{
					var v = primary.VariableLengthOffsetValues[i];
					fields.Add(new Field(v.Offset, Math.Max(v.Count, 0), FieldKind.VarValue, $"Variable value {i + 1}, {v.Count} bytes"));
				}
			}

			if (table != null)
				fields.AddRange(ColumnFields(primary, start, table));

			return fields;
		}

		private static IEnumerable<Field> ColumnFields(RawPrimaryRecord primary, int recordStart, TableInfo table)
		{
			ColumnValue[] values;
			try
			{
				values = RecordDecoder.Decode(primary, table); // API GAP: RecordDecoder is internal.
			}
			catch (Exception ex)
			{
				yield break;
			}

			for (int i = 0; i < table.Columns.Count; i++)
			{
				var column = table.Columns[i];
				var value = values[i];
				var kind = value.Status is ValueStatus.Ok or ValueStatus.Null ? FieldKind.Column : FieldKind.ColumnProblem;
				string label = $"{column.Name} {column.TypeName} = {Show(value)}";

				// API GAP: LeafOffset (where the value is in the record) is internal.
				if (column.LeafOffset > 0)
				{
					int length = column.SystemTypeID == SystemTypes.Bit ? 1 : column.MaxLength;
					yield return new Field(recordStart + column.LeafOffset, length, kind, label);
				}
				else
				{
					int index = -column.LeafOffset - 1;
					var vals = primary.VariableLengthOffsetValues;
					if (vals != null && index < vals.Count)
						yield return new Field(vals[index].Offset, Math.Max(vals[index].Count, 0), kind, label);
				}
			}
		}

		public static string Show(ColumnValue value) => value.Status switch
		{
			ValueStatus.Ok => value.Value is byte[] b ? "0x" + Convert.ToHexString(b) : Convert.ToString(value.Value, System.Globalization.CultureInfo.InvariantCulture),
			ValueStatus.Null => "NULL",
			_ => "<" + value.Status + ">",
		};

		/// <summary>
		/// The page as hex lines of 16 bytes. Each byte gets the kind of the most specific field that
		/// covers it: later fields in the list win, so pass the record's fields last.
		/// </summary>
		public IReadOnlyList<HexLine> HexLines(IEnumerable<Field> recordFields)
		{
			var kinds = new FieldKind[Bytes.Length];
			var labels = new string[Bytes.Length];

			void Mark(Field f)
			{
				for (int i = Math.Max(f.Start, 0); i < Math.Min(f.End, Bytes.Length); i++)
				{
					kinds[i] = f.Kind;
					labels[i] = f.Label;
				}
			}

			Mark(new Field(0, HeaderSize, FieldKind.PageHeader, "Page header"));
			Mark(new Field(PageSize - 2 * Slots.Count, 2 * Slots.Count, FieldKind.SlotArray, "Slot array"));
			foreach (var s in Slots)
				if (s.Offset >= HeaderSize && s.Offset < PageSize)
					Mark(new Field(s.Offset, 1, FieldKind.OtherRecord, $"Slot {s.Slot}: {s.RecordType}"));
			foreach (var f in recordFields)
				Mark(f);

			var lines = new List<HexLine>(Bytes.Length / 16);
			for (int line = 0; line < Bytes.Length; line += 16)
			{
				var cells = new ByteCell[16];
				var ascii = new StringBuilder(16);
				for (int i = 0; i < 16; i++)
				{
					byte b = Bytes[line + i];
					cells[i] = new ByteCell(b.ToString("X2"), kinds[line + i], labels[line + i]);
					ascii.Append(b >= 32 && b < 127 ? (char)b : '.');
				}
				lines.Add(new HexLine(line.ToString("X4"), cells, ascii.ToString()));
			}
			return lines;
		}
	}
}

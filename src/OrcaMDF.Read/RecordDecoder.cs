using OrcaMDF.Framework.SCSU;
using OrcaMDF.RawCore.Records;
using System;
using System.Collections.Generic;
using System.Data.SqlTypes;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Xml;

namespace OrcaMDF.Read
{
	/// <summary>
	/// Decodes the values of a data record, uncompressed or ROW-compressed, by the column layout from
	/// sys.sysrscols.
	/// </summary>
	internal static class RecordDecoder
	{
		// Fixed-length data starts after the status bytes and the 2-byte null bitmap offset.
		private const int RecordHeaderLength = 4;

		/// <param name="forwarded">The record is a forwarded record, whose last variable-length entry is its
		/// back pointer and holds no column value.</param>
		public static ColumnValue[] Decode(RawPrimaryRecord record, IReadOnlyList<ColumnInfo> columns, LobReader lobs, LobReader rowOverflow, bool forwarded = false)
		{
			byte[] fixedData = record.FixedLengthData.ToArray();
			var values = record.VariableLengthOffsetValues;
			int valueCount = (values?.Count ?? 0) - (forwarded ? 1 : 0);
			var sparse = columns.Any(x => x.IsSparse) ? SparseVector(record, columns, valueCount) : null;

			var decoded = columns.Select(column =>
			{
				if (column.IsColumnSet)
					return default;

				if (column.IsComputed)
					return new ColumnValue(null, ValueStatus.UnsupportedType);

				if (column.IsSparse)
					return DecodeSparse(column, sparse);

				// A column added after the record was written is not in it.
				if (record.HasNullBitmap && column.LeafNullBit > record.NullBitmapColumnCount)
					return MissingValue(column);

				if (IsNull(record, column))
					return new ColumnValue(null, ValueStatus.Null);

				if (column.LeafOffset > 0)
				{
					int offset = column.LeafOffset - RecordHeaderLength;

					if (column.SystemTypeID == SystemTypes.Bit)
						return Ok((fixedData[offset] & (1 << column.LeafBitPosition)) != 0);

					return DecodeFixed(column, fixedData.AsSpan(offset));
				}

				// A negative offset is the 1-based index into the variable-length offset array. Trailing
				// entries can be missing from the record; such a value is empty, or NULL by the null bitmap.
				int index = -column.LeafOffset - 1;
				byte[] bytes = index < valueCount ? values[index].ToArray() : Array.Empty<byte>();

				// The high bit of the offset marks a complex column, e.g. a pointer to the value's LOB pages.
				if (index < valueCount && record.VariableLengthOffsetArray[index] < 0)
					return DecodeComplex(column, bytes, lobs, rowOverflow);

				return DecodeVariable(column, bytes);
			}).ToArray();

			for (int i = 0; i < columns.Count; i++)
				if (columns[i].IsColumnSet)
					decoded[i] = ColumnSet(columns, decoded);

			return decoded;
		}

		// The default the column was added with, if it was added with one as a metadata-only change, else NULL. A
		// default whose base type is not the column's is not verified.
		private static ColumnValue MissingValue(ColumnInfo column)
		{
			if (column.Default != null)
				return DecodeVariant(column.Default).Value is VariantValue value && value.BaseType == column.TypeName ? Ok(value.Value) : Unreadable();

			return column.IsNullable ? new ColumnValue(null, ValueStatus.Null) : Unreadable();
		}

		// The sparse vector is the last variable-length entry, a complex column. The NULLs at the end of the other
		// variable-length columns are left out before it, so it can sit at the index of a NULL column. A record whose
		// last entry is the value of a column that is not sparse has no sparse value. Null if it cannot be read.
		private static Dictionary<int, byte[]> SparseVector(RawPrimaryRecord record, IReadOnlyList<ColumnInfo> columns, int valueCount)
		{
			int index = valueCount - 1;
			var column = columns.FirstOrDefault(x => !x.IsSparse && x.LeafOffset == -(index + 1));

			if (index < 0 || column != null && !IsNull(record, column) || record.VariableLengthOffsetArray[index] >= 0)
				return new Dictionary<int, byte[]>();

			return ParseSparseVector(record.VariableLengthOffsetValues[index].ToArray());
		}

		// NULL by the null bitmap, or not in the record, as it was added after the record was written.
		private static bool IsNull(RawPrimaryRecord record, ColumnInfo column)
		{
			return column.LeafNullBit > 0 && record.HasNullBitmap
				&& (column.LeafNullBit > record.NullBitmapColumnCount || record.NullBitmap[column.LeafNullBit - 1]);
		}

		// The complex column id 5, the number of values, their column ids, the end of each value from the start of
		// the vector, then the values.
		private static Dictionary<int, byte[]> ParseSparseVector(byte[] vector)
		{
			if (vector.Length < 4 || BitConverter.ToInt16(vector, 0) != 5)
				return null;

			int count = BitConverter.ToInt16(vector, 2);
			int start = 4 + 4 * count;

			if (count < 0 || start > vector.Length)
				return null;

			var values = new Dictionary<int, byte[]>();

			for (int i = 0; i < count; i++)
			{
				int columnID = BitConverter.ToInt16(vector, 4 + 2 * i);
				int end = BitConverter.ToUInt16(vector, 4 + 2 * count + 2 * i);

				if (end < start || end > vector.Length || !values.TryAdd(columnID, vector[start..end]))
					return null;

				start = end;
			}

			return values;
		}

		// Only the types the fixtures hold in a sparse vector are verified.
		private static ColumnValue DecodeSparse(ColumnInfo column, Dictionary<int, byte[]> vector)
		{
			if (vector == null)
				return Unreadable();

			if (!vector.TryGetValue(column.ColumnID, out var bytes))
				return new ColumnValue(null, ValueStatus.Null);

			if (column.MaxLength == -1)
				return new ColumnValue(null, ValueStatus.UnsupportedType);

			switch (column.SystemTypeID)
			{
				case SystemTypes.Bit:
					return bytes.Length == 1 && bytes[0] <= 1 ? Ok(bytes[0] == 1) : Unreadable();

				case SystemTypes.Int:
				case SystemTypes.BigInt:
				case SystemTypes.Decimal:
				case SystemTypes.Numeric:
				case SystemTypes.Date:
				case SystemTypes.DateTime2:
					// A fixed-length value has the column's length.
					return bytes.Length == column.MaxLength ? DecodeFixed(column, bytes) : Unreadable();

				case SystemTypes.VarChar:
				case SystemTypes.NVarChar:
				case SystemTypes.VarBinary:
					return bytes.Length <= column.MaxLength ? DecodeVariable(column, bytes) : Unreadable();

				default:
					return new ColumnValue(null, ValueStatus.UnsupportedType);
			}
		}

		// The column set as SELECT gives it: an element per non-NULL sparse column, in column order, with the
		// value as its text; NULL if there is none. Only the value types the fixtures verify are formatted.
		private static ColumnValue ColumnSet(IReadOnlyList<ColumnInfo> columns, ColumnValue[] values)
		{
			var xml = new StringBuilder();

			for (int i = 0; i < columns.Count; i++)
			{
				if (!columns[i].IsSparse || values[i].Status == ValueStatus.Null)
					continue;

				if (values[i].Status != ValueStatus.Ok)
					return new ColumnValue(null, values[i].Status);

				string name = columns[i].Name;
				string text = ColumnSetText(columns[i], values[i].Value);

				// A name that is not an XML name would be encoded, which is not verified.
				if (text == null || XmlConvert.EncodeLocalName(name) != name)
					return new ColumnValue(null, ValueStatus.UnsupportedType);

				xml.Append('<').Append(name).Append('>').Append(text).Append("</").Append(name).Append('>');
			}

			return xml.Length == 0 ? new ColumnValue(null, ValueStatus.Null) : Ok(xml.ToString());
		}

		private static string ColumnSetText(ColumnInfo column, object value)
		{
			switch (column.SystemTypeID)
			{
				case SystemTypes.Int:
					return ((int)value).ToString(CultureInfo.InvariantCulture);

				case SystemTypes.Decimal:
				case SystemTypes.Numeric:
					// A decimal keeps the column's scale; a SqlDecimal too large for it is not verified.
					return value is decimal d ? d.ToString(CultureInfo.InvariantCulture) : null;

				case SystemTypes.Date:
					return ((DateTime)value).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

				case SystemTypes.VarChar:
					// Control characters would be escaped too, which is not verified.
					string s = (string)value;
					return s.Any(char.IsControl) ? null : s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

				default:
					return null;
			}
		}

		// In a ROW- or PAGE-compressed record, the negative offset is the 1-based index into the CD array.
		// A record on a PAGE-compressed page refers to the page's compression info, if it has any.
		public static ColumnValue[] Decode(CompressedRecord record, IReadOnlyList<ColumnInfo> columns, CompressionInfo info = null)
		{
			return columns.Select(column =>
			{
				if (column.IsComputed)
					return new ColumnValue(null, ValueStatus.UnsupportedType);

				if (column.LeafOffset >= 0)
					throw new InvalidDataException("Column " + column.Name + " has no CD array index.");

				int index = -column.LeafOffset - 1;

				// Columns past the CD array, e.g. added after the row was written, are not verified.
				if (index >= record.ColumnCount)
					return Unreadable();

				byte description = record.Description(index);

				switch (description)
				{
					case CompressedRecord.Null:
						return new ColumnValue(null, ValueStatus.Null);

					case CompressedRecord.TrueBit:
						return column.SystemTypeID == SystemTypes.Bit ? Ok(true) : Unreadable();

					case > CompressedRecord.PageSymbol:
						// 0xD to 0xF are not used.
						return Unreadable();
				}

				if (record.IsComplex(index))
					// e.g. a row-overflow or LOB pointer, which is not verified in compressed records.
					return new ColumnValue(null, ValueStatus.UnsupportedType);

				byte[] stored = record.Value(index);

				if (description == CompressedRecord.PageSymbol)
				{
					stored = info?.Entry(stored[0]);
					if (stored == null)
						return Unreadable();
				}

				byte[] anchor = info?.Anchor(index);

				if (anchor != null)
				{
					// With an anchor value, empty is the anchor value; any other value starts with the number of
					// bytes it shares with the anchor value, then the rest. A count of 0x80 and more is not verified.
					if (description == CompressedRecord.Empty)
						stored = anchor;
					else if (stored.Length == 0 || stored[0] >= 0x80 || stored[0] > anchor.Length)
						return Unreadable();
					else
						stored = anchor.Take(stored[0]).Concat(stored.Skip(1)).ToArray();
				}

				return DecodeCompressed(column, stored);
			}).ToArray();
		}

		// ROW and PAGE compression store integers, and datetime as one 8-byte integer, in as few bytes as needed;
		// decimal as vardecimal; nvarchar with Unicode compression; the other types verified here as they
		// are uncompressed. Other types are not verified in ROW-compressed records yet.
		private static ColumnValue DecodeCompressed(ColumnInfo column, byte[] bytes)
		{
			switch (column.SystemTypeID)
			{
				case SystemTypes.Bit:
					// A true bit is a CD description of its own; false is empty.
					return bytes.Length == 0 ? Ok(false) : Unreadable();

				case SystemTypes.Int:
					return bytes.Length <= 4 ? Ok((int)CompressedInteger(bytes)) : Unreadable();

				case SystemTypes.BigInt:
					return bytes.Length <= 8 ? Ok(CompressedInteger(bytes)) : Unreadable();

				case SystemTypes.DateTime:
					if (bytes.Length > 8)
						return Unreadable();

					// Days since 1900-01-01 in the high 4 bytes, ticks of 1/300 s in the low 4 bytes.
					long value = CompressedInteger(bytes);
					return DecodeDateTime((int)(value >> 32), (int)value);

				case SystemTypes.Decimal:
				case SystemTypes.Numeric:
					return DecodeVarDecimal(column, bytes);

				case SystemTypes.UniqueIdentifier:
					return bytes.Length == 16 ? Ok(new Guid(bytes)) : Unreadable();

				case SystemTypes.DateTime2:
					return bytes.Length == TimeLength(column.Scale) + 3 ? DecodeDateTime2(column.Scale, bytes) : Unreadable();

				case SystemTypes.VarChar:
					return DecodeVariable(column, bytes);

				case SystemTypes.NVarChar:
					// Unicode compression (SCSU) gives an odd length, if need be with a trailing SC0 tag; a value
					// it would not make shorter is stored as UTF-16, with an even length.
					if (bytes.Length % 2 == 0)
						return DecodeVariable(column, bytes);

					try
					{
						return Ok(new ScsuExpander().Expand(bytes));
					}
					catch (Exception)
					{
						return Unreadable();
					}

				default:
					return new ColumnValue(null, ValueStatus.UnsupportedType);
			}
		}

		// Big-endian, with the sign bit flipped; no bytes is 0.
		private static long CompressedInteger(ReadOnlySpan<byte> bytes)
		{
			if (bytes.Length == 0)
				return 0;

			ulong value = 0;
			foreach (byte b in bytes)
				value = value << 8 | b;

			int bits = bytes.Length * 8;
			value ^= 1UL << (bits - 1);

			// Sign-extends the value from its stored width.
			return (long)(value << (64 - bits)) >> (64 - bits);
		}

		// vardecimal: a byte with the sign (0x80 for positive) and the exponent biased by 64, then the digits
		// in groups of three, 10 bits each, most significant first. The value is d.ddd × 10^exponent.
		// Trailing zero bits can be left out; no bytes is 0.
		private static ColumnValue DecodeVarDecimal(ColumnInfo column, byte[] bytes)
		{
			if (bytes.Length == 0)
				return DecimalValue(column, true, BigInteger.Zero);

			bool positive = (bytes[0] & 0x80) != 0;
			int exponent = (bytes[0] & 0x7F) - 64;
			int bits = (bytes.Length - 1) * 8;
			int groups = (bits + 9) / 10;

			BigInteger digits = 0;

			for (int group = 0; group < groups; group++)
			{
				int chunk = 0;

				for (int bit = group * 10; bit < group * 10 + 10; bit++)
					chunk = chunk << 1 | (bit < bits ? (bytes[1 + bit / 8] >> (7 - bit % 8)) & 1 : 0);

				if (chunk > 999)
					return Unreadable();

				digits = digits * 1000 + chunk;
			}

			// The value in units of 10^-scale: digits × 10^(exponent + 1 − 3 × groups + scale).
			int shift = exponent + 1 - 3 * groups + column.Scale;
			BigInteger unscaled;

			if (shift >= 0)
				unscaled = digits * BigInteger.Pow(10, shift);
			else
			{
				unscaled = BigInteger.DivRem(digits, BigInteger.Pow(10, -shift), out var remainder);
				if (!remainder.IsZero)
					return Unreadable();
			}

			if (unscaled >= BigInteger.Pow(10, column.Precision))
				return Unreadable();

			return DecimalValue(column, positive, unscaled);
		}

		private static ColumnValue DecimalValue(ColumnInfo column, bool positive, BigInteger unscaled)
		{
			var bytes = new byte[16];
			unscaled.TryWriteBytes(bytes, out _, isUnsigned: true);

			var ints = Enumerable.Range(0, 4).Select(i => BitConverter.ToInt32(bytes, i * 4)).ToArray();

			return DecimalValue(new SqlDecimal(column.Precision, column.Scale, positive, ints));
		}

		private static ColumnValue DecodeFixed(ColumnInfo column, ReadOnlySpan<byte> data)
		{
			switch (column.SystemTypeID)
			{
				case SystemTypes.TinyInt:
					return Ok(data[0]);

				case SystemTypes.SmallInt:
					return Ok(BitConverter.ToInt16(data));

				case SystemTypes.Int:
					return Ok(BitConverter.ToInt32(data));

				case SystemTypes.BigInt:
					return Ok(BitConverter.ToInt64(data));

				case SystemTypes.Real:
					return Ok(BitConverter.ToSingle(data));

				case SystemTypes.Float:
					return Ok(BitConverter.ToDouble(data));

				case SystemTypes.Money:
					// Units of 1/10000.
					return Ok(MoneyValue(BitConverter.ToInt64(data)));

				case SystemTypes.SmallMoney:
					return Ok(MoneyValue(BitConverter.ToInt32(data)));

				case SystemTypes.SmallDateTime:
					return DecodeSmallDateTime(data);

				case SystemTypes.Char:
				case SystemTypes.NChar:
					// Padded with spaces to the column's length, which the value includes.
					return DecodeVariable(column, data.Slice(0, column.MaxLength).ToArray());

				case SystemTypes.Binary:
					return Ok(data.Slice(0, column.MaxLength).ToArray());

				case SystemTypes.UniqueIdentifier:
					return Ok(new Guid(data.Slice(0, 16)));

				case SystemTypes.DateTime:
					return DecodeDateTime(data);

				case SystemTypes.Decimal:
				case SystemTypes.Numeric:
					return DecodeDecimal(column, data);

				case SystemTypes.Date:
					return DecodeDate(data, out var date) ? Ok(date) : Unreadable();

				case SystemTypes.Time:
					return DecodeTime(column.Scale, data, out var time) ? Ok(time) : Unreadable();

				case SystemTypes.DateTime2:
					return DecodeDateTime2(column.Scale, data);

				case SystemTypes.DateTimeOffset:
					return DecodeDateTimeOffset(column.Scale, data);

				default:
					return new ColumnValue(null, ValueStatus.UnsupportedType);
			}
		}

		// text, ntext and image point to their value with a 16-byte text pointer, unless 'text in row' is
		// set; the (max) types, and text in row, with a BLOB inline root, complex column type 4. A value
		// pushed off a row longer than 8060 bytes has a row-overflow pointer, complex column type 2: the
		// same layout with one link, into the ROW_OVERFLOW_DATA pages.
		private static ColumnValue DecodeComplex(ColumnInfo column, byte[] pointer, LobReader lobs, LobReader rowOverflow)
		{
			bool textType = column.SystemTypeID is SystemTypes.Text or SystemTypes.NText or SystemTypes.Image;
			byte[] value;

			if (textType && pointer.Length == 16)
				value = lobs.ReadTextPointer(pointer);
			else if (pointer.Length > 0 && pointer[0] == 4)
				value = lobs.ReadInlineRoot(pointer);
			else if (pointer.Length == 24 && pointer[0] == 2)
				value = rowOverflow.ReadInlineRoot(pointer);
			else
				return new ColumnValue(null, ValueStatus.UnsupportedType);

			return value == null ? new ColumnValue(null, ValueStatus.LobMissing) : DecodeVariable(column, value);
		}

		private static ColumnValue DecodeVariable(ColumnInfo column, byte[] bytes)
		{
			switch (column.SystemTypeID)
			{
				case SystemTypes.VarChar:
				case SystemTypes.Char:
				case SystemTypes.Text:
					// The code page depends on the collation, which is not read yet. ASCII is the same in
					// every code page; any other byte cannot be decoded with certainty.
					if (bytes.Any(x => x > 0x7F))
						return new ColumnValue(null, ValueStatus.Unreadable);

					return Ok(Encoding.ASCII.GetString(bytes));

				case SystemTypes.NVarChar:
				case SystemTypes.NChar:
				case SystemTypes.NText:
					if (bytes.Length % 2 != 0)
						return new ColumnValue(null, ValueStatus.Unreadable);

					return Ok(Encoding.Unicode.GetString(bytes));

				case SystemTypes.VarBinary:
				case SystemTypes.Binary:
				case SystemTypes.Image:
					return Ok(bytes);

				case SystemTypes.Xml:
					string xml = BinaryXml.Decode(bytes);
					return xml == null ? Unreadable() : Ok(xml);

				case SystemTypes.SqlVariant:
					return DecodeVariant(bytes);

				default:
					return new ColumnValue(null, ValueStatus.UnsupportedType);
			}
		}

		private static ColumnValue DecodeDateTime(ReadOnlySpan<byte> data)
		{
			// Ticks of 1/300 s since midnight, then days since 1900-01-01.
			return DecodeDateTime(BitConverter.ToInt32(data.Slice(4)), BitConverter.ToInt32(data));
		}

		private static ColumnValue DecodeDateTime(int days, int ticks)
		{
			if (ticks < 0 || ticks >= 25920000 || days < -53690 || days > 2958463)
				return new ColumnValue(null, ValueStatus.Unreadable);

			// SQL Server shows the ticks rounded to milliseconds. ticks × 10 / 3 never ends in exactly .5,
			// so rounding up from two thirds is rounding to the nearest.
			long milliseconds = (ticks * 10L + 1) / 3;

			return Ok(new DateTime(1900, 1, 1).AddDays(days).AddMilliseconds(milliseconds));
		}

		// A sql_variant value: its base type id, the version 1, the base type's properties, then the value as
		// the base type stores it. A decimal value holds as many of its 4-byte groups as it needs.
		private static ColumnValue DecodeVariant(byte[] bytes)
		{
			if (bytes.Length < 2 || bytes[1] != 1)
				return Unreadable();

			byte type = bytes[0];
			short maxLength = 0;
			byte precision = 0, scale = 0;
			int propertiesLength;

			switch (type)
			{
				case SystemTypes.Decimal:
				case SystemTypes.Numeric:
					propertiesLength = 2;
					if (bytes.Length >= 4)
						(precision, scale) = (bytes[2], bytes[3]);
					break;

				case SystemTypes.VarBinary:
				case SystemTypes.Binary:
					propertiesLength = 2;
					if (bytes.Length >= 4)
						maxLength = BitConverter.ToInt16(bytes, 2);
					break;

				// The maximum length, then the collation.
				case SystemTypes.VarChar:
				case SystemTypes.Char:
				case SystemTypes.NVarChar:
				case SystemTypes.NChar:
					propertiesLength = 6;
					if (bytes.Length >= 4)
						maxLength = BitConverter.ToInt16(bytes, 2);
					break;

				case SystemTypes.Time:
				case SystemTypes.DateTime2:
				case SystemTypes.DateTimeOffset:
					propertiesLength = 1;
					if (bytes.Length >= 3)
						scale = bytes[2];
					break;

				default:
					propertiesLength = 0;
					break;
			}

			if (bytes.Length < 2 + propertiesLength)
				return Unreadable();

			var data = bytes.AsSpan(2 + propertiesLength);

			var column = new ColumnInfo(0, "", type, maxLength, precision, scale, true, 0, 0, 0);
			ColumnValue value;

			switch (type)
			{
				case SystemTypes.VarChar:
				case SystemTypes.Char:
				case SystemTypes.NVarChar:
				case SystemTypes.NChar:
				case SystemTypes.VarBinary:
				case SystemTypes.Binary:
					value = DecodeVariable(column, data.ToArray());
					break;

				case SystemTypes.Bit:
					value = data.Length == 1 ? Ok(data[0] != 0) : Unreadable();
					break;

				case SystemTypes.Decimal:
				case SystemTypes.Numeric:
					if (data.Length is not (5 or 9 or 13 or 17) || precision is < 1 or > 38 || scale > precision)
						return Unreadable();

					try
					{
						value = DecodeDecimal(column, data, (data.Length - 1) / 4);
					}
					catch (SqlTypeException)
					{
						// The value has more digits than the precision allows.
						return Unreadable();
					}
					break;

				default:
					int? length = FixedLength(type, scale);
					if (length == null)
						return new ColumnValue(null, ValueStatus.UnsupportedType);

					value = data.Length == length ? DecodeFixed(column, data) : Unreadable();
					break;
			}

			return value.Status == ValueStatus.Ok ? Ok(new VariantValue(column.TypeName, value.Value)) : value;
		}

		// The stored length of the fixed-length types DecodeFixed reads; null for any other type.
		private static int? FixedLength(byte type, byte scale)
		{
			return type switch
			{
				SystemTypes.TinyInt => 1,
				SystemTypes.SmallInt => 2,
				SystemTypes.Int or SystemTypes.Real or SystemTypes.SmallMoney or SystemTypes.SmallDateTime => 4,
				SystemTypes.BigInt or SystemTypes.Float or SystemTypes.Money or SystemTypes.DateTime => 8,
				SystemTypes.UniqueIdentifier => 16,
				SystemTypes.Date => 3,
				SystemTypes.Time when scale <= 7 => TimeLength(scale),
				SystemTypes.DateTime2 when scale <= 7 => TimeLength(scale) + 3,
				SystemTypes.DateTimeOffset when scale <= 7 => TimeLength(scale) + 5,
				_ => null
			};
		}

		private static decimal MoneyValue(long units)
		{
			return new decimal(units) / 10000;
		}

		// Minutes since midnight, then days since 1900-01-01, both unsigned shorts. Every day up to the last,
		// 2079-06-06, fits in an unsigned short.
		private static ColumnValue DecodeSmallDateTime(ReadOnlySpan<byte> data)
		{
			ushort minutes = BitConverter.ToUInt16(data);
			ushort days = BitConverter.ToUInt16(data.Slice(2));

			if (minutes >= 1440)
				return Unreadable();

			return Ok(new DateTime(1900, 1, 1).AddDays(days).AddMinutes(minutes));
		}

		// The time, then the date.
		private static ColumnValue DecodeDateTime2(byte scale, ReadOnlySpan<byte> data)
		{
			if (!DecodeTime(scale, data, out var time) || !DecodeDate(data.Slice(TimeLength(scale)), out var date))
				return Unreadable();

			return Ok(date + time);
		}

		// The time and the date in UTC, then the offset in minutes.
		private static ColumnValue DecodeDateTimeOffset(byte scale, ReadOnlySpan<byte> data)
		{
			int timeLength = TimeLength(scale);
			short offsetMinutes = BitConverter.ToInt16(data.Slice(timeLength + 3));

			if (!DecodeTime(scale, data, out var time) || !DecodeDate(data.Slice(timeLength), out var date)
				|| offsetMinutes < -840 || offsetMinutes > 840)
				return Unreadable();

			var offset = TimeSpan.FromMinutes(offsetMinutes);
			long localTicks = (date + time).Ticks + offset.Ticks;

			if (localTicks < 0 || localTicks > DateTime.MaxValue.Ticks)
				return Unreadable();

			return Ok(new DateTimeOffset(new DateTime(localTicks), offset));
		}

		// time(n) and the time part of datetime2(n) and datetimeoffset(n) store units of 10^-n seconds
		// since midnight in 3, 4 or 5 bytes.
		private static int TimeLength(byte scale)
		{
			return scale <= 2 ? 3 : scale <= 4 ? 4 : 5;
		}

		private static bool DecodeTime(byte scale, ReadOnlySpan<byte> data, out TimeSpan time)
		{
			time = default;

			if (scale > 7)
				return false;

			long units = 0;
			for (int i = TimeLength(scale) - 1; i >= 0; i--)
				units = units << 8 | data[i];

			long unitsPerSecond = (long)Math.Pow(10, scale);
			if (units >= 86400 * unitsPerSecond)
				return false;

			time = TimeSpan.FromTicks(units * (TimeSpan.TicksPerSecond / unitsPerSecond));
			return true;
		}

		// date stores days since 0001-01-01 in 3 bytes.
		private static bool DecodeDate(ReadOnlySpan<byte> data, out DateTime date)
		{
			int days = data[0] | data[1] << 8 | data[2] << 16;
			date = default;

			if (days > 3652058)
				return false;

			date = DateTime.MinValue.AddDays(days);
			return true;
		}

		private static ColumnValue DecodeDecimal(ColumnInfo column, ReadOnlySpan<byte> data)
		{
			return DecodeDecimal(column, data, column.Precision <= 9 ? 1 : column.Precision <= 19 ? 2 : column.Precision <= 28 ? 3 : 4);
		}

		private static ColumnValue DecodeDecimal(ColumnInfo column, ReadOnlySpan<byte> data, int intCount)
		{
			// A sign byte, then the value as 4, 8, 12 or 16 little-endian bytes.
			var ints = new int[4];

			for (int i = 0; i < intCount; i++)
				ints[i] = BitConverter.ToInt32(data.Slice(1 + i * 4));

			return DecimalValue(new SqlDecimal(column.Precision, column.Scale, data[0] == 1, ints));
		}

		private static ColumnValue DecimalValue(SqlDecimal value)
		{
			// System.Decimal holds up to 28-29 digits; larger values stay SqlDecimal.
			try
			{
				return Ok(value.Value);
			}
			catch (OverflowException)
			{
				return Ok(value);
			}
		}

		private static ColumnValue Unreadable()
		{
			return new ColumnValue(null, ValueStatus.Unreadable);
		}

		private static ColumnValue Ok(object value)
		{
			return new ColumnValue(value, ValueStatus.Ok);
		}
	}
}

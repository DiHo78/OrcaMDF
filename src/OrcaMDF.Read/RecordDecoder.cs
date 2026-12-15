using OrcaMDF.RawCore.Records;
using System;
using System.Data.SqlTypes;
using System.Linq;
using System.Text;

namespace OrcaMDF.Read
{
	/// <summary>
	/// Decodes the values of a data record by the column layout from sys.sysrscols.
	/// </summary>
	internal static class RecordDecoder
	{
		// Fixed-length data starts after the status bytes and the 2-byte null bitmap offset.
		private const int RecordHeaderLength = 4;

		public static ColumnValue[] Decode(RawPrimaryRecord record, TableInfo table, LobReader lobs)
		{
			byte[] fixedData = record.FixedLengthData.ToArray();

			return table.Columns.Select(column =>
			{
				if (column.LeafNullBit > 0 && record.HasNullBitmap && record.NullBitmap[column.LeafNullBit - 1])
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
				var values = record.VariableLengthOffsetValues;
				byte[] bytes = values != null && index < values.Count ? values[index].ToArray() : Array.Empty<byte>();

				// The high bit of the offset marks a complex column, e.g. a pointer to the value's LOB pages.
				if (values != null && index < values.Count && record.VariableLengthOffsetArray[index] < 0)
					return DecodeComplex(column, bytes, lobs);

				return DecodeVariable(column, bytes);
			}).ToArray();
		}

		private static ColumnValue DecodeFixed(ColumnInfo column, ReadOnlySpan<byte> data)
		{
			switch (column.SystemTypeID)
			{
				case SystemTypes.Int:
					return Ok(BitConverter.ToInt32(data));

				case SystemTypes.BigInt:
					return Ok(BitConverter.ToInt64(data));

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
		// set; the (max) types, and text in row, with a BLOB inline root, complex column type 4.
		private static ColumnValue DecodeComplex(ColumnInfo column, byte[] pointer, LobReader lobs)
		{
			bool textType = column.SystemTypeID is SystemTypes.Text or SystemTypes.NText or SystemTypes.Image;
			byte[] value;

			if (textType && pointer.Length == 16)
				value = lobs.ReadTextPointer(pointer);
			else if (pointer.Length > 0 && pointer[0] == 4)
				value = lobs.ReadInlineRoot(pointer);
			else
				// e.g. a row-overflow pointer, complex column type 2, which is not read yet.
				return new ColumnValue(null, ValueStatus.UnsupportedType);

			return value == null ? new ColumnValue(null, ValueStatus.LobMissing) : DecodeVariable(column, value);
		}

		private static ColumnValue DecodeVariable(ColumnInfo column, byte[] bytes)
		{
			switch (column.SystemTypeID)
			{
				case SystemTypes.VarChar:
				case SystemTypes.Text:
					// The code page depends on the collation, which is not read yet. ASCII is the same in
					// every code page; any other byte cannot be decoded with certainty.
					if (bytes.Any(x => x > 0x7F))
						return new ColumnValue(null, ValueStatus.Unreadable);

					return Ok(Encoding.ASCII.GetString(bytes));

				case SystemTypes.NVarChar:
				case SystemTypes.NText:
					if (bytes.Length % 2 != 0)
						return new ColumnValue(null, ValueStatus.Unreadable);

					return Ok(Encoding.Unicode.GetString(bytes));

				case SystemTypes.VarBinary:
				case SystemTypes.Image:
					return Ok(bytes);

				default:
					return new ColumnValue(null, ValueStatus.UnsupportedType);
			}
		}

		private static ColumnValue DecodeDateTime(ReadOnlySpan<byte> data)
		{
			// Ticks of 1/300 s since midnight, then days since 1900-01-01.
			int ticks = BitConverter.ToInt32(data);
			int days = BitConverter.ToInt32(data.Slice(4));

			if (ticks < 0 || ticks >= 25920000 || days < -53690 || days > 2958463)
				return new ColumnValue(null, ValueStatus.Unreadable);

			// SQL Server shows the ticks rounded to milliseconds. ticks × 10 / 3 never ends in exactly .5,
			// so rounding up from two thirds is rounding to the nearest.
			long milliseconds = (ticks * 10L + 1) / 3;

			return Ok(new DateTime(1900, 1, 1).AddDays(days).AddMilliseconds(milliseconds));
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
			// A sign byte, then the value as 4, 8, 12 or 16 little-endian bytes.
			int intCount = column.Precision <= 9 ? 1 : column.Precision <= 19 ? 2 : column.Precision <= 28 ? 3 : 4;
			var ints = new int[4];

			for (int i = 0; i < intCount; i++)
				ints[i] = BitConverter.ToInt32(data.Slice(1 + i * 4));

			var value = new SqlDecimal(column.Precision, column.Scale, data[0] == 1, ints);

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

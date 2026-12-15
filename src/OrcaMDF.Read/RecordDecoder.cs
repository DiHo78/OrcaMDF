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

		public static ColumnValue[] Decode(RawPrimaryRecord record, TableInfo table)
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

				default:
					return new ColumnValue(null, ValueStatus.UnsupportedType);
			}
		}

		private static ColumnValue DecodeVariable(ColumnInfo column, byte[] bytes)
		{
			switch (column.SystemTypeID)
			{
				case SystemTypes.VarChar:
					// The code page depends on the collation, which is not read yet. ASCII is the same in
					// every code page; any other byte cannot be decoded with certainty.
					if (bytes.Any(x => x > 0x7F))
						return new ColumnValue(null, ValueStatus.Unreadable);

					return Ok(Encoding.ASCII.GetString(bytes));

				case SystemTypes.NVarChar:
					if (bytes.Length % 2 != 0)
						return new ColumnValue(null, ValueStatus.Unreadable);

					return Ok(Encoding.Unicode.GetString(bytes));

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

		private static ColumnValue Ok(object value)
		{
			return new ColumnValue(value, ValueStatus.Ok);
		}
	}
}

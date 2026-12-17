using System;
using System.Collections.Generic;

namespace OrcaMDF.Read
{
	public enum ValueStatus
	{
		/// <summary>The value was decoded.</summary>
		Ok,

		/// <summary>The value is NULL.</summary>
		Null,

		/// <summary>The stored bytes cannot be decoded with certainty; no value is given.</summary>
		Unreadable,

		/// <summary>The column's type is not supported yet; no value is given.</summary>
		UnsupportedType,

		/// <summary>The value is stored off-row and its pages are missing or damaged.</summary>
		LobMissing,

		/// <summary>
		/// The value was decoded, as Ok or NULL, from a page that failed its checksum; it may be damaged.
		/// </summary>
		Suspect
	}

	/// <summary>
	/// A column value and its status. Value is null unless Status is Ok or Suspect; a Suspect value carries the
	/// decoded value, or null for a stored NULL.
	/// </summary>
	public readonly record struct ColumnValue(object Value, ValueStatus Status);

	/// <summary>
	/// A sql_variant value: its base type, e.g. "decimal(18,4)", and its value as a column of that type gives it.
	/// </summary>
	public sealed record VariantValue(string BaseType, object Value)
	{
		public bool Equals(VariantValue other)
		{
			return other != null && BaseType == other.BaseType
				&& (Value is byte[] bytes && other.Value is byte[] otherBytes ? bytes.AsSpan().SequenceEqual(otherBytes) : Equals(Value, other.Value));
		}

		public override int GetHashCode()
		{
			return BaseType.GetHashCode();
		}
	}

	public class Row
	{
		private readonly IReadOnlyList<ColumnInfo> columns;

		public IReadOnlyList<ColumnValue> Values { get; }

		internal Row(IReadOnlyList<ColumnInfo> columns, IReadOnlyList<ColumnValue> values)
		{
			this.columns = columns;
			Values = values;
		}

		public ColumnValue this[string columnName]
		{
			get
			{
				for (int i = 0; i < columns.Count; i++)
					if (columns[i].Name == columnName)
						return Values[i];

				throw new KeyNotFoundException("No column " + columnName);
			}
		}
	}
}

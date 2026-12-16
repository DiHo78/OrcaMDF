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
		LobMissing
	}

	/// <summary>
	/// A column value and its status. Value is null unless Status is Ok.
	/// </summary>
	public readonly record struct ColumnValue(object Value, ValueStatus Status);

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

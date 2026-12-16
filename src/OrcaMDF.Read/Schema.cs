using System.Collections.Generic;

namespace OrcaMDF.Read
{
	/// <summary>The data compression of a rowset, sys.sysrowsets.cmprlevel.</summary>
	internal enum Compression : byte
	{
		None = 0,
		Row = 1,
		Page = 2
	}

	public class TableInfo
	{
		public int ObjectID { get; }
		public string Name { get; }
		public IReadOnlyList<ColumnInfo> Columns { get; }

		internal long InRowAllocationUnitID { get; }
		internal PagePointer FirstIam { get; }

		/// <summary>The LOB_DATA allocation unit, or 0 if the table has none.</summary>
		internal long LobAllocationUnitID { get; }

		/// <summary>The ROW_OVERFLOW_DATA allocation unit, or 0 if the table has none.</summary>
		internal long RowOverflowAllocationUnitID { get; }

		internal Compression Compression { get; }

		internal TableInfo(int objectID, string name, IReadOnlyList<ColumnInfo> columns, long inRowAllocationUnitID, PagePointer firstIam,
			long lobAllocationUnitID, long rowOverflowAllocationUnitID, Compression compression)
		{
			Compression = compression;
			LobAllocationUnitID = lobAllocationUnitID;
			RowOverflowAllocationUnitID = rowOverflowAllocationUnitID;
			FirstIam = firstIam;
			ObjectID = objectID;
			Name = name;
			Columns = columns;
			InRowAllocationUnitID = inRowAllocationUnitID;
		}

		public override string ToString()
		{
			return Name;
		}
	}

	public class ColumnInfo
	{
		public int ColumnID { get; }
		public string Name { get; }

		/// <summary>The SQL Server type, e.g. "nvarchar(60)" or "decimal(18,4)".</summary>
		public string TypeName { get; }

		public byte SystemTypeID { get; }
		public short MaxLength { get; }
		public byte Precision { get; }
		public byte Scale { get; }
		public bool IsNullable { get; }

		// Where the value is in a record, from sys.sysrscols.
		internal short LeafOffset { get; }
		internal short LeafNullBit { get; }
		internal byte LeafBitPosition { get; }

		internal ColumnInfo(int columnID, string name, byte systemTypeID, short maxLength, byte precision, byte scale, bool isNullable,
			short leafOffset, short leafNullBit, byte leafBitPosition)
		{
			ColumnID = columnID;
			Name = name;
			SystemTypeID = systemTypeID;
			MaxLength = maxLength;
			Precision = precision;
			Scale = scale;
			IsNullable = isNullable;
			LeafOffset = leafOffset;
			LeafNullBit = leafNullBit;
			LeafBitPosition = leafBitPosition;
			TypeName = SystemTypes.Format(systemTypeID, maxLength, precision, scale);
		}

		public override string ToString()
		{
			return Name + " " + TypeName;
		}
	}
}

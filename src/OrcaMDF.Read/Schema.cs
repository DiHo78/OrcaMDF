using System;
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
		/// <summary>The columns, with the record layout of the first partition; none for an unreadable table.</summary>
		public IReadOnlyList<ColumnInfo> Columns => IsReadable ? Partitions[0].Columns : Array.Empty<ColumnInfo>();

		/// <summary>Why the table's catalog entry cannot be read; null for a readable table.</summary>
		public string Error { get; }

		/// <summary>Whether the table's catalog entry can be read. An unreadable table has no columns and no rows.</summary>
		public bool IsReadable => Error == null;

		/// <summary>The partitions in partition number order; a table that is not partitioned has one, an unreadable table none.</summary>
		internal IReadOnlyList<Partition> Partitions { get; }

		internal TableInfo(int objectID, string name, IReadOnlyList<Partition> partitions)
		{
			ObjectID = objectID;
			Name = name;
			Partitions = partitions;
		}

		internal TableInfo(int objectID, string name, string error)
		{
			ObjectID = objectID;
			Name = name;
			Partitions = Array.Empty<Partition>();
			Error = error;
		}

		public override string ToString()
		{
			return Name;
		}
	}

	/// <summary>
	/// One partition of a table: a rowset of its own, with its own allocation units and record layout.
	/// </summary>
	internal class Partition
	{
		/// <summary>The columns, with their offsets and null bits in this partition's records.</summary>
		public IReadOnlyList<ColumnInfo> Columns { get; }

		public long InRowAllocationUnitID { get; }

		/// <summary>The first IAM page of the IN_ROW_DATA allocation unit; null for a partition with no pages.</summary>
		public PagePointer FirstIam { get; }

		/// <summary>The LOB_DATA allocation unit, or 0 if the partition has none.</summary>
		public long LobAllocationUnitID { get; }

		/// <summary>The ROW_OVERFLOW_DATA allocation unit, or 0 if the partition has none.</summary>
		public long RowOverflowAllocationUnitID { get; }

		public Compression Compression { get; }

		public Partition(IReadOnlyList<ColumnInfo> columns, long inRowAllocationUnitID, PagePointer firstIam,
			long lobAllocationUnitID, long rowOverflowAllocationUnitID, Compression compression)
		{
			Columns = columns;
			InRowAllocationUnitID = inRowAllocationUnitID;
			FirstIam = firstIam;
			LobAllocationUnitID = lobAllocationUnitID;
			RowOverflowAllocationUnitID = rowOverflowAllocationUnitID;
			Compression = compression;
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

		/// <summary>A sparse column, whose values live in the record's sparse vector.</summary>
		internal bool IsSparse { get; }

		/// <summary>The column set of the sparse columns, which is not stored.</summary>
		internal bool IsColumnSet { get; }

		/// <summary>A computed column that is not persisted, so not stored.</summary>
		internal bool IsComputed { get; }

		/// <summary>
		/// The sql_variant of the default the column was added with as a metadata-only change, which records written
		/// before lack; null if there is none.
		/// </summary>
		internal byte[] Default { get; init; }

		internal ColumnInfo(int columnID, string name, byte systemTypeID, short maxLength, byte precision, byte scale, bool isNullable,
			short leafOffset, short leafNullBit, byte leafBitPosition, bool isSparse = false, bool isColumnSet = false, bool isComputed = false)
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
			IsSparse = isSparse;
			IsColumnSet = isColumnSet;
			IsComputed = isComputed;
			TypeName = SystemTypes.Format(systemTypeID, maxLength, precision, scale);
		}

		public override string ToString()
		{
			return Name + " " + TypeName;
		}
	}
}

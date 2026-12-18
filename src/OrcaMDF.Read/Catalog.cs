using OrcaMDF.RawCore;
using OrcaMDF.RawCore.Records;
using OrcaMDF.RawCore.Types;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace OrcaMDF.Read
{
	/// <summary>
	/// Reads the user tables and their columns from the system base tables.
	/// </summary>
	internal static class Catalog
	{
		private const byte InRowData = 1;
		private const byte LobData = 2;
		private const byte RowOverflowData = 3;

		// The allocation unit of sys.sysrowsets is fixed: object id 5, index id 0.
		private const long SysRowsetsAllocationUnitID = 5L << 16;

		private const int SysPruFilesID = 24;
		private const int SysSchObjsID = 34;
		private const int SysColParsID = 41;
		private const int SysRsColsID = 3;
		private const int SysSeObjValuesID = 9;

		// sys.sysseobjvalues.valclass of the default a column was added with as a metadata-only change.
		private const byte OutOfRowDefault = 1;

		// sys.syscolpars.status bits of a sparse column and of a column set, and of a computed column and a
		// persisted one.
		private const int SparseStatus = 0x1000000;
		private const int ColumnSetStatus = 0x2000000;
		private const int ComputedStatus = 0x10;
		private const int PersistedStatus = 0x40;

		// The leading columns of the base tables, in their physical order. Only these are read.
		private static readonly IRawType[] sysallocunits = {
			RawType.BigInt("auid"),
			RawType.TinyInt("type"),
			RawType.BigInt("ownerid"),
			RawType.Int("status"),
			RawType.SmallInt("fgid"),
			RawType.Binary("pgfirst", 6),
			RawType.Binary("pgroot", 6),
			RawType.Binary("pgfirstiam", 6)
		};

		private static readonly IRawType[] sysrowsets = {
			RawType.BigInt("rowsetid"),
			RawType.TinyInt("ownertype"),
			RawType.Int("idmajor"),
			RawType.Int("idminor"),
			RawType.Int("numpart"),
			RawType.Int("status"),
			RawType.SmallInt("fgidfs"),
			RawType.BigInt("rcrows"),
			RawType.TinyInt("cmprlevel")
		};

		private static readonly IRawType[] sysprufiles = {
			RawType.Int("dbfragid"),
			RawType.Int("fileid"),
			RawType.Int("grpid"),
			RawType.Int("status"),
			RawType.TinyInt("filetype")
		};

		private static readonly IRawType[] sysschobjs = {
			RawType.Int("id"),
			RawType.Sysname("name"),
			RawType.Int("nsid"),
			RawType.TinyInt("nsclass"),
			RawType.Int("status"),
			RawType.Char("type", 2)
		};

		private static readonly IRawType[] syscolpars = {
			RawType.Int("id"),
			RawType.SmallInt("number"),
			RawType.Int("colid"),
			RawType.Sysname("name"),
			RawType.TinyInt("xtype"),
			RawType.Int("utype"),
			RawType.SmallInt("length"),
			RawType.TinyInt("prec"),
			RawType.TinyInt("scale"),
			RawType.Int("collationid"),
			RawType.Int("status")
		};

		private static readonly IRawType[] sysrscols = {
			RawType.BigInt("rsid"),
			RawType.Int("rscolid"),
			RawType.Int("hbcolid"),
			RawType.BigInt("rcmodified"),
			RawType.Int("ti"),
			RawType.Int("cid"),
			RawType.SmallInt("ordkey"),
			RawType.SmallInt("maxinrowlen"),
			RawType.Int("status"),
			RawType.Int("offset"),
			RawType.Int("nullbit"),
			RawType.SmallInt("bitpos")
		};

		private static readonly IRawType[] sysseobjvalues = {
			RawType.TinyInt("valclass"),
			RawType.BigInt("id"),
			RawType.BigInt("subid"),
			RawType.Int("valnum"),
			// A sql_variant.
			RawType.VarBinary("value")
		};

		/// <summary>
		/// Reads the user tables, and the file ids of the database's data files, which a table's pages may lie in.
		/// </summary>
		public static (IReadOnlyList<TableInfo> Tables, IReadOnlyList<short> DataFileIDs) Read(Pages pages)
		{
			var boot = new RawBootPage(pages.Get(new PagePointer(1, 9)));

			var allocUnits = Rows(pages.Linked(new PagePointer(boot.FirstSysIndexesFileID, boot.FirstSysIndexesPageID)), sysallocunits);
			var rowsets = Rows(DataPages(pages, allocUnits.Single(x => (long)x["auid"] == SysRowsetsAllocationUnitID)), sysrowsets);

			// The in-row allocation unit of each rowset (partition).
			var inRowAllocUnits = allocUnits
				.Where(x => (byte)x["type"] == InRowData)
				.GroupBy(x => (long)x["ownerid"])
				.ToDictionary(x => x.Key, x => x.First());

			Dictionary<string, object> inRowAllocUnit(int objectID, int indexID)
			{
				var rowset = rowsets.Single(x => (int)x["idmajor"] == objectID && (int)x["idminor"] == indexID);
				return inRowAllocUnits[(long)rowset["rowsetid"]];
			}

			List<Dictionary<string, object>> baseTable(int objectID, IRawType[] schema)
			{
				return Rows(DataPages(pages, inRowAllocUnit(objectID, 1)), schema);
			}

			// filetype 0 is a data file, 1 the log.
			var dataFileIDs = baseTable(SysPruFilesID, sysprufiles)
				.Where(x => (byte)x["filetype"] == 0)
				.Select(x => (short)(int)x["fileid"])
				.OrderBy(x => x)
				.ToList();

			var objects = baseTable(SysSchObjsID, sysschobjs);
			var columns = baseTable(SysColParsID, syscolpars);
			var rscols = baseTable(SysRsColsID, sysrscols);

			// The defaults by rowset id and hbcolid; valnum 0 is the default value.
			var defaults = baseTable(SysSeObjValuesID, sysseobjvalues)
				.Where(x => (byte)x["valclass"] == OutOfRowDefault && (int)x["valnum"] == 0)
				.ToDictionary(x => ((long)x["id"], (int)(long)x["subid"]), x => (byte[])x["value"]);

			var tables = new List<TableInfo>();

			foreach (var table in objects.Where(IsUserTable).OrderBy(x => (string)x["name"], StringComparer.Ordinal))
			{
				int objectID = (int)table["id"];
				string name = (string)table["name"];

				// A broken catalog entry costs only its table, which is listed as unreadable.
				try
				{
					// A table is a heap (index id 0) or has a clustered index (index id 1). Each of its partitions is a
					// rowset of its own; numpart is the partition number.
					var partitions = rowsets
						.Where(x => (int)x["idmajor"] == objectID && (int)x["idminor"] <= 1)
						.OrderBy(x => (int)x["numpart"])
						.Select(rowset => ReadPartition(rowset, objectID, allocUnits, inRowAllocUnits, columns, rscols, defaults))
						.ToList();

					if (partitions.Count == 0)
						throw new InvalidDataException("The table has no rowset in sys.sysrowsets.");

					tables.Add(new TableInfo(objectID, name, partitions));
				}
				catch (Exception e)
				{
					tables.Add(new TableInfo(objectID, name, e.Message));
				}
			}

			return (tables, dataFileIDs);
		}

		private static Partition ReadPartition(Dictionary<string, object> rowset, int objectID, List<Dictionary<string, object>> allocUnits,
			Dictionary<long, Dictionary<string, object>> inRowAllocUnits, List<Dictionary<string, object>> columns,
			List<Dictionary<string, object>> rscols, Dictionary<(long, int), byte[]> defaults)
		{
			long rowsetID = (long)rowset["rowsetid"];
			var allocUnit = inRowAllocUnits[rowsetID];

			// rscolid is the column id of syscolpars; hbcolid, the column's position in the record, differs from it
			// once a column was dropped and the table rebuilt. A dropped column that is still in the records has
			// an rscolid of its own, which no column id matches.
			var layout = rscols.Where(x => (long)x["rsid"] == rowsetID).ToDictionary(x => (int)x["rscolid"]);

			var partitionColumns = columns
				.Where(x => (int)x["id"] == objectID && (short)x["number"] == 0)
				.OrderBy(x => (int)x["colid"])
				.Select(x =>
				{
					int status = (int)x["status"];

					// The column set is not stored, so it has no layout; a sparse column has offset and null bit 0.
					if ((status & ColumnSetStatus) != 0)
						return new ColumnInfo((int)x["colid"], (string)x["name"], (byte)x["xtype"], (short)x["length"], (byte)x["prec"],
							(byte)x["scale"], true, 0, 0, 0, isColumnSet: true);

					// A computed column that is not persisted is not stored either; a persisted one is.
					if ((status & (ComputedStatus | PersistedStatus)) == ComputedStatus)
						return new ColumnInfo((int)x["colid"], (string)x["name"], (byte)x["xtype"], (short)x["length"], (byte)x["prec"],
							(byte)x["scale"], (status & 1) == 0, 0, 0, 0, isComputed: true);

					if (!layout.TryGetValue((int)x["colid"], out var rscol))
						throw new InvalidDataException("The column with id " + x["colid"] + " has no record layout in sys.sysrscols.");

					return new ColumnInfo(
						(int)x["colid"],
						(string)x["name"],
						(byte)x["xtype"],
						(short)x["length"],
						(byte)x["prec"],
						(byte)x["scale"],
						// status bit 0x1 marks a NOT NULL column.
						(status & 1) == 0,
						(short)((int)rscol["offset"] & 0xFFFF),
						(short)((int)rscol["nullbit"] & 0xFFFF),
						(byte)((short)rscol["bitpos"] & 0xFF),
						isSparse: (status & SparseStatus) != 0)
					{
						Default = defaults.GetValueOrDefault((rowsetID, (int)rscol["hbcolid"]))
					};
				})
				.ToList();

			long allocUnitID(byte type)
			{
				var unit = allocUnits.FirstOrDefault(x => (byte)x["type"] == type && (long)x["ownerid"] == rowsetID);
				return unit == null ? 0 : (long)unit["auid"];
			}

			return new Partition(partitionColumns, (long)allocUnit["auid"], PagePointer.FromBytes((byte[])allocUnit["pgfirstiam"], 0),
				allocUnitID(LobData), allocUnitID(RowOverflowData), (Compression)(byte)rowset["cmprlevel"]);
		}

		/// <summary>
		/// Returns the data pages of the given sys.sysallocunits row.
		/// </summary>
		public static IEnumerable<RawPage> DataPages(Pages pages, IDictionary<string, object> allocUnit)
		{
			return pages.DataPages(PagePointer.FromBytes((byte[])allocUnit["pgfirstiam"], 0), (long)allocUnit["auid"]);
		}

		private static bool IsUserTable(Dictionary<string, object> obj)
		{
			// status bit 0x1 marks objects shipped by Microsoft (is_ms_shipped).
			return (string)obj["type"] == "U " && ((int)obj["status"] & 1) == 0;
		}

		private static List<Dictionary<string, object>> Rows(IEnumerable<RawPage> pages, IRawType[] schema)
		{
			return pages
				.SelectMany(x => x.Records)
				.OfType<RawPrimaryRecord>()
				.Select(x => (Dictionary<string, object>)RawColumnParser.Parse(x, schema))
				.ToList();
		}
	}
}

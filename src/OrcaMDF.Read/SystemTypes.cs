using System.Collections.Generic;

namespace OrcaMDF.Read
{
	/// <summary>
	/// Names of the SQL Server system types by system_type_id.
	/// </summary>
	internal static class SystemTypes
	{
		public const byte Image = 34;
		public const byte Text = 35;
		public const byte UniqueIdentifier = 36;
		public const byte Date = 40;
		public const byte Time = 41;
		public const byte DateTime2 = 42;
		public const byte DateTimeOffset = 43;
		public const byte TinyInt = 48;
		public const byte SmallInt = 52;
		public const byte Int = 56;
		public const byte SmallDateTime = 58;
		public const byte Real = 59;
		public const byte Money = 60;
		public const byte DateTime = 61;
		public const byte Float = 62;
		public const byte NText = 99;
		public const byte Bit = 104;
		public const byte Decimal = 106;
		public const byte Numeric = 108;
		public const byte SmallMoney = 122;
		public const byte SqlVariant = 98;
		public const byte BigInt = 127;
		public const byte VarBinary = 165;
		public const byte VarChar = 167;
		public const byte Binary = 173;
		public const byte Char = 175;
		public const byte NVarChar = 231;
		public const byte NChar = 239;
		public const byte Xml = 241;

		private static readonly Dictionary<byte, string> names = new Dictionary<byte, string>
		{
			[Image] = "image",
			[Text] = "text",
			[UniqueIdentifier] = "uniqueidentifier",
			[Date] = "date",
			[Time] = "time",
			[DateTime2] = "datetime2",
			[DateTimeOffset] = "datetimeoffset",
			[TinyInt] = "tinyint",
			[SmallInt] = "smallint",
			[Int] = "int",
			[SmallDateTime] = "smalldatetime",
			[Real] = "real",
			[Money] = "money",
			[DateTime] = "datetime",
			[Float] = "float",
			[SqlVariant] = "sql_variant",
			[NText] = "ntext",
			[Bit] = "bit",
			[Decimal] = "decimal",
			[Numeric] = "numeric",
			[SmallMoney] = "smallmoney",
			[BigInt] = "bigint",
			[VarBinary] = "varbinary",
			[VarChar] = "varchar",
			[Binary] = "binary",
			[Char] = "char",
			[189] = "timestamp",
			[NVarChar] = "nvarchar",
			[NChar] = "nchar",
			[Xml] = "xml"
		};

		public static string Format(byte systemTypeID, short maxLength, byte precision, byte scale)
		{
			if (!names.TryGetValue(systemTypeID, out var name))
				return "type " + systemTypeID;

			switch (systemTypeID)
			{
				case VarBinary:
				case VarChar:
				case Binary:
				case Char:
					return name + "(" + (maxLength == -1 ? "max" : maxLength.ToString()) + ")";

				case NVarChar:
				case NChar:
					return name + "(" + (maxLength == -1 ? "max" : (maxLength / 2).ToString()) + ")";

				case Decimal:
				case Numeric:
					return name + "(" + precision + "," + scale + ")";

				case Time:
				case DateTime2:
				case DateTimeOffset:
					return name + "(" + scale + ")";

				default:
					return name;
			}
		}
	}
}

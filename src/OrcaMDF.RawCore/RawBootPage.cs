using System;
using System.Linq;
using System.Text;

namespace OrcaMDF.RawCore
{
	/// <summary>
	/// The boot page, page 9 of the primary data file. The layout of its single record is in
	/// OrcaMDF.Core/Engine/Pages/BootPage.cs.
	/// </summary>
	public class RawBootPage
	{
		public short Version { get; private set; }
		public short CreateVersion { get; private set; }
		public string DatabaseName { get; private set; }
		public short DBID { get; private set; }

		/// <summary>
		/// The first page of sys.sysallocunits.
		/// </summary>
		public short FirstSysIndexesFileID { get; private set; }
		public int FirstSysIndexesPageID { get; private set; }

		public RawBootPage(RawPage page)
		{
			byte[] record = page.Records.First().FixedLengthData.ToArray();

			Version = BitConverter.ToInt16(record, 0);
			CreateVersion = BitConverter.ToInt16(record, 2);

			// The name is an nchar(128) padded with 0x20 bytes, which read as U+2020 characters.
			DatabaseName = Encoding.Unicode.GetString(record, 48, 256).TrimEnd('†');

			DBID = BitConverter.ToInt16(record, 308);
			FirstSysIndexesPageID = BitConverter.ToInt32(record, 512);
			FirstSysIndexesFileID = BitConverter.ToInt16(record, 516);
		}
	}
}

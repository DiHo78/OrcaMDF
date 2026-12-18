using NUnit.Framework;
using OrcaMDF.Framework;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace OrcaMDF.RawCore.Tests
{
	public class RawBootPageTests
	{
		private static readonly string[] Versions = { "2017", "2019", "2022", "2025" };

		private static RawDataFile Open(string version)
		{
			return new RawDataFile(Path.Combine("fixtures", version, "OrcaFixture.mdf"));
		}

		[TestCaseSource(nameof(Versions))]
		public void DatabaseName_HasNoPadding(string version)
		{
			using (var file = Open(version))
				Assert.AreEqual("OrcaFixture", new RawBootPage(file.GetPage(9)).DatabaseName);
		}

		[TestCaseSource(nameof(Versions))]
		public void Version_MatchesMetadata(string version)
		{
			var metadata = JsonDocument.Parse(File.ReadAllText(Path.Combine("fixtures", version, "metadata.json"))).RootElement;

			using (var file = Open(version))
				Assert.AreEqual(metadata.GetProperty("databaseVersion").GetInt16(), new RawBootPage(file.GetPage(9)).Version);
		}

		[TestCaseSource(nameof(Versions))]
		public void FirstSysIndexes_PointsAtADataPage(string version)
		{
			using (var file = Open(version))
			{
				var boot = new RawBootPage(file.GetPage(9));

				Assert.AreEqual(1, boot.FirstSysIndexesFileID);
				Assert.AreEqual(PageType.Data, file.GetPage(boot.FirstSysIndexesPageID).Header.Type);
			}
		}

		[TestCaseSource(nameof(Versions))]
		public void PageType20_IsNamed(string version)
		{
			using (var file = Open(version))
			{
				var types = file.Pages.Select(x => x.Header.Type).Where(x => (byte)x == 20).ToList();

				Assert.IsNotEmpty(types);
				Assert.AreEqual("BulkLoadPreallocated", types[0].ToString());
			}
		}
	}
}

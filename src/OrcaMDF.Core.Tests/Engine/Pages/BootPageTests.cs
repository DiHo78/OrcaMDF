using System.IO;
using NUnit.Framework;
using OrcaMDF.Core.Engine.Pages;

namespace OrcaMDF.Core.Tests.Engine.Pages
{
	[TestFixture]
	public class BootPageTests
	{
		[Test]
		public void DatabaseNameIsTruncatedAtPadding()
		{
			var bytes = new byte[8192];
			using (var fs = File.OpenRead("TestDatabases/AWLT2008R2.mdf"))
			{
				fs.Seek(9 * 8192, SeekOrigin.Begin);
				fs.ReadExactly(bytes);
			}

			var bootPage = new BootPage(bytes, null);

			Assert.AreEqual("AdventureWorksLT2008R2", bootPage.DatabaseName);
		}
	}
}

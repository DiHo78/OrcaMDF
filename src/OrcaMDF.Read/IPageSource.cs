namespace OrcaMDF.Read
{
	/// <summary>
	/// Where the engine gets its pages from. Every page the engine reads goes through this interface.
	/// </summary>
	public interface IPageSource
	{
		/// <summary>
		/// Returns the 8 KB page with the given number from the data file with the given file id.
		/// </summary>
		byte[] GetPage(short fileID, int pageID);
	}
}

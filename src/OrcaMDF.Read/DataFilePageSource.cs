using OrcaMDF.RawCore;
using System;
using System.Collections.Generic;
using System.IO;

namespace OrcaMDF.Read
{
	/// <summary>
	/// Reads pages from .mdf/.ndf data files. The files are opened read-only and shared for reading.
	/// </summary>
	public class DataFilePageSource : IPageSource, IDisposable
	{
		public const int PageSize = 8192;

		private readonly Dictionary<short, FileStream> files = new Dictionary<short, FileStream>();

		public DataFilePageSource(params string[] paths)
		{
			try
			{
				foreach (var path in paths)
				{
					var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
					var fileHeader = new byte[PageSize];
					stream.ReadExactly(fileHeader);

					short fileID = new RawPage(0, fileHeader).Header.FileID;
					if (!files.TryAdd(fileID, stream))
					{
						stream.Dispose();
						throw new ArgumentException("Two data files have file id " + fileID + ": " + path);
					}
				}
			}
			catch
			{
				Dispose();
				throw;
			}
		}

		public byte[] GetPage(short fileID, int pageID)
		{
			if (!files.TryGetValue(fileID, out var stream))
				throw new ArgumentException("No data file with file id " + fileID + " was opened.");

			var page = new byte[PageSize];
			stream.Seek((long)pageID * PageSize, SeekOrigin.Begin);
			stream.ReadExactly(page);

			return page;
		}

		public void Dispose()
		{
			foreach (var stream in files.Values)
				stream.Dispose();

			files.Clear();
		}
	}
}

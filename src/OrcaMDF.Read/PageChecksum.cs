using System;
using System.Buffers.Binary;
using System.Numerics;

namespace OrcaMDF.Read
{
	internal enum PageVerification
	{
		Verified,
		Failed,

		/// <summary>The page was written without a checksum, e.g. with torn-page detection or none.</summary>
		NotVerifiable
	}

	/// <summary>
	/// The page checksum: m_flagBits (header offset 4) has 0x0200 when the page has one, which m_tornBits (offset 60)
	/// holds. The page's 16 sectors of 512 bytes are each XORed as 128 little-endian 32-bit words, with m_tornBits as
	/// zero; sector s is rotated left by 15 − s bits, and the results are XORed.
	/// </summary>
	internal static class PageChecksum
	{
		private const ushort HasChecksum = 0x0200;
		private const int TornBitsWord = 15;

		public static PageVerification Verify(byte[] page)
		{
			if ((BinaryPrimitives.ReadUInt16LittleEndian(page.AsSpan(4)) & HasChecksum) == 0)
				return PageVerification.NotVerifiable;

			return Compute(page) == BinaryPrimitives.ReadUInt32LittleEndian(page.AsSpan(TornBitsWord * 4))
				? PageVerification.Verified
				: PageVerification.Failed;
		}

		public static uint Compute(byte[] page)
		{
			uint total = 0;

			for (int sector = 0; sector < 16; sector++)
			{
				uint sum = 0;

				for (int word = sector * 128; word < sector * 128 + 128; word++)
					if (word != TornBitsWord)
						sum ^= BinaryPrimitives.ReadUInt32LittleEndian(page.AsSpan(word * 4));

				total ^= BitOperations.RotateLeft(sum, 15 - sector);
			}

			return total;
		}
	}
}

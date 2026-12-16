using NUnit.Framework;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace OrcaMDF.Read.Tests
{
	// Values no SQL Server writes, which the fixtures cannot hold: they test the limits of the decoder.
	public class BinaryXmlTests
	{
		// Header, NAMEDEF of the name, QNAMEDEF 0 0 1, then the body.
		private static byte[] Document(string name, IEnumerable<byte> body)
		{
			var nameBytes = Encoding.Unicode.GetBytes(name);
			return new byte[] { 0xDF, 0xFF, 0x01, 0xB0, 0x04 }
				.Concat(new byte[] { 0xF0 }).Concat(Mb32(name.Length)).Concat(nameBytes)
				.Concat(new byte[] { 0xEF, 0x00, 0x00, 0x01 })
				.Concat(body)
				.ToArray();
		}

		private static IEnumerable<byte> Mb32(int value)
		{
			do
			{
				byte b = (byte)(value & 0x7F);
				value >>= 7;
				yield return value > 0 ? (byte)(b | 0x80) : b;
			}
			while (value > 0);
		}

		private static IEnumerable<byte> Nested(int depth)
		{
			return Enumerable.Repeat(new byte[] { 0xF8, 0x01 }, depth).SelectMany(x => x).Concat(Enumerable.Repeat((byte)0xF7, depth));
		}

		[Test]
		public void Decode_Reads128LevelsOfNesting()
		{
			Assert.AreEqual(string.Concat(Enumerable.Repeat("<a>", 127)) + "<a />" + string.Concat(Enumerable.Repeat("</a>", 127)),
				BinaryXml.Decode(Document("a", Nested(128))));
		}

		[Test]
		public void Decode_GivesNoValueForMoreThan128LevelsOfNesting()
		{
			Assert.IsNull(BinaryXml.Decode(Document("a", Nested(100000))));
		}

		// A name of 10000 characters, referred to by 100000 elements of 3 bytes each.
		[Test]
		public void Decode_GivesNoValueForATextFarLongerThanTheValue()
		{
			var body = Enumerable.Repeat(new byte[] { 0xF8, 0x01, 0xF7 }, 100000).SelectMany(x => x);

			Assert.IsNull(BinaryXml.Decode(Document(new string('a', 10000), body)));
		}

		// The same name of 20000 characters as the target of 2000 processing instructions of 3 bytes each.
		[Test]
		public void Decode_GivesNoValueForProcessingInstructionTargetsFarLongerThanTheValue()
		{
			var body = new byte[] { 0xF8, 0x01, 0xF5 }
				.Concat(Enumerable.Repeat(new byte[] { 0xF4, 0x01, 0x00 }, 2000).SelectMany(x => x))
				.Concat(new byte[] { 0xF7 });

			Assert.IsNull(BinaryXml.Decode(Document(new string('a', 20000), body)));
		}

		[Test]
		public void Decode_GivesNoValueForAnElementThatIsNotClosed()
		{
			Assert.IsNull(BinaryXml.Decode(Document("a", new byte[] { 0xF8, 0x01 })));
		}

		[Test]
		public void Decode_GivesNoValueForALengthOfMoreThan5Bytes()
		{
			Assert.IsNull(BinaryXml.Decode(Document("a", new byte[] { 0xF8, 0x01, 0x11, 0x80, 0x80, 0x80, 0x80, 0x80, 0x01, 0xF7 })));
		}

		[Test]
		public void Decode_GivesNoValueForALengthBeyondInt32()
		{
			Assert.IsNull(BinaryXml.Decode(Document("a", new byte[] { 0xF8, 0x01, 0x11, 0xFF, 0xFF, 0xFF, 0xFF, 0x7F, 0xF7 })));
		}

		[Test]
		public void Decode_GivesNoValueForAnUnusedNameIndex()
		{
			// QNAMEDEF 0 0 5 refers to a name that is not defined.
			Assert.IsNull(BinaryXml.Decode(Document("a", new byte[] { 0xEF, 0x00, 0x00, 0x05, 0xF8, 0x02, 0xF7 })));
		}
	}
}

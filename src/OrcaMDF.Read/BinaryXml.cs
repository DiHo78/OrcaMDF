using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace OrcaMDF.Read
{
	/// <summary>
	/// Decodes an xml value, which SQL Server stores in its binary XML format [MS-BINXML], to XML text.
	/// Reads the untyped XML SQL Server writes: elements, attributes, namespace declarations, UTF-16 text,
	/// CDATA, comments and processing instructions. Any other token, e.g. a typed (XSD) value, a DOCTYPE or
	/// a nested document, gives no value. The bytes come from untrusted pages: every length and index is
	/// checked before it is used.
	/// </summary>
	internal class BinaryXml
	{
		// SQL Server allows 128 levels of nesting in an xml value.
		private const int MaxDepth = 128;

		// The text is at most this many characters per byte of input, plus a constant; a name referred to
		// again and again could otherwise make a short value expand without bound.
		private const long MaxCharsPerByte = 256;
		private const long MaxCharsBase = 1 << 20;

		private const byte SqlNChar = 0x0E;
		private const byte SqlNVarChar = 0x11;
		private const byte SqlNText = 0x18;
		private const byte FlushDefinedNames = 0xE9;
		private const byte Extension = 0xEA;
		private const byte QNameDef = 0xEF;
		private const byte NameDef = 0xF0;
		private const byte CDataEnd = 0xF1;
		private const byte CData = 0xF2;
		private const byte Comment = 0xF3;
		private const byte ProcessingInstruction = 0xF4;
		private const byte EndAttributes = 0xF5;
		private const byte Attribute = 0xF6;
		private const byte EndElement = 0xF7;
		private const byte Element = 0xF8;

		private readonly byte[] bytes;
		private int position;
		private long chars;

		// Name index 0 is the empty name; QName index 0 is invalid.
		private readonly List<string> names = new() { "" };
		private readonly List<(int Uri, int Prefix, int Local)> qnames = new() { default };

		private BinaryXml(byte[] bytes)
		{
			this.bytes = bytes;
		}

		/// <summary>
		/// Returns the XML text of the value, or null if it cannot be decoded with certainty.
		/// </summary>
		public static string Decode(byte[] bytes)
		{
			try
			{
				return new BinaryXml(bytes).Decode();
			}
			catch (Exception e) when (e is InvalidOperationException or XmlException or ArgumentException)
			{
				return null;
			}
		}

		private string Decode()
		{
			// Signature, version 1 or 2 (0 is read as 1), then code page 1200, UTF-16LE.
			if (bytes.Length < 5 || bytes[0] != 0xDF || bytes[1] != 0xFF || bytes[2] > 2 || bytes[3] != 0xB0 || bytes[4] != 0x04)
				return null;

			position = 5;

			var root = new List<XNode>();
			var open = new Stack<XElement>();
			XName attributeName = null;
			StringBuilder attributeValue = null;
			bool inStartTag = false;
			StringBuilder cdata = null;

			void endAttribute()
			{
				if (attributeName == null)
					return;

				open.Peek().Add(new XAttribute(attributeName, attributeValue.ToString()));
				attributeName = null;
				attributeValue = null;
			}

			void add(XNode node)
			{
				if (open.Count == 0)
					root.Add(node);
				else
					open.Peek().Add(node);
			}

			while (position < bytes.Length)
			{
				byte token = bytes[position++];

				// Name definitions may stand anywhere, also between an attribute's values.
				switch (token)
				{
					case NameDef:
						names.Add(ReadText(ReadMb32()));
						continue;

					case QNameDef:
						qnames.Add((ReadNameIndex(), ReadNameIndex(), ReadNameIndex()));
						continue;

					case FlushDefinedNames:
						names.RemoveRange(1, names.Count - 1);
						qnames.RemoveRange(1, qnames.Count - 1);
						continue;

					case Extension:
						Skip(ReadMb32());
						continue;
				}

				if (cdata != null && token != CData && token != CDataEnd)
					return null;

				if (token is SqlNChar or SqlNVarChar or SqlNText)
				{
					// SQL-NVARCHAR and SQL-NTEXT store the length as mb64, which SQL Server reads as mb32.
					string text = ReadText(ReadMb32());

					if (attributeValue != null)
						attributeValue.Append(text);
					else
					{
						inStartTag = false;
						add(new XText(text));
					}

					continue;
				}

				endAttribute();

				switch (token)
				{
					case Element:
						if (open.Count == MaxDepth)
							return null;

						var element = new XElement(ReadQName());
						add(element);
						open.Push(element);
						inStartTag = true;
						break;

					case Attribute:
						if (!inStartTag)
							return null;

						attributeName = ReadQName();
						attributeValue = new StringBuilder();
						break;

					case EndAttributes:
						if (!inStartTag)
							return null;

						inStartTag = false;
						break;

					case EndElement:
						if (open.Count == 0)
							return null;

						open.Pop();
						inStartTag = false;
						break;

					case CData:
						inStartTag = false;
						(cdata ??= new StringBuilder()).Append(ReadText(ReadMb32()));
						break;

					case CDataEnd:
						if (cdata == null)
							return null;

						add(new XCData(cdata.ToString()));
						cdata = null;
						break;

					case Comment:
						inStartTag = false;
						add(new XComment(ReadText(ReadMb32())));
						break;

					case ProcessingInstruction:
						inStartTag = false;
						string target = names[ReadNameIndex()];
						Count(target.Length);
						add(new XProcessingInstruction(target, ReadText(ReadMb32())));
						break;

					default:
						return null;
				}
			}

			if (open.Count > 0 || cdata != null)
				return null;

			return string.Concat(root.Select(x => x.ToString(SaveOptions.DisableFormatting)));
		}

		// A namespace declaration has the empty namespace and local name, and "xmlns" or "xmlns:p" as prefix.
		private XName ReadQName()
		{
			int index = ReadMb32();
			if (index < 1 || index >= qnames.Count)
				throw new InvalidOperationException("QName index out of range.");

			var (uri, prefix, local) = qnames[index];

			if (uri == 0 && local == 0)
			{
				string declaration = names[prefix];
				Count(declaration.Length);

				if (declaration == "xmlns")
					return "xmlns";

				if (!declaration.StartsWith("xmlns:", StringComparison.Ordinal))
					throw new InvalidOperationException("A QName without local name is no namespace declaration.");

				return XNamespace.Xmlns + declaration.Substring(6);
			}

			// The prefix is not kept: the text gets the prefixes of the namespace declarations in scope.
			Count(names[uri].Length + names[local].Length);
			return XNamespace.Get(names[uri]) + names[local];
		}

		private int ReadNameIndex()
		{
			int index = ReadMb32();
			if (index >= names.Count)
				throw new InvalidOperationException("Name index out of range.");

			return index;
		}

		// UTF-16LE text of the given number of characters.
		private string ReadText(int length)
		{
			if (length > (bytes.Length - position) / 2)
				throw new InvalidOperationException("Text past the end of the value.");

			Count(length);
			string text = Encoding.Unicode.GetString(bytes, position, length * 2);
			position += length * 2;
			return text;
		}

		private void Skip(int length)
		{
			if (length > bytes.Length - position)
				throw new InvalidOperationException("Extension past the end of the value.");

			position += length;
		}

		private void Count(long length)
		{
			chars += length;
			if (chars > MaxCharsBase + MaxCharsPerByte * bytes.Length)
				throw new InvalidOperationException("The text would be too long for the value.");
		}

		// At most 5 bytes of 7 bits each, least significant first; the high bit marks a following byte.
		private int ReadMb32()
		{
			long value = 0;

			for (int i = 0; i < 5; i++)
			{
				if (position >= bytes.Length)
					throw new InvalidOperationException("Integer past the end of the value.");

				byte b = bytes[position++];
				value |= (long)(b & 0x7F) << (7 * i);

				if ((b & 0x80) == 0)
					return value <= int.MaxValue ? (int)value : throw new InvalidOperationException("mb32 value out of range.");
			}

			throw new InvalidOperationException("Integer longer than 5 bytes.");
		}
	}
}

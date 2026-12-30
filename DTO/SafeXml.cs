using System.Xml;

namespace DTO
{
    /// <summary>
    /// Opens XML from a file someone else made (Office documents, uploads): no DTDs, nothing from outside,
    /// a limit on the whole and on each piece of it. Shared by the server and the tray app.
    /// </summary>
    public static class SafeXml
    {
        /// <summary>
        /// One tag, in bytes of the file; the text between tags may be longer. Without it, one tag with two million
        /// attributes keeps .NET's reader busy for minutes: the time grows with the square of their number, and
        /// it cannot be stopped from outside.
        /// </summary>
        public const int MaxTagBytes = 128 * 1024;

        /// <param name="maxTagBytes">More than the usual for Word, which can keep a whole drawing in one attribute.</param>
        public static XmlReader Open(Stream content, long maxChars, int maxTagBytes = MaxTagBytes)
        {
            var counted = new CountedStream(content, maxTagBytes);
            return new PieceReader(XmlReader.Create(counted, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                MaxCharactersInDocument = maxChars,
                IgnoreComments = true,
                IgnoreProcessingInstructions = true,
                IgnoreWhitespace = true,
                CloseInput = true,
            }), counted);
        }

        /// <summary>Refuses (XmlException) when more is read than one tag may hold; each step of the reader starts again at zero.</summary>
        private sealed class CountedStream(Stream inner, int max) : Stream
        {
            public int InPiece;

            private int Count(int read) =>
                (InPiece += read) <= max ? read : throw new XmlException("One tag in the file is too long.");

            public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
            // Small steps: the reader asks for more and more at once while a tag goes on.
            public override int Read(Span<byte> buffer) => Count(inner.Read(buffer.Length > 16 * 1024 ? buffer[..(16 * 1024)] : buffer));
            protected override void Dispose(bool disposing) { if (disposing) inner.Dispose(); base.Dispose(disposing); }

            public override bool CanRead => true;
            public override bool CanSeek => false;
            public override bool CanWrite => false;
            public override long Length => throw new NotSupportedException();
            public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
            public override void Flush() { }
            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();
            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        }

        /// <summary>The reader itself, telling the stream when a new piece starts.</summary>
        private sealed class PieceReader(XmlReader reader, CountedStream stream) : XmlReader
        {
            private char[]? _skipped;

            public override bool Read()
            {
                // The rest of a text that was not wanted: step by step, so that it does not count as one tag.
                if (reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA && reader.CanReadValueChunk)
                    while (ReadValueChunk(_skipped ??= new char[4096], 0, _skipped.Length) > 0) { }
                stream.InPiece = 0;
                return reader.Read();
            }

            public override int ReadValueChunk(char[] buffer, int index, int count) { stream.InPiece = 0; return reader.ReadValueChunk(buffer, index, count); }

            public override bool CanReadValueChunk => reader.CanReadValueChunk;
            public override int AttributeCount => reader.AttributeCount;
            public override string BaseURI => reader.BaseURI;
            public override int Depth => reader.Depth;
            public override bool EOF => reader.EOF;
            public override bool IsEmptyElement => reader.IsEmptyElement;
            public override string LocalName => reader.LocalName;
            public override string NamespaceURI => reader.NamespaceURI;
            public override XmlNameTable NameTable => reader.NameTable;
            public override XmlNodeType NodeType => reader.NodeType;
            public override string Prefix => reader.Prefix;
            public override ReadState ReadState => reader.ReadState;
            public override string Value => reader.Value;
            public override string GetAttribute(int i) => reader.GetAttribute(i);
            public override string? GetAttribute(string name) => reader.GetAttribute(name);
            public override string? GetAttribute(string name, string? namespaceURI) => reader.GetAttribute(name, namespaceURI);
            public override string? LookupNamespace(string prefix) => reader.LookupNamespace(prefix);
            public override bool MoveToAttribute(string name) => reader.MoveToAttribute(name);
            public override bool MoveToAttribute(string name, string? ns) => reader.MoveToAttribute(name, ns);
            public override bool MoveToElement() => reader.MoveToElement();
            public override bool MoveToFirstAttribute() => reader.MoveToFirstAttribute();
            public override bool MoveToNextAttribute() => reader.MoveToNextAttribute();
            public override bool ReadAttributeValue() => reader.ReadAttributeValue();
            public override void ResolveEntity() => reader.ResolveEntity();
            protected override void Dispose(bool disposing) { if (disposing) reader.Dispose(); base.Dispose(disposing); }
        }
    }
}

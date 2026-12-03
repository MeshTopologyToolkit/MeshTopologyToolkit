using System;
using System.IO;

namespace MeshTopologyToolkit.Doom3
{
    /// <summary>Read-only window over a shared seekable stream. Safe for several concurrent windows over one base stream.</summary>
    internal sealed class WindowStream : Stream
    {
        private readonly Stream _baseStream;
        private readonly object _lock;
        private readonly long _start;
        private readonly long _length;
        private long _position;

        public WindowStream(Stream baseStream, object sync, long start, long length)
        {
            _baseStream = baseStream;
            _lock = sync;
            _start = start;
            _length = length;
        }

        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => _length;

        public override long Position
        {
            get => _position;
            set
            {
                if (value < 0) throw new ArgumentOutOfRangeException(nameof(value));
                _position = value;
            }
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            var remaining = _length - _position;
            if (remaining <= 0) return 0;
            if (count > remaining) count = (int)remaining;
            lock (_lock)
            {
                _baseStream.Position = _start + _position;
                var read = _baseStream.Read(buffer, offset, count);
                _position += read;
                return read;
            }
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            switch (origin)
            {
                case SeekOrigin.Begin: Position = offset; break;
                case SeekOrigin.Current: Position = _position + offset; break;
                default: Position = _length + offset; break;
            }
            return _position;
        }

        public override void Flush() { }
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}

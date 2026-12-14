using System;
using System.IO;
using System.Runtime.InteropServices;

namespace AssetBundleLoadingTools.Core.Conversion
{
    /// <summary>
    /// A memory stream outside of the managed heap. Bundles can take hundreds of megabytes when they're unpacked, and the game never gives
    /// back what the managed heap grew to.
    /// </summary>
    internal sealed unsafe class NativeMemoryStream : Stream
    {
        private const long MinimumCapacity = 1 << 16;

        private byte* data;
        private long capacity;
        private long length;
        private long position;
        private bool disposed;

        public NativeMemoryStream(long capacity = 0)
        {
            EnsureCapacity(Math.Max(capacity, MinimumCapacity));
        }

        ~NativeMemoryStream()
        {
            Dispose(false);
        }

        public override bool CanRead => !disposed;

        public override bool CanSeek => !disposed;

        public override bool CanWrite => !disposed;

        public override long Length => length;

        public override long Position
        {
            get => position;
            set => position = value >= 0 ? value : throw new ArgumentOutOfRangeException(nameof(value));
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            CheckArguments(buffer, offset, count);
            int available = (int)Math.Min(count, Math.Max(0, length - position));

            if (available > 0)
            {
                Marshal.Copy((IntPtr)(data + position), buffer, offset, available);
                position += available;
            }

            return available;
        }

        public override int ReadByte()
        {
            if (disposed) throw new ObjectDisposedException(nameof(NativeMemoryStream));

            return position < length ? data[position++] : -1;
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            CheckArguments(buffer, offset, count);
            PrepareWrite(count);
            Marshal.Copy(buffer, offset, (IntPtr)(data + position), count);
            position += count;
            length = Math.Max(length, position);
        }

        public override void WriteByte(byte value)
        {
            if (disposed) throw new ObjectDisposedException(nameof(NativeMemoryStream));

            PrepareWrite(1);
            data[position++] = value;
            length = Math.Max(length, position);
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            Position = offset + origin switch
            {
                SeekOrigin.Current => position,
                SeekOrigin.End => length,
                _ => 0,
            };

            return position;
        }

        public override void SetLength(long value)
        {
            EnsureCapacity(value);
            if (value > length) Clear(length, value);
            length = value;
            position = Math.Min(position, length);
        }

        public override void Flush()
        {
        }

        protected override void Dispose(bool disposing)
        {
            if (!disposed)
            {
                disposed = true;
                Marshal.FreeHGlobal((IntPtr)data);
                data = null;
            }

            base.Dispose(disposing);
            if (disposing) GC.SuppressFinalize(this);
        }

        private void PrepareWrite(int count)
        {
            EnsureCapacity(position + count);
            // After a seek past the end
            if (position > length) Clear(length, position);
        }

        private void EnsureCapacity(long value)
        {
            if (value <= capacity) return;

            long newCapacity = Math.Max(value, capacity + (capacity / 2));
            data = (byte*)(data == null ? Marshal.AllocHGlobal((IntPtr)newCapacity) : Marshal.ReAllocHGlobal((IntPtr)data, (IntPtr)newCapacity));
            capacity = newCapacity;
        }

        private void Clear(long start, long end)
        {
            for (long i = start; i < end; i++)
            {
                data[i] = 0;
            }
        }

        private void CheckArguments(byte[] buffer, int offset, int count)
        {
            if (disposed) throw new ObjectDisposedException(nameof(NativeMemoryStream));
            if (offset < 0 || count < 0 || offset + count > buffer.Length) throw new ArgumentOutOfRangeException(nameof(count));
        }
    }
}

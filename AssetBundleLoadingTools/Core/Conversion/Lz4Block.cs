using System;
using System.IO;

namespace AssetBundleLoadingTools.Core.Conversion
{
    /// <summary>
    /// The LZ4 block format, which shaders store their compiled code in.
    /// </summary>
    internal static class Lz4Block
    {
        public static byte[] Decompress(byte[] source, int offset, int length, int decompressedLength)
        {
            byte[] output = new byte[decompressedLength];
            int input = offset;
            int end = offset + length;
            int position = 0;

            while (input < end)
            {
                int token = source[input++];
                int literals = ReadLength(source, ref input, token >> 4);
                Buffer.BlockCopy(source, input, output, position, literals);
                input += literals;
                position += literals;

                if (input >= end) break;

                int distance = source[input] | (source[input + 1] << 8);
                input += 2;
                int match = ReadLength(source, ref input, token & 15) + 4;
                if (distance == 0 || distance > position) throw new InvalidDataException("has invalid compressed data");

                // Matches can overlap what they write
                for (int i = 0; i < match; i++, position++)
                {
                    output[position] = output[position - distance];
                }
            }

            if (position != decompressedLength) throw new InvalidDataException("has compressed data of an unexpected length");

            return output;
        }

        /// <summary>
        /// Stores the data in the same format without compressing it, since it's only kept for loading it right after.
        /// </summary>
        public static byte[] Store(byte[] data)
        {
            using MemoryStream stream = new(data.Length + (data.Length / 255) + 16);
            stream.WriteByte((byte)(Math.Min(data.Length, 15) << 4));

            if (data.Length >= 15)
            {
                int rest = data.Length - 15;

                for (; rest >= 255; rest -= 255)
                {
                    stream.WriteByte(255);
                }

                stream.WriteByte((byte)rest);
            }

            stream.Write(data, 0, data.Length);

            return stream.ToArray();
        }

        private static int ReadLength(byte[] source, ref int input, int length)
        {
            if (length != 15) return length;

            int next;

            do
            {
                next = source[input++];
                length += next;
            }
            while (next == 255);

            return length;
        }
    }
}

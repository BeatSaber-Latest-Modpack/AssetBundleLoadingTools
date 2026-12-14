using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace AssetBundleLoadingTools.Core.Conversion
{
    /// <summary>
    /// Reads and writes the container of compiled Direct3D 11 shaders (DXBC), which is a list of named chunks.
    /// </summary>
    internal static class DxbcFile
    {
        private const int ChecksumOffset = 4;
        private const int ChecksumLength = 16;
        private const int ChecksummedOffset = ChecksumOffset + ChecksumLength;

        private static readonly uint[] Constants = Enumerable.Range(1, 64).Select(i => (uint)(long)Math.Floor(Math.Abs(Math.Sin(i)) * 4294967296.0)).ToArray();
        private static readonly int[] Shifts = [7, 12, 17, 22, 5, 9, 14, 20, 4, 11, 16, 23, 6, 10, 15, 21];

        public static List<KeyValuePair<string, byte[]>> ReadChunks(byte[] code)
        {
            List<KeyValuePair<string, byte[]>> chunks = [];
            int count = BitConverter.ToInt32(code, 28);

            for (int i = 0; i < count; i++)
            {
                int offset = BitConverter.ToInt32(code, 32 + (i * 4));
                byte[] data = new byte[BitConverter.ToInt32(code, offset + 4)];
                Buffer.BlockCopy(code, offset + 8, data, 0, data.Length);
                chunks.Add(new(Encoding.ASCII.GetString(code, offset, 4), data));
            }

            return chunks;
        }

        public static byte[] WriteChunks(List<KeyValuePair<string, byte[]>> chunks)
        {
            int headerSize = 32 + (chunks.Count * 4);
            int size = headerSize + chunks.Sum(c => c.Value.Length + 8);

            using MemoryStream stream = new(size);
            using BinaryWriter writer = new(stream);
            writer.Write(Encoding.ASCII.GetBytes("DXBC"));
            writer.Write(new byte[ChecksumLength]);
            writer.Write(1);
            writer.Write(size);
            writer.Write(chunks.Count);

            int offset = headerSize;

            foreach (KeyValuePair<string, byte[]> chunk in chunks)
            {
                writer.Write(offset);
                offset += chunk.Value.Length + 8;
            }

            foreach (KeyValuePair<string, byte[]> chunk in chunks)
            {
                writer.Write(Encoding.ASCII.GetBytes(chunk.Key));
                writer.Write(chunk.Value.Length);
                writer.Write(chunk.Value);
            }

            byte[] code = stream.ToArray();
            Buffer.BlockCopy(ComputeChecksum(code), 0, code, ChecksumOffset, ChecksumLength);

            return code;
        }

        /// <summary>
        /// Direct3D rejects code without the right checksum, which is MD5 with a different padding.
        /// </summary>
        private static byte[] ComputeChecksum(byte[] code)
        {
            uint[] state = [0x67452301, 0xEFCDAB89, 0x98BADCFE, 0x10325476];
            uint[] words = new uint[16];
            int length = code.Length - ChecksummedOffset;
            int rest = length % 64;

            for (int i = 0; i < length - rest; i += 64)
            {
                Buffer.BlockCopy(code, ChecksummedOffset + i, words, 0, 64);
                Transform(state, words);
            }

            byte[] block = new byte[64];
            int restOffset = code.Length - rest;

            if (rest >= 56)
            {
                Buffer.BlockCopy(code, restOffset, block, 0, rest);
                block[rest] = 0x80;
                Buffer.BlockCopy(block, 0, words, 0, 64);
                Transform(state, words);
                Array.Clear(block, 0, 64);
            }
            else
            {
                Buffer.BlockCopy(code, restOffset, block, 4, rest);
                block[4 + rest] = 0x80;
            }

            Buffer.BlockCopy(block, 0, words, 0, 64);
            words[0] = (uint)length * 8;
            words[15] = ((uint)length * 2) | 1;
            Transform(state, words);

            byte[] checksum = new byte[ChecksumLength];
            Buffer.BlockCopy(state, 0, checksum, 0, ChecksumLength);

            return checksum;
        }

        private static void Transform(uint[] state, uint[] words)
        {
            uint a = state[0], b = state[1], c = state[2], d = state[3];

            for (int i = 0; i < 64; i++)
            {
                (uint mix, int word) = (i / 16) switch
                {
                    0 => ((b & c) | (~b & d), i),
                    1 => ((d & b) | (~d & c), ((5 * i) + 1) % 16),
                    2 => (b ^ c ^ d, ((3 * i) + 5) % 16),
                    _ => (c ^ (b | ~d), 7 * i % 16),
                };

                uint sum = mix + a + Constants[i] + words[word];
                int shift = Shifts[(i / 16 * 4) + (i % 4)];
                a = d;
                d = c;
                c = b;
                b += (sum << shift) | (sum >> (32 - shift));
            }

            state[0] += a;
            state[1] += b;
            state[2] += c;
            state[3] += d;
        }
    }
}

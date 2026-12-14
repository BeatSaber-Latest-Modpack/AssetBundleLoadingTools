using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using AssetsTools.NET;

namespace AssetBundleLoadingTools.Core.Conversion
{
    /// <summary>
    /// The compiled programs of a shader in an asset bundle: a table of offsets and lengths, followed by the programs.
    /// </summary>
    internal class ShaderBlob
    {
        private readonly AssetTypeValueField shader;
        private readonly List<byte[]> programs = [];
        private readonly Dictionary<string, int> added = [];
        private readonly bool hasSegments;

        public ShaderBlob(AssetTypeValueField shader)
        {
            this.shader = shader;

            byte[] data = Lz4Block.Decompress(shader["compressedBlob.Array"].AsByteArray, SingleValue("offsets").AsInt, SingleValue("compressedLengths").AsInt, SingleValue("decompressedLengths").AsInt);
            int count = BitConverter.ToInt32(data, 0);
            if (count == 0) throw new NotSupportedException("has no compiled code");

            // Since Unity 2019.3 the entries also have a segment number. The programs start right after the table, in any order
            hasSegments = Enumerable.Range(0, count).Min(i => BitConverter.ToInt32(data, 4 + (i * 8))) != 4 + (count * 8);
            int entrySize = hasSegments ? 12 : 8;

            for (int i = 0; i < count; i++)
            {
                int entry = 4 + (i * entrySize);
                if (hasSegments && BitConverter.ToInt32(data, entry + 8) != 0) throw new NotSupportedException("is split in segments");

                byte[] program = new byte[BitConverter.ToInt32(data, entry + 4)];
                Buffer.BlockCopy(data, BitConverter.ToInt32(data, entry), program, 0, program.Length);
                programs.Add(program);
            }
        }

        public ShaderProgram GetProgram(int index) => new(programs[index]);

        /// <summary>
        /// Adds a program. The one it was made from stays, since variants that aren't converted can use it too.
        /// </summary>
        public int Add(ShaderProgram program)
        {
            byte[] data = program.ToArray();
            string key = Convert.ToBase64String(data);

            if (!added.TryGetValue(key, out int index))
            {
                index = programs.Count;
                programs.Add(data);
                added[key] = index;
            }

            return index;
        }

        public void Save()
        {
            using MemoryStream stream = new();
            using BinaryWriter writer = new(stream);
            writer.Write(programs.Count);
            int offset = 4 + (programs.Count * (hasSegments ? 12 : 8));

            foreach (byte[] program in programs)
            {
                writer.Write(offset);
                writer.Write(program.Length);
                if (hasSegments) writer.Write(0);
                offset += program.Length;
            }

            foreach (byte[] program in programs)
            {
                writer.Write(program);
            }

            byte[] data = stream.ToArray();
            byte[] stored = Lz4Block.Store(data);
            SingleValue("offsets").AsInt = 0;
            SingleValue("compressedLengths").AsInt = stored.Length;
            SingleValue("decompressedLengths").AsInt = data.Length;
            shader["compressedBlob.Array"].AsByteArray = stored;
        }

        // There's one value for each platform, and since Unity 2019.3 a list of them
        private AssetTypeValueField SingleValue(string name)
        {
            List<AssetTypeValueField> values = shader[$"{name}.Array"].Children;
            if (values.Count == 1 && values[0].Children is { Count: 1 } list) values = list[0].Children;

            return values.Count == 1 ? values[0] : throw new NotSupportedException("is split in segments");
        }
    }

    /// <summary>
    /// A compiled program in a <see cref="ShaderBlob"/>: a version, its type and keywords, the code, and the names of what it uses.
    /// </summary>
    internal class ShaderProgram
    {
        private const int TextureBinding = 0;
        private const int ConstantBufferBinding = 1;

        // From this version on (Unity 2018.2), the type of a texture isn't in the same value as its sampler
        private const int VersionWithSeparateTextureType = 201802150;
        private const int Texture2DArray = 5;

        private static readonly byte[] Dxbc = Encoding.ASCII.GetBytes("DXBC");

        private readonly byte[] codePrefix;
        private byte[] parameters;
        private byte[] header;

        public ShaderProgram(byte[] data)
        {
            int code = IndexOf(data, Dxbc, 0);
            if (code < 0) throw new NotSupportedException("has a program without code");

            int codeEnd = code + BitConverter.ToInt32(data, code + 24);

            // The length of the code includes some bytes of Unity's before it, and how many depends on the version
            int lengthPosition = code - 4;

            while (BitConverter.ToInt32(data, lengthPosition) != codeEnd - lengthPosition - 4)
            {
                if (--lengthPosition < 0) throw new NotSupportedException("has an unknown program layout");
            }

            int parametersStart = Align(codeEnd);
            header = Slice(data, 0, lengthPosition);
            codePrefix = Slice(data, lengthPosition + 4, code);
            Code = Slice(data, code, codeEnd);
            parameters = Slice(data, parametersStart, data.Length);
        }

        public byte[] Code { get; set; }

        /// <summary>
        /// Gets or sets the program type, which says what shader model the code needs.
        /// </summary>
        public int Type
        {
            get => BitConverter.ToInt32(header, 4);
            set => BitConverter.GetBytes(value).CopyTo(header, 4);
        }

        /// <summary>
        /// Finds the slot of a constant buffer. The bindings are at the end, as a name, a type and the slot.
        /// </summary>
        public uint? FindConstantBuffer(string name) => FindBinding(name, ConstantBufferBinding) is { } binding ? BitConverter.ToUInt32(parameters, binding + 4) : null;

        /// <summary>
        /// Finds the slot of a texture.
        /// </summary>
        public uint? FindTexture(string name) => FindBinding(name, TextureBinding) is { } binding ? BitConverter.ToUInt32(parameters, binding + 4) : null;

        /// <summary>
        /// Uses a different texture.
        /// </summary>
        /// <param name="name">The texture it uses now.</param>
        /// <param name="newName">The texture to use.</param>
        /// <param name="array">Whether that is a texture array instead of a single texture.</param>
        public void ReplaceTexture(string name, string newName, bool array)
        {
            if (FindBinding(name, TextureBinding) is not { } binding) return;

            if (array)
            {
                if (BitConverter.ToInt32(header, 0) >= VersionWithSeparateTextureType)
                {
                    BitConverter.GetBytes(Texture2DArray << 1).CopyTo(parameters, binding + 12);
                }
                else
                {
                    parameters[binding + 8] = Texture2DArray;
                }
            }

            // The size comes with the texture
            parameters = Replace(parameters, $"{name}_TexelSize", $"{newName}_TexelSize");
            parameters = Replace(parameters, name, newName);
        }

        public void ReplaceKeyword(string oldKeyword, string newKeyword)
        {
            header = Replace(header, oldKeyword, newKeyword);
        }

        public byte[] ToArray()
        {
            using MemoryStream stream = new();
            using BinaryWriter writer = new(stream);
            writer.Write(header);
            writer.Write(codePrefix.Length + Code.Length);
            writer.Write(codePrefix);
            writer.Write(Code);
            writer.Write(new byte[Align((int)stream.Length) - (int)stream.Length]);
            writer.Write(parameters);

            return stream.ToArray();
        }

        private int? FindBinding(string name, int type)
        {
            byte[] text = ToUnityString(name);

            // Bindings come after the parameters, which can have the same name
            for (int i = parameters.Length - text.Length - 8; i >= 0; i--)
            {
                if (IsAt(parameters, text, i) && BitConverter.ToInt32(parameters, i + text.Length) == type) return i + text.Length;
            }

            return null;
        }

        private static byte[] Replace(byte[] data, string text, string newText)
        {
            byte[] value = ToUnityString(text);
            byte[] newValue = ToUnityString(newText);

            for (int i = IndexOf(data, value, 0); i >= 0; i = IndexOf(data, value, i + newValue.Length))
            {
                data = [.. Slice(data, 0, i), .. newValue, .. Slice(data, i + value.Length, data.Length)];
            }

            return data;
        }

        private static int Align(int position) => (position + 3) & ~3;

        private static byte[] ToUnityString(string text)
        {
            byte[] data = new byte[4 + Align(text.Length)];
            BitConverter.GetBytes(text.Length).CopyTo(data, 0);
            Encoding.ASCII.GetBytes(text).CopyTo(data, 4);

            return data;
        }

        private static byte[] Slice(byte[] data, int start, int end)
        {
            byte[] slice = new byte[Math.Max(0, end - start)];
            Buffer.BlockCopy(data, start, slice, 0, slice.Length);

            return slice;
        }

        private static int IndexOf(byte[] data, byte[] value, int start)
        {
            for (int i = start; i <= data.Length - value.Length; i++)
            {
                if (IsAt(data, value, i)) return i;
            }

            return -1;
        }

        private static bool IsAt(byte[] data, byte[] value, int position)
        {
            int matching = 0;
            while (matching < value.Length && data[position + matching] == value[matching]) matching++;

            return matching == value.Length;
        }
    }
}

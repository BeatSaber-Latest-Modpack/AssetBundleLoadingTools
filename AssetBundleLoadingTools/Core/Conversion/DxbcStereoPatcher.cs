using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace AssetBundleLoadingTools.Core.Conversion
{
    /// <summary>
    /// Edits compiled Direct3D 11 shaders that were made for Unity's old single pass stereo, where a constant says which eye is drawn, so
    /// they work with single pass instanced: the eye is the lowest bit of the instance number, and the vertex shader outputs the slice of
    /// the texture array to draw in. Textures of the scene are also read from that slice. Everything else stays as it was compiled.
    /// </summary>
    internal static class DxbcStereoPatcher
    {
        // Opcodes, operand types and names from d3d11TokenizedProgramFormat.hpp
        private const uint OpAnd = 1;
        private const uint OpCustomData = 53;
        private const uint OpMov = 54;
        private const uint OpRet = 62;
        private const uint OpSample = 69;
        private const uint OpSampleWithBias = 74;
        private const uint OpUtof = 86;
        private const uint OpDclResource = 88;
        private const uint OpDclInputSgv = 96;
        private const uint OpDclInputPsSiv = 100;
        private const uint OpDclOutputSiv = 103;
        private const uint OpDclTemps = 104;
        private const uint OperandImmediate32 = 4;
        private const uint OperandImmediate64 = 5;
        private const uint OperandResource = 7;
        private const uint OperandConstantBuffer = 8;
        private const uint ResourceTexture2D = 3;
        private const uint ResourceTexture2DArray = 8;
        private const uint ExtendedResourceDimension = 2;
        private const uint NameRenderTargetArrayIndex = 4;
        private const uint NameInstanceId = 8;
        private const uint ExtendedBit = 1u << 31;
        private const uint ConstantInterpolation = 1u << 11;

        // Operands for the x component of a register
        private const uint TempDestination = 0x00100012;
        private const uint TempDestinationXY = 0x00100032;
        private const uint TempDestinationZ = 0x00100042;
        private const uint TempSource = 0x0010000A;
        private const uint TempSourceXYZ = 0x00100246;
        private const uint InputDestination = 0x00101012;
        private const uint InputSource = 0x0010100A;
        private const uint OutputDestination = 0x00102012;
        private const uint ImmediateScalar = 0x00004001;

        // Lets a vertex shader write the slice, which otherwise needs a geometry shader
        private const ulong FeatureArrayIndexFromAnyShader = 0x2000;

        private const string InstanceIdSemantic = "SV_InstanceID";
        private const string ArrayIndexSemantic = "SV_RenderTargetArrayIndex";

        private class Element(string name, uint index, uint systemValue, uint componentType, uint register, uint mask)
        {
            public string Name { get; } = name;

            public uint Index { get; } = index;

            public uint SystemValue { get; } = systemValue;

            public uint ComponentType { get; } = componentType;

            public uint Register { get; } = register;

            public uint Mask { get; } = mask;
        }

        /// <summary>
        /// Patches a vertex shader.
        /// </summary>
        /// <param name="code">The whole compiled shader.</param>
        /// <param name="eyeBuffer">The constant buffer slot with the eye, or null if the shader doesn't use it.</param>
        /// <param name="sliceRegister">The output register for the slice, which is the one the pixel shader has to read it from.</param>
        public static byte[] PatchVertex(byte[] code, uint? eyeBuffer, uint sliceRegister) => Patch(code, true, eyeBuffer, [], sliceRegister);

        /// <summary>
        /// Patches a pixel shader that uses the eye or textures of the scene.
        /// </summary>
        /// <param name="code">The whole compiled shader.</param>
        /// <param name="eyeBuffer">The constant buffer slot with the eye, or null if the shader doesn't use it.</param>
        /// <param name="sceneTextures">The slots of textures that have a slice for each eye now.</param>
        /// <param name="sliceRegister">The register the vertex shader puts the slice in.</param>
        public static byte[] PatchPixel(byte[] code, uint? eyeBuffer, uint[] sceneTextures, uint sliceRegister) => Patch(code, false, eyeBuffer, sceneTextures, sliceRegister);

        /// <summary>
        /// Gets the first input register that a pixel shader doesn't use.
        /// </summary>
        public static uint GetFreeInputRegister(byte[] code) => NextRegister(ReadSignature(DxbcFile.ReadChunks(code).Find(c => c.Key == "ISGN").Value));

        /// <summary>
        /// Whether a vertex shader already draws to the slice of an eye.
        /// </summary>
        public static bool OutputsSlice(byte[] code) =>
            ReadSignature(DxbcFile.ReadChunks(code).Find(c => c.Key == "OSGN").Value).Any(e => e.Name.Equals(ArrayIndexSemantic, StringComparison.OrdinalIgnoreCase));

        /// <summary>
        /// Gets the first output register that a vertex shader doesn't use.
        /// </summary>
        public static uint GetFreeOutputRegister(byte[] code) => NextRegister(ReadSignature(DxbcFile.ReadChunks(code).Find(c => c.Key == "OSGN").Value));

        private static byte[] Patch(byte[] code, bool vertex, uint? eyeBuffer, uint[] sceneTextures, uint sliceRegister)
        {
            List<KeyValuePair<string, byte[]>> chunks = DxbcFile.ReadChunks(code);
            int programIndex = chunks.FindIndex(c => c.Key is "SHDR" or "SHEX");
            int inputIndex = chunks.FindIndex(c => c.Key == "ISGN");
            int outputIndex = chunks.FindIndex(c => c.Key == "OSGN");
            if (programIndex < 0 || inputIndex < 0 || outputIndex < 0) throw new NotSupportedException("has an unknown code layout");

            List<Element> inputs = ReadSignature(chunks[inputIndex].Value);
            List<Element> outputs = ReadSignature(chunks[outputIndex].Value);
            uint inputRegister = vertex ? NextRegister(inputs) : sliceRegister;

            if (vertex)
            {
                if (inputs.Any(e => e.Name.Equals(InstanceIdSemantic, StringComparison.OrdinalIgnoreCase))) throw new NotSupportedException("already uses the instance number");

                inputs.Add(new Element(InstanceIdSemantic, 0, NameInstanceId, 1, inputRegister, 0x0101));
                outputs.Add(new Element(ArrayIndexSemantic, 0, NameRenderTargetArrayIndex, 1, sliceRegister, 0x0E01));
            }
            else
            {
                inputs.Add(new Element(ArrayIndexSemantic, 0, NameRenderTargetArrayIndex, 1, inputRegister, 0x0101));
            }

            uint[] tokens = new uint[chunks[programIndex].Value.Length / 4];
            Buffer.BlockCopy(chunks[programIndex].Value, 0, tokens, 0, tokens.Length * 4);
            uint[] patched = PatchProgram(tokens, vertex, eyeBuffer, sceneTextures, inputRegister, sliceRegister);
            byte[] program = new byte[patched.Length * 4];
            Buffer.BlockCopy(patched, 0, program, 0, program.Length);

            chunks[programIndex] = new("SHEX", program);
            chunks[inputIndex] = new("ISGN", WriteSignature(inputs));
            chunks[outputIndex] = new("OSGN", WriteSignature(outputs));
            // Statistics and reflection wouldn't match anymore, and aren't needed
            chunks.RemoveAll(c => c.Key is "SFI0" or "STAT" or "RDEF");
            if (vertex) chunks.Add(new("SFI0", BitConverter.GetBytes(FeatureArrayIndexFromAnyShader)));

            return DxbcFile.WriteChunks(chunks);
        }

        private static uint[] PatchProgram(uint[] tokens, bool vertex, uint? eyeBuffer, uint[] sceneTextures, uint inputRegister, uint sliceRegister)
        {
            List<uint[]> declarations = [];
            List<uint[]> instructions = [];
            uint temps = 0;
            int length;

            // The first two tokens are the version and length
            for (int i = 2; i < tokens.Length; i += length)
            {
                uint opcode = tokens[i] & 0x7FF;
                length = (int)(opcode == OpCustomData ? tokens[i + 1] : (tokens[i] >> 24) & 0x7F);
                if (length <= 0 || i + length > tokens.Length) throw new InvalidDataException("has an invalid instruction");

                uint[] instruction = new uint[length];
                Array.Copy(tokens, i, instruction, 0, length);

                if (opcode == OpDclTemps)
                {
                    temps = instruction[1];
                }
                else if (instructions.Count == 0 && (IsDeclaration(opcode) || opcode == OpCustomData))
                {
                    declarations.Add(instruction);
                }
                else
                {
                    instructions.Add(instruction);
                }
            }

            // The eye gets a register of its own, and so do coordinates with the slice
            uint eye = temps;
            uint coordinates = temps + 1;
            declarations.Add([Opcode(OpDclTemps, 2), temps + 2]);
            List<uint[]> patched = [];

            if (vertex)
            {
                declarations.Add([Opcode(OpDclInputSgv, 4), InputDestination, inputRegister, NameInstanceId]);
                declarations.Add([Opcode(OpDclOutputSiv, 4), OutputDestination, sliceRegister, NameRenderTargetArrayIndex]);
                patched.Add([Opcode(OpAnd, 7), TempDestination, eye, InputSource, inputRegister, ImmediateScalar, 1]);
            }
            else
            {
                declarations.Add([Opcode(OpDclInputPsSiv, 4) | ConstantInterpolation, InputDestination, inputRegister, NameRenderTargetArrayIndex]);
                patched.Add([Opcode(OpMov, 5), TempDestination, eye, InputSource, inputRegister]);
                if (sceneTextures.Length > 0) patched.Add([Opcode(OpUtof, 5), TempDestinationZ, coordinates, InputSource, inputRegister]);
            }

            foreach (uint[] declaration in declarations.Where(d => (d[0] & 0x7FF) == OpDclResource && sceneTextures.Contains(d[2])))
            {
                if (((declaration[0] >> 11) & 0x1F) != ResourceTexture2D) throw new NotSupportedException("reads the scene in an unexpected way");
                declaration[0] = (declaration[0] & ~(0x1Fu << 11)) | (ResourceTexture2DArray << 11);
            }

            foreach (uint[] instruction in instructions)
            {
                uint opcode = instruction[0] & 0x7FF;

                if (vertex && opcode == OpRet)
                {
                    patched.Add([Opcode(OpMov, 5), OutputDestination, sliceRegister, TempSource, eye]);
                }

                uint[] replaced = eyeBuffer is { } buffer && opcode != OpCustomData ? ReplaceEye(instruction, buffer, eye) : instruction;

                if (opcode != OpCustomData && UsesTexture(replaced, sceneTextures))
                {
                    if (opcode is < OpSample or > OpSampleWithBias) throw new NotSupportedException("reads the scene in an unexpected way");
                    AddSceneSample(replaced, coordinates, patched);
                }
                else
                {
                    patched.Add(replaced);
                }
            }

            // The same kind of program, as shader model 5.0
            List<uint> result = [(tokens[0] & ~0xFFu) | 0x50, 0];
            foreach (uint[] part in declarations.Concat(patched)) result.AddRange(part);
            result[1] = (uint)result.Count;

            return result.ToArray();
        }

        private static uint Opcode(uint opcode, uint length) => opcode | (length << 24);

        private static bool IsDeclaration(uint opcode) => opcode is (>= 88 and <= 106) or (>= 143 and <= 162) or 206;

        private static bool UsesTexture(uint[] instruction, uint[] textures)
        {
            if (textures.Length == 0) return false;

            for (int i = SkipExtended(instruction, 0); i < instruction.Length; i = OperandEnd(instruction, i))
            {
                if (OperandType(instruction[i]) == OperandResource && textures.Contains(instruction[SkipExtended(instruction, i)])) return true;
            }

            return false;
        }

        /// <summary>
        /// Samples from the eye's slice: the coordinates, which are the second operand, get it as their third component.
        /// </summary>
        private static void AddSceneSample(uint[] sample, uint coordinates, List<uint[]> result)
        {
            int operands = SkipExtended(sample, 0);
            int start = OperandEnd(sample, operands);
            int end = OperandEnd(sample, start);

            List<uint> move = [0, TempDestinationXY, coordinates, .. sample.Skip(start).Take(end - start)];
            move[0] = Opcode(OpMov, (uint)move.Count);
            result.Add(move.ToArray());

            List<uint> arraySample = [.. sample.Take(start), TempSourceXYZ, coordinates, .. sample.Skip(end)];
            arraySample[0] = (arraySample[0] & ~(0x7Fu << 24)) | ((uint)arraySample.Count << 24);

            // Shader model 5 repeats the kind of texture in the instruction
            for (int i = 1; i < operands; i++)
            {
                if ((arraySample[i] & 0x3F) == ExtendedResourceDimension) arraySample[i] = (arraySample[i] & ~(0x1Fu << 6)) | (ResourceTexture2DArray << 6);
            }

            result.Add(arraySample.ToArray());
        }

        private static uint[] ReplaceEye(uint[] instruction, uint eyeBuffer, uint eyeRegister)
        {
            int operands = SkipExtended(instruction, 0);
            List<uint> result = new(instruction.Length);
            result.AddRange(instruction.Take(operands));
            ReplaceEye(instruction, operands, instruction.Length, eyeBuffer, eyeRegister, result);
            result[0] = (result[0] & ~(0x7Fu << 24)) | ((uint)result.Count << 24);

            return result.ToArray();
        }

        private static void ReplaceEye(uint[] tokens, int position, int end, uint eyeBuffer, uint eyeRegister, List<uint> result)
        {
            while (position < end)
            {
                uint token = tokens[position];
                uint type = OperandType(token);
                int operandEnd = OperandEnd(tokens, position);
                int index = SkipExtended(tokens, position);

                if (type == OperandConstantBuffer && Representation(token, 0) == 0 && tokens[index] == eyeBuffer)
                {
                    if (Dimensions(token) != 2 || Representation(token, 1) != 0 || tokens[index + 1] != 0) throw new NotSupportedException("reads the eye in an unexpected way");

                    // The same component and modifiers, but from the register
                    result.Add((token & (ExtendedBit | 0xFFF)) | (1u << 20));
                    result.AddRange(tokens.Skip(position + 1).Take(index - position - 1));
                    result.Add(eyeRegister);
                }
                else if (type is OperandImmediate32 or OperandImmediate64)
                {
                    result.AddRange(tokens.Skip(position).Take(operandEnd - position));
                }
                else
                {
                    result.AddRange(tokens.Skip(position).Take(index - position));

                    for (int dimension = 0; dimension < Dimensions(token); dimension++)
                    {
                        uint representation = Representation(token, dimension);

                        for (int i = ImmediateTokens(representation); i > 0; i--)
                        {
                            result.Add(tokens[index++]);
                        }

                        if (!IsRelative(representation)) continue;

                        // The index is an operand itself
                        int relativeEnd = OperandEnd(tokens, index);
                        ReplaceEye(tokens, index, relativeEnd, eyeBuffer, eyeRegister, result);
                        index = relativeEnd;
                    }
                }

                position = operandEnd;
            }
        }

        private static int OperandEnd(uint[] tokens, int position)
        {
            uint token = tokens[position];
            int index = SkipExtended(tokens, position);
            int components = (token & 3) switch { 0 => 0, 1 => 1, 2 => 4, _ => throw new NotSupportedException("has an unknown operand size") };

            switch (OperandType(token))
            {
                case OperandImmediate32: return index + components;
                case OperandImmediate64: return index + (components * 2);
            }

            for (int dimension = 0; dimension < Dimensions(token); dimension++)
            {
                uint representation = Representation(token, dimension);
                index += ImmediateTokens(representation);
                if (IsRelative(representation)) index = OperandEnd(tokens, index);
            }

            return index;
        }

        private static int SkipExtended(uint[] tokens, int position)
        {
            while ((tokens[position] & ExtendedBit) != 0) position++;
            return position + 1;
        }

        private static uint OperandType(uint token) => (token >> 12) & 0xFF;

        private static int Dimensions(uint token) => (int)((token >> 20) & 3);

        private static uint Representation(uint token, int dimension) => (token >> (22 + (3 * dimension))) & 7;

        private static bool IsRelative(uint representation) => representation >= 2;

        private static int ImmediateTokens(uint representation) => representation switch
        {
            0 or 3 => 1,
            1 or 4 => 2,
            2 => 0,
            _ => throw new NotSupportedException("has an unknown operand index"),
        };

        private static List<Element> ReadSignature(byte[] data)
        {
            List<Element> elements = [];
            int count = BitConverter.ToInt32(data, 0);

            for (int i = 0; i < count; i++)
            {
                int entry = 8 + (i * 24);
                int name = BitConverter.ToInt32(data, entry);
                uint Value(int index) => BitConverter.ToUInt32(data, entry + (index * 4));

                elements.Add(new Element(Encoding.ASCII.GetString(data, name, Array.IndexOf(data, (byte)0, name) - name), Value(1), Value(2), Value(3), Value(4), Value(5)));
            }

            return elements;
        }

        private static byte[] WriteSignature(List<Element> elements)
        {
            using MemoryStream names = new();
            Dictionary<string, int> offsets = [];

            foreach (string name in elements.Select(e => e.Name).Distinct())
            {
                offsets[name] = 8 + (elements.Count * 24) + (int)names.Length;
                byte[] text = Encoding.ASCII.GetBytes(name + "\0");
                names.Write(text, 0, text.Length);
            }

            while (names.Length % 4 != 0) names.WriteByte(0xAB);

            using MemoryStream stream = new();
            using BinaryWriter writer = new(stream);
            writer.Write(elements.Count);
            writer.Write(8);

            foreach (Element element in elements)
            {
                writer.Write(offsets[element.Name]);
                writer.Write(element.Index);
                writer.Write(element.SystemValue);
                writer.Write(element.ComponentType);
                writer.Write(element.Register);
                writer.Write(element.Mask);
            }

            writer.Write(names.ToArray());

            return stream.ToArray();
        }

        // Some outputs, like the depth, don't have a register
        private static uint NextRegister(List<Element> elements) => elements.Where(e => e.Register != uint.MaxValue).Select(e => e.Register + 1).DefaultIfEmpty(0u).Max();
    }
}

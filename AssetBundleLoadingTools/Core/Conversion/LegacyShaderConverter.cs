using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AssetsTools.NET;
using AssetsTools.NET.Extra;

namespace AssetBundleLoadingTools.Core.Conversion
{
    /// <summary>
    /// Makes a shader that was compiled for the built-in render pipeline and Unity's old single pass stereo work in URP with single pass
    /// instanced, by editing its compiled code (see <see cref="DxbcStereoPatcher"/>), keywords and LightMode tags. GrabPass, which URP
    /// doesn't have, is replaced by its Opaque Texture.
    /// </summary>
    internal static class LegacyShaderConverter
    {
        private const string OldStereoKeyword = "UNITY_SINGLE_PASS_STEREO";
        private const string NewStereoKeyword = "STEREO_INSTANCING_ON";
        private const string EyeBufferName = "UnityStereoEyeIndex";
        private const string DefaultGrabTexture = "_GrabTexture";
        private const string OpaqueTexture = "_CameraOpaqueTexture";
        private const int Direct3D11 = 4;
        private const int NormalPass = 0;
        private const int GrabPass = 2;

        // Program types
        private const int VertexShaderModel4 = 15;
        private const int VertexShaderModel5 = 16;
        private const int PixelShaderModel4 = 17;
        private const int PixelShaderModel5 = 18;

        /// <summary>
        /// The tag on passes that read the Opaque Texture. Its value is the keywords a material needs for that, or
        /// <see cref="OpaqueTextureAlways"/>
        /// </summary>
        public const string OpaqueTextureTag = "ABLTOpaqueTexture";

        public const string OpaqueTextureAlways = "Always";

        /// <summary>
        /// The tag on all passes of shaders from old bundles that says how they can be drawn: one of the three below. There's no other way to
        /// tell once a shader is loaded
        /// </summary>
        public const string StereoTag = "ABLTStereo";

        public const string StereoInstanced = "Instanced";

        public const string StereoPerEye = "PerEye";

        public const string StereoUnsupported = "Unsupported";

        /// <summary>
        /// The tag on all passes of shaders with a basic lit pass (ForwardBase) but none for additional lights, unlike e.g. Unity's Standard
        /// shader. The built-in render pipeline drew them after others
        /// </summary>
        public const string BasicLitTag = "ABLTBasicLit";

        /// <summary>
        /// The LightModes of shaders that have to be drawn once per eye, by <see cref="LegacyPassRenderer"/>. One for each pass, because only
        /// the first pass with the same one is drawn
        /// </summary>
        public static readonly string[] PerEyeLightModes = Enumerable.Range(0, 8).Select(i => $"ABLTPerEye{i}").ToArray();

        // GPU instancing needs the instance number for itself. It only matters for materials that turn it on, which still work without it
        private static readonly string[] InstancingKeywords = ["INSTANCING_ON", "PROCEDURAL_INSTANCING_ON"];

        // The LightModes URP draws, in that order
        private static readonly string[] UrpLightModes = ["SRPDefaultUnlit", "UniversalForward", "UniversalForwardOnly"];

        // The built-in pipeline's LightModes that the game drew. Others were for shadows, deferred rendering, additional lights or the editor
        private static readonly string[] DrawnLightModes = ["", "Always", "ForwardBase", "Vertex"];

        /// <summary>
        /// Whether the shader was made for URP already, so it has to stay as it is.
        /// </summary>
        public static bool IsForUrp(AssetTypeValueField shader) => shader["m_ParsedForm"]["m_SubShaders.Array"].Children
            .SelectMany(s => s["m_Passes.Array"].Children)
            .Any(p => UrpLightModes.Contains(GetLightMode(p)?["second"].AsString ?? string.Empty, StringComparer.OrdinalIgnoreCase));

        /// <summary>
        /// Converts the shader, if every pass that is drawn can be converted.
        /// </summary>
        /// <param name="shader">The shader asset. If it can't be converted, it may have been changed in part and must not be used anymore.</param>
        /// <param name="reason">Why it can't be converted.</param>
        /// <returns>Whether the shader works now.</returns>
        public static bool Convert(AssetTypeValueField shader, out string? reason)
        {
            reason = null;
            List<AssetTypeValueField> subShaders = shader["m_ParsedForm"]["m_SubShaders.Array"].Children;
            List<AssetTypeValueField> passes = subShaders.SelectMany(s => s["m_Passes.Array"].Children).ToList();
            List<AssetTypeValueField> drawn = passes.Where(p => p["m_Type"].AsInt == NormalPass && IsDrawn(p)).ToList();

            if (drawn.Count == 0)
            {
                reason = "has nothing to draw";
                return false;
            }

            if (drawn.All(p => SupportsInstancedStereo(p, shader)) && passes.All(p => p["m_Type"].AsInt != GrabPass))
            {
                if (!SetLightModes(subShaders, UrpLightModes))
                {
                    reason = "has too many passes";
                    return false;
                }

                AddTags(passes, StereoInstanced);

                return true;
            }

            if (HasSharedKeywords(shader))
            {
                reason = "is from a Unity version without the old single pass stereo";
                return false;
            }

            try
            {
                if (shader["platforms.Array"].Children is not { Count: 1 } platforms || platforms[0].AsInt != Direct3D11) throw new NotSupportedException("isn't only for Direct3D 11");

                ShaderBlob blob = new(shader);
                string[] grabTextures = passes.Where(p => p["m_Type"].AsInt == GrabPass)
                    .Select(p => p["m_TextureName"].AsString is { Length: > 0 } name ? name : DefaultGrabTexture)
                    .Distinct().ToArray();

                foreach (AssetTypeValueField pass in drawn)
                {
                    if (grabTextures.Length > 0) AddOpaqueTextureTag(pass, blob, grabTextures);
                    ConvertPass(pass, blob, grabTextures);
                }

                foreach (AssetTypeValueField subShader in subShaders)
                {
                    subShader["m_Passes.Array"].Children.RemoveAll(p => p["m_Type"].AsInt == GrabPass);
                }

                if (!SetLightModes(subShaders, UrpLightModes)) throw new NotSupportedException("has too many passes");
                AddTags(passes, StereoInstanced);
                blob.Save();

                return true;
            }
            catch (Exception ex) when (IsConversionException(ex))
            {
                reason = ex.Message;

                return false;
            }
        }

        /// <summary>
        /// Marks a shader that can't be converted, and makes it one that is drawn once per eye if possible.
        /// </summary>
        public static void MarkUnconverted(AssetTypeValueField shader)
        {
            List<AssetTypeValueField> subShaders = shader["m_ParsedForm"]["m_SubShaders.Array"].Children;
            List<AssetTypeValueField> passes = subShaders.SelectMany(s => s["m_Passes.Array"].Children).ToList();
            bool perEye = passes.All(p => p["m_Type"].AsInt != GrabPass) && shader["platforms.Array"].Children.Any(p => p.AsInt == Direct3D11) && SetLightModes(subShaders, PerEyeLightModes);

            AddTags(passes, perEye ? StereoPerEye : StereoUnsupported);
        }

        private static void ConvertPass(AssetTypeValueField pass, ShaderBlob blob, string[] grabTextures)
        {
            if (new[] { "progGeometry", "progHull", "progDomain" }.Any(stage => pass[stage]["m_SubPrograms.Array"].Children.Count > 0))
            {
                throw new NotSupportedException("has geometry or tessellation stages");
            }

            Dictionary<int, string> names = GetNames(pass);
            List<AssetTypeValueField> vertexPrograms = pass["progVertex"]["m_SubPrograms.Array"].Children;
            List<AssetTypeValueField> pixelPrograms = pass["progFragment"]["m_SubPrograms.Array"].Children;

            // Replaced by the converted ones
            vertexPrograms.RemoveAll(p => GetKeywords(p, names).Contains(NewStereoKeyword));
            pixelPrograms.RemoveAll(p => GetKeywords(p, names).Contains(NewStereoKeyword));
            pass["m_NameIndices.Array"].Children.RemoveAll(n => n["first"].AsString == NewStereoKeyword);

            bool UsesGrabTexture(AssetTypeValueField programField)
            {
                ShaderProgram program = blob.GetProgram(programField["m_BlobIndex"].AsInt);
                return grabTextures.Any(t => program.FindTexture(t) != null);
            }

            if (vertexPrograms.Any(UsesGrabTexture)) throw new NotSupportedException("reads the scene in an unexpected way");
            if (!vertexPrograms.Any(p => GetKeywords(p, names).Contains(OldStereoKeyword))) throw new NotSupportedException("has no variant for single pass stereo");

            // Vertex programs put the eye in a register that pixel programs read it from, so it has to be free in all of them. It's the same
            // for every variant, since the two kinds don't have to have the same ones
            uint sliceRegister = 0;
            ForEachStereoProgram(vertexPrograms, names, p => sliceRegister = Math.Max(sliceRegister, DxbcStereoPatcher.GetFreeOutputRegister(blob.GetProgram(p["m_BlobIndex"].AsInt).Code)));
            ForEachStereoProgram(pixelPrograms, names, p => sliceRegister = Math.Max(sliceRegister, DxbcStereoPatcher.GetFreeInputRegister(blob.GetProgram(p["m_BlobIndex"].AsInt).Code)));

            ConvertPrograms(vertexPrograms, names, blob, (program, eyeBuffer) =>
            {
                program.Code = DxbcStereoPatcher.PatchVertex(program.Code, eyeBuffer, sliceRegister);
                if (program.Type == VertexShaderModel4) program.Type = VertexShaderModel5;
            });

            ConvertPrograms(pixelPrograms, names, blob, (program, eyeBuffer) =>
            {
                uint[] slots = grabTextures.Select(program.FindTexture).OfType<uint>().ToArray();
                if (eyeBuffer == null && slots.Length == 0) return;

                program.Code = DxbcStereoPatcher.PatchPixel(program.Code, eyeBuffer, slots, sliceRegister);
                if (program.Type == PixelShaderModel4) program.Type = PixelShaderModel5;

                foreach (string texture in grabTextures) program.ReplaceTexture(texture, OpaqueTexture, true);
            });

            // Without stereo it's a single texture
            foreach (AssetTypeValueField programField in pixelPrograms.Where(UsesGrabTexture))
            {
                ShaderProgram program = blob.GetProgram(programField["m_BlobIndex"].AsInt);
                foreach (string texture in grabTextures) program.ReplaceTexture(texture, OpaqueTexture, false);
                programField["m_BlobIndex"].AsInt = blob.Add(program);
            }

            foreach (AssetTypeValueField name in pass["m_NameIndices.Array"].Children)
            {
                if (name["first"].AsString == OldStereoKeyword) name["first"].AsString = NewStereoKeyword;
            }
        }

        private static void ConvertPrograms(List<AssetTypeValueField> programs, Dictionary<int, string> names, ShaderBlob blob, Action<ShaderProgram, uint?> convert)
        {
            programs.RemoveAll(program => GetKeywords(program, names) is var keywords && keywords.Contains(OldStereoKeyword) && keywords.Intersect(InstancingKeywords).Any());

            ForEachStereoProgram(programs, names, programField =>
            {
                ShaderProgram program = blob.GetProgram(programField["m_BlobIndex"].AsInt);
                convert(program, program.FindConstantBuffer(EyeBufferName));
                program.ReplaceKeyword(OldStereoKeyword, NewStereoKeyword);
                programField["m_BlobIndex"].AsInt = blob.Add(program);
                programField["m_GpuProgramType"].AsInt = program.Type;
            });
        }

        /// <summary>
        /// Goes through the programs for the old single pass stereo.
        /// </summary>
        private static void ForEachStereoProgram(List<AssetTypeValueField> programs, Dictionary<int, string> names, Action<AssetTypeValueField> action)
        {
            foreach (AssetTypeValueField program in programs)
            {
                if (GetKeywords(program, names).Contains(OldStereoKeyword)) action(program);
            }
        }

        private static void AddOpaqueTextureTag(AssetTypeValueField pass, ShaderBlob blob, string[] grabTextures)
        {
            Dictionary<int, string> names = GetNames(pass);
            List<List<string>> users = pass["progFragment"]["m_SubPrograms.Array"].Children
                .Where(p => blob.GetProgram(p["m_BlobIndex"].AsInt) is var program && grabTextures.Any(t => program.FindTexture(t) != null))
                .Select(p => GetKeywords(p, names)).ToList();

            if (users.Count == 0) return;

            // Only the shader's own keywords, which start like this by convention. Others, like for the kind of light, aren't set on materials
            string[] required = users.Aggregate((a, b) => a.Intersect(b).ToList()).Where(k => k.StartsWith("_", StringComparison.Ordinal)).ToArray();
            AddTag(pass, OpaqueTextureTag, required.Length > 0 ? string.Join(" ", required) : OpaqueTextureAlways);
        }

        private static void AddTags(List<AssetTypeValueField> passes, string stereo)
        {
            foreach (AssetTypeValueField pass in passes)
            {
                AddTag(pass, StereoTag, stereo);
            }
        }

        private static void AddTag(AssetTypeValueField pass, string name, string value)
        {
            AssetTypeValueField tags = pass["m_State"]["m_Tags"]["tags.Array"];
            AssetTypeValueField tag = ValueBuilder.DefaultValueFieldFromArrayTemplate(tags);
            tag["first"].AsString = name;
            tag["second"].AsString = value;
            tags.Children.Add(tag);
        }

        /// <summary>
        /// Whether keyword names are in the shader instead of each pass, as since Unity 2021.
        /// </summary>
        private static bool HasSharedKeywords(AssetTypeValueField shader) => !shader["m_ParsedForm"]["m_KeywordNames.Array"].IsDummy;

        private static bool SupportsInstancedStereo(AssetTypeValueField pass, AssetTypeValueField shader)
        {
            if (HasSharedKeywords(shader)) return shader["m_ParsedForm"]["m_KeywordNames.Array"].Children.Any(k => k.AsString == NewStereoKeyword);

            Dictionary<int, string> names = GetNames(pass);
            if (!names.ContainsValue(NewStereoKeyword)) return false;

            // In some it was turned on for the project, but the shader wasn't made for it and only draws in the left eye
            try
            {
                ShaderBlob blob = new(shader);

                return pass["progVertex"]["m_SubPrograms.Array"].Children
                    .Where(p => GetKeywords(p, names).Contains(NewStereoKeyword))
                    .All(p => DxbcStereoPatcher.OutputsSlice(blob.GetProgram(p["m_BlobIndex"].AsInt).Code));
            }
            catch (Exception ex) when (IsConversionException(ex))
            {
                return false;
            }
        }

        private static bool IsConversionException(Exception ex) => ex is NotSupportedException or InvalidDataException or ArgumentException or IndexOutOfRangeException or OverflowException;

        private static bool IsDrawn(AssetTypeValueField pass) => DrawnLightModes.Contains(GetLightMode(pass)?["second"].AsString ?? string.Empty, StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Gives each pass that is drawn a different LightMode, in order, and the others one that nothing draws.
        /// </summary>
        /// <returns>Whether there were enough of them.</returns>
        private static bool SetLightModes(List<AssetTypeValueField> subShaders, string[] lightModes)
        {
            List<List<AssetTypeValueField>> drawn = subShaders.Select(s => s["m_Passes.Array"].Children.Where(p => p["m_Type"].AsInt == NormalPass && IsDrawn(p)).ToList()).ToList();
            if (drawn.Any(p => p.Count > lightModes.Length)) return false;

            List<AssetTypeValueField> allPasses = subShaders.SelectMany(s => s["m_Passes.Array"].Children).ToList();
            bool HasLightMode(string name) => allPasses.Any(p => GetLightMode(p)?["second"].AsString.Equals(name, StringComparison.OrdinalIgnoreCase) == true);

            if (HasLightMode("ForwardBase") && !HasLightMode("ForwardAdd"))
            {
                foreach (AssetTypeValueField pass in allPasses) AddTag(pass, BasicLitTag, "True");
            }

            foreach (AssetTypeValueField pass in allPasses.Except(drawn.SelectMany(p => p)))
            {
                if (GetLightMode(pass) is { } tag) tag["second"].AsString = $"BuiltIn{tag["second"].AsString}";
            }

            foreach (List<AssetTypeValueField> passes in drawn)
            {
                for (int i = 0; i < passes.Count; i++)
                {
                    if (GetLightMode(passes[i]) is { } tag)
                    {
                        tag["second"].AsString = lightModes[i];
                    }
                    else
                    {
                        AddTag(passes[i], "LIGHTMODE", lightModes[i]);
                    }
                }
            }

            return true;
        }

        private static AssetTypeValueField? GetLightMode(AssetTypeValueField pass) =>
            pass["m_State"]["m_Tags"]["tags.Array"].Children.FirstOrDefault(t => t["first"].AsString.Equals("LightMode", StringComparison.OrdinalIgnoreCase));

        private static Dictionary<int, string> GetNames(AssetTypeValueField pass) => pass["m_NameIndices.Array"].Children.ToDictionary(n => n["second"].AsInt, n => n["first"].AsString);

        private static List<string> GetKeywords(AssetTypeValueField program, Dictionary<int, string> names)
        {
            // The first one was split in the other two in Unity 2019.1
            return new[] { "m_KeywordIndices.Array", "m_GlobalKeywordIndices.Array", "m_LocalKeywordIndices.Array" }
                .Select(field => program[field])
                .Where(field => !field.IsDummy)
                .SelectMany(field => field.Children)
                .Select(index => names[index.AsInt])
                .ToList();
        }
    }
}

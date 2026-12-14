using System.Collections.Generic;
using AssetBundleLoadingTools.Models.Shaders;
using UnityEngine;
using UnityEngine.Rendering;

namespace AssetBundleLoadingTools.Core
{
    /// <summary>
    /// Repairs for <see cref="ShaderRepairTarget.Model"/>. Shaders that were converted when the bundle was loaded (see
    /// <see cref="LegacyBundles"/>) are kept. Other materials using a known shader get its Unity 6 rebuild (matched by name,
    /// properties carry over by name), GrabPass shaders get a version sampling the URP Opaque Texture, and anything else URP
    /// can't draw gets a simple stand-in.
    /// </summary>
    internal static class ModelShaderRepair
    {
        private const string FallbackShaderName = "AssetBundleLoadingTools/Legacy Fallback";
        private const string FrostedGlassShaderName = "AssetBundleLoadingTools/Frosted Glass";
        private const string GlowKeyword = "_GLOW";
        private const string GammaLightingKeyword = "_GAMMA_LIGHTING";

        // BeatSaber/Uber only samples the scene in its "Grabpass" rendering mode
        private const string UberShaderName = "BeatSaber/Uber";
        private const string UberGrabPassKeyword = "_GRABPASS_ON";

        // Shaders that used GrabPass and have no rebuild of their own
        private static readonly Dictionary<string, string> GrabPassReplacements = new()
        {
            ["BeatSaber/FrostyNoBlurTexLight"] = FrostedGlassShaderName,
            ["BeatSaber/GlassRefraction"] = FrostedGlassShaderName,
        };

        // GrabPass shaders that only refract what's behind them; drawn as clear glass instead of being tinted
        private static readonly HashSet<string> RefractionShaders = ["BeatSaber/GlassRefraction"];

        // These sample the Opaque Texture in place of their old GrabPass
        private static readonly HashSet<string> ShadersUsingOpaqueTexture = ["BeatSaber/Standard", "BeatSaber/StandardAlpha(cookie)", FrostedGlassShaderName];

        private static readonly int MainTexId = Shader.PropertyToID("_MainTex");
        private static readonly int TexId = Shader.PropertyToID("_Tex");
        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");
        private static readonly int SrcBlendId = Shader.PropertyToID("_SrcBlend");
        private static readonly int DstBlendId = Shader.PropertyToID("_DstBlend");
        private static readonly int ZWriteId = Shader.PropertyToID("_ZWrite");
        private static readonly int AlphaToMaskId = Shader.PropertyToID("_AlphaToMask");
        private static readonly int AlphaId = Shader.PropertyToID("_Alpha");
        private static readonly int BumpMapId = Shader.PropertyToID("_BumpMap");
        private static readonly int NormalTexId = Shader.PropertyToID("_NormalTex");
        private static readonly int GlowTexId = Shader.PropertyToID("_GlowTex");
        private static readonly int LightDirId = Shader.PropertyToID("_LightDir");
        private static readonly Vector4 DefaultLightDir = new(0f, -1f, -2f, 0f);

        public static ShaderReplacementInfo Repair(IReadOnlyCollection<Material> materials, ShaderRepairOptions options)
        {
            string name = options.Name ?? "Object";
            int replaced = 0;
            List<string> fallbacks = [];
            List<string> missing = [];
            bool needsOpaqueTexture = false;

            foreach (Material material in materials)
            {
                Shader? shader = material.shader;
                string shaderName = shader != null ? shader.name : string.Empty;

                if (ShaderInspector.KeepsShader(material))
                {
                    if (options.DisableUnmaskedGlow) DisableUnmaskedGlow(material);
                    needsOpaqueTexture |= UseOpaqueTexture(material);
                    continue;
                }

                bool hasGrabPass = ShaderInspector.HasGrabPass(material);
                Texture? normalMap = material.HasProperty(BumpMapId) ? material.GetTexture(BumpMapId) : null;
                Shader? replacement = (GrabPassReplacements.TryGetValue(shaderName, out string replacementName) ? ReplacementShaders.Find(replacementName) : null)
                    ?? ReplacementShaders.Find(shaderName);

                if (replacement != null)
                {
                    SetShader(material, replacement);
                    SetLighting(material, options);

                    if (RefractionShaders.Contains(shaderName))
                    {
                        MakeClearGlass(material, normalMap);
                    }

                    if (options.DisableUnmaskedGlow && DisableUnmaskedGlow(material))
                    {
                        Plugin.Log.Debug($"{name}: turned off full-surface glow on textured material '{material.name}'");
                    }

                    needsOpaqueTexture |= SamplesOpaqueTexture(material);
                    replaced++;
                }
                else if (hasGrabPass && material.renderQueue > (int)RenderQueue.GeometryLast && ReplacementShaders.Find(FrostedGlassShaderName) is { } glass)
                {
                    // Unknown transparent GrabPass shaders are almost always refraction or distortion effects. The Opaque
                    // Texture only exists once opaque geometry is drawn, so this only works for transparent materials.
                    fallbacks.Add($"'{material.name}' ({shaderName}, as clear glass)");
                    AddMissing(missing, shaderName);
                    SetShader(material, glass);
                    MakeClearGlass(material, normalMap);
                    needsOpaqueTexture = true;
                }
                else if (shader == null || hasGrabPass || !ShaderInspector.CanRenderInUrp(shader))
                {
                    AddMissing(missing, shaderName);

                    if (ReplacementShaders.Find(FallbackShaderName) is not { } fallback) continue;

                    fallbacks.Add($"'{material.name}' ({(shader != null ? shaderName : "no shader")})");
                    ApplyFallback(material, fallback);
                }
            }

            if (replaced > 0)
            {
                Plugin.Log.Debug($"{name}: replaced the shader on {replaced} of {materials.Count} material(s) with Unity 6 rebuilds");
            }

            if (fallbacks.Count > 0)
            {
                Plugin.Log.Info($"{name}: {fallbacks.Count} material(s) use a shader that can't be drawn in Beat Saber; using a simple stand-in for: {string.Join(", ", fallbacks)}");
            }

            return new ShaderReplacementInfo(missing.Count == 0, missing, needsOpaqueTexture);
        }

        /// <summary>
        /// Whether the material's shader, one of the replacements, reads the URP Opaque Texture.
        /// </summary>
        public static bool SamplesOpaqueTexture(Material material)
        {
            string shaderName = material.shader.name;
            return ShadersUsingOpaqueTexture.Contains(shaderName) || (shaderName == UberShaderName && material.IsKeywordEnabled(UberGrabPassKeyword));
        }

        /// <summary>
        /// Makes sure that a material with a converted shader is drawn after the Opaque Texture was copied, if it reads that.
        /// </summary>
        /// <returns>Whether it does.</returns>
        public static bool UseOpaqueTexture(Material material)
        {
            if (!ShaderInspector.ReadsOpaqueTexture(material)) return false;

            if (material.renderQueue <= (int)RenderQueue.GeometryLast) material.renderQueue = (int)RenderQueue.GeometryLast + 1;

            return true;
        }

        /// <summary>
        /// Changes the shader, keeping the keywords, render queue and main texture.
        /// </summary>
        public static void SetShader(Material material, Shader shader)
        {
            // Keywords the new shader doesn't declare are dropped, and the render queue would be reset to the shader's
            string[] keywords = material.shaderKeywords;
            int renderQueue = material.renderQueue;

            // Some SDK versions of e.g. BeatSaber/Unlit Glow named the texture _MainTex while the rebuilds use _Tex
            Texture? mainTexture = null;
            Vector2 mainTextureScale = Vector2.one;
            Vector2 mainTextureOffset = Vector2.zero;

            if (material.HasProperty(MainTexId))
            {
                mainTexture = material.GetTexture(MainTexId);
                mainTextureScale = material.GetTextureScale(MainTexId);
                mainTextureOffset = material.GetTextureOffset(MainTexId);
            }

            material.shader = shader;
            material.shaderKeywords = keywords;
            material.renderQueue = renderQueue;

            // The SDK shaders normalize the light direction; a zero vector (left over from other shaders) gives NaN shading
            if (material.HasProperty(LightDirId) && ((Vector3)material.GetVector(LightDirId)).sqrMagnitude < 1e-6f)
            {
                material.SetVector(LightDirId, DefaultLightDir);
            }

            if (mainTexture != null && !material.HasProperty(MainTexId) && material.HasProperty(TexId) && material.GetTexture(TexId) == null)
            {
                material.SetTexture(TexId, mainTexture);
                material.SetTextureScale(TexId, mainTextureScale);
                material.SetTextureOffset(TexId, mainTextureOffset);
            }
        }

        /// <summary>
        /// Picks the lit shaders' version for the color space the object was built with.
        /// </summary>
        public static void SetLighting(Material material, ShaderRepairOptions options)
        {
            if (options.GammaLighting && material.shader.keywordSpace.FindKeyword(GammaLightingKeyword).isValid)
            {
                material.EnableKeyword(GammaLightingKeyword);
            }
        }

        private static void AddMissing(List<string> missing, string shaderName)
        {
            if (!missing.Contains(shaderName)) missing.Add(shaderName);
        }

        /// <summary>
        /// Frosted Glass tints what's behind it; refraction glass only distorts it.
        /// </summary>
        private static void MakeClearGlass(Material material, Texture? normalMap)
        {
            material.SetFloat(AlphaId, 0f);
            if (normalMap != null) material.SetTexture(NormalTexId, normalMap);
        }

        /// <summary>
        /// With glow on and no glow map, the SDK shaders glow over the whole surface at full strength (the map defaults to white).
        /// That's fine for solid glow colors, but on a textured material it's almost always a leftover toggle.
        /// </summary>
        private static bool DisableUnmaskedGlow(Material material)
        {
            if (!material.IsKeywordEnabled(GlowKeyword) || !material.HasProperty(GlowTexId) || material.GetTexture(GlowTexId) != null) return false;

            Texture? texture = material.HasProperty(MainTexId) ? material.GetTexture(MainTexId)
                : material.HasProperty(TexId) ? material.GetTexture(TexId) : null;

            if (texture == null) return false;

            material.DisableKeyword(GlowKeyword);
            return true;
        }

        private static void ApplyFallback(Material material, Shader fallback)
        {
            // Unity's Standard shader only uses emission when the keyword is on
            bool emission = material.IsKeywordEnabled("_EMISSION");
            // Poiyomi and similar shaders have their own transparency and cutout settings instead of Standard's blend properties
            bool transparent = material.IsKeywordEnabled("_TRANSPARENCY_ON") || material.IsKeywordEnabled("_ALPHABLEND_ON") || material.renderQueue >= 3000;
            bool cutout = material.IsKeywordEnabled("_ALPHATEST_ON") || (material.HasProperty(AlphaToMaskId) && material.GetFloat(AlphaToMaskId) > 0.5f);
            bool hasBlendProperties = material.HasProperty(SrcBlendId) && material.HasProperty(DstBlendId);

            SetShader(material, fallback);

            if (!emission && material.HasProperty(EmissionColorId))
            {
                material.SetColor(EmissionColorId, Color.black);
            }

            if (cutout)
            {
                material.EnableKeyword("_ALPHATEST_ON");
            }

            if (transparent && (!hasBlendProperties || material.GetFloat(DstBlendId) == (float)BlendMode.Zero))
            {
                material.SetFloat(SrcBlendId, (float)BlendMode.SrcAlpha);
                material.SetFloat(DstBlendId, (float)BlendMode.OneMinusSrcAlpha);
                material.SetFloat(ZWriteId, 0f);
            }
        }
    }
}

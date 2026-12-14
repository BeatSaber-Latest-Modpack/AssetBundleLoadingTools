using System;
using System.Collections.Generic;
using AssetBundleLoadingTools.Models.Shaders;
using UnityEngine;
using UnityEngine.Rendering;

namespace AssetBundleLoadingTools.Core
{
    /// <summary>
    /// Repairs for <see cref="ShaderRepairTarget.Wall"/>. Wall bundles were built for the built-in render pipeline. The game now uses URP with single pass instanced
    /// stereo, so their shaders either don't draw at all (ForwardBase/Always/GrabPass passes) or only draw in one eye.
    /// This swaps them for shaders from the embedded bundle.
    /// </summary>
    internal static class WallShaderRepair
    {
        private const string LegacyPrefix = "CustomWalls/Legacy/";
        private const string UnlitShader = "CustomWalls/Unlit";
        private const string PixelateShader = "CustomWalls/Pixelate";
        private const string RefractionShader = "CustomWalls/Refraction";
        private const string BlurShader = "CustomWalls/Blur";
        private const string ElectricShader = "CustomWalls/Electric";

        private static readonly int MainTexId = Shader.PropertyToID("_MainTex");
        private static readonly int ColorId = Shader.PropertyToID("_Color");
        private static readonly int SrcBlendId = Shader.PropertyToID("_SrcBlend");
        private static readonly int DstBlendId = Shader.PropertyToID("_DstBlend");
        private static readonly int ZWriteId = Shader.PropertyToID("_ZWrite");
        private static readonly int CullId = Shader.PropertyToID("_Cull");
        private static readonly int OpacityId = Shader.PropertyToID("_Opacity");
        private static readonly int PremultiplyId = Shader.PropertyToID("_Premultiply");
        private static readonly int OpaqueId = Shader.PropertyToID("_Opaque");
        private static readonly int UnlitEmissionId = Shader.PropertyToID("_UnlitEmission");

        // Shaders recreated for URP: the embedded walls, and common ones from downloadable walls
        private static readonly Dictionary<string, string> Replacements = new()
        {
            [".HToga/Spawn Holo (Optimized)"] = "CustomWalls/MysticalSnow",
            ["FX/BWResAll_noCull"] = PixelateShader,
            ["Particles/Standard Unlit"] = UnlitShader,
            ["Unlit/InfoTXT"] = "CustomWalls/Invisible",
            ["_L05am/Refraction+"] = RefractionShader,
            ["Shader Forge/pcRecreatedWallShader"] = ElectricShader,
            ["Shader Forge/pcRecreatedWallShader2"] = ElectricShader,
            ["Custom/Blur"] = BlurShader,
        };

        // Variants of the refraction shader keep its property names
        private static readonly int GrabpassNormalMapId = Shader.PropertyToID("_GrabpassNormalMap");

        /// <returns>The shaders URP can't draw that have no proper replacement, and whether any material now samples the Opaque Texture</returns>
        public static ShaderReplacementInfo Repair(IReadOnlyCollection<Material> materials, ShaderRepairOptions options)
        {
            var missing = new List<string>();
            var needsOpaqueTexture = false;
            foreach (var material in materials)
            {
                if (material.shader == null) continue;
                if (ShaderInspector.KeepsShader(material))
                {
                    needsOpaqueTexture |= ModelShaderRepair.UseOpaqueTexture(material);
                    continue;
                }
                Repair(material, options.Name ?? "Wall", missing);
                ModelShaderRepair.SetLighting(material, options);
                needsOpaqueTexture |= material.shader.name is PixelateShader or RefractionShader or BlurShader || ModelShaderRepair.SamplesOpaqueTexture(material);
            }
            return new ShaderReplacementInfo(missing.Count == 0, missing, needsOpaqueTexture);
        }

        private static void Repair(Material material, string objectName, List<string> missing)
        {
            var originalName = material.shader.name;

            if (!Replacements.TryGetValue(originalName, out string? replacementName) && !ShaderInspector.CanRenderInUrp(material.shader))
            {
                // BeatSaber/Uber with its grab pass on only falls back to the refraction shader when its own port is missing
                if (material.HasProperty(GrabpassNormalMapId)
                    || (originalName == "BeatSaber/Uber" && material.IsKeywordEnabled("_GRABPASS_ON") && FindRebuild(originalName) == null))
                {
                    replacementName = RefractionShader;
                }
            }

            if (replacementName != null)
            {
                // Read before the swap: keywords and properties the replacement doesn't declare are dropped
                var uber = originalName == "BeatSaber/Uber" ? UberGrabPass.Read(material) : default;
                var premultiply = material.IsKeywordEnabled("_ALPHAPREMULTIPLY_ON");
                var emission = material.IsKeywordEnabled("_EMISSION");
                if (!TrySetShader(material, replacementName)) return;
                switch (originalName)
                {
                    case "Particles/Standard Unlit":
                        FromParticlesStandardUnlit(material, premultiply, emission);
                        break;
                    case "BeatSaber/Uber":
                        uber.ApplyTo(material);
                        break;
                    case "Shader Forge/pcRecreatedWallShader2":
                        // Reverse_Ghost_Walls: no edges, dimmer, thick streaks in the wall color
                        material.SetFloat("_ElecBrightness", 1f);
                        material.SetFloat("_ElecEdge", 0f);
                        material.SetFloat("_ElecBoltWhite", 0f);
                        material.SetFloat("_ElecBoltWidth", 12f);
                        break;
                    default:
                        if (replacementName == RefractionShader)
                        {
                            material.SetFloat("_RefrOffsetMap", 0f);
                            material.SetFloat("_RefrTint", 1f);
                        }
                        break;
                }
            }
            else if (FindRebuild(originalName) is { } rebuild)
            {
                // SDK shaders (and a port of BeatSaber/Uber); same properties and keywords, recompiled for single pass instanced
                ModelShaderRepair.SetShader(material, rebuild);
            }
            else if (!ShaderInspector.CanRenderInUrp(material.shader))
            {
                if (!missing.Contains(originalName)) missing.Add(originalName);
                var textureProperty = FindMainTexture(material);
                var texture = textureProperty != null ? material.GetTexture(textureProperty) : null;
                var scale = textureProperty != null ? material.GetTextureScale(textureProperty) : Vector2.one;
                var offset = textureProperty != null ? material.GetTextureOffset(textureProperty) : Vector2.zero;
                var transparent = material.renderQueue > (int)RenderQueue.GeometryLast;
                if (!TrySetShader(material, UnlitShader)) return;
                material.SetTexture(MainTexId, texture);
                material.SetTextureScale(MainTexId, scale);
                material.SetTextureOffset(MainTexId, offset);
                if (transparent) SetTransparent(material);
                else SetOpaque(material);
            }
            else
            {
                return;
            }

            Plugin.Log.Debug($"{objectName}: replaced shader '{originalName}' with '{material.shader.name}'");
        }

        // The CustomWalls SDK has shaders of its own, and versions of shared ones that differ from the avatar and platform SDKs'
        private static Shader? FindRebuild(string shaderName) =>
            ReplacementShaders.Find(LegacyPrefix + shaderName) ?? ReplacementShaders.Find(shaderName);

        private static bool TrySetShader(Material material, string shaderName)
        {
            if (ReplacementShaders.Find(shaderName) is not { } shader) return false;
            // Properties with the same name keep their values
            material.shader = shader;
            return true;
        }

        /// <summary>
        /// "Particles/Standard Unlit" kept its blend settings in _SrcBlend/_DstBlend/_ZWrite/_Cull, which carry over.
        /// </summary>
        private static void FromParticlesStandardUnlit(Material material, bool premultiply, bool emission)
        {
            var opaque = material.GetFloat(DstBlendId) == (float)BlendMode.Zero;
            material.SetFloat(PremultiplyId, premultiply ? 1f : 0f);
            material.SetFloat(OpaqueId, opaque ? 1f : 0f);
            material.SetFloat(UnlitEmissionId, emission ? 1f : 0f);
            // Without a texture the original drew at half opacity (PlainWalls relies on this)
            material.SetFloat(OpacityId, material.GetTexture(MainTexId) == null ? 0.5f : 1f);
            // Blended walls showed one layer, not the front and back faces on top of each other
            if (!opaque) material.SetFloat(CullId, (float)CullMode.Back);
            // Changing the shader resets the render queue; blended walls have to draw after the opaque geometry
            material.renderQueue = opaque ? (int)RenderQueue.Geometry : (int)RenderQueue.Transparent;
        }

        /// <summary>
        /// "BeatSaber/Uber" with its grab pass on (e.g. Jelly_Walls) distorts the scene behind it with an offset map.
        /// The albedo was premultiplied by its alpha; at 0 only the distortion shows.
        /// </summary>
        private readonly struct UberGrabPass
        {
            private readonly Texture? distortionMap;
            private readonly float distortionIntensity;
            private readonly float albedoAlpha;

            private UberGrabPass(Texture? distortionMap, float distortionIntensity, float albedoAlpha)
            {
                this.distortionMap = distortionMap;
                this.distortionIntensity = distortionIntensity;
                this.albedoAlpha = albedoAlpha;
            }

            public static UberGrabPass Read(Material material) => new(
                material.HasProperty("_DistortionMap") ? material.GetTexture("_DistortionMap") : null,
                material.HasProperty("_DistortionIntensity") ? material.GetFloat("_DistortionIntensity") : 0f,
                material.HasProperty("_AlbedoColor") ? material.GetColor("_AlbedoColor").a : 0f);

            public void ApplyTo(Material material)
            {
                material.SetTexture(GrabpassNormalMapId, distortionMap);
                material.SetFloat("_RefrOffsetMap", 1f);
                material.SetFloat("_NormalMapScale", 1f);
                material.SetFloat("_RefractionStrength", distortionIntensity * 0.25f);
                material.SetFloat("_ToggleScreenspace", 0f);
                material.SetVector("_GrabpassTextureMovement", Vector4.zero);
                material.SetFloat("_MainTextureStrength", 0f);
                material.SetFloat("_RefrTint", albedoAlpha);
            }
        }

        private static void SetOpaque(Material material)
        {
            material.SetFloat(SrcBlendId, (float)BlendMode.One);
            material.SetFloat(DstBlendId, (float)BlendMode.Zero);
            material.SetFloat(ZWriteId, 1f);
            material.SetFloat(CullId, (float)CullMode.Back);
            material.SetFloat(OpaqueId, 1f);
            material.SetFloat(OpacityId, 1f);
            material.SetFloat(PremultiplyId, 0f);
            material.SetFloat(UnlitEmissionId, 0f);
            if (!material.HasProperty(ColorId)) material.SetColor(ColorId, Color.white);
            material.renderQueue = -1;
        }

        /// <summary>
        /// Fallback for shaders that drew in the transparent queue: their effect is gone, but keep them see-through.
        /// </summary>
        private static void SetTransparent(Material material)
        {
            SetOpaque(material);
            material.SetFloat(SrcBlendId, (float)BlendMode.SrcAlpha);
            material.SetFloat(DstBlendId, (float)BlendMode.OneMinusSrcAlpha);
            material.SetFloat(ZWriteId, 0f);
            material.SetFloat(CullId, (float)CullMode.Off);
            material.SetFloat(OpaqueId, 0f);
            material.SetFloat(OpacityId, 0.5f);
            material.renderQueue = (int)RenderQueue.Transparent;
        }

        // Texture properties that hold data rather than the wall's look
        private static readonly string[] NonColorTextureHints =
        {
            "normal", "bump", "displace", "distort", "noise", "mask", "lookup", "grab", "matcap", "cube", "ramp", "flow", "height", "dither"
        };

        /// <summary>
        /// The texture property of the original shader that most likely holds the wall's colors (_MainTex, _Tex,
        /// _MainTexture...), or null.
        /// </summary>
        private static string? FindMainTexture(Material material)
        {
            var shader = material.shader;
            string? best = null;
            var bestScore = 0;
            for (var i = 0; i < shader.GetPropertyCount(); i++)
            {
                if (shader.GetPropertyType(i) != ShaderPropertyType.Texture) continue;
                var name = shader.GetPropertyName(i);
                if (material.GetTexture(name) is not Texture2D) continue;

                var lower = name.ToLowerInvariant();
                if (Array.Exists(NonColorTextureHints, lower.Contains)) continue;
                var score = lower is "_maintex" or "_tex" ? 3 : lower.Contains("main") || lower.Contains("albedo") ? 2 : 1;
                if (score > bestScore)
                {
                    best = name;
                    bestScore = score;
                }
            }
            return best;
        }
    }
}

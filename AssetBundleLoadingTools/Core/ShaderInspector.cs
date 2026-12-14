using AssetBundleLoadingTools.Core.Conversion;
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace AssetBundleLoadingTools.Core
{
    /// <summary>
    /// Finds out whether the current renderer can draw a shader that was compiled for an older version of the game.
    /// </summary>
    internal static class ShaderInspector
    {
        private static readonly ShaderTagId LightModeTagId = new("LightMode");

        private static readonly ShaderTagId OpaqueTextureTagId = new(LegacyShaderConverter.OpaqueTextureTag);

        private static readonly ShaderTagId BasicLitTagId = new(LegacyShaderConverter.BasicLitTag);
        private static readonly ShaderTagId StereoTagId = new(LegacyShaderConverter.StereoTag);

        private static readonly HashSet<string> BuiltInLightModes = new(StringComparer.OrdinalIgnoreCase)
        {
            "Always", "ForwardBase", "ForwardAdd", "Deferred", "PrepassBase", "PrepassFinal", "Vertex", "VertexLM", "VertexLMRGBM",
        };

        private static readonly HashSet<string> UrpLightModes = new(StringComparer.OrdinalIgnoreCase)
        {
            "SRPDefaultUnlit", "UniversalForward", "UniversalForwardOnly",
        };

        // GrabPass shaders the pass name check misses, because their GrabPass has a LightMode tag
        private static readonly HashSet<string> KnownGrabPassShaders = new(StringComparer.Ordinal) { "FX/Crystal" };

        /// <summary>
        /// Whether URP draws the shader. It only draws passes without a LightMode tag or with one of its own. A shader with any
        /// built-in pipeline pass is treated as built-in only, since what URP would draw of it is just a part (e.g. the outline).
        /// </summary>
        public static bool CanRenderInUrp(Shader shader)
        {
            if (!shader.isSupported) return false;

            bool hasUrpPass = false;

            for (int i = 0; i < shader.passCount; i++)
            {
                string lightMode = shader.FindPassTagValue(i, LightModeTagId).name;

                if (string.IsNullOrEmpty(lightMode) || UrpLightModes.Contains(lightMode))
                {
                    hasUrpPass = true;
                }
                else if (BuiltInLightModes.Contains(lightMode))
                {
                    return false;
                }
            }

            return hasUrpPass;
        }

        /// <summary>
        /// Whether the shader is from a bundle that went through <see cref="LegacyBundles"/>, even if it couldn't be converted.
        /// </summary>
        public static bool IsFromConvertedBundle(Shader shader) => shader.passCount > 0 && !string.IsNullOrEmpty(shader.FindPassTagValue(0, StereoTagId).name);

        /// <summary>
        /// Whether the built-in render pipeline drew a shader from such a bundle after others, see <see cref="LegacyShaderConverter.BasicLitTag"/>.
        /// </summary>
        public static bool WasDrawnLast(Shader shader) => shader.passCount > 0 && !string.IsNullOrEmpty(shader.FindPassTagValue(0, BasicLitTagId).name);

        /// <summary>
        /// Whether the material can keep its shader, because <see cref="LegacyBundles"/> converted it or it's drawn once per eye.
        /// </summary>
        public static bool KeepsShader(Material material)
        {
            if (material.shader == null || !material.shader.isSupported || HasGrabPass(material)) return false;

            LegacyPassRenderer.Enable();

            if (HasStereoTag(material.shader, LegacyShaderConverter.StereoInstanced)) return true;
            if (!HasStereoTag(material.shader, LegacyShaderConverter.StereoPerEye)) return false;

            LegacyPassRenderer.EnablePerEyeShaders();

            return true;
        }

        /// <summary>
        /// Whether a converted shader reads the URP Opaque Texture, which it does in place of its GrabPass, with the material's keywords.
        /// </summary>
        public static bool ReadsOpaqueTexture(Material material)
        {
            for (int i = 0; i < material.passCount; i++)
            {
                string keywords = material.shader.FindPassTagValue(i, OpaqueTextureTagId).name;
                if (string.IsNullOrEmpty(keywords)) continue;

                if (keywords.Equals(LegacyShaderConverter.OpaqueTextureAlways, StringComparison.OrdinalIgnoreCase)
                    || keywords.Split(' ').All(keyword => material.shaderKeywords.Contains(keyword, StringComparer.OrdinalIgnoreCase))) return true;
            }

            return false;
        }

        /// <summary>
        /// GrabPass is unsupported in URP and logs errors every frame. Unity has no API for it, but a GrabPass is counted as a pass
        /// and is the only kind of pass without a name (unnamed regular passes are reported as "&lt;Unnamed Pass N&gt;").
        /// </summary>
        public static bool HasGrabPass(Material? material)
        {
            if (material == null || material.shader == null) return false;
            if (KnownGrabPassShaders.Contains(material.shader.name)) return true;

            for (int i = 0; i < material.passCount; i++)
            {
                if (string.IsNullOrEmpty(material.GetPassName(i))) return true;
            }

            return false;
        }

        private static bool HasStereoTag(Shader shader, string value) => shader.passCount > 0 && shader.FindPassTagValue(0, StereoTagId).name.Equals(value, StringComparison.OrdinalIgnoreCase);
    }
}

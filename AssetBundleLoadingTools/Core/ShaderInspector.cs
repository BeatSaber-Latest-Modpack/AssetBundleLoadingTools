using System;
using System.Collections.Generic;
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
    }
}

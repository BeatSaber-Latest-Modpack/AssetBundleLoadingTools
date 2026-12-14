using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering.Universal.Internal;

namespace AssetBundleLoadingTools.Patches
{
    /// <summary>
    /// Without downsampling, the Opaque Texture isn't filtered, so glass and distortion look pixelated. What GrabPass made was.
    /// </summary>
    [HarmonyPatch(typeof(CopyColorPass), nameof(CopyColorPass.ConfigureDescriptor))]
    internal class CopyColorPass_ConfigureDescriptor
    {
        public static void Postfix(ref FilterMode filterMode)
        {
            filterMode = FilterMode.Bilinear;
        }
    }
}

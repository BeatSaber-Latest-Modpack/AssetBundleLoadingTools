using System.Collections.Generic;

namespace AssetBundleLoadingTools.Models.Shaders
{
    /// <summary>
    /// Information regarding a shader replacement operation.
    /// </summary>
    public class ShaderReplacementInfo
    {
        /// <summary>
        /// Gets whether every shader that can't be drawn in the current game had a proper replacement.
        /// </summary>
        public bool AllShadersReplaced { get; }

        /// <summary>
        /// Gets the names of the shaders that can't be drawn in the current game and have no proper replacement.
        /// Materials using them were given a simple stand-in where possible.
        /// </summary>
        public List<string> MissingShaderNames { get; }

        /// <summary>
        /// Gets whether any replacement samples the URP Opaque Texture. See <see cref="Utilities.ShaderRepair.EnsureOpaqueTexture"/>.
        /// </summary>
        public bool NeedsOpaqueTexture { get; }

        internal ShaderReplacementInfo(bool allShadersReplaced, List<string>? missingShaderNames = null, bool needsOpaqueTexture = false)
        {
            if (missingShaderNames == null) missingShaderNames = new List<string>();

            AllShadersReplaced = allShadersReplaced;
            MissingShaderNames = missingShaderNames;
            NeedsOpaqueTexture = needsOpaqueTexture;
        }
    }
}

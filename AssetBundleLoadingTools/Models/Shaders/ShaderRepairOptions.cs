namespace AssetBundleLoadingTools.Models.Shaders
{
    /// <summary>
    /// Options for the methods in <see cref="Utilities.ShaderRepair"/>.
    /// </summary>
    public class ShaderRepairOptions
    {
        /// <summary>
        /// Gets or sets what kind of object is being repaired.
        /// </summary>
        public ShaderRepairTarget Target { get; set; } = ShaderRepairTarget.Model;

        /// <summary>
        /// Gets or sets the name to use in the log. Defaults to the name of the GameObject.
        /// </summary>
        public string? Name { get; set; }

        /// <summary>
        /// Gets or sets whether the URP Opaque Texture is turned on right away if a replacement needs it. It costs a screen copy per frame, so
        /// when loading objects that may never be shown, set this to false and call <see cref="Utilities.ShaderRepair.EnsureOpaqueTexture"/>
        /// when an object with <see cref="ShaderReplacementInfo.NeedsOpaqueTexture"/> is shown.
        /// </summary>
        public bool EnableOpaqueTexture { get; set; } = true;

        /// <summary>
        /// Gets or sets whether glow is turned off on textured materials that have it on without a glow map. Those glow at full
        /// strength over the whole surface, which turns them fully white with the current bloom.
        /// </summary>
        public bool DisableUnmaskedGlow { get; set; }

        /// <summary>
        /// Gets or sets whether lit shaders (BeatSaber/Uber and BeatSaber/Standard) use the lighting they had when built in a Unity project
        /// with gamma color space, as most platforms, walls, notes and sabers were. Avatars were mostly built with linear color space.
        /// A bundle doesn't say which one it used, so this is a choice for each kind of object.
        /// </summary>
        public bool GammaLighting { get; set; }
    }
}

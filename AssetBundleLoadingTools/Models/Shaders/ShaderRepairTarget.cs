namespace AssetBundleLoadingTools.Models.Shaders
{
    /// <summary>
    /// What kind of object is being repaired. Old shaders were used differently by each kind of model, so some need different replacements.
    /// </summary>
    public enum ShaderRepairTarget
    {
        /// <summary>
        /// Avatars, platforms, notes and anything else without rules of its own. Shaders are changed on the existing materials.
        /// </summary>
        Model,

        /// <summary>
        /// Walls: adds replacements for common wall effects and keeps unknown transparent walls see-through. Shaders are changed on the existing materials.
        /// </summary>
        Wall,

        /// <summary>
        /// Sabers: only shaders with a GrabPass are replaced, by new materials assigned to the renderers. Other old shaders are
        /// left alone, to be drawn as they are after calling <see cref="Utilities.ShaderRepair.EnableLegacyPasses"/> on the spawned object.
        /// Can only be used on a GameObject.
        /// </summary>
        Saber,
    }
}

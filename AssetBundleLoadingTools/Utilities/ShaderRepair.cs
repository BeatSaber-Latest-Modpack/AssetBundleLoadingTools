using AssetBundleLoadingTools.Core;
using AssetBundleLoadingTools.Models.Shaders;
using IPA.Utilities;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace AssetBundleLoadingTools.Utilities
{
    /// <summary>
    /// Helpers to replace legacy shaders on loaded assets.
    /// </summary>
    public static class ShaderRepair
    {
        /// <summary>
        /// Replace legacy shaders on the given <see cref="GameObject"/>.
        /// </summary>
        /// <param name="gameObject">The <see cref="GameObject"/> on which to replace shaders.</param>
        /// <returns>A <see cref="ShaderReplacementInfo"/> instance containing information on the result of the operation.</returns>
        public static ShaderReplacementInfo FixShadersOnGameObject(GameObject gameObject) => FixShadersOnGameObject(gameObject, new ShaderRepairOptions());

        /// <summary>
        /// Replace legacy shaders on the given <see cref="GameObject"/>.
        /// </summary>
        /// <param name="gameObject">The <see cref="GameObject"/> on which to replace shaders.</param>
        /// <param name="options">What kind of object this is and how to repair it.</param>
        /// <returns>A <see cref="ShaderReplacementInfo"/> instance containing information on the result of the operation.</returns>
        public static ShaderReplacementInfo FixShadersOnGameObject(GameObject gameObject, ShaderRepairOptions options)
        {
            MainThreadCheck();
            ReplacementShaders.Load();

            return Repair(gameObject, options);
        }

        /// <summary>
        /// Replace legacy shaders on the given <see cref="GameObject"/> asynchronously.
        /// </summary>
        /// <param name="gameObject">The <see cref="GameObject"/> on which to replace shaders.</param>
        /// <returns>The task object representing the asynchronous operation.</returns>
        public static Task<ShaderReplacementInfo> FixShadersOnGameObjectAsync(GameObject gameObject) => FixShadersOnGameObjectAsync(gameObject, new ShaderRepairOptions());

        /// <summary>
        /// Replace legacy shaders on the given <see cref="GameObject"/> asynchronously.
        /// </summary>
        /// <param name="gameObject">The <see cref="GameObject"/> on which to replace shaders.</param>
        /// <param name="options">What kind of object this is and how to repair it.</param>
        /// <returns>The task object representing the asynchronous operation.</returns>
        public static async Task<ShaderReplacementInfo> FixShadersOnGameObjectAsync(GameObject gameObject, ShaderRepairOptions options)
        {
            MainThreadCheck();
            await ReplacementShaders.LoadAsync();

            return Repair(gameObject, options);
        }

        /// <summary>
        /// Replace the shader on the given <see cref="Material"/> if it is a legacy shader.
        /// </summary>
        /// <param name="material">The material on which the shader will be replaced, if necessary.</param>
        /// <returns>A <see cref="ShaderReplacementInfo"/> instance containing information on the result of the operation.</returns>
        public static ShaderReplacementInfo FixShaderOnMaterial(Material material) => FixShadersOnMaterials([material]);

        /// <summary>
        /// Replace legacy shaders on the given <see cref="Material"/>s.
        /// </summary>
        /// <param name="materials">The <see cref="Material"/>s on which to replace shaders.</param>
        /// <returns>A <see cref="ShaderReplacementInfo"/> instance containing information on the result of the operation.</returns>
        public static ShaderReplacementInfo FixShadersOnMaterials(List<Material> materials) => FixShadersOnMaterials(materials, new ShaderRepairOptions());

        /// <summary>
        /// Replace legacy shaders on the given <see cref="Material"/>s.
        /// </summary>
        /// <param name="materials">The <see cref="Material"/>s on which to replace shaders.</param>
        /// <param name="options">What kind of object this is and how to repair it.</param>
        /// <returns>A <see cref="ShaderReplacementInfo"/> instance containing information on the result of the operation.</returns>
        public static ShaderReplacementInfo FixShadersOnMaterials(IEnumerable<Material> materials, ShaderRepairOptions options)
        {
            MainThreadCheck();
            ReplacementShaders.Load();

            return Repair(materials, options);
        }

        /// <summary>
        /// Replace the shader on the given <see cref="Material"/> if it is a legacy shader.
        /// </summary>
        /// <param name="material">The material on which the shader will be replaced, if necessary.</param>
        /// <returns>The task object representing the asynchronous operation.</returns>
        public static Task<ShaderReplacementInfo> FixShaderOnMaterialAsync(Material material) => FixShadersOnMaterialsAsync([material]);

        /// <summary>
        /// Replace legacy shaders on the given <see cref="Material"/>s.
        /// </summary>
        /// <param name="materials">The <see cref="Material"/>s on which to replace shaders.</param>
        /// <returns>The task object representing the asynchronous operation.</returns>
        public static Task<ShaderReplacementInfo> FixShadersOnMaterialsAsync(List<Material> materials) => FixShadersOnMaterialsAsync(materials, new ShaderRepairOptions());

        /// <summary>
        /// Replace legacy shaders on the given <see cref="Material"/>s.
        /// </summary>
        /// <param name="materials">The <see cref="Material"/>s on which to replace shaders.</param>
        /// <param name="options">What kind of object this is and how to repair it.</param>
        /// <returns>The task object representing the asynchronous operation.</returns>
        public static async Task<ShaderReplacementInfo> FixShadersOnMaterialsAsync(IEnumerable<Material> materials, ShaderRepairOptions options)
        {
            MainThreadCheck();
            await ReplacementShaders.LoadAsync();

            return Repair(materials, options);
        }

        /// <summary>
        /// Turns on the URP Opaque Texture, which replacements for shaders that used GrabPass sample. Costs a screen copy per frame.
        /// Only needs to be called if <see cref="ShaderRepairOptions.EnableOpaqueTexture"/> was false.
        /// </summary>
        public static void EnsureOpaqueTexture()
        {
            if (GraphicsSettings.currentRenderPipeline is not UniversalRenderPipelineAsset urp)
            {
                Plugin.Log.Warn("The render pipeline is not URP; materials that sample the scene behind them won't work");
                return;
            }

            if (urp.supportsCameraOpaqueTexture) return;

            urp.supportsCameraOpaqueTexture = true;
            // Like GrabPass. The game's setting is for half the resolution, which is visible on glass and distortion
            urp.m_OpaqueDownsampling = Downsampling.None;
            Plugin.Log.Info("Enabled the URP Opaque Texture");
        }

        /// <summary>
        /// Draws what URP doesn't of the object's current renderers: ForwardBase and Vertex passes, and the right eye of shaders that don't
        /// work with single pass instanced. This shows old shaders that couldn't be converted as they were.
        /// </summary>
        /// <param name="gameObject">The spawned object. Objects instantiated from it keep the setting.</param>
        public static void EnableLegacyPasses(GameObject gameObject)
        {
            MainThreadCheck();
            LegacyPassRenderer.EnableFor(gameObject);
        }

        /// <summary>
        /// Gets one of the shaders used as replacements, by name.
        /// </summary>
        /// <param name="name">The name of the shader.</param>
        /// <returns>The shader, or null if there is none with that name.</returns>
        public static Shader? GetReplacementShader(string name)
        {
            MainThreadCheck();
            ReplacementShaders.Load();

            return ReplacementShaders.Find(name);
        }

        /// <summary>
        /// Gets all the materials used by components on the given <see cref="GameObject"/>.
        /// </summary>
        /// <param name="gameObject">The <see cref="GameObject"/> on which to look for materials.</param>
        /// <returns>The list of <see cref="Material"/>s found.</returns>
        public static List<Material> GetMaterialsFromGameObjectRenderers(GameObject gameObject)
        {
            List<Material> sharedMaterials = [];

            // Materials that aren't on a renderer (e.g. swapped in by animations or scripts) have to be found by the caller
            foreach (Renderer renderer in gameObject.GetComponentsInChildren<Renderer>(true))
            {
                if (renderer == null)
                {
                    continue;
                }

                foreach (Material material in renderer.sharedMaterials)
                {
                    if (material == null)
                    {
                        continue;
                    }

                    if (!sharedMaterials.Contains(material))
                    {
                        sharedMaterials.Add(material);
                    }
                }

                if (renderer is ParticleSystemRenderer { trailMaterial: var trailMaterial } && trailMaterial != null && !sharedMaterials.Contains(trailMaterial))
                {
                    sharedMaterials.Add(trailMaterial);
                }
            }

            return sharedMaterials;
        }

        private static ShaderReplacementInfo Repair(GameObject gameObject, ShaderRepairOptions options)
        {
            options = WithName(options, options.Name ?? gameObject.name);

            ShaderReplacementInfo info = options.Target == ShaderRepairTarget.Saber
                ? Finish(SaberShaderRepair.Repair(gameObject, options), options)
                : Repair(GetMaterialsFromGameObjectRenderers(gameObject), options);

            DrawOrder.LimitQueues(GetMaterialsFromGameObjectRenderers(gameObject));
            DrawOrder.RestoreOrder(gameObject);

            return info;
        }

        private static ShaderReplacementInfo Repair(IEnumerable<Material> materials, ShaderRepairOptions options)
        {
            List<Material> distinctMaterials = materials.Where(m => m != null).Distinct().ToList();
            DrawOrder.LimitQueues(distinctMaterials);

            return options.Target switch
            {
                ShaderRepairTarget.Model => Finish(ModelShaderRepair.Repair(distinctMaterials, options), options),
                ShaderRepairTarget.Wall => Finish(WallShaderRepair.Repair(distinctMaterials, options), options),
                _ => throw new ArgumentException($"{options.Target} shaders can only be repaired on a GameObject", nameof(options)),
            };
        }

        private static ShaderReplacementInfo Finish(ShaderReplacementInfo info, ShaderRepairOptions options)
        {
            if (info.NeedsOpaqueTexture && options.EnableOpaqueTexture) EnsureOpaqueTexture();

            return info;
        }

        private static ShaderRepairOptions WithName(ShaderRepairOptions options, string name) => new()
        {
            Target = options.Target,
            Name = name,
            EnableOpaqueTexture = options.EnableOpaqueTexture,
            DisableUnmaskedGlow = options.DisableUnmaskedGlow,
            GammaLighting = options.GammaLighting,
        };

        private static void MainThreadCheck()
        {
            if (!UnityGame.OnMainThread)
            {
                throw new InvalidOperationException("ShaderRepair methods must be called from the main thread.");
            }
        }
    }
}

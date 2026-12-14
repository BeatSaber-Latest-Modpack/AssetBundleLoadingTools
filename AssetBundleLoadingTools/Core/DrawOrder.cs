using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace AssetBundleLoadingTools.Core
{
    /// <summary>
    /// Fixes render queues so URP draws materials in the order the built-in render pipeline did.
    /// </summary>
    internal static class DrawOrder
    {
        // URP doesn't draw anything above this
        private const int LastQueue = 5000;

        public static void LimitQueues(IEnumerable<Material> materials)
        {
            foreach (Material material in materials)
            {
                if (material.renderQueue > LastQueue) material.renderQueue = LastQueue;
            }
        }

        /// <summary>
        /// Materials can cover the same surface: those of one renderer, for example because there are more of them than parts of the mesh,
        /// which draws the last part again with each, or those of different renderers. What is drawn last is visible. In URP that is undefined
        /// unless their render queues differ, so this sets them to get the order of the built-in render pipeline, which was found by comparing
        /// it with Beat Saber 1.29.1. With the same render queue, opaque materials were ordered as follows. Transparent ones are sorted by
        /// distance, which URP does as well.
        /// <list type="number">
        /// <item>Shaders with only a basic lit pass came after others, see <see cref="ShaderInspector.WasDrawnLast"/></item>
        /// <item>If there are more than parts of the mesh, how they're listed</item>
        /// <item>The instance IDs of the shader and then the material. These depend on the bundle, so they're always in the same order</item>
        /// </list>
        /// </summary>
        public static void RestoreOrder(GameObject gameObject)
        {
            List<Layer> layers = gameObject.GetComponentsInChildren<Renderer>(true).SelectMany(GetLayers).ToList();

            foreach (IGrouping<int, Layer> queue in layers.GroupBy(l => l.Queue))
            {
                int position = 0;

                foreach (IGrouping<bool, Layer> order in queue.GroupBy(l => l.IsLast).OrderBy(g => g.Key))
                {
                    Dictionary<Material, int> positions = GetPositions(order.ToList());

                    foreach (KeyValuePair<Material, int> material in positions)
                    {
                        material.Key.renderQueue = Math.Min(queue.Key + position + material.Value, (int)RenderQueue.GeometryLast);
                    }

                    position += positions.Values.Max() + 1;
                }
            }
        }

        private static Dictionary<Material, int> GetPositions(List<Layer> layers)
        {
            Dictionary<Material, int> positions = layers.Select(l => l.Material).Distinct()
                .OrderBy(m => m.shader.GetInstanceID()).ThenBy(m => m.GetInstanceID())
                .Select((material, index) => (material, index)).ToDictionary(m => m.material, m => m.index);

            foreach (IGrouping<Renderer, Layer> renderer in layers.Where(l => l.IsStacked).GroupBy(l => l.Renderer))
            {
                int next = 0;

                foreach (Material material in renderer.OrderBy(l => l.Index).Select(l => l.Material).Distinct())
                {
                    positions[material] = Math.Max(positions[material], next);
                    next = positions[material] + 1;
                }
            }

            return positions;
        }

        private static IEnumerable<Layer> GetLayers(Renderer renderer)
        {
            Mesh? mesh = renderer switch
            {
                SkinnedMeshRenderer skinned => skinned.sharedMesh,
                MeshRenderer when renderer.TryGetComponent(out MeshFilter filter) => filter.sharedMesh,
                _ => null,
            };

            // Particles and trails aren't in a fixed place
            if (mesh == null) yield break;

            Material[] materials = renderer.sharedMaterials;

            for (int i = 0; i < materials.Length; i++)
            {
                Material material = materials[i];
                if (material == null || material.shader == null || material.renderQueue > (int)RenderQueue.GeometryLast) continue;

                yield return new Layer(renderer, material, i, materials.Length > mesh.subMeshCount);
            }
        }

        private class Layer(Renderer renderer, Material material, int index, bool isStacked)
        {
            public Renderer Renderer { get; } = renderer;

            public Material Material { get; } = material;

            public int Index { get; } = index;

            public bool IsStacked { get; } = isStacked;

            public int Queue { get; } = material.renderQueue;

            public bool IsLast { get; } = ShaderInspector.WasDrawnLast(material.shader);
        }
    }
}

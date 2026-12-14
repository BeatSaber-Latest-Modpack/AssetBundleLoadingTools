using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;

namespace AssetBundleLoadingTools.Core
{
    /// <summary>
    /// The shaders from the embedded bundle, which is built from the ShaderBundle Unity project.
    /// </summary>
    internal static class ReplacementShaders
    {
        private const string BundleResource = "AssetBundleLoadingTools.Resources.shaders";

        private static readonly Dictionary<string, Shader> shaders = new();

        // The bundle stays loaded for the session: Unity can drop its shaders when nothing uses them, and they're loaded from it again
        private static AssetBundleCreateRequest? bundleRequest;
        private static bool failed;

        public static Shader? Find(string name) => shaders.TryGetValue(name, out Shader shader) && shader != null ? shader : null;

        public static void Load()
        {
            if (IsReady()) return;

            try
            {
                // Reading assetBundle finishes the request if it's still loading
                ReadShaders(GetBundleRequest().assetBundle);
            }
            catch (Exception ex)
            {
                Fail(ex);
            }
        }

        public static async Task LoadAsync()
        {
            if (IsReady()) return;

            try
            {
                AssetBundleCreateRequest request = GetBundleRequest();

                if (!request.isDone)
                {
                    TaskCompletionSource<bool> taskCompletionSource = new();
                    request.completed += _ => taskCompletionSource.TrySetResult(true);
                    await taskCompletionSource.Task;
                }

                // Another caller may have read them in the meantime
                if (!IsReady()) ReadShaders(request.assetBundle);
            }
            catch (Exception ex)
            {
                Fail(ex);
            }
        }

        private static bool IsReady() => failed || (shaders.Count > 0 && shaders.Values.All(shader => shader != null));

        private static AssetBundleCreateRequest GetBundleRequest()
        {
            // Something else may have unloaded every bundle
            if (bundleRequest != null && bundleRequest.isDone && bundleRequest.assetBundle == null)
            {
                bundleRequest = null;
            }

            if (bundleRequest == null)
            {
                using Stream stream = typeof(ReplacementShaders).Assembly.GetManifestResourceStream(BundleResource)
                    ?? throw new FileNotFoundException($"Embedded resource {BundleResource} is missing");
                using MemoryStream memoryStream = new();
                stream.CopyTo(memoryStream);
                bundleRequest = AssetBundle.LoadFromMemoryAsync(memoryStream.ToArray());
            }

            return bundleRequest;
        }

        private static void ReadShaders(AssetBundle? bundle)
        {
            if (bundle == null) throw new InvalidOperationException("The bundle could not be loaded");

            shaders.Clear();

            foreach (Shader shader in bundle.LoadAllAssets<Shader>())
            {
                shaders[shader.name] = shader;
                if (!shader.isSupported) Plugin.Log.Warn($"Replacement shader '{shader.name}' is not supported on this GPU");
            }

            if (shaders.Count == 0) throw new InvalidOperationException("The bundle has no shaders");

            Plugin.Log.Debug($"Loaded {shaders.Count} replacement shaders");
        }

        private static void Fail(Exception ex)
        {
            failed = true;
            Plugin.Log.Error($"Failed to load the replacement shaders; old shaders won't be repaired\n{ex}");
        }
    }
}

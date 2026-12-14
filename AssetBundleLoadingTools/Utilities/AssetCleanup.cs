using IPA.Utilities;
using System;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AssetBundleLoadingTools.Utilities
{
    /// <summary>
    /// Unloads the textures, meshes, etc. of objects that were destroyed after their asset bundle was unloaded with <c>Unload(false)</c>.
    /// The game only does that when the scene changes, so they would pile up for as long as the player stays in the menu.
    /// This is shared by all mods, since unloading unused assets also affects the ones that another mod is still loading.
    /// </summary>
    public static class AssetCleanup
    {
        private const string GameplaySceneName = "GameCore";

        // How many assets can be loaded before the next ones have to wait until unused ones are unloaded
        private const int MaxLoads = 20;

        // How long to wait after the last asset was loaded, in seconds
        private const float Delay = 1;

        private static Task task = Task.CompletedTask;
        private static bool isUnloading;
        private static int activeLoads;
        private static int loads;
        private static int lastFrame;
        private static float lastTime;

        /// <summary>
        /// Has to be called before loading something that isn't referenced by an object in a scene until it's done loading, or it could be
        /// unloaded in the meantime. Waits if assets are being unloaded at the moment. Don't start another load before disposing the result.
        /// </summary>
        /// <returns>Dispose this once the asset is loaded. Unused assets are unloaded some time after that.</returns>
        public static async Task<IDisposable> BeginLoadAsync()
        {
            MainThreadCheck();

            while (isUnloading || loads >= MaxLoads)
            {
                await Task.Yield();
            }

            activeLoads++;
            loads++;
            Schedule();

            return new Load();
        }

        /// <summary>
        /// Unloads unused assets once nothing was loaded for a second. Call this after destroying something that was loaded from an asset bundle.
        /// </summary>
        public static void Schedule()
        {
            MainThreadCheck();

            lastFrame = Time.frameCount;
            lastTime = Time.realtimeSinceStartup;

            if (task.IsCompleted)
            {
                task = UnloadWhenIdleAsync();
            }
        }

        private static async Task UnloadWhenIdleAsync()
        {
            try
            {
                // Objects are only destroyed at the end of the frame
                do
                {
                    await Task.Yield();
                }
                while (activeLoads > 0 || Time.frameCount - lastFrame < 3 || (loads < MaxLoads && Time.realtimeSinceStartup - lastTime < Delay));

                // It takes longer than a frame, and the game does it after the level anyway
                if (SceneManager.GetSceneByName(GameplaySceneName).isLoaded) return;

                isUnloading = true;
                float startTime = Time.realtimeSinceStartup;
                TaskCompletionSource<bool> taskCompletionSource = new();
                Resources.UnloadUnusedAssets().completed += _ => taskCompletionSource.SetResult(true);
                await taskCompletionSource.Task;
                Plugin.Log.Debug($"Unloaded unused assets after {loads} load(s) in {(Time.realtimeSinceStartup - startTime) * 1000:0} ms");
            }
            catch (Exception ex)
            {
                Plugin.Log.Error($"Failed to unload unused assets\n{ex}");
            }
            finally
            {
                isUnloading = false;
                loads = 0;
            }
        }

        private static void MainThreadCheck()
        {
            if (!UnityGame.OnMainThread) throw new InvalidOperationException("Assets can only be loaded and unloaded on the main thread");
        }

        private sealed class Load : IDisposable
        {
            private bool isDisposed;

            public void Dispose()
            {
                if (isDisposed) return;

                isDisposed = true;
                activeLoads--;
                Schedule();
            }
        }
    }
}

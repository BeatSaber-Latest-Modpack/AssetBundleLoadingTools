using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using AssetBundleLoadingTools.Core.Conversion;
using IPA.Utilities;
using UnityEngine;
using ThreadPriority = UnityEngine.ThreadPriority;

namespace AssetBundleLoadingTools.Core
{
    /// <summary>
    /// Converts the shaders of asset bundles from old Unity versions when they're loaded, so they work in URP and in both eyes. Bundles that
    /// are large or take long are kept in a cache. Those files are only for this computer: the shaders in them belong to whoever made the bundle.
    /// </summary>
    internal static class LegacyBundles
    {
        /// <summary>
        /// Has to change when the conversion does, so files in the cache aren't used anymore
        /// </summary>
        private const int ConverterVersion = 1;

        private const long MaximumCacheSize = 4L * 1024 * 1024 * 1024;
        private const int MinimumCachedMilliseconds = 500;

        /// <summary>
        /// Unity can only load a bundle from managed memory, which the game never gives back, so larger ones are loaded from the cache instead
        /// </summary>
        private const long MaximumSizeInMemory = 8 * 1024 * 1024;

        /// <summary>
        /// Unpacking is most of the time, and Unity is faster at it but needs a file to write to
        /// </summary>
        private const long MinimumSizeForUnityToUnpack = 1024 * 1024;

        private const string CacheExtension = ".bundle";

        // The signature, a version, the player version and the Unity version, as null-terminated strings. Later ones than Unity 2019 don't
        // have the old single pass stereo anymore, but their shaders still need other LightModes. Unity 6 is what the game uses with URP
        private static readonly Regex LegacyHeader = new("^UnityFS\0.{4}[^\0]*\0(5|20[12][0-9])\\.", RegexOptions.CultureInvariant | RegexOptions.Singleline);

        private static string CacheFolder => Path.Combine(UnityGame.UserDataPath, "AssetBundleLoadingTools", "Cache");

        /// <summary>
        /// What to load instead of the original bundle. Both are null if that can be loaded as it is.
        /// </summary>
        internal readonly struct Replacement(string? path, byte[]? data)
        {
            public string? Path { get; } = path;

            public byte[]? Data { get; } = data;
        }

        public static bool IsLegacy(byte[] bundle) => IsLegacyHeader(bundle, bundle.Length);

        public static bool IsLegacy(string path)
        {
            byte[] header = new byte[64];

            try
            {
                using FileStream stream = File.OpenRead(path);
                return IsLegacyHeader(header, stream.Read(header, 0, header.Length));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Loading the bundle reports it
                return false;
            }
        }

        /// <summary>
        /// Converts a bundle, or gets it from the cache.
        /// </summary>
        /// <param name="path">Path of the bundle.</param>
        /// <returns>What to load instead of it.</returns>
        public static Replacement Convert(string path)
        {
            string name = Path.GetFileName(path);

            try
            {
                return TryGetCached(path, out string cachePath, out Replacement cached) ? cached : Convert(path, name, cachePath);
            }
            catch (Exception ex)
            {
                return Fail(name, ex);
            }
        }

        /// <summary>
        /// Like <see cref="Convert(string)"/>, but on another thread and faster for large bundles. Has to be called from the main thread.
        /// </summary>
        public static async Task<Replacement> ConvertAsync(string path, string? name = null)
        {
            name ??= Path.GetFileName(path);
            string? unpackedPath = null;

            try
            {
                (bool isCached, string cachePath, Replacement cached) = await Task.Run(() => (TryGetCached(path, out string newPath, out Replacement replacement), newPath, replacement));
                if (isCached) return cached;

                if (new FileInfo(path).Length >= MinimumSizeForUnityToUnpack)
                {
                    Directory.CreateDirectory(CacheFolder);
                    unpackedPath = GetTemporaryPath();
                    if (!await Unpack(path, unpackedPath)) Plugin.Log.Debug($"{name}: Unity couldn't unpack it");
                }

                return await Task.Run(() => Convert(unpackedPath != null && File.Exists(unpackedPath) ? unpackedPath : path, name, cachePath));
            }
            catch (Exception ex)
            {
                return Fail(name, ex);
            }
            finally
            {
                if (unpackedPath != null) TryDelete(unpackedPath);
            }
        }

        /// <summary>
        /// Like <see cref="ConvertAsync(string, string?)"/>, for a bundle that was already read.
        /// </summary>
        public static async Task<Replacement> ConvertAsync(byte[] bundle)
        {
            const string name = "Bundle";
            string? path = null;

            try
            {
                path = GetTemporaryPath();

                await Task.Run(() =>
                {
                    Directory.CreateDirectory(CacheFolder);
                    File.WriteAllBytes(path, bundle);
                });

                return await ConvertAsync(path, name);
            }
            catch (Exception ex)
            {
                return Fail(name, ex);
            }
            finally
            {
                if (path != null) TryDelete(path);
            }
        }

        private static bool TryGetCached(string path, out string cachePath, out Replacement replacement)
        {
            using FileStream stream = File.OpenRead(path);
            using MD5 md5 = MD5.Create();
            string hash = BitConverter.ToString(md5.ComputeHash(stream)).Replace("-", string.Empty).ToLowerInvariant();
            cachePath = Path.Combine(CacheFolder, $"{hash}-{ConverterVersion}{CacheExtension}");
            replacement = default;

            FileInfo cached = new(cachePath);
            if (!cached.Exists) return false;

            cached.LastAccessTimeUtc = DateTime.UtcNow;
            // Empty files are for bundles without anything to convert
            if (cached.Length > 0) replacement = new Replacement(cachePath, null);

            return true;
        }

        private static Task<bool> Unpack(string path, string unpackedPath)
        {
            TaskCompletionSource<bool> taskCompletionSource = new();
            AssetBundleRecompressOperation operation = AssetBundle.RecompressAssetBundleAsync(path, unpackedPath, BuildCompression.UncompressedRuntime, 0, ThreadPriority.High);
            operation.completed += _ => taskCompletionSource.SetResult(operation.success);

            return taskCompletionSource.Task;
        }

        private static Replacement Convert(string path, string name, string cachePath)
        {
            Stopwatch stopwatch = Stopwatch.StartNew();
            using NativeMemoryStream bundle = new(new FileInfo(path).Length);
            using NativeMemoryStream output = new();

            using (FileStream stream = File.OpenRead(path)) stream.CopyTo(bundle);
            bundle.Position = 0;

            LegacyBundleConverter.Result result = LegacyBundleConverter.Convert(bundle, name, new NativeMemoryStream(), output);
            Replacement replacement = default;

            if (output.Length > MaximumSizeInMemory || stopwatch.ElapsedMilliseconds >= MinimumCachedMilliseconds)
            {
                AddToCache(cachePath, output);
                if (result.Changed) replacement = new Replacement(cachePath, null);
            }
            else if (result.Changed)
            {
                byte[] data = new byte[output.Length];
                output.Read(data, 0, data.Length);
                replacement = new Replacement(null, data);
            }

            if (result.ConvertedShaders > 0 || result.Skipped.Count > 0)
            {
                Plugin.Log.Debug($"{name}: converted {result.ConvertedShaders} shader(s) to single pass instanced in {stopwatch.ElapsedMilliseconds} ms" +
                    (result.Skipped.Count > 0 ? $", except {string.Join(", ", result.Skipped)}" : string.Empty));
            }

            return replacement;
        }

        private static Replacement Fail(string name, Exception exception)
        {
            Plugin.Log.Warn($"{name}: couldn't convert the shaders, loading it as it is\n{exception}");

            return default;
        }

        private static bool IsLegacyHeader(byte[] header, int length) => LegacyHeader.IsMatch(Encoding.GetEncoding("iso-8859-1").GetString(header, 0, Math.Min(length, 64)));

        private static string GetTemporaryPath() => Path.Combine(CacheFolder, $"{Guid.NewGuid():N}.tmp");

        private static void AddToCache(string path, Stream bundle)
        {
            Directory.CreateDirectory(CacheFolder);
            string temporaryPath = GetTemporaryPath();

            using (FileStream file = File.Create(temporaryPath))
            {
                bundle.Position = 0;
                bundle.CopyTo(file);
            }

            if (File.Exists(path))
            {
                // Something else loaded the same bundle
                File.Delete(temporaryPath);
            }
            else
            {
                File.Move(temporaryPath, path);
            }

            TrimCache();
        }

        private static void TryDelete(string path)
        {
            try
            {
                File.Delete(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // In use, or it's removed by TrimCache later
            }
        }

        /// <summary>
        /// Removes what was used the longest ago until the rest fits.
        /// </summary>
        private static void TrimCache()
        {
            long size = 0;

            foreach (FileInfo file in new DirectoryInfo(CacheFolder).GetFiles().OrderByDescending(f => f.LastAccessTimeUtc))
            {
                bool leftover = file.Extension != CacheExtension && file.LastWriteTimeUtc < DateTime.UtcNow.AddHours(-1);
                size += file.Length;

                if (!leftover && size <= MaximumCacheSize) continue;

                TryDelete(file.FullName);
            }
        }
    }
}

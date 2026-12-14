using System.Collections.Generic;
using System.IO;
using AssetsTools.NET;
using AssetsTools.NET.Extra;

namespace AssetBundleLoadingTools.Core.Conversion
{
    /// <summary>
    /// Converts the shaders in an asset bundle, see <see cref="LegacyShaderConverter"/>.
    /// </summary>
    internal static class LegacyBundleConverter
    {
        private const uint SerializedFileFlag = 4;

        internal class Result
        {
            /// <summary>
            /// Gets or sets a value indicating whether anything was changed. If not, there is no converted bundle.
            /// </summary>
            public bool Changed { get; set; }

            public int ConvertedShaders { get; set; }

            /// <summary>
            /// Gets the shaders that can't be converted, and why. They are only marked as that.
            /// </summary>
            public List<string> Skipped { get; } = [];
        }

        /// <summary>
        /// Converts a bundle.
        /// </summary>
        /// <param name="bundle">The bundle. It's closed afterwards, like <paramref name="unpacked"/>.</param>
        /// <param name="name">Any name.</param>
        /// <param name="unpacked">An empty stream to unpack the bundle to, if it's compressed.</param>
        /// <param name="output">Where to write the converted bundle, uncompressed.</param>
        public static Result Convert(Stream bundle, string name, Stream unpacked, Stream output)
        {
            Result result = new();
            AssetsManager manager = new();
            AssetBundleFile packed = new();

            try
            {
                packed.Read(new AssetsFileReader(bundle));

                if (packed.DataIsCompressed)
                {
                    packed.Unpack(new AssetsFileWriter(unpacked));
                }
                else
                {
                    unpacked = bundle;
                }

                unpacked.Position = 0;

                BundleFileInstance bundleInstance = manager.LoadBundleFile(unpacked, name, false);
                List<AssetBundleDirectoryInfo> files = bundleInstance.file.BlockAndDirInfo.DirectoryInfos;

                for (int i = 0; i < files.Count; i++)
                {
                    // The others are data like textures
                    if ((files[i].Flags & SerializedFileFlag) == 0) continue;

                    AssetsFileInstance assets = manager.LoadAssetsFileFromBundle(bundleInstance, i, false);

                    if (ConvertShaders(manager, assets, result))
                    {
                        files[i].SetNewData(assets.file);
                        result.Changed = true;
                    }
                }

                if (result.Changed)
                {
                    // Not disposed, since that closes the stream
                    AssetsFileWriter writer = new(output);
                    bundleInstance.file.Write(writer);
                    writer.Flush();
                    output.Position = 0;
                }

                return result;
            }
            finally
            {
                manager.UnloadAll(true);
                packed.Close();
                bundle.Dispose();
                unpacked.Dispose();
            }
        }

        private static bool ConvertShaders(AssetsManager manager, AssetsFileInstance assets, Result result)
        {
            if (!assets.file.Metadata.TypeTreeEnabled) return false;

            bool changed = false;

            foreach (AssetFileInfo info in assets.file.GetAssetsOfType(AssetClassID.Shader))
            {
                AssetTypeValueField shader = manager.GetBaseField(assets, info);
                if (LegacyShaderConverter.IsForUrp(shader)) continue;

                if (LegacyShaderConverter.Convert(shader, out string? reason))
                {
                    result.ConvertedShaders++;
                }
                else
                {
                    result.Skipped.Add($"{shader["m_ParsedForm"]["m_Name"].AsString} {reason}");
                    shader = manager.GetBaseField(assets, info);
                    LegacyShaderConverter.MarkUnconverted(shader);
                }

                info.SetNewData(shader);
                changed = true;
            }

            return changed;
        }
    }
}

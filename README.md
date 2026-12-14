# AssetBundleLoadingTools
A Beat Saber library that adds utilities to alleviate various problems caused by Unity upgrades.

# Features
- Automatically harmony patches `UnityEvent`s to be safe when loaded. If you're maintaining a Beat Saber mod that loads any sort of user-generated AssetBundles, it is **VERY IMPORTANT** you add this library as a dependency to avoid malicious asset bundles from executing code. In Unity 2020+, UnityEvents have [a new field that can be exploited to execute arbitrary code](https://blog.includesecurity.com/2021/06/hacking-unity-games-malicious-unity-game-objects/).
- A toggle to switch between Single Pass Instanced (SPI) and Multi-Pass XR rendering.
- Utilities to help load asset bundles using [C#'s task-based asynchronous pattern (`async`/`await`)](https://learn.microsoft.com/en-us/dotnet/standard/asynchronous-programming-patterns/task-based-asynchronous-pattern-tap).

- Shader conversion and repair for models made for older versions of the game. Their shaders were built for the built-in render pipeline, so in the current game they are invisible, log `GrabPass` errors or only draw in one eye.
  - Bundles loaded with `AssetBundleExtensions` have their shaders converted first: the compiled code is edited to draw in both eyes with Single Pass Instanced, and to use URP's Opaque Texture instead of `GrabPass`. They keep their original look. This only happens on the player's computer, where bundles that are large or take long are kept in `UserData/AssetBundleLoadingTools/Cache` (at most 4 GB, it can be deleted at any time).
  - Shaders that can't be converted are handled by `ShaderRepair`: known ones are swapped for copies rebuilt with the game's Unity version, and the rest get a simple stand-in.
- `AssetCleanup` unloads the textures and meshes of assets that were destroyed after `AssetBundle.Unload(false)`, which the game only does when the scene changes. Dispose the result of `AssetCleanup.BeginLoadAsync()` once an asset is loaded, and call `AssetCleanup.Schedule()` after destroying one.

# Usage
> [!NOTE]
> Replacement shaders are matched by name and come from the bundle built from the [ShaderBundle](ShaderBundle) Unity project. See its README to add or change one.

### Example Usage
```csharp
using AssetBundleLoadingTools.Utilities;

var assetBundle = await AssetBundleExtensions.LoadFromFileAsync(bundlePath);
var gameObject = await AssetBundleExtensions.LoadAssetAsync<GameObject>(assetName);
var replacementInfo = await ShaderRepair.FixShadersOnGameObjectAsync(gameObject);

// Handle replacement information
if (!replacementInfo.AllShadersReplaced)
{
    // MissingShaderNames contains the shaders that can't be drawn and have no proper replacement.
    // Their materials use a simple stand-in where possible.
}
```

### Advanced Usage
```csharp
using AssetBundleLoadingTools.Utilities;
using AssetBundleLoadingTools.Models.Shaders;

// Some models have custom types that aren't renderers and contain a material
// For example, custom sabers have CustomTrails with a TrailRenderer property
// These can't be automatically found with FixShadersOnGameObject, and it's
// your responsibility to manually provide them.

// IMPORTANT: Always call only *one* ShaderRepair method for each GameObject.
// If you call FixShadersOnGameObject on a saber then FixShaderOnMaterial on
// the saber's trails, the second call is missing important material context
// from the first call.

var assetBundle = await AssetBundleExtensions.LoadFromFileAsync(bundlePath);
var gameObject = await AssetBundleExtensions.LoadAssetAsync<GameObject>(assetName);

List<Material> materials = ShaderRepair.GetMaterialsFromGameObjectRenderers(gameObject);

// Manually add CustomTrails to materials list
foreach (var customTrail in gameObject.GetComponentsInChildren<CustomTrail>(true))
{
    if (!materials.Contains(customTrail.TrailMaterial))
    {
        materials.Add(customTrail.TrailMaterial);
    }
}

var replacementInfo = await ShaderRepair.FixShadersOnMaterialsAsync(materials);
```

### Synchronous Usage
```csharp
using AssetBundleLoadingTools.Utilities;

// NOTE: Although the library contains synchronous methods for everything, it's
// discouraged. Please use async for model loading & shader replacement
// whenever possible. Large models may involve loading a lot of shaders and can
// cause noticeable lag spikes.

var assetBundle = AssetBundle.LoadFromFile(bundlePath);
var gameObject = assetBundle.LoadAsset<GameObject>(assetName);
var replacementInfo = ShaderRepair.FixShadersOnGameObject(gameObject);
```
### AssetBundleExtensions
```csharp
using AssetBundleLoadingTools.Utilities;

// AssetBundleLoadingTools contains some extensions to make awaiting
// AssetBundles and assets easier.
await AssetBundleExtensions.LoadFromFileAsync(path); 
await AssetBundleExtensions.LoadFromMemoryAsync(bytes); 
await AssetBundleExtensions.LoadFromStreamAsync(stream); 

// Generic method for loading assets similar to AssetBundle.LoadAssetAsync<T>
await AssetBundleExtensions.LoadAssetAsync<GameObject>(assetBundle, assetName);
await AssetBundleExtensions.LoadAssetAsync<Material>(assetBundle, materialAssetName);
```

### ShaderRepair
```csharp
using AssetBundleLoadingTools.Utilities;

// ShaderRepair contains multiple ways to fix shaders in legacy AssetBundles.
// IMPORTANT: Always call only *one* ShaderRepair method for each GameObject.
// If you call FixShadersOnGameObject on a saber then FixShaderOnMaterial on
// the saber's trails, the second call is missing important material context
// from the first call.

// Async
await ShaderRepair.FixShadersOnGameObjectAsync(gameObject);
await ShaderRepair.FixShadersOnMaterialsAsync(materials);
await ShaderRepair.FixShaderOnMaterialAsync(material);

// Sync
ShaderRepair.FixShadersOnGameObject(gameObject);
ShaderRepair.FixShadersOnMaterials(materials);
ShaderRepair.FixShaderOnMaterial(material);
```

`ShaderRepairOptions` says what kind of object is being repaired and how:

| Option | Default | Use |
| --- | --- | --- |
| `Target` | `Model` | `Model` for avatars, platforms, notes and other objects. `Wall` adds replacements for common wall effects and keeps unknown transparent walls see-through. `Saber` only replaces shaders that use `GrabPass`, and needs a `GameObject`. |
| `Name` | GameObject name | The name used in the log. |
| `EnableOpaqueTexture` | `true` | Turns on the URP Opaque Texture right away when a replacement samples what's behind it. This costs a screen copy per frame. |
| `DisableUnmaskedGlow` | `false` | Turns off glow on textured materials that have no glow map, which would otherwise be fully white. |
| `GammaLighting` | `false` | Lights `BeatSaber/Uber` and `BeatSaber/Standard` like objects built in a gamma color space project. Most platforms, walls, notes and sabers were, while avatars mostly used linear. |

```csharp
using AssetBundleLoadingTools.Models.Shaders;
using AssetBundleLoadingTools.Utilities;

// When loading many objects that may never be shown, turn the Opaque Texture on later.
var info = await ShaderRepair.FixShadersOnGameObjectAsync(prefab, new ShaderRepairOptions
{
    Target = ShaderRepairTarget.Saber,
    EnableOpaqueTexture = false,
});

// When the object is shown:
var saber = Object.Instantiate(prefab);
if (info.NeedsOpaqueTexture) ShaderRepair.EnsureOpaqueTexture();

// Old saber shaders that weren't replaced only have passes URP never runs. This draws them.
ShaderRepair.EnableLegacyPasses(saber);
```

# TODO:
- Reformat project so only the absolute necessities (some public APIs in Utilities) are static (maybe use DI too).

# License
MIT, see [LICENSE.txt](LICENSE.txt). Some of the replacement shaders have a different license (LGPL-3.0), see [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

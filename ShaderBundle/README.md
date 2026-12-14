# Replacement shaders

Shaders that `ShaderRepair` puts on materials from bundles made for older versions of the game. Those were built for the built-in
render pipeline, so in the current game (URP, single pass instanced) they only draw in one eye, use GrabPass (unsupported, logs errors
every frame) or don't draw at all.

- `BeatSaber`: Unity 6 rebuilds of the shaders that come with the avatar, platform and note SDKs. The material's shader is matched by name
  and its properties and keywords carry over. Modified from the Unity project of https://github.com/nicoco007/BeatSaberCustomAvatars (LGPL-3.0,
  see `Assets/Shaders/BeatSaber/LICENSE.txt`), except `Uber`, which is a port of `BS_Uber.unitypackage` from
  https://github.com/Ikeiwa/BeatSaber-shaders (MIT).
- `LegacyFallback`: stand-in for shaders without a replacement (Unity's Standard, surface shaders, Poiyomi...).
- `FrostedGlass`: glass from older platforms and other transparent GrabPass shaders.
- `Walls`: recreations of shaders of common walls. `Walls/Sdk` are the ones only the CustomWalls SDK has (or has a different version of),
  modified from the Unity project of https://github.com/Pespiri/BeatSaberCustomWalls (MIT).
- `Sabers`: GrabPass replacements for `.saber` files. `LegacyDistortion` is for screen distortion shaders and `LegacyLit` for the rest.
  `AssetBundleLoadingTools/Core/SaberShaderRepair.cs` maps the original properties onto these.

Those without a source here were written for this modpack, and are MIT like the rest of the mod. See `THIRD-PARTY-NOTICES.md` for the others.

`_CustomAvatarsBrightness` was set by Custom Avatars while it had a brightness option; it does nothing at its default of 1.

Shaders reading `_CameraOpaqueTexture` need the URP Opaque Texture, see `ShaderRepair.EnsureOpaqueTexture`.

## Building

Must use the game's Unity version, currently 6000.3.19f1. Keep the project's color space on Linear like the game.
Lit shaders (Uber, Standard) are compiled for one color space, and old bundles contain either one depending on the project they were built
in, which changes their brightness. The `_GAMMA_LIGHTING` variant compiles them as in a gamma project; see `ShaderRepairOptions.GammaLighting`. Use the AssetBundleLoadingTools > Build Shader Bundle menu, or:

    Unity.exe -batchmode -nographics -quit -projectPath ShaderBundle -executeMethod BuildReplacementShaders.Build

It writes `AssetBundleLoadingTools/Resources/shaders`, which is embedded in the plugin.

To see what the materials of a `.saber` file use (shader passes and LightMode tags, saved properties):

    Unity.exe -batchmode -nographics -quit -projectPath ShaderBundle -executeMethod DumpSaberMaterials.Run -in <.saber files...> -out <txt>

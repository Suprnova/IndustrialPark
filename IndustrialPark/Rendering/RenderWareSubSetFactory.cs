using IndustrialPark.Assets.Colors;
using RenderWareFile;
using RenderWareFile.Sections;
using SharpDX;
using SharpDX.Direct3D11;

namespace IndustrialPark.Rendering;

/// <summary>
/// Constructs <see cref="SharpSubSet"/> instances and resolves diffuse, dual-texture, and lightmap material properties.
/// </summary>
internal static class RenderWareSubSetFactory
{
    internal const string DefaultTexture = "default";

    internal static (bool UseLights, bool UsePrelight, bool ModulateMaterialColor) GetRenderFlags(RWSection geo)
    {
        bool useLights = geo is World_000B worldLights
            ? worldLights.worldStruct != null && (worldLights.worldStruct.worldFlags & WorldFlags.UseLighting) != 0
            : geo is Geometry_000F geoLights && geoLights.geometryStruct != null && (geoLights.geometryStruct.geometryFlags & GeometryFlags.rpGEOMETRYLIGHTS) != 0;
        bool usePrelight = geo is World_000B worldPrelight
            ? worldPrelight.worldStruct != null && (worldPrelight.worldStruct.worldFlags & WorldFlags.HasVertexColors) != 0
            : geo is Geometry_000F geoPrelight && geoPrelight.geometryStruct != null && (geoPrelight.geometryStruct.geometryFlags & GeometryFlags.rpGEOMETRYPRELIT) != 0;
        bool modulateMaterialColor = geo is World_000B worldModulate
            ? worldModulate.worldStruct != null && (worldModulate.worldStruct.worldFlags & WorldFlags.ModulateMaterialColors) != 0
            : geo is Geometry_000F geoModulate && geoModulate.geometryStruct != null && (geoModulate.geometryStruct.geometryFlags & GeometryFlags.rpGEOMETRYMODULATEMATERIALCOLOR) != 0;
        return (useLights, usePrelight, modulateMaterialColor);
    }

    internal static (Vector4 DiffuseColor, string DiffuseTextureName, float DiffuseMult, float AmbientMult) ResolveMaterialSubsetProperties(
        Material_0007 material,
        bool modulateMaterialColor,
        bool requireTextureForColor = false)
    {
        bool hasMaterialStruct = material?.materialStruct != null;
        bool useMaterialColor = modulateMaterialColor && hasMaterialStruct && (!requireTextureForColor || material.texture != null);
        Vector4 diffuseColor = useMaterialColor
            ? ((AssetColor)material.materialStruct.color).ToVector4()
            : Vector4.One;
        string diffuseTextureName = material?.texture?.DiffuseTextureName ?? DefaultTexture;
        float diffuseMult = hasMaterialStruct ? material.materialStruct.diffuse : 1f;
        float ambientMult = hasMaterialStruct ? material.materialStruct.ambient : 1f;
        return (diffuseColor, diffuseTextureName, diffuseMult, ambientMult);
    }

    internal static ShaderResourceView TryResolveSecondaryTexture(ITextureProvider textureProvider, MaterialEffectDualTextures dual)
    {
        string textureName = dual?.Texture?.DiffuseTextureName;
        if (string.IsNullOrEmpty(textureName))
            return null;

        return textureProvider != null && textureProvider.TryGetTexture(textureName, out ShaderResourceView texture)
            ? texture
            : null;
    }

    internal static SharpSubSet CreateSubSet(
        int startIndex,
        int indexCount,
        Material_0007 material,
        ITextureProvider textureProvider,
        bool modulateMaterialColor,
        bool requireTextureForColor,
        bool enablePrelight,
        bool enableLights,
        bool useMaterialSurfaceMultipliers = true,
        bool includeLightmap = false,
        bool hasLightmapCoordinates = false)
    {
        var (dualTexture, jspDualTexture) = RenderWareTriangleHelpers.GetDualTextureEffects(material);
        var (diffuseColor, diffuseTextureName, diffuseMult, ambientMult) = ResolveMaterialSubsetProperties(
            material,
            modulateMaterialColor,
            requireTextureForColor);

        SharpSubSet subset = useMaterialSurfaceMultipliers
            ? new SharpSubSet(
                startIndex,
                indexCount,
                textureProvider?.GetTextureFromDictionary(material),
                diffuseColor,
                diffuseTextureName,
                diffuseMult,
                ambientMult,
                enablePrelight,
                enableLights)
            : new SharpSubSet(
                startIndex,
                indexCount,
                textureProvider?.GetTextureFromDictionary(material),
                diffuseColor,
                diffuseTextureName,
                EnablePrelight: enablePrelight,
                EnableLights: enableLights);

        if (includeLightmap)
        {
            string lightmapName = RenderWareTriangleHelpers.GetJspLightmapName(material, hasLightmapCoordinates);
            subset.LightmapName = lightmapName;
            subset.Lightmap = lightmapName != null ? textureProvider?.GetTextureFromDictionary(lightmapName) : null;
        }

        subset.DualTextureEffect = dualTexture;
        subset.JspDualTextureEffect = jspDualTexture;
        subset.DualTextureMap = TryResolveSecondaryTexture(textureProvider, dualTexture);
        subset.JspDualTextureMap = TryResolveSecondaryTexture(textureProvider, jspDualTexture);
        return subset;
    }
}

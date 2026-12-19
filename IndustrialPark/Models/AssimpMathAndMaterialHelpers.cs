using Assimp;
using RenderWareFile;
using RenderWareFile.Sections;
using System;
using System.Collections.Generic;
using System.IO;

namespace IndustrialPark.Models;

internal static class AssimpMathAndMaterialHelpers
{
    internal static string GetImportFilter()
    {
        using var importer = new AssimpContext();
        string[] formats = importer.GetSupportedImportFormats();

        string filter = "All supported types|";

        foreach (string s in formats)
            filter += "*" + s + ";";

        filter += "*.dff|DFF Files|*.dff";

        foreach (string s in formats)
            filter += "|" + s.Substring(1).ToUpper() + " files|*" + s;

        filter += "|All files|*.*";

        return filter;
    }

    internal static Texture_0006 RWTextureFromAssimpMaterial(TextureSlot texture) =>
        new Texture_0006()
        {
            textureStruct = new TextureStruct_0001()
            {
                FilterMode = TextureFilterMode.FILTERLINEARMIPLINEAR,
                AddressModeU = RWTextureAddressModeFromAssimp(texture.WrapModeU),
                AddressModeV = RWTextureAddressModeFromAssimp(texture.WrapModeV),
                UseMipLevels = 1
            },
            diffuseTextureName = new String_0002(Path.GetFileNameWithoutExtension(texture.FilePath ?? string.Empty)),
            alphaTextureName = new String_0002(""),
            textureExtension = new Extension_0003()
        };

    // use wrap as default
    internal static TextureAddressMode RWTextureAddressModeFromAssimp(TextureWrapMode mode) => mode switch
    {
        TextureWrapMode.Clamp => TextureAddressMode.TEXTUREADDRESSCLAMP,
        TextureWrapMode.Decal => TextureAddressMode.TEXTUREADDRESSBORDER,
        TextureWrapMode.Mirror => TextureAddressMode.TEXTUREADDRESSMIRROR,
        _ => TextureAddressMode.TEXTUREADDRESSWRAP,
    };

    internal static bool TryGetDiffuseTextureName(Material_0007 material, out string textureName)
    {
        if (material?.materialStruct != null && material.materialStruct.isTextured != 0)
        {
            string candidate = material.texture?.diffuseTextureName?.stringString;
            if (candidate != null)
            {
                textureName = candidate;
                return true;
            }
        }

        textureName = null;
        return false;
    }

    internal static Material CreateAssimpMaterial(
        Material_0007 mat,
        string textureExtension,
        string untexturedMaterialName,
        out string diffuseTextureName)
    {
        RenderWareFile.Color color = mat?.materialStruct != null
            ? mat.materialStruct.color
            : new RenderWareFile.Color(255, 255, 255, 255);

        Material material = new Material()
        {
            ColorDiffuse = new System.Numerics.Vector4(
                color.R / 255f,
                color.G / 255f,
                color.B / 255f,
                color.A / 255f),
            Name = untexturedMaterialName
        };

        if (TryGetDiffuseTextureName(mat, out diffuseTextureName))
        {
            material.TextureDiffuse = new TextureSlot()
            {
                FilePath = diffuseTextureName + textureExtension,
                TextureType = TextureType.Diffuse
            };
            material.Name = "mat_" + diffuseTextureName;
        }

        return material;
    }

    internal static List<Material_0007> BuildRenderWareMaterials(Scene scene, bool ignoreMeshColors, out bool atomicNeedsMaterialEffects)
    {
        var materials = new List<Material_0007>();
        atomicNeedsMaterialEffects = false;

        foreach (var m in scene.Materials)
        {
            materials.Add(new Material_0007(
                materialStruct: new MaterialStruct_0001()
                {
                    unusedFlags = 0,
                    color = ignoreMeshColors
                        ? new RenderWareFile.Color(255, 255, 255, 255)
                        : new RenderWareFile.Color(m.ColorDiffuse.X, m.ColorDiffuse.Y, m.ColorDiffuse.Z, m.ColorDiffuse.W),
                    unusedInt2 = 0,
                    isTextured = m.HasTextureDiffuse ? 1 : 0,
                    ambient = ignoreMeshColors ? 1f : m.ColorAmbient.W,
                    specular = ignoreMeshColors ? 1f : m.ColorSpecular.W,
                    diffuse = ignoreMeshColors ? 1f : m.ColorDiffuse.W
                },
                texture: m.HasTextureDiffuse ? RWTextureFromAssimpMaterial(m.TextureDiffuse) : null,
                materialExtension: new Extension_0003(m.HasTextureReflection ?
                [
                    new MaterialEffectsPLG_0120()
                    {
                        isAtomicExtension = false,
                        value = MaterialEffectType.EnvironmentMap,
                        materialEffect1 = new MaterialEffectEnvironmentMap()
                        {
                            EnvironmentMapTexture = RWTextureFromAssimpMaterial(m.TextureReflection),
                            ReflectionCoefficient = m.Reflectivity,
                            UseFrameBufferAlphaChannel = false
                        }
                    }
                ] : [])));

            atomicNeedsMaterialEffects |= m.HasTextureReflection;
        }

        return materials;
    }

    internal static SharpDX.Matrix ComputeNormalTransformMatrix(SharpDX.Matrix transform)
    {
        var linear = new SharpDX.Matrix(
            transform.M11, transform.M12, transform.M13, 0f,
            transform.M21, transform.M22, transform.M23, 0f,
            transform.M31, transform.M32, transform.M33, 0f,
            0f, 0f, 0f, 1f);

        float det = linear.Determinant();
        if (!float.IsFinite(det) || MathF.Abs(det) <= 1e-12f)
            return SharpDX.Matrix.Identity;

        SharpDX.Matrix.Invert(ref linear, out SharpDX.Matrix inverse);
        SharpDX.Matrix.Transpose(ref inverse, out SharpDX.Matrix inverseTranspose);

        if (!float.IsFinite(inverseTranspose.M11) || !float.IsFinite(inverseTranspose.M12) || !float.IsFinite(inverseTranspose.M13) ||
            !float.IsFinite(inverseTranspose.M21) || !float.IsFinite(inverseTranspose.M22) || !float.IsFinite(inverseTranspose.M23) ||
            !float.IsFinite(inverseTranspose.M31) || !float.IsFinite(inverseTranspose.M32) || !float.IsFinite(inverseTranspose.M33))
            return SharpDX.Matrix.Identity;

        return inverseTranspose;
    }

    internal static SharpDX.Vector3 TransformNormal(SharpDX.Vector3 normal, SharpDX.Matrix transform)
    {
        SharpDX.Matrix normalMatrix = ComputeNormalTransformMatrix(transform);
        return TransformNormalWithMatrix(normal, normalMatrix);
    }

    internal static SharpDX.Vector3 TransformNormalWithMatrix(SharpDX.Vector3 normal, SharpDX.Matrix normalMatrix)
    {
        SharpDX.Vector3 transformed = SharpDX.Vector3.TransformNormal(normal, normalMatrix);
        float lengthSquared = transformed.LengthSquared();
        if (lengthSquared > 0f && float.IsFinite(lengthSquared))
            return transformed / MathF.Sqrt(lengthSquared);

        float originalLengthSquared = normal.LengthSquared();
        if (originalLengthSquared > 0f && float.IsFinite(originalLengthSquared))
            return normal / MathF.Sqrt(originalLengthSquared);

        return SharpDX.Vector3.Zero;
    }
}

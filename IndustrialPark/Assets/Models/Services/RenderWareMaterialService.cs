using IndustrialPark.Archives;
using RenderWareFile;
using RenderWareFile.Sections;
using System;
using System.Collections.Generic;
using System.Threading;

namespace IndustrialPark.Assets;

public static class RenderWareMaterialService
{
    public static Material_0007[] ExtractMaterials(RWSection[] sections)
    {
        if (sections == null)
            return Array.Empty<Material_0007>();

        var materials = new List<Material_0007>();
        foreach (RWSection rws in sections)
            if (rws is Clump_0010 clump && clump.geometryList?.geometryList != null)
            {
                foreach (Geometry_000F geo in clump.geometryList.geometryList)
                    if (geo?.materialList?.materialList != null)
                        materials.AddRange(geo.materialList.materialList);
            }
            else if (rws is World_000B world && world.materialList?.materialList != null)
            {
                materials.AddRange(world.materialList.materialList);
            }

        return materials.ToArray();
    }

    public static (byte[] Data, RWVersion RenderWareVersion) ApplyMaterialsData(
        byte[] data,
        Material_0007[] materials,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(materials);
        var (sections, renderWareVersion) = RenderWareSectionMetadataService.ReadValidatedRenderWareSections(data, treatStuffAsByteArray: true, cancellationToken);

        int k = 0;
        foreach (RWSection rws in sections)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (rws is Clump_0010 clump && clump.geometryList?.geometryList != null)
            {
                for (int i = 0; i < clump.geometryList.geometryList.Length; i++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    Extension_0003 atomicExtension = clump.atomicList != null && i < clump.atomicList.Length
                        ? clump.atomicList[i]?.atomicExtension
                        : null;
                    ApplyMaterials(clump.geometryList.geometryList[i]?.materialList, atomicExtension, materials, ref k);
                }
            }
            else if (rws is World_000B world)
            {
                ApplyMaterials(world.materialList, world.worldExtension, materials, ref k);
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        return (RenderWareModelSectionUtility.ExportSections(sections, renderWareVersion, treatStuffAsByteArray: true), renderWareVersion);
    }

    public static void ApplyMaterials(MaterialList_0008 materialList, Extension_0003 extension, Material_0007[] value, ref int k)
    {
        if (materialList?.materialList == null || value == null)
            return;

        bool hasMaterialEffects = false;
        for (int j = 0; j < materialList.materialList.Length; j++)
        {
            if (k >= value.Length)
                break;

            materialList.materialList[j] = value[k];

            if (value[k]?.materialExtension?.extensionSectionList != null)
            {
                foreach (var rwss in value[k].materialExtension.extensionSectionList)
                    if (rwss is MaterialEffectsPLG_0120)
                        hasMaterialEffects = true;
            }
            k++;
        }

        if (extension == null)
            return;

        // giving the atomic the material effects
        if (hasMaterialEffects)
        {
            var plg = new MaterialEffectsPLG_0120 { value = MaterialEffectType.BumpMap, isAtomicExtension = true };

            if (extension.extensionSectionList == null)
            {
                extension.extensionSectionList = new RWSection[] { plg };
                return;
            }

            bool newMatEffsFound = false;
            for (int j = 0; j < extension.extensionSectionList.Length; j++)
                if (extension.extensionSectionList[j] is MaterialEffectsPLG_0120)
                {
                    extension.extensionSectionList[j] = plg;
                    newMatEffsFound = true;
                    break;
                }

            if (!newMatEffsFound)
                extension.Add(plg);
        }
        else if (extension.extensionSectionList != null)
        {
            extension.RemoveAll(s => s is MaterialEffectsPLG_0120);
        }
    }
}

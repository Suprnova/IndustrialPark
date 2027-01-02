using IndustrialPark.ArchiveEditors;
using RenderWareFile;
using RenderWareFile.Sections;
using System.Windows.Forms;
using Xunit;
using IndustrialPark.ArchiveEditors.Dialogs;

namespace IndustrialParkTest.AssetEditors;

public class MaterialEffectEditorTests
{
    private static Material_0007 CreateMaterial(byte r, byte g, byte b, byte a, string textureName = null)
    {
        var matStruct = new MaterialStruct_0001
        {
            color = new Color(r, g, b, a),
            isTextured = textureName != null ? 1 : 0,
            ambient = 1f,
            specular = 0f,
            diffuse = 1f,
        };
        Texture_0006 texture = textureName != null
            ? new Texture_0006 { DiffuseTextureName = textureName }
            : null;
        var extension = new Extension_0003();
        var material = new Material_0007(matStruct, texture, extension);
        // Stamp renderWareVersion via GetBytes so RW header is initialized like a real RW section.
        _ = material.GetBytes(new RWVersion(3, 5).Write());
        return material;
    }

    [Fact]
    public void CloneMaterials_DeepClonesColorTextureAndMaterialEffects_SoCancelDiscardsAllEdits()
    {
        var original = new[]
        {
            CreateMaterial(10, 20, 30, 255, "orig_tex"),
            CreateMaterial(40, 50, 60, 255),
        };
        original[0].materialExtension.Add(new MaterialEffectsPLG_0120
        {
            MaterialEffectType = MaterialEffectType.BumpMap
        });

        Material_0007[] working = MaterialEffectEditor.CloneMaterials(original);

        Assert.Equal(original.Length, working.Length);
        Assert.NotSame(original[0], working[0]);
        Assert.NotSame(original[0].materialStruct, working[0].materialStruct);
        Assert.NotSame(original[0].texture, working[0].texture);
        Assert.NotSame(original[0].materialExtension, working[0].materialExtension);

        // Mutate every editable aspect on the working clones.
        working[0].materialStruct.color = new Color(255, 0, 0, 128);
        working[0].texture.DiffuseTextureName = "edited_tex";
        ((MaterialEffectsPLG_0120)working[0].materialExtension.extensionSectionList[0]).MaterialEffectType = MaterialEffectType.DualTextures;
        working[1].IsTextured = true;
        working[1].texture.DiffuseTextureName = "added_tex";

        // Cancel returns null and leaves the original array completely untouched.
        Material_0007[] canceled = MaterialEffectEditor.CommitEditedMaterials(working, DialogResult.Cancel);
        Assert.Null(canceled);

        Assert.Equal(new Color(10, 20, 30, 255), original[0].materialStruct.color);
        Assert.Equal("orig_tex", original[0].texture.DiffuseTextureName);
        Assert.Equal(
            MaterialEffectType.BumpMap,
            ((MaterialEffectsPLG_0120)original[0].materialExtension.extensionSectionList[0]).MaterialEffectType);
        Assert.False(original[1].IsTextured);
        Assert.Null(original[1].texture);
    }

    [Fact]
    public void CommitEditedMaterials_OnOk_ReturnsEditedClones()
    {
        var original = new[] { CreateMaterial(10, 20, 30, 255) };
        Material_0007[] working = MaterialEffectEditor.CloneMaterials(original);
        working[0].materialStruct.color = new Color(99, 88, 77, 255);

        Material_0007[] committed = MaterialEffectEditor.CommitEditedMaterials(working, DialogResult.OK);

        Assert.NotNull(committed);
        Assert.Same(working, committed);
        Assert.Equal(new Color(99, 88, 77, 255), committed[0].materialStruct.color);
        Assert.Equal(new Color(10, 20, 30, 255), original[0].materialStruct.color);
    }

    [Fact]
    public void AddTextureToMaterials_AddsTextureToUntexturedMaterialsOnly()
    {
        var untextured = CreateMaterial(1, 2, 3, 255);
        var alreadyTextured = CreateMaterial(4, 5, 6, 255, "existing_tex");
        var originalTextureRef = alreadyTextured.texture;

        bool changed = MaterialEffectEditor.AddTextureToMaterials([untextured, alreadyTextured]);

        Assert.True(changed);
        Assert.True(untextured.IsTextured);
        Assert.NotNull(untextured.texture);
        Assert.Same(originalTextureRef, alreadyTextured.texture);
        Assert.Equal("existing_tex", alreadyTextured.texture.DiffuseTextureName);

        // Calling again when all materials are already textured is a no-op.
        bool changedAgain = MaterialEffectEditor.AddTextureToMaterials([untextured, alreadyTextured]);
        Assert.False(changedAgain);
    }

    [Fact]
    public void CloneMaterials_FiltersNullEntries_AndHandlesNullEmptyAndAllNullArrays()
    {
        Assert.Empty(MaterialEffectEditor.CloneMaterials(null));
        Assert.Empty(MaterialEffectEditor.CloneMaterials([]));
        Assert.Empty(MaterialEffectEditor.CloneMaterials([null, null]));

        var first = CreateMaterial(10, 20, 30, 255, "tex_a");
        var second = CreateMaterial(40, 50, 60, 200);

        Material_0007[] cloned = MaterialEffectEditor.CloneMaterials([null, first, null, second, null]);

        Assert.Equal(2, cloned.Length);
        Assert.All(cloned, Assert.NotNull);
        Assert.NotSame(first, cloned[0]);
        Assert.NotSame(second, cloned[1]);
        Assert.Equal("tex_a", cloned[0].texture.DiffuseTextureName);
        Assert.Equal(new Color(40, 50, 60, 200), cloned[1].materialStruct.color);
    }

    [Fact]
    public void FindMaterialEffects_ReturnsNull_WhenMaterialOrExtensionOrSectionListIsNullOrEmpty()
    {
        Assert.Null(MaterialEffectEditor.FindMaterialEffects(null));

        var nullExtension = new Material_0007(new MaterialStruct_0001(), null, null);
        Assert.Null(MaterialEffectEditor.FindMaterialEffects(nullExtension));

        var nullSectionList = new Material_0007(
            new MaterialStruct_0001(),
            null,
            new Extension_0003 { extensionSectionList = null });
        Assert.Null(MaterialEffectEditor.FindMaterialEffects(nullSectionList));

        var emptyExtension = CreateMaterial(1, 2, 3, 255);
        Assert.Null(MaterialEffectEditor.FindMaterialEffects(emptyExtension));

        var nonEffectExtension = new Material_0007(
            new MaterialStruct_0001(),
            null,
            new Extension_0003([null, new String_0002("non_effect")]));
        Assert.Null(MaterialEffectEditor.FindMaterialEffects(nonEffectExtension));
    }

    [Fact]
    public void FindMaterialEffects_ReturnsExistingEffect_WhenPresent()
    {
        var material = CreateMaterial(1, 2, 3, 255);
        var expected = new MaterialEffectsPLG_0120 { MaterialEffectType = MaterialEffectType.EnvironmentMap };
        material.materialExtension.Add(expected);

        MaterialEffectsPLG_0120 found = MaterialEffectEditor.FindMaterialEffects(material);

        Assert.Same(expected, found);
        Assert.Equal(MaterialEffectType.EnvironmentMap, found.MaterialEffectType);
    }

    [Fact]
    public void ApplyMaterialEffect_LazilyInitializesExtension_WhenMaterialExtensionIsNull()
    {
        var material = new Material_0007(new MaterialStruct_0001(), null, null);

        MaterialEffectsPLG_0120 applied = MaterialEffectEditor.ApplyMaterialEffect(material, MaterialEffectType.BumpMap);

        Assert.NotNull(applied);
        Assert.NotNull(material.materialExtension);
        RWSection singleSection = Assert.Single(material.materialExtension.extensionSectionList);
        Assert.Same(applied, singleSection);
        Assert.Equal(MaterialEffectType.BumpMap, applied.MaterialEffectType);
        Assert.Same(applied, MaterialEffectEditor.FindMaterialEffects(material));
    }

    [Fact]
    public void ApplyMaterialEffect_InitializesSectionList_WhenExtensionSectionListIsNull()
    {
        var existingExtension = new Extension_0003 { extensionSectionList = null };
        var material = new Material_0007(new MaterialStruct_0001(), null, existingExtension);

        MaterialEffectsPLG_0120 applied = MaterialEffectEditor.ApplyMaterialEffect(material, MaterialEffectType.DualTextures);

        Assert.NotNull(applied);
        Assert.Same(existingExtension, material.materialExtension);
        RWSection singleSection = Assert.Single(material.materialExtension.extensionSectionList);
        Assert.Same(applied, singleSection);
        Assert.Equal(MaterialEffectType.DualTextures, applied.MaterialEffectType);
    }

    [Fact]
    public void ApplyMaterialEffect_UpdatesExistingEffectInPlace_AndHandlesNullMaterial()
    {
        Assert.Null(MaterialEffectEditor.ApplyMaterialEffect(null, MaterialEffectType.NoEffect));

        var material = CreateMaterial(1, 2, 3, 255);
        var existing = new MaterialEffectsPLG_0120 { MaterialEffectType = MaterialEffectType.BumpMap };
        material.materialExtension.Add(existing);

        MaterialEffectsPLG_0120 updated = MaterialEffectEditor.ApplyMaterialEffect(material, MaterialEffectType.EnvironmentMap);

        Assert.Same(existing, updated);
        Assert.Equal(MaterialEffectType.EnvironmentMap, existing.MaterialEffectType);
        Assert.Single(material.materialExtension.extensionSectionList);
    }

    [Fact]
    public void TryGetMaterialColor_AndApplyColorToMaterials_HandleNullMaterialAndNullMaterialStruct()
    {
        Assert.False(MaterialEffectEditor.TryGetMaterialColor(null, out _));

        var nullStructMaterial = new Material_0007(null, null, null);
        Assert.False(MaterialEffectEditor.TryGetMaterialColor(nullStructMaterial, out _));

        var validMaterial = CreateMaterial(10, 20, 30, 128);
        Assert.True(MaterialEffectEditor.TryGetMaterialColor(validMaterial, out System.Drawing.Color color));
        Assert.Equal(System.Drawing.Color.FromArgb(128, 10, 20, 30), color);

        var targetColor = System.Drawing.Color.FromArgb(200, 11, 22, 33);
        Assert.False(MaterialEffectEditor.ApplyColorToMaterials(null, targetColor));
        Assert.False(MaterialEffectEditor.ApplyColorToMaterials([null, nullStructMaterial], targetColor));
        Assert.True(MaterialEffectEditor.ApplyColorToMaterials([null, nullStructMaterial, validMaterial], targetColor));
        Assert.Equal(new Color(11, 22, 33, 200), validMaterial.materialStruct.color);
    }

    [Fact]
    public void AddTextureToMaterials_AndGetMaterialDisplayName_HandleNullMaterialAndNullMaterialStruct()
    {
        var nullStructMaterial = new Material_0007(null, null, null);
        Assert.False(MaterialEffectEditor.AddTextureToMaterials([null, nullStructMaterial]));

        Assert.Null(MaterialEffectEditor.GetMaterialDisplayName(null));
        Assert.Null(MaterialEffectEditor.GetMaterialDisplayName(nullStructMaterial));

        var textured = CreateMaterial(1, 2, 3, 255, "my_tex");
        Assert.Equal("my_tex", MaterialEffectEditor.GetMaterialDisplayName(textured));

        var untextured = CreateMaterial(4, 5, 6, 255);
        Assert.Equal(untextured.ToString(), MaterialEffectEditor.GetMaterialDisplayName(untextured));
    }
}

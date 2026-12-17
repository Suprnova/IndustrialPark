using IndustrialPark.ArchiveEditors;
using RenderWareFile;
using RenderWareFile.Sections;
using System.Windows.Forms;
using Xunit;

namespace IndustrialParkTest;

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
}

using IndustrialPark.Assets.Colors;
using RenderWareFile.Sections;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace IndustrialPark.ArchiveEditors
{
    public partial class MaterialEffectEditor : Form
    {
        private readonly Material_0007[] workingMaterials;

        private MaterialEffectEditor(Material_0007[] materials)
        {
            InitializeComponent();

            workingMaterials = CloneMaterials(materials);

            listBoxMaterials.BeginUpdate();
            try
            {
                if (workingMaterials.Length > 0)
                    listBoxMaterials.Items.AddRange(workingMaterials);
            }
            finally
            {
                listBoxMaterials.EndUpdate();
            }

            comboBoxMatEffects.Items.Add(MaterialEffectType.NoEffect);
            comboBoxMatEffects.Items.Add(MaterialEffectType.BumpMap);
            comboBoxMatEffects.Items.Add(MaterialEffectType.EnvironmentMap);
            comboBoxMatEffects.Items.Add(MaterialEffectType.DualTextures);

            components ??= new System.ComponentModel.Container();
            toolTip = new ToolTip(components);
        }

        internal static Material_0007 CloneMaterial(Material_0007 material)
        {
            if (material == null)
                return null;

            byte[] bytes = material.GetBytes(material.renderWareVersion.Write());
            using var stream = new MemoryStream(bytes);
            using var reader = new BinaryReader(stream);
            RenderWareFile.Section section = (RenderWareFile.Section)reader.ReadInt32();
            if (section != RenderWareFile.Section.Material)
                throw new InvalidDataException($"Expected Material section while cloning material, got {section}.");
            return new Material_0007(reader);
        }

        internal static Material_0007[] CloneMaterials(Material_0007[] materials)
        {
            if (materials == null || materials.Length == 0)
                return [];

            var clones = new Material_0007[materials.Length];
            for (int i = 0; i < materials.Length; i++)
                clones[i] = CloneMaterial(materials[i]);
            return clones;
        }

        internal static Material_0007[] CommitEditedMaterials(Material_0007[] editedMaterials, DialogResult result) =>
            result == DialogResult.OK ? editedMaterials : null;

        internal static bool AddTextureToMaterials(IEnumerable<Material_0007> materials)
        {
            if (materials == null)
                return false;

            bool changed = false;
            foreach (var material in materials)
            {
                if (material != null && !material.IsTextured)
                {
                    material.IsTextured = true;
                    changed = true;
                }
            }
            return changed;
        }

        public static Material_0007[] GetMaterials(Material_0007[] materials)
        {
            using MaterialEffectEditor materialEffectEditor = new MaterialEffectEditor(materials);
            DialogResult result = materialEffectEditor.ShowDialog();
            return CommitEditedMaterials([.. materialEffectEditor.listBoxMaterials.Items.Cast<Material_0007>()], result);
        }

        private void buttonCancel_Click(object sender, EventArgs e)
        {
            Close();
        }

        private void buttonOK_Click(object sender, EventArgs e)
        {
            Close();
        }

        private Material_0007[] currentMaterials => listBoxMaterials.SelectedItems.Cast<Material_0007>().ToArray();

        private bool programIsChangingStuff = false;

        private void listBoxMaterials_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (programIsChangingStuff)
                return;

            programIsChangingStuff = true;
            try
            {
                var materials = currentMaterials;

                if (materials.Length > 0)
                    panelColor.BackColor = Color.FromArgb(
                        materials[0].materialStruct.color.A,
                        materials[0].materialStruct.color.R,
                        materials[0].materialStruct.color.G,
                        materials[0].materialStruct.color.B);

                propertyGridTextureInfo.SelectedObjects = [.. materials.Where(m => m.texture != null).Select(m => m.texture)];

                // Using PropertyGrid with multiple objects is broken with "Categorized" sorting after switching to .NET 10
                propertyGridTextureInfo.PropertySort = PropertySort.CategorizedAlphabetical;

                if (materials.Length == 1)
                {
                    comboBoxMatEffects.Enabled = true;
                    propertyGridMatEffects.Enabled = true;

                    bool foundMatEffect = false;
                    foreach (var rws in materials[0].materialExtension.extensionSectionList)
                        if (rws is MaterialEffectsPLG_0120 matEffects)
                        {
                            comboBoxMatEffects.SelectedItem = matEffects.MaterialEffectType;
                            propertyGridMatEffects.SelectedObject = matEffects.materialEffect1;
                            foundMatEffect = true;
                            break;
                        }
                    if (!foundMatEffect)
                    {
                        comboBoxMatEffects.SelectedItem = null;
                        propertyGridMatEffects.SelectedObject = null;
                    }
                }
                else
                {
                    comboBoxMatEffects.Enabled = false;
                    propertyGridMatEffects.Enabled = false;
                    comboBoxMatEffects.SelectedItem = null;
                    propertyGridMatEffects.SelectedObject = null;
                }
            }
            finally
            {
                programIsChangingStuff = false;
            }
        }

        private void panelColor_Click(object sender, EventArgs e)
        {
            var materials = currentMaterials;
            if (materials.Length == 0)
                return;

            var dialog = AssetColorEditor.GetColorFromDialog(Color.FromArgb(
                materials[0].materialStruct.color.A,
                materials[0].materialStruct.color.R,
                materials[0].materialStruct.color.G,
                materials[0].materialStruct.color.B)
            );

            if (dialog.Result == DialogResult.OK)
            {
                var newColor = new RenderWareFile.Color(
                    dialog.Color.R,
                    dialog.Color.G,
                    dialog.Color.B,
                    dialog.Color.A);
                foreach (var currentMaterial in materials)
                    currentMaterial.materialStruct.color = newColor;
                panelColor.BackColor = dialog.Color;
            }
        }

        private void comboBoxMatEffects_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (programIsChangingStuff)
                return;

            if (comboBoxMatEffects.SelectedItem is not MaterialEffectType selectedEffect)
                return;

            var materials = currentMaterials;
            if (materials.Length != 1)
                return;

            var material = materials[0];
            bool foundMatEffect = false;

            for (int j = 0; j < material.materialExtension.extensionSectionList.Length; j++)
                if (material.materialExtension.extensionSectionList[j] is MaterialEffectsPLG_0120 matEffects)
                {
                    matEffects.MaterialEffectType = selectedEffect;
                    propertyGridMatEffects.SelectedObject = matEffects.materialEffect1;
                    foundMatEffect = true;
                    break;
                }

            if (!foundMatEffect)
            {
                var matEffects = new MaterialEffectsPLG_0120()
                {
                    MaterialEffectType = selectedEffect
                };
                propertyGridMatEffects.SelectedObject = matEffects.materialEffect1;
                material.materialExtension.Add(matEffects);
            }
        }

        private void RefreshSelectedMaterialListItems()
        {
            if (listBoxMaterials.SelectedIndices.Count == 0)
                return;

            programIsChangingStuff = true;
            listBoxMaterials.BeginUpdate();
            try
            {
                var selectedIndices = listBoxMaterials.SelectedIndices.Cast<int>().ToList();
                listBoxMaterials.SelectedIndices.Clear();
                foreach (int i in selectedIndices)
                {
                    listBoxMaterials.Items[i] = listBoxMaterials.Items[i];
                    listBoxMaterials.SetSelected(i, true);
                }
            }
            finally
            {
                listBoxMaterials.EndUpdate();
                programIsChangingStuff = false;
            }
        }

        private void propertyGridTextureInfo_PropertyValueChanged(object s, PropertyValueChangedEventArgs e)
        {
            RefreshSelectedMaterialListItems();
        }

        private void buttonAddTexture_Click(object sender, EventArgs e)
        {
            if (!AddTextureToMaterials(currentMaterials))
                return;

            RefreshSelectedMaterialListItems();
            listBoxMaterials_SelectedIndexChanged(sender, e);
        }

        private void buttonSelectSimilar_Click(object sender, EventArgs e)
        {
            var materials = currentMaterials;
            if (materials.Length == 0)
                return;

            var names = new HashSet<string>();
            foreach (var m in materials)
                names.Add(m.ToString());

            programIsChangingStuff = true;
            listBoxMaterials.BeginUpdate();
            try
            {
                for (int i = 0; i < listBoxMaterials.Items.Count; i++)
                    if (names.Contains(listBoxMaterials.Items[i].ToString()))
                        listBoxMaterials.SetSelected(i, true);
            }
            finally
            {
                listBoxMaterials.EndUpdate();
                programIsChangingStuff = false;
            }

            listBoxMaterials_SelectedIndexChanged(sender, e);
        }

        ToolTip toolTip;

        private void buttonSelectSimilar_MouseHover(object sender, EventArgs e)
        {
            toolTip.Show("Select all materials which have the same name as the currently selected materials", buttonSelectSimilar);
        }
    }
}
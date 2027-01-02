using IndustrialPark.Assets.Colors;
using RenderWareFile.Sections;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using IndustrialPark.Other;
using IndustrialPark.AssetEditors;

namespace IndustrialPark.ArchiveEditors.Dialogs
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
            toolTip.SetToolTip(buttonSelectSimilar, "Select all materials which have the same name as the currently selected materials");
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

            var clones = new List<Material_0007>(materials.Length);
            for (int i = 0; i < materials.Length; i++)
            {
                var clone = CloneMaterial(materials[i]);
                if (clone != null)
                    clones.Add(clone);
            }
            return clones.ToArray();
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
                if (material?.materialStruct != null && !material.IsTextured)
                {
                    material.IsTextured = true;
                    changed = true;
                }
            }
            return changed;
        }

        internal static MaterialEffectsPLG_0120 FindMaterialEffects(Material_0007 material)
        {
            var sections = material?.materialExtension?.extensionSectionList;
            if (sections == null)
                return null;

            foreach (var section in sections)
                if (section is MaterialEffectsPLG_0120 matEffects)
                    return matEffects;

            return null;
        }

        internal static MaterialEffectsPLG_0120 ApplyMaterialEffect(Material_0007 material, MaterialEffectType selectedEffect)
        {
            if (material == null)
                return null;

            var existing = FindMaterialEffects(material);
            if (existing != null)
            {
                existing.MaterialEffectType = selectedEffect;
                return existing;
            }

            material.materialExtension ??= new Extension_0003();
            material.materialExtension.extensionSectionList ??= [];

            var matEffects = new MaterialEffectsPLG_0120()
            {
                MaterialEffectType = selectedEffect
            };
            material.materialExtension.Add(matEffects);
            return matEffects;
        }

        internal static bool TryGetMaterialColor(Material_0007 material, out Color color)
        {
            if (material?.materialStruct == null)
            {
                color = default;
                return false;
            }

            var matColor = material.materialStruct.color;
            color = Color.FromArgb(matColor.A, matColor.R, matColor.G, matColor.B);
            return true;
        }

        internal static bool ApplyColorToMaterials(IEnumerable<Material_0007> materials, Color color)
        {
            if (materials == null)
                return false;

            var newColor = new RenderWareFile.Color(color.R, color.G, color.B, color.A);
            bool changed = false;
            foreach (var material in materials)
            {
                if (material?.materialStruct != null)
                {
                    material.materialStruct.color = newColor;
                    changed = true;
                }
            }
            return changed;
        }

        internal static string GetMaterialDisplayName(Material_0007 material)
        {
            if (material == null)
                return null;
            if (material.texture != null)
                return material.texture.diffuseTextureName?.stringString;
            return material.materialStruct != null ? material.ToString() : null;
        }

        public static Material_0007[] GetMaterials(Material_0007[] materials, IWin32Window owner = null)
        {
            using MaterialEffectEditor materialEffectEditor = new MaterialEffectEditor(materials);
            DialogResult result = materialEffectEditor.ShowDialog(ModalOwnerResolver.Resolve(owner));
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

                if (materials.Length > 0 && TryGetMaterialColor(materials[0], out Color materialColor))
                    panelColor.BackColor = materialColor;

                propertyGridTextureInfo.SelectedObjects = [.. materials.Where(m => m?.texture != null).Select(m => m.texture)];

                // Using PropertyGrid with multiple objects is broken with "Categorized" sorting after switching to .NET 10
                propertyGridTextureInfo.PropertySort = PropertySort.CategorizedAlphabetical;

                if (materials.Length == 1)
                {
                    comboBoxMatEffects.Enabled = true;
                    propertyGridMatEffects.Enabled = true;

                    var matEffects = FindMaterialEffects(materials[0]);
                    if (matEffects != null)
                    {
                        comboBoxMatEffects.SelectedItem = matEffects.MaterialEffectType;
                        propertyGridMatEffects.SelectedObject = matEffects.materialEffect1;
                    }
                    else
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

            var firstMaterialWithStruct = materials.FirstOrDefault(m => m?.materialStruct != null);
            if (firstMaterialWithStruct == null || !TryGetMaterialColor(firstMaterialWithStruct, out Color initialColor))
                return;

            var dialog = AssetColorEditor.GetColorFromDialog(initialColor, this);

            if (dialog.Result == DialogResult.OK && ApplyColorToMaterials(materials, dialog.Color))
                panelColor.BackColor = dialog.Color;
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

            var matEffects = ApplyMaterialEffect(materials[0], selectedEffect);
            propertyGridMatEffects.SelectedObject = matEffects?.materialEffect1;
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
            {
                string name = GetMaterialDisplayName(m);
                if (name != null)
                    names.Add(name);
            }

            if (names.Count == 0)
                return;

            programIsChangingStuff = true;
            listBoxMaterials.BeginUpdate();
            try
            {
                for (int i = 0; i < listBoxMaterials.Items.Count; i++)
                {
                    if (listBoxMaterials.Items[i] is Material_0007 item)
                    {
                        string name = GetMaterialDisplayName(item);
                        if (name != null && names.Contains(name))
                            listBoxMaterials.SetSelected(i, true);
                    }
                }
            }
            finally
            {
                listBoxMaterials.EndUpdate();
                programIsChangingStuff = false;
            }

            listBoxMaterials_SelectedIndexChanged(sender, e);
        }

        private readonly ToolTip toolTip;
    }
}
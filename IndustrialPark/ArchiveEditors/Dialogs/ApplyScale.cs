using IndustrialPark.Archives;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using IndustrialPark.Other;

namespace IndustrialPark.ArchiveEditors.Dialogs
{
    public partial class ApplyScale : Form
    {
        internal const decimal MinNumericValue = -1_000_000_000m;
        internal const decimal MaxNumericValue = 1_000_000_000m;

        internal static readonly Vector3 DefaultScaleValue = new Vector3(1f, 1f, 1f);
        internal static readonly Vector3 DefaultRotationValue = new Vector3(0f, 0f, 0f);

        private static Vector3 SavedScaleValue = DefaultScaleValue;
        private static Vector3 SavedRotationValue = DefaultRotationValue;

        private readonly bool isRotation;

        internal ApplyScale(bool hasAssets, bool isRotation = false)
        {
            InitializeComponent();

            this.isRotation = isRotation;

            numericUpDownX.Minimum = MinNumericValue;
            numericUpDownY.Minimum = MinNumericValue;
            numericUpDownZ.Minimum = MinNumericValue;
            numericUpDownX.Maximum = MaxNumericValue;
            numericUpDownY.Maximum = MaxNumericValue;
            numericUpDownZ.Maximum = MaxNumericValue;

            System.Drawing.Point SubHeight(System.Drawing.Point prevLocation) =>
                new System.Drawing.Point(prevLocation.X, prevLocation.Y - DecreaseHeight);

            if (!hasAssets || isRotation)
            {
                label2.Visible = false;
                checkedListBoxAssetTypes.Visible = false;
                checkBoxBakeNpcScales.Visible = false;
                checkBoxBakeScales.Visible = false;
                Height -= DecreaseHeight;
                button1.Location = SubHeight(button1.Location);
                button2.Location = SubHeight(button2.Location);

                if (isRotation)
                {
                    Text = "Apply Rotation";
                    groupBox1.Text = "Rotation in Degrees (Yaw, Pitch, Roll)";
                    label1.Visible = false;
                }
            }

            Vector3 savedValue = GetSavedValue(isRotation);
            numericUpDownX.Value = SanitizeComponent(savedValue.X, isRotation);
            numericUpDownY.Value = SanitizeComponent(savedValue.Y, isRotation);
            numericUpDownZ.Value = SanitizeComponent(savedValue.Z, isRotation);

            SetInverseLabel();
        }

        private const int DecreaseHeight = 223;

        internal ApplyScale(IEnumerable<AssetTypeContainer> assetTypes) : this(true)
        {
            checkedListBoxAssetTypes.BeginUpdate();
            try
            {
                foreach (var assetType in assetTypes)
                    checkedListBoxAssetTypes.Items.Add(assetType, true);
            }
            finally
            {
                checkedListBoxAssetTypes.EndUpdate();
            }
        }

        internal static Vector3 GetSavedValue(bool isRotation) =>
            isRotation ? SavedRotationValue : SavedScaleValue;

        internal static void SetSavedValue(bool isRotation, Vector3 value)
        {
            if (isRotation)
                SavedRotationValue = value;
            else
                SavedScaleValue = value;
        }

        internal static void ResetSavedValues()
        {
            SavedScaleValue = DefaultScaleValue;
            SavedRotationValue = DefaultRotationValue;
        }

        internal static decimal SanitizeComponent(float value, bool isRotation)
        {
            if (!float.IsFinite(value))
                return isRotation ? 0m : 1m;

            if (value <= (float)MinNumericValue)
                return MinNumericValue;

            if (value >= (float)MaxNumericValue)
                return MaxNumericValue;

            decimal converted = (decimal)value;
            if (converted < MinNumericValue)
                return MinNumericValue;
            if (converted > MaxNumericValue)
                return MaxNumericValue;

            return converted;
        }

        public static Vector3? GetVector(bool isRotation, IWin32Window owner = null)
        {
            using ApplyScale edit = new ApplyScale(false, isRotation);
            edit.ShowDialog(ModalOwnerResolver.Resolve(owner));
            return edit.CommitIfAccepted();
        }

        private Vector3 SaveValues()
        {
            Vector3 value = GetValue();
            SetSavedValue(isRotation, value);
            return value;
        }

        internal Vector3? CommitIfAccepted()
        {
            if (!OK)
                return null;

            return SaveValues();
        }

        public static (Vector3, IReadOnlyCollection<AssetType>, bool, bool)? GetScaleWithAssets(IEnumerable<AssetTypeContainer> assetTypes, IWin32Window owner = null)
        {
            using ApplyScale edit = new ApplyScale(assetTypes);
            edit.ShowDialog(ModalOwnerResolver.Resolve(owner));

            if (edit.CommitIfAccepted() is Vector3 savedValue)
                return (savedValue, edit.GetAssetTypes(), edit.checkBoxBakeScales.Checked, edit.checkBoxBakeNpcScales.Checked);

            return null;
        }

        private Vector3 GetValue() => new Vector3((float)numericUpDownX.Value, (float)numericUpDownY.Value, (float)numericUpDownZ.Value);

        internal (decimal X, decimal Y, decimal Z) NumericValues =>
            (numericUpDownX.Value, numericUpDownY.Value, numericUpDownZ.Value);

        internal (decimal Minimum, decimal Maximum) NumericBounds =>
            (numericUpDownX.Minimum, numericUpDownX.Maximum);

        internal string InverseLabelText => label1.Text;

        internal void SetNumericValues(decimal x, decimal y, decimal z)
        {
            numericUpDownX.Value = x;
            numericUpDownY.Value = y;
            numericUpDownZ.Value = z;
        }

        internal Vector3? CompleteDialog(bool ok)
        {
            OK = ok;
            return CommitIfAccepted();
        }

        private IReadOnlyCollection<AssetType> GetAssetTypes() =>
            MaterializeCheckedAssetTypes(checkedListBoxAssetTypes.CheckedItems);

        internal static IReadOnlyCollection<AssetType> MaterializeCheckedAssetTypes(System.Collections.IEnumerable checkedItems)
        {
            if (checkedItems == null)
                return Array.Empty<AssetType>();

            return checkedItems
                .OfType<AssetTypeContainer>()
                .Where(a => a.assetType.HasValue)
                .Select(a => a.assetType.Value.AssetType)
                .ToArray();
        }

        private bool OK = false;

        private void button1_Click(object sender, EventArgs e)
        {
            OK = true;
            Close();
        }

        private void button2_Click(object sender, EventArgs e)
        {
            Close();
        }

        private void numericUpDown_ValueChanged(object sender, EventArgs e)
        {
            SetInverseLabel();
        }

        private void SetInverseLabel()
        {
            label1.Text = FormatInverseLabel(GetValue());
        }

        internal static string FormatInverseLabel(Vector3 val)
        {
            static string FormatInverseComponent(float component)
            {
                if (!float.IsFinite(component) || component == 0f)
                    return "N/A";

                double inverse = 1.0 / component;
                return double.IsFinite(inverse) ? inverse.ToString() : "N/A";
            }

            return $"To inverse: [{FormatInverseComponent(val.X)}, {FormatInverseComponent(val.Y)}, {FormatInverseComponent(val.Z)}]";
        }
    }
}

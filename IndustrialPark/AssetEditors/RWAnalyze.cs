using RenderWareFile;
using System.Windows.Forms;
using IndustrialPark.Other;

namespace IndustrialPark.ArchiveEditors
{
    public partial class RWAnalyze : OwnerFocusForm
    {
        private RWSection[] data;

        internal RWSection[] Data => data;

        public RWAnalyze(RWSection[] data)
        {
            InitializeComponent();
            SetData(data);
        }

        public void SetData(RWSection[] data)
        {
            if (IsDisposed || Disposing)
                return;

            this.data = data;
            if (propertyGridData != null && !propertyGridData.IsDisposed && !propertyGridData.Disposing)
            {
                propertyGridData.SelectedObject = this.data;
                propertyGridData.Refresh();
            }
        }
    }
}
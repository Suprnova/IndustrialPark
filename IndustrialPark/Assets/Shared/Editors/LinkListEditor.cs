using System;
using System.ComponentModel;
using System.Drawing.Design;
using System.Windows.Forms.Design;

namespace IndustrialPark.Assets
{
    public class LinkListEditor : UITypeEditor
    {
        public override UITypeEditorEditStyle GetEditStyle(ITypeDescriptorContext context)
        {
            return UITypeEditorEditStyle.Modal;
        }

        public override object EditValue(ITypeDescriptorContext context, IServiceProvider provider, object value)
        {
            if (value is not Link[] links)
                return value;

            var linkEditorService = provider?.GetService(typeof(ILinkEditorService)) as ILinkEditorService;
            if (linkEditorService == null)
            {
                var winFormsService = provider?.GetService(typeof(IWindowsFormsEditorService)) as IWindowsFormsEditorService;
                if (winFormsService == null)
                    return value;

                linkEditorService = AssetServices.LinkEditorService;
            }

            if (linkEditorService == null)
                return value;

            LinkEditContext editContext = ResolveLinkContext(context, provider);
            var newLinks = linkEditorService.EditLinks(editContext.Game, links, editContext.LinkType, editContext.OwnerAssetID);
            if (newLinks != null)
            {
                foreach (var link in newLinks)
                    if (link != null)
                        link.LinkType = editContext.LinkType;
                return newLinks;
            }

            return value;
        }

        internal static LinkEditContext ResolveLinkContext(ITypeDescriptorContext context, IServiceProvider provider)
        {
            object instance = context?.Instance;
            if (instance is DynamicTypeDescriptor dtd)
                instance = dtd.Component;
            else if (instance is object[] array && array.Length > 0)
                instance = array[0] is DynamicTypeDescriptor firstDtd ? firstDtd.Component : array[0];

            string propertyName = context?.PropertyDescriptor?.Name;

            if (instance is ILinkContextProvider contextProvider)
                return contextProvider.GetLinkEditContext(propertyName);

            if (provider?.GetService(typeof(ILinkContextProvider)) is ILinkContextProvider serviceProviderContext)
                return serviceProviderContext.GetLinkEditContext(propertyName);

            if (instance is AssetSCRP scrp && propertyName == nameof(AssetSCRP.TimedLinks))
                return new LinkEditContext(scrp.game, scrp.game >= GameVersion.ROTU ? LinkType.TimedRotu : LinkType.Timed, scrp.assetID);

            if (instance is AssetPGRS pgrs && propertyName == nameof(AssetPGRS.ProgressLinks))
                return new LinkEditContext(pgrs.game, LinkType.Progress, pgrs.assetID);

            if (instance is BaseAsset baseAsset)
                return new LinkEditContext(baseAsset.game, LinkType.Normal, baseAsset.assetID);

            return new LinkEditContext(GameVersion.BFBB, LinkType.Normal, 0);
        }
    }
}

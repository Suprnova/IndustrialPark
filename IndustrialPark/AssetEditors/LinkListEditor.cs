using EvilHop.Assets;
using IndustrialPark.Archives;
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.ComponentModel;
using System.Drawing.Design;
using System.Windows.Forms.Design;
using EvilBaseAsset = EvilHop.Assets.BaseAsset;
using EvilLink = EvilHop.Assets.Link;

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
            var linkEditorService = ResolveLinkEditorService(provider);
            if (linkEditorService == null)
                return value;

            if (value is Link[] links)
            {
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

            if (value is IList<EvilLink> evilLinks)
            {
                LinkEditContext editContext = ResolveLinkContext(context, provider);
                bool isBigEndian = ResolveBigEndian(context);
                Link[] legacyLinks = ToIndustrialParkLinks(evilLinks, editContext.Game, editContext.LinkType, isBigEndian);

                var newLinks = linkEditorService.EditLinks(editContext.Game, legacyLinks, editContext.LinkType, editContext.OwnerAssetID);
                if (newLinks == null)
                    return value;

                List<EvilLink> converted = ToEvilHopLinks(newLinks, evilLinks, isBigEndian);
                if (!evilLinks.IsReadOnly)
                {
                    evilLinks.Clear();
                    foreach (var convertedLink in converted)
                        evilLinks.Add(convertedLink);
                    return evilLinks;
                }

                if (value is EvilLink[])
                    return converted.ToArray();

                return converted;
            }

            return value;
        }

        private static ILinkEditorService ResolveLinkEditorService(IServiceProvider provider)
        {
            var linkEditorService = provider?.GetService(typeof(ILinkEditorService)) as ILinkEditorService;
            if (linkEditorService != null)
                return linkEditorService;

            var winFormsService = provider?.GetService(typeof(IWindowsFormsEditorService)) as IWindowsFormsEditorService;
            if (winFormsService == null)
                return null;

            return AssetServices.LinkEditorService;
        }

        private static object UnwrapInstance(ITypeDescriptorContext context)
        {
            object instance = context?.Instance;
            if (instance is DynamicTypeDescriptor dtd)
                instance = dtd.Component;
            else if (instance is object[] array && array.Length > 0)
                instance = array[0] is DynamicTypeDescriptor firstDtd ? firstDtd.Component : array[0];
            return instance;
        }

        private static bool ResolveBigEndian(ITypeDescriptorContext context)
        {
            if (UnwrapInstance(context) is AssetHost host)
                return host.Platform.Endianness() == Endianness.Big;
            return false;
        }

        internal static Link[] ToIndustrialParkLinks(IList<EvilLink> evilLinks, GameVersion game, LinkType linkType, bool isBigEndian = false)
        {
            if (evilLinks == null || evilLinks.Count == 0)
                return Array.Empty<Link>();

            var result = new Link[evilLinks.Count];
            for (int i = 0; i < evilLinks.Count; i++)
            {
                EvilLink source = evilLinks[i];
                var link = new Link(game) { LinkType = linkType };
                if (source != null)
                {
                    link.EventReceiveID = unchecked((ushort)source.SourceEvent);
                    link.EventSendID = unchecked((ushort)source.DestinationEvent);
                    link.TargetAsset = source.DestinationAssetId.Value;
                    link.Parameter1 = ParameterToUInt32(source.Params, 0, isBigEndian);
                    link.Parameter2 = ParameterToUInt32(source.Params, 1, isBigEndian);
                    link.Parameter3 = ParameterToUInt32(source.Params, 2, isBigEndian);
                    link.Parameter4 = ParameterToUInt32(source.Params, 3, isBigEndian);
                    link.ArgumentAsset = source.ParamWidgetAssetId.Value;
                    link.SourceCheckAsset = source.CheckAssetId.Value;
                }
                result[i] = link;
            }

            return result;
        }

        internal static List<EvilLink> ToEvilHopLinks(Link[] links, IList<EvilLink> originalLinks = null, bool isBigEndian = false)
        {
            var result = new List<EvilLink>(links?.Length ?? 0);
            if (links == null)
                return result;

            for (int i = 0; i < links.Length; i++)
            {
                Link source = links[i];
                if (source == null)
                    continue;

                EvilLink template = originalLinks != null && i < originalLinks.Count ? originalLinks[i] : null;
                var converted = new EvilLink
                {
                    SourceEvent = unchecked((short)source.EventReceiveID),
                    DestinationEvent = unchecked((short)source.EventSendID),
                    DestinationAssetId = new AssetId((uint)source.TargetAsset),
                    ParamWidgetAssetId = new AssetId((uint)source.ArgumentAsset),
                    CheckAssetId = new AssetId((uint)source.SourceCheckAsset),
                    Params = ImmutableArray.Create(
                        UInt32ToParameter((uint)source.Parameter1, GetTemplateParam(template, 0), isBigEndian),
                        UInt32ToParameter((uint)source.Parameter2, GetTemplateParam(template, 1), isBigEndian),
                        UInt32ToParameter((uint)source.Parameter3, GetTemplateParam(template, 2), isBigEndian),
                        UInt32ToParameter((uint)source.Parameter4, GetTemplateParam(template, 3), isBigEndian))
                };
                result.Add(converted);
            }

            return result;
        }

        private static Parameter GetTemplateParam(EvilLink template, int index)
        {
            if (template == null || template.Params.IsDefault || index >= template.Params.Length)
                return null;
            return template.Params[index];
        }

        private static uint ParameterToUInt32(ImmutableArray<Parameter> parameters, int index, bool isBigEndian)
        {
            if (parameters.IsDefault || index < 0 || index >= parameters.Length)
                return 0u;

            return parameters[index] switch
            {
                FloatParameter fp => BitConverter.SingleToUInt32Bits(fp.Value),
                IntParameter ip => unchecked((uint)ip.Value),
                AssetIdParameter ap => ap.Value.Value,
                RawParameter rp when !rp.Bytes.IsDefault && rp.Bytes.Length == 4 =>
                    isBigEndian
                        ? BinaryPrimitives.ReadUInt32BigEndian(rp.Bytes.AsSpan())
                        : BinaryPrimitives.ReadUInt32LittleEndian(rp.Bytes.AsSpan()),
                _ => 0u
            };
        }

        private static Parameter UInt32ToParameter(uint value, Parameter template, bool isBigEndian)
        {
            if (template is FloatParameter)
                return new FloatParameter(BitConverter.UInt32BitsToSingle(value));
            if (template is AssetIdParameter)
                return new AssetIdParameter(new AssetId(value));
            if (template is RawParameter)
            {
                byte[] bytes = new byte[4];
                if (isBigEndian)
                    BinaryPrimitives.WriteUInt32BigEndian(bytes, value);
                else
                    BinaryPrimitives.WriteUInt32LittleEndian(bytes, value);
                return new RawParameter(bytes);
            }

            return new IntParameter(unchecked((int)value));
        }

        internal static LinkEditContext ResolveLinkContext(ITypeDescriptorContext context, IServiceProvider provider)
        {
            object instance = UnwrapInstance(context);
            string propertyName = context?.PropertyDescriptor?.Name;

            if (instance is ILinkContextProvider contextProvider)
                return contextProvider.GetLinkEditContext(propertyName);

            if (provider?.GetService(typeof(ILinkContextProvider)) is ILinkContextProvider serviceProviderContext)
                return serviceProviderContext.GetLinkEditContext(propertyName);

            if (instance is AssetHost host)
            {
                if (host.LegacyAsset is AssetSCRP scrpHost && propertyName == nameof(AssetSCRP.TimedLinks))
                    return new LinkEditContext(host.Game, host.Game >= GameVersion.ROTU ? LinkType.TimedRotu : LinkType.Timed, host.AssetID);

                if (host.LegacyAsset is AssetPGRS pgrsHost && propertyName == nameof(AssetPGRS.ProgressLinks))
                    return new LinkEditContext(host.Game, LinkType.Progress, host.AssetID);

                return new LinkEditContext(host.Game, LinkType.Normal, host.AssetID);
            }

            if (instance is EvilBaseAsset evilBase)
                return new LinkEditContext(GameVersion.BFBB, LinkType.Normal, evilBase.Id.Value);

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

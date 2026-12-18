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

            Type propertyType = MultiTargetEditorHelper.ResolvePropertyType(context, value);

            if (value is Link[] || (value == null && propertyType == typeof(Link[])))
            {
                Link[] seedLinks = value as Link[];
                if (seedLinks == null &&
                    MultiTargetEditorHelper.TryGetFirstTargetPropertyValue(context, out object firstTargetValue))
                {
                    seedLinks = firstTargetValue as Link[];
                }
                seedLinks ??= Array.Empty<Link>();

                LinkEditContext editContext = ResolveLinkContext(context, provider);
                var newLinks = linkEditorService.EditLinks(editContext.Game, seedLinks, editContext.LinkType, editContext.OwnerAssetID);
                if (newLinks == null)
                    return value;

                foreach (var link in newLinks)
                    if (link != null)
                        link.LinkType = editContext.LinkType;

                if (TryApplyLegacyLinksToMultiTargets(context, newLinks))
                {
                    NotifyInPlaceChange(provider);
                    return value;
                }

                return newLinks;
            }

            if (value is IList<EvilLink> || (value == null && propertyType != null && typeof(IList<EvilLink>).IsAssignableFrom(propertyType)))
            {
                LinkEditContext editContext = ResolveLinkContext(context, provider);
                bool isBigEndian = editContext.IsBigEndian;
                return EditEvilHopList<EvilLink>(
                    context,
                    provider,
                    value,
                    propertyType,
                    linkEditorService,
                    editContext,
                    editContext.LinkType,
                    list => ToIndustrialParkLinks(list, editContext.Game, editContext.LinkType, isBigEndian),
                    links => ToEvilHopLinks(links, isBigEndian));
            }

            if (value is IList<ScriptAsset.ScriptEvent> || (value == null && propertyType != null && typeof(IList<ScriptAsset.ScriptEvent>).IsAssignableFrom(propertyType)))
            {
                LinkEditContext editContext = ResolveLinkContext(context, provider);
                bool isBigEndian = editContext.IsBigEndian;
                LinkType linkType = editContext.LinkType == LinkType.Normal
                    ? (editContext.Game >= GameVersion.ROTU ? LinkType.TimedRotu : LinkType.Timed)
                    : editContext.LinkType;
                return EditEvilHopList<ScriptAsset.ScriptEvent>(
                    context,
                    provider,
                    value,
                    propertyType,
                    linkEditorService,
                    editContext,
                    linkType,
                    list => ToIndustrialParkScriptLinks(list, editContext.Game, linkType, isBigEndian),
                    links => ToEvilHopScriptEvents(links, isBigEndian));
            }

            if (value is IList<ProgressScriptAsset.ProgressEvent> || (value == null && propertyType != null && typeof(IList<ProgressScriptAsset.ProgressEvent>).IsAssignableFrom(propertyType)))
            {
                LinkEditContext editContext = ResolveLinkContext(context, provider);
                bool isBigEndian = editContext.IsBigEndian;
                return EditEvilHopList<ProgressScriptAsset.ProgressEvent>(
                    context,
                    provider,
                    value,
                    propertyType,
                    linkEditorService,
                    editContext,
                    LinkType.Progress,
                    list => ToIndustrialParkProgressLinks(list, editContext.Game, isBigEndian),
                    links => ToEvilHopProgressEvents(links, isBigEndian));
            }

            return value;
        }

        private static object EditEvilHopList<T>(
            ITypeDescriptorContext context,
            IServiceProvider provider,
            object value,
            Type propertyType,
            ILinkEditorService linkEditorService,
            LinkEditContext editContext,
            LinkType linkType,
            Func<IList<T>, Link[]> toLegacyLinks,
            Func<Link[], List<T>> toEvilHopItems)
        {
            List<IList<T>> targetLists = CollectMutableTargetLists<T>(context, value);
            IList<T> seedList = value as IList<T> ?? (targetLists.Count > 0 ? targetLists[0] : null);
            Link[] legacyLinks = toLegacyLinks(seedList);

            Link[] newLinks = linkEditorService.EditLinks(editContext.Game, legacyLinks, linkType, editContext.OwnerAssetID);
            if (newLinks == null)
                return value;

            if (targetLists.Count > 0)
            {
                for (int i = 0; i < targetLists.Count; i++)
                {
                    IList<T> targetList = targetLists[i];
                    List<T> converted = toEvilHopItems(newLinks);
                    targetList.Clear();
                    foreach (T convertedItem in converted)
                        targetList.Add(convertedItem);
                }

                NotifyInPlaceChange(provider);

                if (targetLists.Count > 1 && context?.PropertyDescriptor is { IsReadOnly: false })
                    return value;

                return value ?? targetLists[0];
            }

            return ConvertToTargetCollection(toEvilHopItems(newLinks), value, propertyType);
        }

        private static List<IList<T>> CollectMutableTargetLists<T>(ITypeDescriptorContext context, object value)
        {
            var result = new List<IList<T>>();
            var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);

            IReadOnlyList<object> rawTargets = MultiTargetEditorHelper.GetRawTargets(context);
            for (int i = 0; i < rawTargets.Count; i++)
            {
                if (MultiTargetEditorHelper.TryGetTargetPropertyValue(context, rawTargets[i], out object targetValue) &&
                    targetValue is IList<T> targetList &&
                    !targetList.IsReadOnly &&
                    seen.Add(targetList))
                {
                    result.Add(targetList);
                }
            }

            if (result.Count == 0 && value is IList<T> valueList && !valueList.IsReadOnly && seen.Add(valueList))
                result.Add(valueList);

            return result;
        }

        private static bool TryApplyLegacyLinksToMultiTargets(ITypeDescriptorContext context, Link[] newLinks)
        {
            IReadOnlyList<object> rawTargets = MultiTargetEditorHelper.GetRawTargets(context);
            if (rawTargets.Count <= 1)
                return false;

            var writableTargets = new List<(PropertyDescriptor Descriptor, object Owner)>(rawTargets.Count);
            for (int i = 0; i < rawTargets.Count; i++)
            {
                if (MultiTargetEditorHelper.TryResolvePropertyDescriptorForTarget(
                        context?.PropertyDescriptor,
                        rawTargets[i],
                        out PropertyDescriptor targetProp,
                        out object owner) &&
                    !targetProp.IsReadOnly)
                {
                    writableTargets.Add((targetProp, owner));
                }
            }

            if (writableTargets.Count <= 1)
                return false;

            for (int i = 0; i < writableTargets.Count; i++)
            {
                Link[] targetLinks = CloneLegacyLinks(newLinks);
                writableTargets[i].Descriptor.SetValue(writableTargets[i].Owner, targetLinks);
            }

            return true;
        }

        private static Link[] CloneLegacyLinks(Link[] links)
        {
            if (links == null || links.Length == 0)
                return Array.Empty<Link>();

            var cloned = new Link[links.Length];
            for (int i = 0; i < links.Length; i++)
            {
                Link source = links[i];
                if (source == null)
                    continue;

                cloned[i] = new Link(source.game)
                {
                    LinkType = source.LinkType,
                    TargetAsset = source.TargetAsset,
                    EventReceiveID = source.EventReceiveID,
                    EventSendID = source.EventSendID,
                    Parameter1 = source.Parameter1,
                    Parameter2 = source.Parameter2,
                    Parameter3 = source.Parameter3,
                    Parameter4 = source.Parameter4,
                    ParameterKind1 = source.ParameterKind1,
                    ParameterKind2 = source.ParameterKind2,
                    ParameterKind3 = source.ParameterKind3,
                    ParameterKind4 = source.ParameterKind4,
                    ArgumentAsset = source.ArgumentAsset,
                    SourceCheckAsset = source.SourceCheckAsset,
                    Time = source.Time,
                    Flags = source.Flags,
                    Enabled = source.Enabled
                };
            }

            return cloned;
        }

        private static object ConvertToTargetCollection<T>(List<T> converted, object originalValue, Type propertyType)
        {
            if (originalValue is T[] || propertyType == typeof(T[]))
                return converted.ToArray();

            if (propertyType != null &&
                !propertyType.IsInstanceOfType(converted) &&
                !propertyType.IsAbstract &&
                !propertyType.IsInterface &&
                typeof(IList<T>).IsAssignableFrom(propertyType) &&
                propertyType.GetConstructor(Type.EmptyTypes) != null &&
                Activator.CreateInstance(propertyType) is IList<T> created &&
                !created.IsReadOnly)
            {
                foreach (T item in converted)
                    created.Add(item);
                return created;
            }

            return converted;
        }

        private static void NotifyInPlaceChange(IServiceProvider provider)
        {
            if (provider?.GetService(typeof(IAssetPropertyChangeNotifier)) is IAssetPropertyChangeNotifier notifier)
                notifier.NotifyPropertyChanged();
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

        private static object UnwrapInstance(ITypeDescriptorContext context) =>
            MultiTargetEditorHelper.UnwrapTarget(context?.Instance);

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
                    link.ParameterKind1 = GetParameterKind(source.Params, 0);
                    link.ParameterKind2 = GetParameterKind(source.Params, 1);
                    link.ParameterKind3 = GetParameterKind(source.Params, 2);
                    link.ParameterKind4 = GetParameterKind(source.Params, 3);
                    link.ArgumentAsset = source.ParamWidgetAssetId.Value;
                    link.SourceCheckAsset = source.CheckAssetId.Value;
                }
                result[i] = link;
            }

            return result;
        }

        internal static List<EvilLink> ToEvilHopLinks(Link[] links, bool isBigEndian = false)
        {
            var result = new List<EvilLink>(links?.Length ?? 0);
            if (links == null)
                return result;

            for (int i = 0; i < links.Length; i++)
            {
                Link source = links[i];
                if (source == null)
                    continue;

                var converted = new EvilLink
                {
                    SourceEvent = unchecked((short)source.EventReceiveID),
                    DestinationEvent = unchecked((short)source.EventSendID),
                    DestinationAssetId = new AssetId((uint)source.TargetAsset),
                    ParamWidgetAssetId = new AssetId((uint)source.ArgumentAsset),
                    CheckAssetId = new AssetId((uint)source.SourceCheckAsset),
                    Params = ImmutableArray.Create(
                        UInt32ToParameter((uint)source.Parameter1, source.ParameterKind1, isBigEndian),
                        UInt32ToParameter((uint)source.Parameter2, source.ParameterKind2, isBigEndian),
                        UInt32ToParameter((uint)source.Parameter3, source.ParameterKind3, isBigEndian),
                        UInt32ToParameter((uint)source.Parameter4, source.ParameterKind4, isBigEndian))
                };
                result.Add(converted);
            }

            return result;
        }

        private static LinkParameterKind GetParameterKind(ImmutableArray<Parameter> parameters, int index)
        {
            if (parameters.IsDefault || index < 0 || index >= parameters.Length)
                return LinkParameterKind.Unknown;

            return parameters[index] switch
            {
                FloatParameter => LinkParameterKind.Float,
                IntParameter => LinkParameterKind.Int,
                AssetIdParameter => LinkParameterKind.AssetId,
                RawParameter => LinkParameterKind.Raw,
                _ => LinkParameterKind.Unknown
            };
        }

        internal static Link[] ToIndustrialParkScriptLinks(IList<ScriptAsset.ScriptEvent> scriptEvents, GameVersion game, LinkType linkType, bool isBigEndian = false)
        {
            if (scriptEvents == null || scriptEvents.Count == 0)
                return Array.Empty<Link>();

            var result = new Link[scriptEvents.Count];
            for (int i = 0; i < scriptEvents.Count; i++)
            {
                ScriptAsset.ScriptEvent source = scriptEvents[i];
                var link = new Link(game) { LinkType = linkType };
                if (source != null)
                {
                    link.Time = source.Time;
                    link.TargetAsset = source.WidgetId.Value;
                    link.EventSendID = unchecked((ushort)source.ParamEvent);
                    link.Parameter1 = ParameterToUInt32(source.Param, 0, isBigEndian);
                    link.Parameter2 = ParameterToUInt32(source.Param, 1, isBigEndian);
                    link.Parameter3 = ParameterToUInt32(source.Param, 2, isBigEndian);
                    link.Parameter4 = ParameterToUInt32(source.Param, 3, isBigEndian);
                    link.ParameterKind1 = GetParameterKind(source.Param, 0);
                    link.ParameterKind2 = GetParameterKind(source.Param, 1);
                    link.ParameterKind3 = GetParameterKind(source.Param, 2);
                    link.ParameterKind4 = GetParameterKind(source.Param, 3);
                    link.ArgumentAsset = source.ParamWidgetId.Value;
                    link.Enabled = source.Enabled;
                }
                result[i] = link;
            }

            return result;
        }

        internal static List<ScriptAsset.ScriptEvent> ToEvilHopScriptEvents(Link[] links, bool isBigEndian = false)
        {
            var result = new List<ScriptAsset.ScriptEvent>(links?.Length ?? 0);
            if (links == null)
                return result;

            for (int i = 0; i < links.Length; i++)
            {
                Link source = links[i];
                if (source == null)
                    continue;

                result.Add(new ScriptAsset.ScriptEvent
                {
                    Time = source.Time,
                    WidgetId = new AssetId((uint)source.TargetAsset),
                    ParamEvent = source.EventSendID,
                    Param = ImmutableArray.Create(
                        UInt32ToParameter((uint)source.Parameter1, source.ParameterKind1, isBigEndian),
                        UInt32ToParameter((uint)source.Parameter2, source.ParameterKind2, isBigEndian),
                        UInt32ToParameter((uint)source.Parameter3, source.ParameterKind3, isBigEndian),
                        UInt32ToParameter((uint)source.Parameter4, source.ParameterKind4, isBigEndian)),
                    ParamWidgetId = new AssetId((uint)source.ArgumentAsset),
                    Enabled = source.Enabled
                });
            }

            return result;
        }

        internal static Link[] ToIndustrialParkProgressLinks(IList<ProgressScriptAsset.ProgressEvent> progressEvents, GameVersion game, bool isBigEndian = false)
        {
            if (progressEvents == null || progressEvents.Count == 0)
                return Array.Empty<Link>();

            var result = new Link[progressEvents.Count];
            for (int i = 0; i < progressEvents.Count; i++)
            {
                ProgressScriptAsset.ProgressEvent source = progressEvents[i];
                var link = new Link(game) { LinkType = LinkType.Progress };
                if (source != null)
                {
                    link.Time = source.Percent;
                    link.Flags = (int)source.Flags;
                    link.TargetAsset = source.WidgetId.Value;
                    link.EventSendID = unchecked((ushort)source.ParamEvent);
                    link.Parameter1 = ParameterToUInt32(source.Param, 0, isBigEndian);
                    link.Parameter2 = ParameterToUInt32(source.Param, 1, isBigEndian);
                    link.Parameter3 = ParameterToUInt32(source.Param, 2, isBigEndian);
                    link.Parameter4 = ParameterToUInt32(source.Param, 3, isBigEndian);
                    link.ParameterKind1 = GetParameterKind(source.Param, 0);
                    link.ParameterKind2 = GetParameterKind(source.Param, 1);
                    link.ParameterKind3 = GetParameterKind(source.Param, 2);
                    link.ParameterKind4 = GetParameterKind(source.Param, 3);
                    link.ArgumentAsset = source.ParamWidgetId.Value;
                }
                result[i] = link;
            }

            return result;
        }

        internal static List<ProgressScriptAsset.ProgressEvent> ToEvilHopProgressEvents(Link[] links, bool isBigEndian = false)
        {
            var result = new List<ProgressScriptAsset.ProgressEvent>(links?.Length ?? 0);
            if (links == null)
                return result;

            for (int i = 0; i < links.Length; i++)
            {
                Link source = links[i];
                if (source == null)
                    continue;

                result.Add(new ProgressScriptAsset.ProgressEvent
                {
                    Percent = source.Time,
                    Flags = (ProgressScriptAsset.Behavior)source.Flags,
                    WidgetId = new AssetId((uint)source.TargetAsset),
                    ParamEvent = source.EventSendID,
                    Param = ImmutableArray.Create(
                        UInt32ToParameter((uint)source.Parameter1, source.ParameterKind1, isBigEndian),
                        UInt32ToParameter((uint)source.Parameter2, source.ParameterKind2, isBigEndian),
                        UInt32ToParameter((uint)source.Parameter3, source.ParameterKind3, isBigEndian),
                        UInt32ToParameter((uint)source.Parameter4, source.ParameterKind4, isBigEndian)),
                    ParamWidgetId = new AssetId((uint)source.ArgumentAsset)
                });
            }

            return result;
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

        private static Parameter UInt32ToParameter(uint value, LinkParameterKind kind, bool isBigEndian)
        {
            switch (kind)
            {
                case LinkParameterKind.Float:
                    return new FloatParameter(BitConverter.UInt32BitsToSingle(value));
                case LinkParameterKind.AssetId:
                    return new AssetIdParameter(new AssetId(value));
                case LinkParameterKind.Raw:
                {
                    byte[] bytes = new byte[4];
                    if (isBigEndian)
                        BinaryPrimitives.WriteUInt32BigEndian(bytes, value);
                    else
                        BinaryPrimitives.WriteUInt32LittleEndian(bytes, value);
                    return new RawParameter(bytes);
                }
                case LinkParameterKind.Int:
                case LinkParameterKind.Unknown:
                default:
                    return new IntParameter(unchecked((int)value));
            }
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
                bool isBigEndian = host.Platform.Endianness() == Endianness.Big;
                if ((host.LegacyAsset is AssetSCRP && propertyName == nameof(AssetSCRP.TimedLinks)) ||
                    (host.EvilHopAsset is ScriptAsset && propertyName == nameof(ScriptAsset.Events)))
                    return new LinkEditContext(host.Game, host.Game >= GameVersion.ROTU ? LinkType.TimedRotu : LinkType.Timed, host.AssetID, isBigEndian);

                if ((host.LegacyAsset is AssetPGRS && propertyName == nameof(AssetPGRS.ProgressLinks)) ||
                    (host.EvilHopAsset is ProgressScriptAsset && propertyName == nameof(ProgressScriptAsset.Events)))
                    return new LinkEditContext(host.Game, LinkType.Progress, host.AssetID, isBigEndian);

                return new LinkEditContext(host.Game, LinkType.Normal, host.AssetID, isBigEndian);
            }

            if (instance is ScriptAsset evilScript && propertyName == nameof(ScriptAsset.Events))
                return new LinkEditContext(GameVersion.BFBB, LinkType.Timed, evilScript.Id.Value);

            if (instance is ProgressScriptAsset evilProgress && propertyName == nameof(ProgressScriptAsset.Events))
                return new LinkEditContext(GameVersion.BFBB, LinkType.Progress, evilProgress.Id.Value);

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

using Newtonsoft.Json;
using System.Collections.Generic;
using System.Linq;

namespace IndustrialPark.Assets
{
    public abstract class GenericAssetDataContainer
    {
        [JsonProperty]
        protected GameVersion _game;

        public GameVersion game => _game;

        public void SetGame(GameVersion game)
        {
            _game = game;

            foreach (var prop in GetType().GetProperties())
            {
                var type = prop.PropertyType;

                if (typeof(GenericAssetDataContainer).IsAssignableFrom(type))
                {
                    if (prop.GetValue(this) is GenericAssetDataContainer gadc)
                        gadc.SetGame(game);
                }
                else if (typeof(IEnumerable<GenericAssetDataContainer>).IsAssignableFrom(type))
                {
                    if (prop.GetValue(this) is IEnumerable<GenericAssetDataContainer> gadcs)
                        foreach (var gadc in gadcs)
                            gadc?.SetGame(game);
                }
            }
        }

        public abstract void Serialize(EndianWriter writer);

        public byte[] Serialize(Endianness endianness)
        {
            using var writer = EndianIO.CreateWriter(endianness);
            Serialize(writer);
            return writer.ToArray();
        }

        public virtual bool HasReference(uint assetID)
        {
            var properties = GetType().GetProperties();

            foreach (var prop in properties)
            {
                if (!prop.CanRead || prop.GetIndexParameters().Length != 0)
                    continue;

                var propType = prop.PropertyType;

                if (propType == typeof(AssetID))
                {
                    var propValue = prop.GetValue(this);
                    if (propValue != null && ((AssetID)propValue).Equals(assetID))
                        return true;
                    continue;
                }

                bool isContainer = typeof(GenericAssetDataContainer).IsAssignableFrom(propType);
                bool isAssetIdEnumerable = typeof(IEnumerable<AssetID>).IsAssignableFrom(propType);
                bool isContainerEnumerable = typeof(IEnumerable<GenericAssetDataContainer>).IsAssignableFrom(propType);

                if (!isContainer && !isAssetIdEnumerable && !isContainerEnumerable)
                    continue;

                var value = prop.GetValue(this);
                if (value == null)
                    continue;

                if (isContainer && ((GenericAssetDataContainer)value).HasReference(assetID))
                    return true;

                if (isAssetIdEnumerable)
                {
                    foreach (var id in (IEnumerable<AssetID>)value)
                        if (id.Equals(assetID))
                            return true;
                }

                if (isContainerEnumerable)
                {
                    foreach (var container in (IEnumerable<GenericAssetDataContainer>)value)
                        if (container != null && container.HasReference(assetID))
                            return true;
                }
            }

            return false;
        }

        public virtual List<uint> GetHierarchy()
        {
            var hierarchy = new List<uint>();
            var properties = GetType().GetProperties();

            foreach (var prop in properties)
            {
                if (!prop.CanRead || prop.GetIndexParameters().Length != 0)
                    continue;

                var propType = prop.PropertyType;

                if (propType == typeof(AssetID))
                {
                    var propValue = prop.GetValue(this);
                    if (propValue != null)
                    {
                        uint id = (AssetID)propValue;
                        if (!hierarchy.Contains(id))
                            hierarchy.Add(id);
                    }
                    continue;
                }

                bool isContainer = typeof(GenericAssetDataContainer).IsAssignableFrom(propType);
                bool isAssetIdEnumerable = typeof(IEnumerable<AssetID>).IsAssignableFrom(propType);
                bool isContainerEnumerable = typeof(IEnumerable<GenericAssetDataContainer>).IsAssignableFrom(propType);

                if (!isContainer && !isAssetIdEnumerable && !isContainerEnumerable)
                    continue;

                var value = prop.GetValue(this);
                if (value == null)
                    continue;

                if (isContainer)
                    hierarchy.AddRange(((GenericAssetDataContainer)value).GetHierarchy());

                if (isAssetIdEnumerable)
                {
                    foreach (var id in (IEnumerable<AssetID>)value)
                        if (!hierarchy.Contains(id))
                            hierarchy.Add(id);
                }

                if (isContainerEnumerable)
                {
                    foreach (var container in (IEnumerable<GenericAssetDataContainer>)value)
                        if (container != null)
                            hierarchy.AddRange(container.GetHierarchy());
                }
            }

            return hierarchy;
        }

        public virtual bool ReplaceReferences(uint oldAssetId, uint newAssetId)
        {
            if (oldAssetId == 0)
                return false;

            var result = false;

            var typeProperties = GetType().GetProperties();

            foreach (var prop in typeProperties.Where(prop => prop.PropertyType.Equals(typeof(AssetID)) && ((AssetID)prop.GetValue(this)).Equals(oldAssetId)))
            {
                result = true;
                prop.SetValue(this, new AssetID(newAssetId));
            }
            
            foreach (var gadc in typeProperties.Where(prop => typeof(GenericAssetDataContainer).IsAssignableFrom(prop.PropertyType)).Select(prop => (GenericAssetDataContainer)prop.GetValue(this)))
                result |= gadc?.ReplaceReferences(oldAssetId, newAssetId) ?? false;
            
            foreach (var array in typeProperties.Where(prop => prop.PropertyType.Equals(typeof(AssetID[]))).Select(prop => (AssetID[])prop.GetValue(this)))
                for (int i = 0; i < array.Length; i++)
                    if (array[i] == oldAssetId)
                    {
                        result = true;
                        array[i] = newAssetId;
                    }

            foreach (var gadcs in typeProperties.Where(prop => prop.PropertyType.GetInterfaces().Any(i => i.IsGenericType && i.GetGenericTypeDefinition().Equals(typeof(IEnumerable<>)) && typeof(GenericAssetDataContainer).IsAssignableFrom(i.GenericTypeArguments[0]))).Select(prop => (IEnumerable<GenericAssetDataContainer>)prop.GetValue(this)))
                foreach (var gadc in gadcs)
                    result |= gadc?.ReplaceReferences(oldAssetId, newAssetId) ?? false;

            return result;
        }

        public virtual void Verify(ref List<string> result)
        {
            Verify(AssetServices.VerificationService, result);
        }

        public virtual void Verify(IAssetVerificationService verificationService, List<string> result)
        {
            (verificationService ?? AssetServices.VerificationService).VerifyAsset(this, result);
        }

        protected static void Verify(uint assetID, string propName, bool validReferenceRequired, ref List<string> result)
        {
            AssetServices.VerificationService.VerifyAssetReference(assetID, propName, validReferenceRequired, result);
        }

        protected static void Verify(IAssetVerificationService verificationService, uint assetID, string propName, bool validReferenceRequired, List<string> result)
        {
            (verificationService ?? AssetServices.VerificationService).VerifyAssetReference(assetID, propName, validReferenceRequired, result);
        }

        public virtual void SetDynamicProperties(DynamicTypeDescriptor dt)
        {
        }

        protected static FlagBitmask ByteFlagsDescriptor(params string[] flagNames) => FlagsDescriptor(8, flagNames);

        protected static FlagBitmask ShortFlagsDescriptor(params string[] flagNames) => FlagsDescriptor(16, flagNames);

        protected static FlagBitmask IntFlagsDescriptor(params string[] flagNames) => FlagsDescriptor(32, flagNames);

        private static FlagBitmask FlagsDescriptor(int bitSize, params string[] flagNames) => new FlagBitmask(bitSize, flagNames);
    }
}

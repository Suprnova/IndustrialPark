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

        public abstract void Serialize(EndianBinaryWriter writer);

        public byte[] Serialize(Endianness endianness)
        {
            using var writer = new EndianBinaryWriter(endianness);
            Serialize(writer);
            return writer.ToArray();
        }

        public virtual bool HasReference(uint assetID)
        {
            var properties = GetType().GetProperties();

            foreach (var prop in properties)
            {
                var propValue = prop.GetValue(this);

                if (propValue == null)
                    continue;

                if (prop.PropertyType.Equals(typeof(AssetID)) && ((AssetID)propValue).Equals(assetID))
                    return true;

                if (typeof(GenericAssetDataContainer).IsAssignableFrom(prop.PropertyType))
                {
                    if (((GenericAssetDataContainer)propValue).HasReference(assetID))
                        return true;
                }

                var interfaces = prop.PropertyType.GetInterfaces();
                foreach (var i in interfaces)
                {
                    if (i.IsGenericType && i.GetGenericTypeDefinition().Equals(typeof(IEnumerable<>)))
                    {
                        if (i.GenericTypeArguments[0].Equals(typeof(AssetID)))
                        {
                            var enumerable = (IEnumerable<AssetID>)propValue;
                            if (enumerable != null && enumerable.Any(a => a.Equals(assetID)))
                                return true;
                        }
                        else if (typeof(GenericAssetDataContainer).IsAssignableFrom(i.GenericTypeArguments[0]))
                        {
                            var enumerable = (IEnumerable<GenericAssetDataContainer>)propValue;
                            if (enumerable != null && enumerable.Any(a => a != null && a.HasReference(assetID)))
                                return true;
                        }
                    }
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
                var propValue = prop.GetValue(this);

                if (propValue == null)
                    continue;

                if (prop.PropertyType.Equals(typeof(AssetID)) && !hierarchy.Contains((AssetID)propValue))
                    hierarchy.Add((AssetID)propValue);

                if (typeof(GenericAssetDataContainer).IsAssignableFrom(prop.PropertyType))
                    hierarchy.AddRange(((GenericAssetDataContainer)propValue).GetHierarchy());

                var interfaces = prop.PropertyType.GetInterfaces();
                foreach (var i in interfaces)
                {
                    if (i.IsGenericType && i.GetGenericTypeDefinition().Equals(typeof(IEnumerable<>)))
                    {
                        if (i.GenericTypeArguments[0].Equals(typeof(AssetID)))
                        {
                            var enumerable = (IEnumerable<AssetID>)propValue;
                            foreach (var u in enumerable)
                                if (!hierarchy.Contains(u))
                                    hierarchy.Add(u);
                        }
                        else if (typeof(GenericAssetDataContainer).IsAssignableFrom(i.GenericTypeArguments[0]))
                        {
                            var enumerable = (IEnumerable<GenericAssetDataContainer>)propValue;
                            foreach (var gadc in enumerable)
                                hierarchy.AddRange(gadc.GetHierarchy());
                        }
                    }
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

        private static FlagBitmask FlagsDescriptor(int bitSize, params string[] flagNames)
        {
            var dt = new FlagBitmask(typeof(FlagField));
            var ff = new FlagField(bitSize, flagNames, dt);
            return dt.DFD_FromComponent(ff);
        }
    }
}

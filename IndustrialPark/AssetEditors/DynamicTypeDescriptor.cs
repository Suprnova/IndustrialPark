using EvilHop.Serialization;
using IndustrialPark.Assets;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing.Design;
using System.Threading;

[TypeConverter(typeof(ExpandableObjectConverter))]
public class DynamicTypeDescriptor : ICustomTypeDescriptor, INotifyPropertyChanged
{
    /// <summary>
    /// The layout <see cref="Component"/> is stored in, or <see langword="null"/> when it isn't known. Fields the layout
    /// lacks are left out of <see cref="Properties"/>.
    /// </summary>
    internal FormatProfile FormatProfile { get; private init; }

    public static DynamicTypeDescriptor Create(object item, FormatProfile profile = null)
    {
        if (item == null)
            throw new ArgumentNullException(nameof(item));

        IndustrialPark.AssetMetadataRegistration.EnsureRegistered();
        Type itemType = item.GetType();
        DynamicTypeDescriptor dt = new DynamicTypeDescriptor(itemType)
        {
            FormatProfile = profile
        };
        if (item is GenericAssetDataContainer gadc)
            gadc.SetDynamicProperties(dt);

        System.Collections.Frozen.FrozenSet<string> hiddenProperties = IndustrialPark.FormatProfileFieldPolicy.GetHiddenProperties(itemType, profile);
        if (hiddenProperties.Count > 0)
        {
            PropertyDescriptorCollection properties = dt.Properties;
            int count = properties.Count;
            var filtered = new PropertyDescriptor[count];
            int keptCount = 0;
            for (int i = 0; i < count; i++)
            {
                PropertyDescriptor property = properties[i];
                if (!hiddenProperties.Contains(property.Name))
                    filtered[keptCount++] = property;
            }

            if (keptCount != count)
            {
                Array.Resize(ref filtered, keptCount);
                dt.Properties = new PropertyDescriptorCollection(filtered);
            }
        }

        return dt.FromComponent(item);
    }

    private sealed class TypeMetadataCache(long version)
    {
        public long Version { get; } = version;
        public ConcurrentDictionary<Type, TypeMetadata> Entries { get; } = new();
    }

    private static TypeMetadataCache _typeMetadataCache = new(IndustrialPark.AssetMetadataRegistry.Default.Version);

    private static TypeMetadataCache GetTypeMetadataCache()
    {
        long currentVersion = IndustrialPark.AssetMetadataRegistry.Default.Version;
        TypeMetadataCache current = Volatile.Read(ref _typeMetadataCache);
        if (current != null && current.Version == currentVersion)
            return current;

        var updated = new TypeMetadataCache(currentVersion);
        TypeMetadataCache previous = Interlocked.CompareExchange(ref _typeMetadataCache, updated, current);
        if (previous == current)
            return updated;

        return previous != null && previous.Version == currentVersion ? previous : updated;
    }

    public static void ClearTypeMetadataCache()
    {
        Volatile.Write(ref _typeMetadataCache, new TypeMetadataCache(IndustrialPark.AssetMetadataRegistry.Default.Version));
    }

    private readonly Type _type;
    private readonly AttributeCollection _attributes;
    private readonly TypeConverter _typeConverter;
    private readonly Dictionary<Type, object> _editors;
    private readonly EventDescriptor _defaultEvent;
    private readonly PropertyDescriptor _defaultProperty;
    private readonly EventDescriptorCollection _events;

    public event PropertyChangedEventHandler PropertyChanged;

    private sealed class TypeMetadata
    {
        public TypeConverter TypeConverter { get; }
        public EventDescriptor DefaultEvent { get; }
        public PropertyDescriptor DefaultProperty { get; }
        public EventDescriptorCollection Events { get; }
        public PropertyDescriptorCollection OriginalProperties { get; }
        public PropertyDescriptor[] BrowsableProperties { get; }
        public AttributeCollection Attributes { get; }
        public Dictionary<Type, object> Editors { get; }

        public TypeMetadata(Type type)
        {
            TypeConverter = TypeDescriptor.GetConverter(type);
            DefaultEvent = TypeDescriptor.GetDefaultEvent(type);
            DefaultProperty = TypeDescriptor.GetDefaultProperty(type);
            Events = TypeDescriptor.GetEvents(type);

            List<PropertyDescriptor> normalProperties = new List<PropertyDescriptor>();
            OriginalProperties = TypeDescriptor.GetProperties(type);
            foreach (PropertyDescriptor property in OriginalProperties)
            {
                if (!property.IsBrowsable)
                    continue;

                normalProperties.Add(property);
            }
            BrowsableProperties = normalProperties.ToArray();

            Attributes = TypeDescriptor.GetAttributes(type);

            Editors = new Dictionary<Type, object>();
            object editor = TypeDescriptor.GetEditor(type, typeof(UITypeEditor));
            if (editor != null)
            {
                Editors.Add(typeof(UITypeEditor), editor);
            }
            editor = TypeDescriptor.GetEditor(type, typeof(ComponentEditor));
            if (editor != null)
            {
                Editors.Add(typeof(ComponentEditor), editor);
            }
            editor = TypeDescriptor.GetEditor(type, typeof(InstanceCreationEditor));
            if (editor != null)
            {
                Editors.Add(typeof(InstanceCreationEditor), editor);
            }
        }
    }

    public DynamicTypeDescriptor(Type type)
    {
        if (type == null)
            throw new ArgumentNullException(nameof(type));

        IndustrialPark.AssetMetadataRegistration.EnsureRegistered();
        IndustrialPark.AssetMetadataRegistration.EnsureProviderRegisteredForEvilHopType(type);
        TypeMetadata metadata = GetTypeMetadataCache().Entries.GetOrAdd(type, static t => new TypeMetadata(t));

        _type = type;
        _typeConverter = metadata.TypeConverter;
        _defaultEvent = metadata.DefaultEvent;
        _defaultProperty = metadata.DefaultProperty;
        _events = metadata.Events;
        OriginalProperties = metadata.OriginalProperties;
        Properties = new PropertyDescriptorCollection((PropertyDescriptor[])metadata.BrowsableProperties.Clone());
        _attributes = metadata.Attributes;
        _editors = metadata.Editors;
    }

    internal void OnValueChanged(PropertyDescriptor prop)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(prop.Name));
    }

    public sealed class DynamicProperty : PropertyDescriptor, INotifyPropertyChanged
    {
        private readonly PropertyDescriptor _existing;
        private readonly DynamicTypeDescriptor _descriptor;

        public event PropertyChangedEventHandler PropertyChanged;

        internal DynamicProperty(DynamicTypeDescriptor descriptor, PropertyDescriptor existing)
            : base(existing)
        {
            _descriptor = descriptor;
            _existing = existing;
        }

        internal PropertyDescriptor InnerProperty => _existing;

        public override AttributeCollection Attributes => _existing.Attributes;

        public override bool CanResetValue(object component) => _existing.CanResetValue(component);

        public override Type ComponentType => _existing.ComponentType;

        public override object GetValue(object component) => _existing.GetValue(component);

        public override string Category => _existing.Category;

        public override string Description => _existing.Description;

        public override string DisplayName => _existing.DisplayName;

        public override bool IsBrowsable => _existing.IsBrowsable;

        public override bool IsReadOnly => _existing.IsReadOnly;

        public override Type PropertyType => _existing.PropertyType;

        public override void ResetValue(object component)
        {
            _existing.ResetValue(component);
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(Name));
            _descriptor.OnValueChanged(this);
        }

        public override void SetValue(object component, object value)
        {
            if (_existing is IndustrialPark.MetadataOverlayPropertyDescriptor overlay)
                overlay.SetValue(component, value, _descriptor.FormatProfile);
            else
                _existing.SetValue(component, value);
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(Name));
            _descriptor.OnValueChanged(this);
        }

        public override bool ShouldSerializeValue(object component) => _existing.ShouldSerializeValue(component);

        public override TypeConverter Converter => _existing.Converter;

        public override object GetEditor(Type editorBaseType)
        {
            if (editorBaseType == null)
                throw new ArgumentNullException(nameof(editorBaseType));

            return _existing.GetEditor(editorBaseType);
        }
    }

    public void RemoveProperty(string name)
    {
        if (name == null)
            throw new ArgumentNullException(nameof(name));

        int count = Properties.Count;
        int matchCount = 0;
        for (int i = 0; i < count; i++)
        {
            if (Properties[i].Name == name)
                matchCount++;
        }

        if (matchCount == 0)
            return;

        var remaining = new PropertyDescriptor[count - matchCount];
        int index = 0;
        for (int i = 0; i < count; i++)
        {
            PropertyDescriptor prop = Properties[i];
            if (prop.Name != name)
                remaining[index++] = prop;
        }

        Properties = new PropertyDescriptorCollection(remaining);
    }

    public void RemovePropertiesByCategory(string name)
    {
        if (name == null)
            throw new ArgumentNullException(nameof(name));

        int count = Properties.Count;
        int matchCount = 0;
        for (int i = 0; i < count; i++)
        {
            if (Properties[i].Category == name)
                matchCount++;
        }

        if (matchCount == 0)
            return;

        var remaining = new PropertyDescriptor[count - matchCount];
        int index = 0;
        for (int i = 0; i < count; i++)
        {
            PropertyDescriptor prop = Properties[i];
            if (prop.Category != name)
                remaining[index++] = prop;
        }

        Properties = new PropertyDescriptorCollection(remaining);
    }

    public void AddProperty(PropertyDescriptor property)
    {
        if (property == null)
            throw new ArgumentNullException(nameof(property));

        Properties.Add(property);
    }

    public override string ToString()
    {
        return Component != null ? Component.ToString() : _type.Name;
    }

    public PropertyDescriptorCollection OriginalProperties { get; private set; }
    public PropertyDescriptorCollection Properties { get; private set; }

    public DynamicTypeDescriptor FromComponent(object component)
    {
        if (component == null)
            throw new ArgumentNullException(nameof(component));

        if (!_type.IsAssignableFrom(component.GetType()))
            throw new ArgumentException(null, nameof(component));

        Component = component;

        int count = Properties.Count;
        var wrapped = new PropertyDescriptor[count];
        for (int i = 0; i < count; i++)
        {
            wrapped[i] = new DynamicProperty(this, Properties[i]);
        }

        Properties = new PropertyDescriptorCollection(wrapped);
        return this;
    }

    public object Component { get; private set; }

    AttributeCollection ICustomTypeDescriptor.GetAttributes()
    {
        return _attributes;
    }

    string ICustomTypeDescriptor.GetClassName()
    {
        if (Component != null)
            return Component.GetType().Name;

        return _type?.Name;
    }

    string ICustomTypeDescriptor.GetComponentName()
    {
        return Component != null ? Component.ToString() : null;
    }

    TypeConverter ICustomTypeDescriptor.GetConverter()
    {
        return _typeConverter;
    }

    EventDescriptor ICustomTypeDescriptor.GetDefaultEvent()
    {
        return _defaultEvent;
    }

    PropertyDescriptor ICustomTypeDescriptor.GetDefaultProperty()
    {
        return _defaultProperty;
    }

    object ICustomTypeDescriptor.GetEditor(Type editorBaseType)
    {
        return _editors.TryGetValue(editorBaseType, out object editor) ? editor : null;
    }

    EventDescriptorCollection ICustomTypeDescriptor.GetEvents(Attribute[] attributes)
    {
        return _events;
    }

    EventDescriptorCollection ICustomTypeDescriptor.GetEvents()
    {
        return _events;
    }

    PropertyDescriptorCollection ICustomTypeDescriptor.GetProperties(Attribute[] attributes)
    {
        return Properties;
    }

    PropertyDescriptorCollection ICustomTypeDescriptor.GetProperties()
    {
        return Properties;
    }

    object ICustomTypeDescriptor.GetPropertyOwner(PropertyDescriptor pd)
    {
        return Component;
    }
}

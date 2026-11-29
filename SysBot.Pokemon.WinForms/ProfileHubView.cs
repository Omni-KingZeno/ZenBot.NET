using System.ComponentModel;

namespace SysBot.Pokemon.WinForms;

/// <summary>
/// <see cref="ICustomTypeDescriptor"/> wrapper around <see cref="ProfileHubSettings"/> (and its nested sub-settings)
/// that hides properties inapplicable to the profile's <see cref="GameMode"/> in WinForms <see cref="PropertyGrid"/>.
/// </summary>
[TypeConverter(typeof(ExpandableObjectConverter))]
internal class ModeFilteredObject(object target, GameMode mode) : CustomTypeDescriptor(TypeDescriptor.GetProvider(target).GetTypeDescriptor(target))
{
    public object Target { get; } = target;
    public GameMode Mode { get; } = mode;

    private readonly Dictionary<string, ModeFilteredObject> _childCache = new(StringComparer.Ordinal);

    public override string ToString() => Target.ToString() ?? string.Empty;

    public override bool Equals(object? obj)
        => obj is ModeFilteredObject other && ReferenceEquals(Target, other.Target) && Mode == other.Mode;

    public override int GetHashCode() => HashCode.Combine(Target, Mode);

    public override object GetPropertyOwner(PropertyDescriptor? pd) => Target;

    public override PropertyDescriptorCollection GetProperties() => GetProperties(null);

    public override PropertyDescriptorCollection GetProperties(Attribute[]? attributes)
    {
        var targetType = Target.GetType();
        var raw = TypeDescriptor.GetProperties(Target, attributes);
        var filtered = new List<PropertyDescriptor>(raw.Count);

        foreach (PropertyDescriptor pd in raw)
        {
            if (!ProfileHubVisibility.IsPropertyVisible(targetType, pd.Name, Mode))
                continue;

            if (ProfileHubVisibility.IsFilteredContainerType(pd.PropertyType))
                filtered.Add(new FilteredSubObjectPropertyDescriptor(pd, Mode));
            else
                filtered.Add(new ForwardingPropertyDescriptor(pd));
        }

        return new PropertyDescriptorCollection([.. filtered]);
    }

    internal ModeFilteredObject? GetOrCreateChild(string propertyName, object? childValue)
    {
        if (childValue is null)
            return null;

        if (_childCache.TryGetValue(propertyName, out var existing) && ReferenceEquals(existing.Target, childValue))
            return existing;

        var wrapped = new ModeFilteredObject(childValue, Mode);
        _childCache[propertyName] = wrapped;
        return wrapped;
    }

    private sealed class ForwardingPropertyDescriptor(PropertyDescriptor inner) : PropertyDescriptor(inner)
    {
        public override Type ComponentType => typeof(ModeFilteredObject);
        public override Type PropertyType => inner.PropertyType;
        public override bool IsReadOnly => inner.IsReadOnly;

        private static object? Unwrap(object? component) => component is ModeFilteredObject m ? m.Target : component;

        public override bool CanResetValue(object component) => Unwrap(component) is { } target && inner.CanResetValue(target);
        public override object? GetValue(object? component) => Unwrap(component) is { } target ? inner.GetValue(target) : null;
        public override void ResetValue(object component)
        {
            if (Unwrap(component) is { } target)
                inner.ResetValue(target);
        }
        public override void SetValue(object? component, object? value)
        {
            if (Unwrap(component) is { } target)
                inner.SetValue(target, value);
        }
        public override bool ShouldSerializeValue(object component) => Unwrap(component) is { } target && inner.ShouldSerializeValue(target);
    }

    private sealed class FilteredSubObjectPropertyDescriptor(PropertyDescriptor inner, GameMode mode) : PropertyDescriptor(inner)
    {
        public override Type ComponentType => typeof(ModeFilteredObject);
        public override Type PropertyType => typeof(ModeFilteredObject);
        public override bool IsReadOnly => true;

        public override bool CanResetValue(object component) => false;
        public override void ResetValue(object component) { }
        public override void SetValue(object? component, object? value) { }
        public override bool ShouldSerializeValue(object component) => false;

        public override object? GetValue(object? component)
        {
            if (component is ModeFilteredObject wrapper)
                return wrapper.GetOrCreateChild(inner.Name, inner.GetValue(wrapper.Target));

            var raw = component is not null ? inner.GetValue(component) : null;
            return raw is not null ? new ModeFilteredObject(raw, mode) : null;
        }
    }
}

internal sealed class ProfileHubView(ProfileHubSettings settings, GameMode mode) : ModeFilteredObject(settings, mode)
{
    public ProfileHubSettings Settings { get; } = settings;
}


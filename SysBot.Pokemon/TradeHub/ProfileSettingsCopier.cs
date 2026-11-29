using System.Collections;
using System.Reflection;
using System.Text.Json;

namespace SysBot.Pokemon;

/// <summary>
/// Deep-copies individual settings or nested setting blocks between <see cref="ProfileHubSettings"/> instances
/// while preserving live object references where possible (e.g. <see cref="RemoteControlAccessList"/>, <see cref="QueueSettings"/>).
/// </summary>
public static class ProfileSettingsCopier
{
    private static readonly HashSet<string> BlockedRootProperties = new(StringComparer.OrdinalIgnoreCase)
    {
        nameof(ProfileHubSettings.Mode),
        nameof(ProfileHubSettings.Token),
    };

    public static bool IsCopyablePropertyPath(IReadOnlyList<string> propertyPath)
        => propertyPath.Count > 0 && !BlockedRootProperties.Contains(propertyPath[0]);

    public static int CopyPropertyPaths(
        ProfileHubSettings source,
        ProfileHubSettings target,
        IEnumerable<IReadOnlyList<string>> propertyPaths)
    {
        var copied = 0;
        foreach (var path in propertyPaths)
        {
            if (CopyPropertyPath(source, target, path))
                copied++;
        }
        return copied;
    }

    public static bool CopyPropertyPath(
        ProfileHubSettings source,
        ProfileHubSettings target,
        IReadOnlyList<string> propertyPath)
    {
        if (!IsCopyablePropertyPath(propertyPath))
            return false;

        object currentSource = source;
        object currentTarget = target;

        for (int i = 0; i < propertyPath.Count - 1; i++)
        {
            var segment = propertyPath[i];
            var srcProp = GetProperty(currentSource.GetType(), segment);
            var dstProp = GetProperty(currentTarget.GetType(), segment);
            if (srcProp is null || dstProp is null)
                return false;

            var nextSource = srcProp.GetValue(currentSource);
            if (nextSource is null)
                return false;

            var nextTarget = dstProp.GetValue(currentTarget);
            if (nextTarget is null)
            {
                if (!dstProp.CanWrite)
                    return false;
                nextTarget = Activator.CreateInstance(dstProp.PropertyType);
                if (nextTarget is null)
                    return false;
                dstProp.SetValue(currentTarget, nextTarget);
            }

            currentSource = nextSource;
            currentTarget = nextTarget;
        }

        var leafName = propertyPath[^1];
        var leafSourceProp = GetProperty(currentSource.GetType(), leafName);
        var leafTargetProp = GetProperty(currentTarget.GetType(), leafName);
        if (leafSourceProp is null || leafTargetProp is null)
            return false;

        return CopyPropertyValue(currentSource, leafSourceProp, currentTarget, leafTargetProp);
    }

    private static bool CopyPropertyValue(
        object sourceOwner,
        PropertyInfo sourceProp,
        object targetOwner,
        PropertyInfo targetProp)
    {
        var sourceValue = sourceProp.GetValue(sourceOwner);
        var targetValue = targetProp.CanRead ? targetProp.GetValue(targetOwner) : null;

        if (sourceValue is null)
        {
            if (!targetProp.CanWrite)
                return false;
            targetProp.SetValue(targetOwner, null);
            return true;
        }

        var valueType = sourceValue.GetType();
        if (valueType.IsValueType || valueType == typeof(string))
        {
            if (!targetProp.CanWrite)
                return false;
            targetProp.SetValue(targetOwner, sourceValue);
            return true;
        }

        if (sourceValue is RemoteControlAccessList srcAccess && targetValue is RemoteControlAccessList dstAccess)
        {
            CopyAccessListInPlace(srcAccess, dstAccess);
            return true;
        }

        if (targetValue is not null
            && targetValue.GetType() == valueType
            && !valueType.IsArray
            && !typeof(IEnumerable).IsAssignableFrom(valueType))
        {
            return CopyObjectPropertiesInPlace(sourceValue, targetValue);
        }

        if (!targetProp.CanWrite)
            return false;

        var cloned = CloneValue(sourceValue, valueType);
        targetProp.SetValue(targetOwner, cloned);
        return true;
    }

    private static bool CopyObjectPropertiesInPlace(object source, object target)
    {
        var props = source.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance);
        var copiedAny = false;
        foreach (var prop in props)
        {
            if (!prop.CanRead || prop.GetIndexParameters().Length > 0)
                continue;

            var dstProp = GetProperty(target.GetType(), prop.Name);
            if (dstProp is null)
                continue;

            if (CopyPropertyValue(source, prop, target, dstProp))
                copiedAny = true;
        }
        return copiedAny;
    }

    private static void CopyAccessListInPlace(RemoteControlAccessList source, RemoteControlAccessList target)
    {
        target.AllowIfEmpty = source.AllowIfEmpty;
        target.List.Clear();
        foreach (var entry in source.List)
        {
            target.List.Add(new RemoteControlAccess
            {
                ID = entry.ID,
                Name = entry.Name,
                Comment = entry.Comment,
            });
        }
    }

    private static object? CloneValue(object sourceValue, Type valueType)
    {
        if (sourceValue is RemoteControlAccessList srcAccess)
        {
            var copy = new RemoteControlAccessList();
            CopyAccessListInPlace(srcAccess, copy);
            return copy;
        }

        var json = JsonSerializer.Serialize(sourceValue, valueType);
        return JsonSerializer.Deserialize(json, valueType);
    }

    private static PropertyInfo? GetProperty(Type type, string name)
        => type.GetProperty(name, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
}


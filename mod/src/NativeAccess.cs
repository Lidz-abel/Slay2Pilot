using System.Reflection;

namespace StsLab;

// The game assembly hash is checked before use. Read exact, inspected fields;
// never guess defaults when a required field or callback changes.
internal static class NativeAccess
{
    public static T Read<T>(object obj, string name)
    {
        for (Type? t = obj.GetType(); t is not null; t = t.BaseType)
            if (t.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly) is { } f)
                return (T)f.GetValue(obj)!;
        throw new MissingFieldException(obj.GetType().FullName, name);
    }

    public static object? Call(object obj, string name, params object?[] args)
    {
        for (Type? t = obj.GetType(); t is not null; t = t.BaseType)
        {
            var methods = t.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                .Where(m => m.Name == name && m.GetParameters().Length == args.Length
                    && m.GetParameters().Select((p, i) => args[i] is null || p.ParameterType.IsInstanceOfType(args[i])).All(x => x)).ToArray();
            if (methods.Length == 1) return methods[0].Invoke(obj, args);
            if (methods.Length > 1) throw new AmbiguousMatchException(name);
        }
        throw new MissingMethodException(obj.GetType().FullName, name);
    }
}

using System.Reflection;
using System.Reflection.Emit;

namespace MatBiz.Tests.Architecture;

/// <summary>The rule of the host's own data (K-03): which of its types may use EF Core and the namespaces of data.</summary>
public static partial class ArchitectureRules
{
    private static readonly Dictionary<short, OpCode> OpCodesByValue = typeof(OpCodes)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Select(f => (OpCode)f.GetValue(null)!)
        .ToDictionary(o => o.Value);

    /// <summary>
    /// No type of <paramref name="types"/> (all of an assembly: <c>GetTypes()</c>) uses EF Core, Npgsql or a type of a MatBiz namespace <c>*.Data</c>/<c>*.Models</c> (in its base types,
    /// interfaces, fields, properties, signatures or method bodies), except the types of the namespaces <paramref name="allowedNamespaces"/> and of
    /// the namespaces below them (<c>MatBiz.Host.Data.Migrations</c>), and of the namespace a <c>*.Models</c> entry belongs to (<c>MatBiz.Host.Accounts.Models</c> → <c>MatBiz.Host.Accounts</c>, its business part, as a
    /// module's <c>Business/</c> next to its <c>Models/</c>). Compiler-made types (lambdas, state machines) count as the type they are in.
    /// </summary>
    public static IReadOnlyList<string> DataUse(IEnumerable<Type> types, IReadOnlyCollection<string> allowedNamespaces)
    {
        ArgumentNullException.ThrowIfNull(types);
        ArgumentNullException.ThrowIfNull(allowedNamespaces);
        var owners = allowedNamespaces.Where(n => n.EndsWith(".Models", StringComparison.Ordinal)).Select(n => n[..^".Models".Length]).ToHashSet(StringComparer.Ordinal);
        bool InScope(string space) => owners.Contains(space)
                                      || allowedNamespaces.Any(n => space == n || space.StartsWith(n + ".", StringComparison.Ordinal));

        return [.. types
            .Where(t => !InScope(Outermost(t).Namespace ?? string.Empty))
            .SelectMany(t => UsedTypes(t).Where(IsData).Select(u => $"{Outermost(t).FullName} uses {u.FullName ?? u.Name}"))
            .Distinct()
            .Order(StringComparer.Ordinal)];
    }

    private static bool IsData(Type type)
    {
        var space = type.Namespace ?? string.Empty;
        return space.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal)
               || space.StartsWith("Npgsql", StringComparison.Ordinal)
               || IsDataNamespace(space);
    }

    private static Type Outermost(Type type)
    {
        while (type.DeclaringType is { } outer)
        {
            type = outer;
        }

        return type;
    }

    /// <summary>The types <paramref name="type"/> uses: its signatures and the operands of its method bodies, unfolded (generic arguments).</summary>
    private static IEnumerable<Type> UsedTypes(Type type)
    {
        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        var used = new List<Type>();
        if (type.BaseType is { } baseType)
        {
            used.Add(baseType);
        }

        used.AddRange(type.GetInterfaces());
        used.AddRange(type.GetFields(all).Select(f => f.FieldType));
        used.AddRange(type.GetProperties(all).Select(p => p.PropertyType));
        var methods = type.GetMethods(all).Cast<MethodBase>().Concat(type.GetConstructors(all)).ToList();
        foreach (var method in methods)
        {
            if (method is MethodInfo info)
            {
                used.Add(info.ReturnType);
            }

            used.AddRange(method.GetParameters().Select(p => p.ParameterType));
            used.AddRange(BodyTypes(type, method));
        }

        return used.SelectMany(Unfold).Distinct();
    }

    /// <summary>The types the IL of <paramref name="method"/> names: the types, and the declaring types of the methods and fields it calls.</summary>
    private static IEnumerable<Type> BodyTypes(Type type, MethodBase method)
    {
        byte[]? il;
        try
        {
            il = method.GetMethodBody()?.GetILAsByteArray();
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException)
        {
            il = null;
        }

        if (il is null)
        {
            yield break;
        }

        var typeArgs = type.IsGenericType ? type.GetGenericArguments() : null;
        var methodArgs = method.IsGenericMethod ? method.GetGenericArguments() : null;
        var i = 0;
        while (i < il.Length)
        {
            short value = il[i++];
            if (value == 0xFE && i < il.Length)
            {
                value = (short)(0xFE00 | il[i++]);
            }

            if (!OpCodesByValue.TryGetValue(value, out var op))
            {
                yield break;
            }

            switch (op.OperandType)
            {
                case OperandType.InlineMethod:
                case OperandType.InlineField:
                case OperandType.InlineType:
                case OperandType.InlineTok:
                    foreach (var found in Resolve(method.Module, BitConverter.ToInt32(il, i), typeArgs, methodArgs))
                    {
                        yield return found;
                    }

                    i += 4;
                    break;
                case OperandType.InlineNone:
                    break;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar:
                    i += 1;
                    break;
                case OperandType.InlineVar:
                    i += 2;
                    break;
                case OperandType.InlineI8:
                case OperandType.InlineR:
                    i += 8;
                    break;
                case OperandType.InlineSwitch:
                    i += 4 + (4 * BitConverter.ToInt32(il, i));
                    break;
                default:
                    i += 4;
                    break;
            }
        }
    }

    private static IEnumerable<Type> Resolve(Module module, int token, Type[]? typeArgs, Type[]? methodArgs)
    {
        MemberInfo? member;
        try
        {
            member = module.ResolveMember(token, typeArgs, methodArgs);
        }
        catch (Exception ex) when (ex is ArgumentException or BadImageFormatException or TypeLoadException or FileNotFoundException)
        {
            member = null;
        }

        switch (member)
        {
            case Type t:
                yield return t;
                break;
            case MethodInfo m:
                if (m.DeclaringType is { } declaring)
                {
                    yield return declaring;
                }

                yield return m.ReturnType;
                foreach (var argument in m.IsGenericMethod ? m.GetGenericArguments() : [])
                {
                    yield return argument;
                }

                break;
            case MemberInfo other when other.DeclaringType is { } owner:
                yield return owner;
                break;
        }
    }
}

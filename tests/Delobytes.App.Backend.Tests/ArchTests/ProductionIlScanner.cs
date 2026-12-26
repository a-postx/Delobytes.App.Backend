using System.Buffers.Binary;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;

namespace Delobytes.App.Backend.Tests.ArchTests;

/// <summary>
/// Scans compiled product assemblies for method calls that match a predicate and groups them by the
/// method that owns the call. Calls inside an async/iterator state machine are attributed to the
/// source method rather than to the compiler-generated <c>MoveNext</c>.
/// </summary>
internal static class ProductionIlScanner
{
    private const string RootNamespace = "Delobytes.App.Backend";

    private static readonly Dictionary<short, OpCode> OpCodesByValue = BuildOpCodesByValue();

    public static Dictionary<string, int> CountCalls(Func<MethodBase, bool> isTargetCall)
    {
        Assembly[] assemblies = ProductAssemblies();
        Dictionary<Type, MethodBase> stateMachineOwners = BuildStateMachineOwners(assemblies);
        Dictionary<string, int> usages = new(StringComparer.Ordinal);

        foreach (Assembly assembly in assemblies)
        {
            foreach (Type type in GetTypes(assembly))
            {
                bool isStateMachine = stateMachineOwners.TryGetValue(type, out MethodBase? stateMachineOwner);

                foreach (MethodBase method in EnumerateMethods(type))
                {
                    int calls = CountMatchingCalls(method, isTargetCall);

                    if (calls == 0)
                    {
                        continue;
                    }

                    MethodBase owner = isStateMachine ? stateMachineOwner! : method;
                    string key = FormatKey(owner);
                    usages[key] = usages.TryGetValue(key, out int existing) ? existing + calls : calls;
                }
            }
        }

        return usages;
    }

    public static string FormatKey(MethodBase method)
    {
        return $"{method.DeclaringType?.FullName}.{method.Name}";
    }

    private static int CountMatchingCalls(MethodBase method, Func<MethodBase, bool> isTargetCall)
    {
        MethodBody? body = method.GetMethodBody();

        if (body == null)
        {
            return 0;
        }

        byte[] il = body.GetILAsByteArray()!;
        int count = 0;
        int index = 0;

        while (index < il.Length)
        {
            short opCodeValue = il[index] == 0xFE
                ? (short)(0xFE00 | il[index + 1])
                : il[index];

            if (!OpCodesByValue.TryGetValue(opCodeValue, out OpCode opCode))
            {
                throw new InvalidOperationException(
                    $"Unknown IL opcode 0x{opCodeValue:X4} in {FormatKey(method)}.");
            }

            index += opCode.Size;

            if (opCode.OperandType == OperandType.InlineSwitch)
            {
                int switchCaseCount = BinaryPrimitives.ReadInt32LittleEndian(il.AsSpan(index));
                index += 4 + (switchCaseCount * 4);
                continue;
            }

            int operandSize = GetOperandSize(opCode.OperandType);

            if (operandSize == 4
                && (opCode == OpCodes.Call || opCode == OpCodes.Callvirt || opCode == OpCodes.Newobj))
            {
                int metadataToken = BinaryPrimitives.ReadInt32LittleEndian(il.AsSpan(index));
                MethodBase? calledMethod = ResolveCalledMethod(method, metadataToken);

                if (calledMethod == null)
                {
                    throw new InvalidOperationException(
                        $"Cannot resolve method token 0x{metadataToken:X8} called from {FormatKey(method)}; " +
                        "the scan must not silently skip unresolved calls.");
                }

                if (isTargetCall(calledMethod))
                {
                    count++;
                }
            }

            index += operandSize;
        }

        return count;
    }

    private static MethodBase? ResolveCalledMethod(MethodBase caller, int metadataToken)
    {
        try
        {
            return caller.Module.ResolveMethod(metadataToken);
        }
        catch (Exception ex) when (ex is ArgumentException or BadImageFormatException)
        {
            return ResolveCalledMethodWithGenericArguments(caller, metadataToken);
        }
    }

    private static MethodBase? ResolveCalledMethodWithGenericArguments(MethodBase caller, int metadataToken)
    {
        try
        {
            Type[]? typeArguments = caller.DeclaringType?.IsGenericType == true
                ? caller.DeclaringType.GetGenericArguments()
                : null;
            Type[]? methodArguments = caller.IsGenericMethod
                ? caller.GetGenericArguments()
                : null;

            return caller.Module.ResolveMethod(metadataToken, typeArguments, methodArguments);
        }
        catch (Exception ex) when (ex is ArgumentException or BadImageFormatException or TypeLoadException)
        {
            return null;
        }
    }

    private static int GetOperandSize(OperandType operandType)
    {
        return operandType switch
        {
            OperandType.InlineNone => 0,
            OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
            OperandType.InlineVar => 2,
            OperandType.InlineBrTarget
                or OperandType.InlineField
                or OperandType.InlineI
                or OperandType.InlineMethod
                or OperandType.InlineSig
                or OperandType.InlineString
                or OperandType.InlineTok
                or OperandType.InlineType
                or OperandType.ShortInlineR => 4,
            OperandType.InlineI8 or OperandType.InlineR => 8,
            _ => throw new NotSupportedException(
                $"IL operand type '{operandType}' is not supported by the scanner."),
        };
    }

    private static Dictionary<short, OpCode> BuildOpCodesByValue()
    {
        Dictionary<short, OpCode> opCodes = new();

        foreach (FieldInfo field in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
        {
            if (field.GetValue(null) is OpCode opCode)
            {
                opCodes[opCode.Value] = opCode;
            }
        }

        return opCodes;
    }

    private static Dictionary<Type, MethodBase> BuildStateMachineOwners(Assembly[] assemblies)
    {
        Dictionary<Type, MethodBase> owners = new();

        foreach (Assembly assembly in assemblies)
        {
            foreach (Type type in GetTypes(assembly))
            {
                foreach (MethodBase method in EnumerateMethods(type))
                {
                    StateMachineAttribute? attribute = method.GetCustomAttribute<StateMachineAttribute>();

                    if (attribute?.StateMachineType != null)
                    {
                        owners[attribute.StateMachineType] = method;
                    }
                }
            }
        }

        return owners;
    }

    private static IEnumerable<MethodBase> EnumerateMethods(Type type)
    {
        const BindingFlags Flags = BindingFlags.Public
            | BindingFlags.NonPublic
            | BindingFlags.Static
            | BindingFlags.Instance
            | BindingFlags.DeclaredOnly;

        foreach (MethodBase method in type.GetMethods(Flags))
        {
            yield return method;
        }

        foreach (ConstructorInfo constructor in type.GetConstructors(Flags))
        {
            yield return constructor;
        }
    }

    private static IEnumerable<Type> GetTypes(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            throw new InvalidOperationException(
                $"Cannot load all types from {assembly.GetName().Name}; the architecture scan would be incomplete.",
                ex);
        }
    }

    private static Assembly[] ProductAssemblies()
    {
        return Directory.GetFiles(AppContext.BaseDirectory, $"{RootNamespace}*.dll")
            .Where(path =>
            {
                string fileName = Path.GetFileName(path);
                return !fileName.Contains(".Tests", StringComparison.Ordinal)
                    && !fileName.Contains(".Testing", StringComparison.Ordinal);
            })
            .Select(Assembly.LoadFrom)
            .ToArray();
    }
}

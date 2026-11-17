using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using BepInEx.Unity.IL2CPP.Hook;

namespace SultansGameFxQol.EventSort;

internal sealed class NativeHandComparison : IDisposable
{
    public delegate bool TryCompareCards(nint left, nint right, out int comparison);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int CompareCards(nint instance, nint left, nint right, nint methodInfo);

    private readonly TryCompareCards tryCompare;
    private readonly CompareCards replacement;
    private readonly CompareCards original;
    private readonly INativeDetour detour;

    public NativeHandComparison(nint address, TryCompareCards tryCompare)
    {
        this.tryCompare = tryCompare;

        // The native sort invokes a compiled delegate. Forward its original IL2CPP MethodInfo unchanged.
        replacement = Compare;
        detour = INativeDetour.CreateAndApply(address, replacement, out original);
    }

    public static nint GetAddress(Type handType, string methodName, nint moduleStart, int moduleSize)
    {
        const BindingFlags NestedFlags = BindingFlags.Public | BindingFlags.NonPublic;
        const BindingFlags FieldFlags = BindingFlags.Static | BindingFlags.NonPublic;
        var closure = handType.GetNestedType("__c", NestedFlags);
        var prefix = $"NativeMethodInfoPtr_{methodName}_";
        var fields = closure?.GetFields(FieldFlags).Where(field => field.Name.StartsWith(prefix, StringComparison.Ordinal)).ToArray();
        if (closure is null || fields is not { Length: 1 })
            throw new MissingMethodException(handType.FullName, methodName);

        RuntimeHelpers.RunClassConstructor(closure.TypeHandle);
        var value = fields[0].GetValue(null);
        var methodInfo = value is IntPtr pointer ? pointer : IntPtr.Zero;
        if (methodInfo == IntPtr.Zero) throw new MissingMethodException(handType.FullName, methodName);

        var address = Marshal.ReadIntPtr(methodInfo);
        if (address < moduleStart || address >= moduleStart + moduleSize)
            throw new InvalidOperationException($"Unexpected native address for {handType.Name}.{methodName}.");

        return address;
    }

    public void Dispose()
    {
        detour.Dispose();
        GC.KeepAlive(replacement);
    }

    private int Compare(nint instance, nint left, nint right, nint methodInfo)
    {
        if (tryCompare(left, right, out var comparison)) return comparison;

        return original(instance, left, right, methodInfo);
    }
}

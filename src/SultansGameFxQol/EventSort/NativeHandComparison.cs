using System.Diagnostics;
using System.Reflection;
using System.Reflection.PortableExecutable;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Il2CppInterop.Runtime;

namespace SultansGameFxQol.EventSort;

internal sealed class NativeHandComparison : IDisposable
{
    public delegate bool TryCompareCards(nint left, nint right, out int comparison);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int CompareCards(nint instance, nint left, nint right, nint methodInfo);

    private readonly TryCompareCards tryCompare;
    private readonly CompareCards replacement;
    private readonly nint address;
    private CompareCards original = null!;
    private GCHandle replacementHandle;
    private bool prepared;

    public NativeHandComparison(nint address, TryCompareCards tryCompare)
    {
        this.address = address;
        this.tryCompare = tryCompare;

        // The native sort invokes a compiled delegate. Forward its original IL2CPP MethodInfo unchanged.
        replacement = Compare;
    }

    public void Apply()
    {
        // The loader's wrapper follows jump thunks and drops Dobby's result codes. Use the validated entry point directly.
        var replacementPointer = Marshal.GetFunctionPointerForDelegate(replacement);
        var result = Prepare(address, replacementPointer, out var trampoline);
        if (result != 0) throw new InvalidOperationException($"DobbyPrepare failed with status {result}.");

        prepared = true;
        if (trampoline == 0) throw new InvalidOperationException("Dobby did not return an original hand comparator.");

        original = Marshal.GetDelegateForFunctionPointer<CompareCards>(trampoline);
        replacementHandle = GCHandle.Alloc(replacement);
        result = Commit(address);
        if (result != 0) throw new InvalidOperationException($"DobbyCommit failed with status {result}.");
    }

    public static nint GetAddress(Type handType, ProcessModule module, PEHeaders image)
    {
        const BindingFlags NestedFlags = BindingFlags.Public | BindingFlags.NonPublic;
        const BindingFlags MethodFlags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        const BindingFlags FieldFlags = BindingFlags.Static | BindingFlags.NonPublic;
        const string UpdateCallbackPrefix = "_Update_b__";
        var closure = handType.GetNestedType("__c", NestedFlags) ?? throw new MissingMemberException(handType.FullName, "__c");
        var comparators = closure.GetMethods(MethodFlags).Where(IsHandComparator).ToArray();
        if (comparators.Length != 1) throw new InvalidOperationException($"Expected one Update card comparator on {handType.Name}.");

        var method = comparators[0];
        var prefix = $"NativeMethodInfoPtr_{method.Name}_";
        var fields = closure.GetFields(FieldFlags).Where(field => field.Name.StartsWith(prefix, StringComparison.Ordinal)).ToArray();
        if (fields.Length != 1 || fields[0].FieldType != typeof(IntPtr))
            throw new MissingMemberException(closure.FullName, prefix);

        RuntimeHelpers.RunClassConstructor(closure.TypeHandle);
        var methodInfo = (IntPtr)fields[0].GetValue(null)!;
        if (methodInfo == IntPtr.Zero) throw new MissingMethodException(handType.FullName, method.Name);

        var address = Marshal.ReadIntPtr(methodInfo);
        var offset = address.ToInt64() - module.BaseAddress.ToInt64();
        if (offset < 0 || offset >= module.ModuleMemorySize)
            throw new InvalidOperationException($"Native target {handType.Name}.{method.Name} is outside GameAssembly.dll.");

        var section = image.GetContainingSectionIndex((int)offset);
        if (section < 0 || (image.SectionHeaders[section].SectionCharacteristics & SectionCharacteristics.MemExecute) == 0)
            throw new InvalidOperationException($"Native target {handType.Name}.{method.Name} is outside executable code.");

        // Generated interop resolves MethodInfo by token. Verify the live method before using the comparator ABI.
        const string NativeUpdateCallbackPrefix = "<Update>b__";
        var nativeName = NativeUpdateCallbackPrefix + method.Name[UpdateCallbackPrefix.Length..];
        if (!MatchesNativeComparator(methodInfo, nativeName))
            throw new InvalidOperationException($"Native target {handType.Name}.{method.Name} does not match the expected comparator signature.");

        return address;

        static bool IsHandComparator(MethodInfo candidate)
        {
            if (!candidate.Name.StartsWith(UpdateCallbackPrefix, StringComparison.Ordinal) || candidate.ReturnType != typeof(int) ||
                candidate.IsGenericMethod) return false;

            var parameters = candidate.GetParameters();
            return parameters.Length == 2 && parameters[0].ParameterType == typeof(CardController)
                && parameters[1].ParameterType == typeof(CardController);
        }

        static bool MatchesNativeComparator(nint method, string expectedName)
        {
            const uint ParameterCount = 2;
            if (!IL2CPP.il2cpp_method_is_instance(method) || IL2CPP.il2cpp_method_is_generic(method)) return false;
            if (IL2CPP.il2cpp_method_get_param_count(method) != ParameterCount || IL2CPP.il2cpp_method_get_name_(method) != expectedName) return false;

            var returnType = IL2CPP.il2cpp_method_get_return_type(method);
            var leftType = IL2CPP.il2cpp_method_get_param(method, 0);
            var rightType = IL2CPP.il2cpp_method_get_param(method, 1);
            var cardTypeName = typeof(CardController).FullName;

            return IL2CPP.il2cpp_type_get_name_(returnType) == typeof(int).FullName &&
                IL2CPP.il2cpp_type_get_name_(leftType) == cardTypeName && IL2CPP.il2cpp_type_get_name_(rightType) == cardTypeName;
        }
    }

    public void Dispose()
    {
        if (!prepared) return;

        var result = Destroy(address);
        if (result != 0) throw new InvalidOperationException($"DobbyDestroy failed with status {result}.");

        prepared = false;
        if (replacementHandle.IsAllocated) replacementHandle.Free();
    }

    private int Compare(nint instance, nint left, nint right, nint methodInfo)
    {
        if (tryCompare(left, right, out var comparison)) return comparison;

        return original(instance, left, right, methodInfo);
    }

    [DllImport("dobby", CallingConvention = CallingConvention.Cdecl, EntryPoint = "DobbyPrepare")]
    private static extern int Prepare(nint target, nint detour, out nint trampoline);

    [DllImport("dobby", CallingConvention = CallingConvention.Cdecl, EntryPoint = "DobbyCommit")]
    private static extern int Commit(nint target);

    [DllImport("dobby", CallingConvention = CallingConvention.Cdecl, EntryPoint = "DobbyDestroy")]
    private static extern int Destroy(nint target);
}

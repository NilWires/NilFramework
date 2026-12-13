namespace NilFramework.CompilerServices;

// CLR source-profile fallback. The AOT compiler evaluates this exact closed
// signature from metadata and emits a boolean constant; no Type/reflection is
// carried into firmware. This is a compiler/framework intrinsic contract.
internal static class TypeTraits
{
    internal static bool Implements<T, TInterface>() => typeof(TInterface).IsAssignableFrom(typeof(T));
}

using System;

namespace System
{
    [Serializable]
    public class WeakReference
    {
        public WeakReference(object? target)
        {
            NilFramework.CompilerServices.WeakMetadata.Bind(this, target);
        }

        public virtual bool IsAlive => NilFramework.CompilerServices.WeakMetadata.Read(this) != null;
        public virtual object? Target
        {
            get => NilFramework.CompilerServices.WeakMetadata.Read(this);
            set => NilFramework.CompilerServices.WeakMetadata.Bind(this, value);
        }
    }
}

namespace NilFramework.CompilerServices
{
    internal static class WeakMetadata
    {
        internal static void Bind(object owner, object? target) =>
            throw new NotSupportedException("Weak GC profile required.");

        internal static object? Read(object owner) => throw new NotSupportedException("Weak GC profile required.");
    }
}

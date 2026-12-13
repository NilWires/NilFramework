// Licensed under the MIT license. See LICENSE in the repository root.
// The public surface follows nanoFramework.Runtime.Events.WeakDelegate. In nanoFramework the combined
// delegate does not keep its targets alive; here it does, as an ordinary delegate.
namespace nanoFramework.Runtime.Events
{
    /// <summary>Combines and removes event handlers.</summary>
    public static class WeakDelegate
    {
        /// <summary>Returns a delegate that calls both.</summary>
        public static global::System.Delegate Combine(global::System.Delegate a, global::System.Delegate b) => global::System.Delegate.Combine(a, b);

        /// <summary>Returns the first delegate without the second.</summary>
        public static global::System.Delegate Remove(global::System.Delegate a, global::System.Delegate b) => global::System.Delegate.Remove(a, b);
    }
}

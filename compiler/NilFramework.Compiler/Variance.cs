// Generic variance in the legacy dispatch search.
//
// A call through a variant generic interface can reach an object that implements a different instantiation of
// that interface: a call of IEnumerable<object>.GetEnumerator() on a class that implements IEnumerable<string>.
// The legacy override search (ResolveOverride in TypeSystem.cs) matches methods by exact signature and would not
// find the implementation. LegacyDispatchTarget rewrites the called method to the instantiation the receiver
// implements before that search runs. It is called only from ResolveImplementation (ResolverBridge.cs).
using System.Reflection.Metadata;

namespace NilFramework.Compiler;

public sealed partial class AotCompiler
{
    /// <summary>
    /// Returns the interface method the legacy override search should look for on <paramref name="receiver"/>.
    /// When the receiver implements the exact interface instantiation that <paramref name="target"/> belongs to,
    /// or the target is not a method of a generic interface, this is the target itself. When the receiver
    /// implements only a variance-compatible instantiation, the result is the same method re-instantiated for
    /// that interface.
    /// </summary>
    /// <param name="receiver">Concrete receiver type.</param>
    /// <param name="target">The declared method; Arguments[0] is the interface type it is called through.</param>
    private MethodModel LegacyDispatchTarget(CliType receiver, MethodModel target)
    {
        // The receiver type of the call is the interface instantiation asked for.
        var requested = target.Arguments[0];
        // Variance exists only for generic interfaces defined in the assembly.
        if (requested.Definition.IsNil || !IsInterface(requested.Definition) || requested.GenericArguments == null)
            return target;
        // Every interface the class currently inspected implements, directly or through other interfaces.
        var interfaces = new List<CliType>();
        // Decodes an entry of an interface list in the generic context of the type that lists it.
        CliType Decode(EntityHandle handle, CliType owner) =>
            handle.Kind == HandleKind.TypeReference
                ? signatures.GetTypeFromReference(metadata, (TypeReferenceHandle)handle, (byte)SignatureTypeKind.Class)
                : ResolveOwner(handle, TypeContext(owner));
        // Interfaces whose inherited interfaces are being collected; an interface that inherits itself, which
        // only cyclic metadata can express, is then not entered again.
        var visiting = new HashSet<CliType>();
        // Adds an interface and, first, all interfaces it inherits. Built-in interfaces without a definition
        // and interfaces already collected are skipped.
        void Interface(CliType type)
        {
            if (type.Definition.IsNil || interfaces.Contains(type) || !visiting.Add(type))
                return;
            foreach (
                var implementationHandle in metadata.GetTypeDefinition(type.Definition).GetInterfaceImplementations()
            )
            {
                var handle = metadata.GetInterfaceImplementation(implementationHandle).Interface;
                Interface(Decode(handle, type));
            }
            interfaces.Add(type);
        }
        // Walk from the receiver's class up through its base classes. The first class that implements the
        // requested instantiation exactly, or failing that a compatible one, decides.
        CliType? variant = null;
        for (var current = receiver; current != null && !current.Definition.IsNil; current = Parent(current))
        {
            interfaces.Clear();
            foreach (
                var implementationHandle in metadata.GetTypeDefinition(current.Definition).GetInterfaceImplementations()
            )
                Interface(Decode(metadata.GetInterfaceImplementation(implementationHandle).Interface, current));
            // Exact implementation: the ordinary search applies unchanged.
            if (interfaces.Contains(requested))
                return target;
            // Another instantiation of the same interface definition whose objects are assignable to the
            // requested one.
            variant = interfaces.FirstOrDefault(candidate =>
                candidate.Definition == requested.Definition && Accepts(requested, candidate)
            );
            if (variant != null)
                break;
        }
        if (variant == null)
            return target;
        // Re-instantiate the method for the implemented interface: same definition, signature decoded with the
        // variant's type arguments, receiver replaced by the variant.
        var context = new GenericContext(variant.GenericArguments ?? [], target.Generic.Methods);
        var signature = metadata.GetMethodDefinition(target.Handle).DecodeSignature(signatures, context);
        return target with
        {
            Signature = signature,
            Arguments = new[] { variant }.Concat(signature.ParameterTypes).ToArray(),
            Generic = context,
        };
    }
}

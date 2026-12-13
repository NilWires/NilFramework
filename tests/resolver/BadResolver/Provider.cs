using NilFramework.Compiler;

namespace NilFramework.Tests.Resolver;

// Negative test plugin only: never selected by normal builds.
public sealed class BadProvider : IMethodBindingResolverProvider
{
    public int ContractVersion => Environment.GetEnvironmentVariable("NILFRAMEWORK_TEST_RESOLVER_FAULT") == "contract" ? 1 : 2;
    public IMethodBindingResolver Create(string assembly, int maximumModules, int maximumBindings) => new BadResolver(assembly);
}
internal sealed class BadResolver(string assembly) : IMethodBindingResolver
{
    private IMethodBindingResolver? inner;
    private string Mode => Environment.GetEnvironmentVariable("NILFRAMEWORK_TEST_RESOLVER_FAULT") ?? "mismatch";
    private IMethodBindingResolver Real => inner ??= MethodResolverPlugin.Open(Environment.GetEnvironmentVariable("NILFRAMEWORK_TEST_REAL_RESOLVER")!, assembly, new CompilationLimits());
    public string Name => "negative test plugin";
    public MethodBinding Resolve(MethodBindingRequest request)
    {
        string mode = Mode;
        if (mode.StartsWith("field-") || mode.StartsWith("dispatch-")) return Real.Resolve(request);
        if (mode == "throw") throw new InvalidOperationException("injected binding failure");
        if (mode == "external") return new(0x0a000001, [], []);
        if (mode == "profile") return new(0x06000001, [new("System", SystemName:"System.Decimal")], []);
        if (mode == "arity") return new(0x06000001, [new("System", SystemName:"System.Int32")], []);
        return new(0x06000001, [], []);
    }
    public FieldBinding ResolveField(MethodBindingRequest request)
    {
        if (Mode=="field-token") return new(0x0a000001,new("System",SystemName:"System.Object"),new("System",SystemName:"System.Int32"));
        var value=Real.ResolveField(request);
        return Mode switch {
            "field-owner" => value with { Owner=new("System",SystemName:"System.Object") },
            "field-type" => value with { FieldType=new("System",SystemName:"System.Double") },
            _ => value
        };
    }
    public MethodBinding? ResolveDispatch(DispatchBindingRequest request) => Mode switch {
        "dispatch-token" => new(0x0a000001,[],[]),
        "dispatch-signature" => new(0x06000001,[],[]),
        "dispatch-missing" => null,
        _ => Real.ResolveDispatch(request)
    };
    public void Dispose() { inner?.Dispose(); }
}

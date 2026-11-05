using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace NCoreUtils;

/// <summary>
/// Enforces the intended usage of <c>NCoreUtils.SpanOwner&lt;T&gt;</c> and <c>NCoreUtils.SharedSpanOwner&lt;T&gt;</c>.
/// The only accepted form is a <c>using</c> declaration or <c>using</c> statement of a single local initialized directly
/// with <c>SpanOwner.Allocate(...)</c> or an explicit constructor call:
/// <code>
/// using var buffer = SpanOwner.Allocate&lt;byte&gt;(size);
/// using (SharedSpanOwner&lt;byte&gt; buffer = new(size)) { ... }
/// </code>
/// Owners are therefore always disposed exactly once, by the <c>using</c> that created them.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class SpanOwnerAnalyzer : DiagnosticAnalyzer
{
    private const string Category = "Usage";

    public static readonly DiagnosticDescriptor DefaultInstance = new(
        id: "NCUP0001",
        title: "Span owner must not be default-initialized",
        messageFormat: "'{0}' must not be default-initialized; use 'using var x = SpanOwner.Allocate(...)' to create an instance",
        category: Category,
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "A default span owner has no backing array: accessing its span or disposing it throws."
    );

    public static readonly DiagnosticDescriptor UsingPattern = new(
        id: "NCUP0002",
        title: "SpanOwners should follow the 'using' disposal pattern",
        messageFormat: "SpanOwners should follow the 'using' disposal pattern: {0}",
        category: Category,
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "Span owners must be created as 'using var x = SpanOwner.Allocate(...)' (or with an explicit constructor call, or in a 'using (...)' statement) so that the rented array is returned to the pool exactly once. Any other way of creating or disposing an owner may return the same array to the pool more than once or never."
    );

    public static readonly DiagnosticDescriptor EscapesScope = new(
        id: "NCUP0003",
        title: "Span owner escapes its 'using' scope",
        messageFormat: "'{0}' is disposed at the end of its 'using' scope and must not escape it by {1}",
        category: Category,
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "The rented array is returned to the pool when the 'using' scope ends; any copy that outlives the scope refers to an array that may already be used by another renter."
    );

    internal const string NotInUsing = "allocate it with 'using var x = SpanOwner.Allocate(...)'";

    internal const string NotDirectAllocation = "a 'using' owner must be initialized directly with SpanOwner.Allocate(...) or a constructor call";

    internal const string ExplicitDispose = "do not call Dispose explicitly, the owning 'using' disposes it";

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        ImmutableArray.Create(DefaultInstance, UsingPattern, EscapesScope);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(static start =>
        {
            var spanOwner = start.Compilation.GetTypeByMetadataName("NCoreUtils.SpanOwner`1");
            var sharedSpanOwner = start.Compilation.GetTypeByMetadataName("NCoreUtils.SharedSpanOwner`1");
            if (spanOwner is null && sharedSpanOwner is null)
            {
                return;
            }
            var types = new OwnerTypes(spanOwner, sharedSpanOwner, start.Compilation.GetTypeByMetadataName("NCoreUtils.SpanOwner"));
            start.RegisterOperationAction(ctx => AnalyzeDefaultValue(ctx, types), OperationKind.DefaultValue);
            start.RegisterOperationAction(ctx => AnalyzeObjectCreation(ctx, types), OperationKind.ObjectCreation);
            start.RegisterOperationAction(ctx => AnalyzeInvocation(ctx, types), OperationKind.Invocation);
            start.RegisterOperationAction(ctx => AnalyzeDeclarator(ctx, types), OperationKind.VariableDeclarator);
            start.RegisterOperationAction(ctx => AnalyzeReturn(ctx, types), OperationKind.Return);
            start.RegisterOperationAction(ctx => AnalyzeAssignment(ctx, types), OperationKind.SimpleAssignment);
        });
    }

    private sealed class OwnerTypes(INamedTypeSymbol? spanOwner, INamedTypeSymbol? sharedSpanOwner, INamedTypeSymbol? factory)
    {
        public bool IsOwner(ITypeSymbol? type)
            => type is INamedTypeSymbol { OriginalDefinition: var def }
                && (SymbolEqualityComparer.Default.Equals(def, spanOwner)
                    || SymbolEqualityComparer.Default.Equals(def, sharedSpanOwner));

        /// <summary>
        /// <c>SpanOwner.Allocate(...)</c> or an explicit (non-default) owner constructor call.
        /// </summary>
        public bool IsAllocation(IOperation? op) => op switch
        {
            IInvocationOperation invocation => IsAllocateMethod(invocation.TargetMethod),
            IObjectCreationOperation creation => IsOwner(creation.Type) && creation.Constructor is { Parameters.Length: > 0 },
            _ => false
        };

        public bool IsAllocateMethod(IMethodSymbol method)
            => method is { Name: "Allocate", IsStatic: true }
                && SymbolEqualityComparer.Default.Equals(method.ContainingType, factory)
                && IsOwner(method.ReturnType);

        /// <summary>
        /// The factory itself (<c>SpanOwner.Allocate</c>) has to create owners outside of 'using'.
        /// </summary>
        public bool IsInsideFactory(ISymbol? symbol)
        {
            for (var type = symbol?.ContainingType; type is not null; type = type.ContainingType)
            {
                if (SymbolEqualityComparer.Default.Equals(type, factory))
                {
                    return true;
                }
            }
            return false;
        }
    }

    // NCUP0001: default, default(T), parameter = default
    private static void AnalyzeDefaultValue(OperationAnalysisContext context, OwnerTypes types)
    {
        var op = context.Operation;
        if (types.IsOwner(op.Type))
        {
            context.ReportDiagnostic(Diagnostic.Create(DefaultInstance, op.Syntax.GetLocation(), op.Type!.Name));
        }
    }

    // NCUP0001: new SpanOwner<T>() -- the implicit parameterless struct constructor.
    // NCUP0002: explicit constructor call outside of 'using var x = new ...'.
    private static void AnalyzeObjectCreation(OperationAnalysisContext context, OwnerTypes types)
    {
        var op = (IObjectCreationOperation)context.Operation;
        if (!types.IsOwner(op.Type))
        {
            return;
        }
        if (op.Constructor is not { Parameters.Length: > 0 })
        {
            context.ReportDiagnostic(Diagnostic.Create(DefaultInstance, op.Syntax.GetLocation(), op.Type!.Name));
            return;
        }
        if (!types.IsInsideFactory(context.ContainingSymbol))
        {
            AnalyzeAllocation(context, types, op);
        }
    }

    // NCUP0002: SpanOwner.Allocate(...) outside of 'using var x = ...'; explicit Dispose() calls.
    private static void AnalyzeInvocation(OperationAnalysisContext context, OwnerTypes types)
    {
        var op = (IInvocationOperation)context.Operation;
        if (types.IsAllocateMethod(op.TargetMethod))
        {
            AnalyzeAllocation(context, types, op);
        }
        else if (op.TargetMethod is { Name: "Dispose", Parameters.Length: 0, IsStatic: false } && types.IsOwner(op.TargetMethod.ContainingType))
        {
            context.ReportDiagnostic(Diagnostic.Create(UsingPattern, op.Syntax.GetLocation(), ExplicitDispose));
        }
    }

    private static void AnalyzeAllocation(OperationAnalysisContext context, OwnerTypes types, IOperation allocation)
    {
        var node = allocation;
        while (node.Parent is IConversionOperation { OperatorMethod: null, IsImplicit: true } conversion)
        {
            node = conversion; // target-typed new(...) is wrapped in an implicit conversion
        }
        if (node.Parent is IVariableInitializerOperation { Parent: IVariableDeclaratorOperation declarator }
            && IsUsingDeclarator(declarator))
        {
            return; // the intended usage
        }
        // allocation nested in the initializer of a 'using' owner (e.g. a conditional): reported once by AnalyzeDeclarator
        for (var parent = allocation.Parent; parent is not null; parent = parent.Parent)
        {
            if (parent is IVariableInitializerOperation { Parent: IVariableDeclaratorOperation outer }
                && IsUsingDeclarator(outer)
                && types.IsOwner(outer.Symbol.Type))
            {
                return;
            }
        }
        context.ReportDiagnostic(Diagnostic.Create(UsingPattern, allocation.Syntax.GetLocation(), NotInUsing));
    }

    // NCUP0002: using var x = <anything but a direct allocation>;
    private static void AnalyzeDeclarator(OperationAnalysisContext context, OwnerTypes types)
    {
        var op = (IVariableDeclaratorOperation)context.Operation;
        if (!types.IsOwner(op.Symbol.Type) || !IsUsingDeclarator(op))
        {
            return;
        }
        var value = SkipConversions(op.GetVariableInitializer()?.Value);
        if (value is null || types.IsAllocation(value))
        {
            return;
        }
        if (value is IDefaultValueOperation || (value is IObjectCreationOperation creation && types.IsOwner(creation.Type)))
        {
            return; // reported as NCUP0001
        }
        context.ReportDiagnostic(Diagnostic.Create(UsingPattern, value.Syntax.GetLocation(), NotDirectAllocation));
    }

    // NCUP0003: return owner;
    private static void AnalyzeReturn(OperationAnalysisContext context, OwnerTypes types)
    {
        var op = (IReturnOperation)context.Operation;
        if (AsUsingOwnerLocal(op.ReturnedValue, types) is { } local)
        {
            context.ReportDiagnostic(Diagnostic.Create(EscapesScope, op.ReturnedValue!.Syntax.GetLocation(), local.Name, "being returned"));
        }
    }

    // NCUP0003: refParam = owner; refParam.Field = owner;
    private static void AnalyzeAssignment(OperationAnalysisContext context, OwnerTypes types)
    {
        var op = (ISimpleAssignmentOperation)context.Operation;
        if (!op.IsRef && AsUsingOwnerLocal(op.Value, types) is { } local && IsOutsideOfMethod(op.Target))
        {
            context.ReportDiagnostic(Diagnostic.Create(EscapesScope, op.Value.Syntax.GetLocation(), local.Name, "being assigned through a 'ref' or 'out' parameter"));
        }

        static bool IsOutsideOfMethod(IOperation target)
        {
            while (true)
            {
                switch (target)
                {
                    case IParameterReferenceOperation { Parameter.RefKind: RefKind.Ref or RefKind.Out }:
                        return true;
                    case IFieldReferenceOperation { Instance: { } instance }:
                        target = instance;
                        break;
                    case IPropertyReferenceOperation { Instance: { } instance }:
                        target = instance;
                        break;
                    default:
                        return false;
                }
            }
        }
    }

    private static ILocalSymbol? AsUsingOwnerLocal(IOperation? op, OwnerTypes types)
    {
        return SkipConversions(op) is ILocalReferenceOperation { Local: var local } && types.IsOwner(local.Type) && IsUsingLocal(local)
            ? local
            : null;
    }

    /// <summary>
    /// Strips non-user-defined conversions (target-typed new/default, identity). User-defined ones are the
    /// Span/ReadOnlySpan operators, which produce a different value.
    /// </summary>
    private static IOperation? SkipConversions(IOperation? op)
    {
        while (op is IConversionOperation { OperatorMethod: null } conversion)
        {
            op = conversion.Operand;
        }
        return op;
    }

    private static bool IsUsingDeclarator(IVariableDeclaratorOperation declarator)
        => declarator.Parent is IVariableDeclarationOperation { Parent: IVariableDeclarationGroupOperation { Parent: IUsingDeclarationOperation or IUsingOperation } };

    private static bool IsUsingLocal(ILocalSymbol local)
    {
        foreach (var reference in local.DeclaringSyntaxReferences)
        {
            if (reference.GetSyntax() is VariableDeclaratorSyntax { Parent: VariableDeclarationSyntax { Parent: var owner } })
            {
                switch (owner)
                {
                    case LocalDeclarationStatementSyntax { UsingKeyword.RawKind: not 0 }:
                    case UsingStatementSyntax:
                        return true;
                }
            }
        }
        return false;
    }
}

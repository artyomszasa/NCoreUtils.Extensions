using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace NCoreUtils.ObservableProperties;

internal class TypeDescriptor(string @namespace, string name, string qualifiedName)
    : IEquatable<TypeDescriptor>
{
    private static readonly SymbolDisplayFormat qualifiedFormat = new(
        globalNamespaceStyle: SymbolDisplayGlobalNamespaceStyle.Included,
        typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypesAndNamespaces,
        genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters,
        miscellaneousOptions: SymbolDisplayMiscellaneousOptions.EscapeKeywordIdentifiers
            | SymbolDisplayMiscellaneousOptions.UseSpecialTypes
            | SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier
    );

    public static TypeDescriptor FromSymbol(ITypeSymbol ty) => new(
        @namespace: ty.ContainingNamespace is { IsGlobalNamespace: false } containingNamespace
            ? containingNamespace.ToDisplayString(new(typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypesAndNamespaces))
            : string.Empty,
        name: ty.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat),
        qualifiedName: ty.ToDisplayString(qualifiedFormat)
    );

    public string Namespace { get; } = @namespace;

    public string Name { get; } = name;

    public string QualifiedName { get; } = qualifiedName;

    public TypeSyntax Syntax => ParseTypeName(QualifiedName);

    #region equality

    public static bool operator== (TypeDescriptor? a, TypeDescriptor? b)
        => a is null
            ? b is null
            : a.Equals(b);

    public static bool operator!= (TypeDescriptor? a, TypeDescriptor? b)
        => a is null
            ? b is not null
            : !a.Equals(b);

    public bool Equals([NotNullWhen(true)] TypeDescriptor? other)
        => other is not null && StringComparer.Ordinal.Equals(QualifiedName, other.QualifiedName);

    public override bool Equals([NotNullWhen(true)] object? obj)
        => Equals(obj as TypeDescriptor);

    public override int GetHashCode()
        => StringComparer.Ordinal.GetHashCode(QualifiedName);

    #endregion
}

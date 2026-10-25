using System.Collections.Immutable;
using System.Text;
using Microsoft.CodeAnalysis.Text;

namespace NCoreUtils.ObservableProperties;

[Generator(LanguageNames.CSharp)]
public class ObservableGenerator : IIncrementalGenerator
{
    private const string attributeSource = @"#nullable enable
namespace NCoreUtils
{
    internal sealed class HasObservablePropertyAttribute : System.Attribute
    {
        public System.Type? EqualityComparer { get; set; }

        public NCoreUtils.ChangeTriggerStrategy Strategy { get; set; }

        public HasObservablePropertyAttribute() { /* noop */ }
    }
}";

    private static UTF8Encoding Utf8 { get; } = new(false);

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        context.RegisterPostInitializationOutput(context => context.AddSource("HasObservablePropertyAttribute.g.cs", SourceText.From(attributeSource, Utf8)));

        IncrementalValuesProvider<PropertyDescriptor?> fields = context.SyntaxProvider.ForAttributeWithMetadataName(
            "NCoreUtils.HasObservablePropertyAttribute",
            static (node, _) => node is FieldDeclarationSyntax or VariableDeclaratorSyntax,
            (ctx, cancellationToken) =>
            {
                if (ctx.TargetSymbol is IFieldSymbol fieldSymbol && fieldSymbol.ContainingSymbol is INamedTypeSymbol host)
                {
                    var attr = ctx.Attributes.FirstOrDefault(a => a.AttributeClass?.Name == "HasObservablePropertyAttribute");
                    INamedTypeSymbol? equalityComparer = null;
                    FieldChangeTriggerStrategy strategy = FieldChangeTriggerStrategy.Default;
                    if (attr is not null)
                    {
                        equalityComparer = attr.NamedArguments.TryGetFirst("EqualityComparer", out var eq)
                            ? eq.Value as INamedTypeSymbol
                            : default;
                        strategy = attr.NamedArguments.TryGetFirst("Strategy", out var strat) && strat.Value is int istrat
                            ? (FieldChangeTriggerStrategy)istrat
                            : FieldChangeTriggerStrategy.Default;
                    }
                    return new PropertyDescriptor(
                        ownerType: TypeDescriptor.FromSymbol(host),
                        valueType: TypeDescriptor.FromSymbol(fieldSymbol.Type),
                        fieldName: fieldSymbol.Name,
                        propertyName: fieldSymbol.Name.Capitalize(),
                        equalityComparer: equalityComparer is not null
                            ? new EqualityComparerDescriptor(
                                type: TypeDescriptor.FromSymbol(equalityComparer),
                                singletonMember: equalityComparer.GetMembers().FirstOrDefault(m => m is IPropertySymbol p && p.IsStatic && p.Name == "Singleton")?.Name
                            )
                            : default,
                        strategy: strategy
                    );
                }
                return default;
            }
        );

        // var targets = fields.Collect().SelectMany((items, cancellationToken) =>
        // {
        //     return items
        //         .GroupBy(item => item.Host)
        //         .Select(g => new TargetDescriptor(
        //             g.Key,
        //             g.Select(item => new PropertyDescriptor(
        //                 ownerType: g.Key,
        //                 valueType: item.ValueType,
        //                 fieldName: item.FieldName,
        //                 propertyName: item.FieldName.Capitalize(),
        //                 equalityComparer: item.EqualityComparer,
        //                 strategy: item.Strategy
        //             )).ToImmutableArray()
        //         ));
        // });

        // context.RegisterSourceOutput(targets, (ctx, target) =>
        // {
        //     var unit = ObservableEmitter.EmitUnit(target);
        //     ctx.AddSource($"{target.Type.Name}.g.cs", unit.GetText(Utf8));
        // });

        context.RegisterSourceOutput(fields, (ctx, target) =>
        {
            if (target is null)
            {
                return;
            }
            // var unit = ObservableEmitter.EmitUnit(target);
            var unit = ObservableEmitter.EmitUnit(target.OwnerType, ImmutableArray.Create(target));
            var hintName = $"{target.OwnerType.QualifiedName.Replace("global::", "").Replace('.', '_')}_{target.PropertyName}.g.cs";
            ctx.AddSource(hintName, unit.GetText(Utf8));
        });
    }
}
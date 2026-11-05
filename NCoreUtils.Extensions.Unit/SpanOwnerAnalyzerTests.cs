using System;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Xunit;

namespace NCoreUtils.Extensions.Unit;

public class SpanOwnerAnalyzerTests
{
    private static readonly ImmutableArray<MetadataReference> References =
    [
        .. ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator)
            .Select(path => MetadataReference.CreateFromFile(path)),
        MetadataReference.CreateFromFile(typeof(SpanOwner<>).Assembly.Location)
    ];

    private static async Task<string[]> AnalyzeAsync(string body)
    {
        var source = $$"""
            using System;
            using System.Buffers;
            using NCoreUtils;

            ref struct Wrapper
            {
                public SharedSpanOwner<byte> Owner;
            }

            static class C
            {
                static void ByValue(SharedSpanOwner<byte> owner) { }
                static void ByIn(in SharedSpanOwner<byte> owner) { }
                static void BySpan(Span<byte> span) { }

                {{body}}
            }
            """;
        var compilation = CSharpCompilation.Create(
            "Test",
            [CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.Latest))],
            References,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
        );
        var errors = compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
        Assert.True(errors.Length == 0, string.Join(Environment.NewLine, errors.Select(e => e.ToString())));
        var diagnostics = await compilation
            .WithAnalyzers([new SpanOwnerAnalyzer()])
            .GetAnalyzerDiagnosticsAsync();
        Assert.All(diagnostics, d => Assert.Equal(DiagnosticSeverity.Warning, d.Severity));
        return [.. diagnostics.Select(d => d.Id).Order()];
    }

    [Theory]
    // using declaration: var / exact type, Allocate / explicit constructor (incl. target-typed)
    [InlineData("static void M() { using var o = SpanOwner.Allocate<byte>(10); }")]
    [InlineData("static void M() { using SharedSpanOwner<byte> o = SpanOwner.Allocate<byte>(10); }")]
    [InlineData("static void M() { using var o = SpanOwner.Allocate(ArrayPool<byte>.Shared, 10); }")]
    [InlineData("static void M() { using var o = new SharedSpanOwner<byte>(10); }")]
    [InlineData("static void M() { using var o = new SpanOwner<byte>(ArrayPool<byte>.Shared, 10); }")]
    [InlineData("static void M() { using SpanOwner<byte> o = new(ArrayPool<byte>.Shared, 10); }")]
    // using statement: var / exact type
    [InlineData("static void M() { using (var o = SpanOwner.Allocate<byte>(10)) { BySpan(o); } }")]
    [InlineData("static void M() { using (SharedSpanOwner<byte> o = new(10)) { BySpan(o); } }")]
    // regular usage of a properly declared owner, copies are harmless
    [InlineData("static int M() { using var o = SpanOwner.Allocate<byte>(10); o[0] = 1; BySpan(o); BySpan(o.Span); ByIn(o); ByValue(o); var copy = o; ReadOnlySpan<byte> s = o; return s.Length + o.Slice(0, 2).Length; }")]
    [InlineData("static void M() { using var o = SpanOwner.Allocate<byte>(10); ref readonly var r = ref o; BySpan(r); }")]
    public async Task NoDiagnostics(string body)
        => Assert.Empty(await AnalyzeAsync(body));

    [Theory]
    [InlineData("static void M() { SharedSpanOwner<byte> o = default; }")]
    [InlineData("static void M() { var o = default(SpanOwner<int>); }")]
    [InlineData("static void M() { var o = new SharedSpanOwner<byte>(); }")]
    [InlineData("static void M() { SpanOwner<byte> o = new(); }")]
    [InlineData("static void M() { using SpanOwner<byte> o = default; }")]
    [InlineData("static void M() { using var o = new SharedSpanOwner<byte>(); }")]
    [InlineData("static SharedSpanOwner<byte> M() => default;")]
    [InlineData("static void M() { ByValue(default); }")]
    [InlineData("static void M(SharedSpanOwner<byte> o = default) { }")]
    [InlineData("static void M() { var w = new Wrapper { Owner = default }; }")]
    public async Task DefaultInstance(string body)
        => Assert.Equal(["NCUP0001"], await AnalyzeAsync(body));

    [Theory]
    // allocation outside of 'using'
    [InlineData("static void M() { var o = SpanOwner.Allocate<byte>(10); }")]
    [InlineData("static void M() { var o = new SharedSpanOwner<byte>(10); }")]
    [InlineData("static void M() { SharedSpanOwner<byte> o; o = SpanOwner.Allocate<byte>(10); }")]
    [InlineData("static void M() { ByValue(SpanOwner.Allocate<byte>(10)); }")]
    [InlineData("static void M() { BySpan(SpanOwner.Allocate<byte>(10)); }")]
    [InlineData("static void M() { BySpan(new SharedSpanOwner<byte>(10)); }")]
    [InlineData("static SharedSpanOwner<byte> M() => SpanOwner.Allocate<byte>(10);")]
    [InlineData("static void M() { var w = new Wrapper { Owner = new(10) }; }")]
    [InlineData("static void M() { using (SpanOwner.Allocate<byte>(10)) { } }")]
    // 'using' owner not initialized directly by an allocation
    [InlineData("static void M() { using var o = SpanOwner.Allocate<byte>(10); using var o2 = o; }")]
    [InlineData("static void M(bool c) { using var o = c ? SpanOwner.Allocate<byte>(10) : SpanOwner.Allocate<byte>(20); }")]
    [InlineData("static void M(bool c) { using SharedSpanOwner<byte> o = c ? new(10) : new(20); }")]
    [InlineData("static void M(Wrapper w) { using var o = w.Owner; }")]
    [InlineData("static void M(SharedSpanOwner<byte> p) { using (var o = p) { } }")]
    // explicit Dispose
    [InlineData("static void M(SharedSpanOwner<byte> p) { p.Dispose(); }")]
    [InlineData("static void M(Wrapper w) { w.Owner.Dispose(); }")]
    public async Task UsingPattern(string body)
        => Assert.Equal(["NCUP0002"], await AnalyzeAsync(body));

    [Fact]
    public async Task UsingPatternReportsEachViolation()
        => Assert.Equal(
            ["NCUP0002", "NCUP0002"],
            await AnalyzeAsync("static void M() { var o = SpanOwner.Allocate<byte>(10); try { } finally { o.Dispose(); } }")
        );

    [Fact]
    public async Task ExplicitDisposeOfUsingOwner()
        => Assert.Equal(
            ["NCUP0002"],
            await AnalyzeAsync("static void M() { using var o = SpanOwner.Allocate<byte>(10); o.Dispose(); }")
        );

    [Theory]
    [InlineData("static SharedSpanOwner<byte> M() { using var o = SpanOwner.Allocate<byte>(10); return o; }")]
    [InlineData("static SharedSpanOwner<byte> M() { using (var o = SpanOwner.Allocate<byte>(10)) { return o; } }")]
    [InlineData("static void M(out SharedSpanOwner<byte> r) { using var o = SpanOwner.Allocate<byte>(10); r = o; }")]
    [InlineData("static void M(ref Wrapper w) { using var o = SpanOwner.Allocate<byte>(10); w.Owner = o; }")]
    public async Task EscapesScope(string body)
        => Assert.Equal(["NCUP0003"], await AnalyzeAsync(body));
}

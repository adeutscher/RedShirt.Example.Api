using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using System.Collections.Immutable;

namespace RedShirt.Example.Api.DataStores.Analyzers.DapperMySql.Generation.UnitTests.Support;

/// <summary>
///     Runs <see cref="ServiceGenerator" /> over DTO source and compiles the result, the way a data store project does.
/// </summary>
internal static class GeneratorHarness
{
    /// <summary>
    ///     Data store projects enable implicit usings, and generated code relies on them (Guid, Math, LINQ).
    /// </summary>
    private const string ImplicitUsings = """
                                          global using System;
                                          global using System.Collections.Generic;
                                          global using System.Linq;
                                          global using System.Threading;
                                          global using System.Threading.Tasks;
                                          """;

    private static readonly Lazy<ImmutableArray<MetadataReference>> References = new(() =>
    {
        // The test app's trusted platform assemblies are the framework plus every project this one references, which is
        // what generated code compiles against.
        var paths = ((string) AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator);
        return [..paths.Select(path => (MetadataReference) MetadataReference.CreateFromFile(path))];
    });

    public static GeneratorResult Run(string dtoSource)
    {
        var parseOptions = new CSharpParseOptions(LanguageVersion.Preview);
        var compilation = CSharpCompilation.Create("GeneratorUnderTest",
            [
                CSharpSyntaxTree.ParseText(ImplicitUsings, parseOptions),
                CSharpSyntaxTree.ParseText(dtoSource, parseOptions)
            ],
            References.Value,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,
                nullableContextOptions: NullableContextOptions.Enable));

        GeneratorDriver driver = CSharpGeneratorDriver.Create([new ServiceGenerator().AsSourceGenerator()],
            parseOptions: parseOptions);
        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out var output, out var generatorDiagnostics);

        var runResult = driver.GetRunResult();
        var generated = string.Join("\n", runResult.Results
            .SelectMany(result => result.GeneratedSources)
            .Select(source => source.SourceText.ToString()));

        return new GeneratorResult(
            generated,
            generatorDiagnostics.AddRange(runResult.Results.SelectMany(result => result.Diagnostics)).Distinct()
                .ToImmutableArray(),
            output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToImmutableArray(),
            runResult.Results.Select(result => result.Exception).OfType<Exception>().ToImmutableArray());
    }
}

/// <param name="Source">Every generated file, joined.</param>
/// <param name="GeneratorDiagnostics">Diagnostics the generator reported.</param>
/// <param name="CompileErrors">Errors compiling the DTOs together with the generated code.</param>
/// <param name="Exceptions">Exceptions the generator threw (it should report diagnostics instead).</param>
internal sealed record GeneratorResult(
    string Source,
    ImmutableArray<Diagnostic> GeneratorDiagnostics,
    ImmutableArray<Diagnostic> CompileErrors,
    ImmutableArray<Exception> Exceptions)
{
    /// <summary>
    ///     Fails with the compiler's messages, so a broken generator shows what it got wrong.
    /// </summary>
    public void AssertCompiles()
    {
        Assert.Empty(Exceptions);
        Assert.Empty(GeneratorDiagnostics);
        Assert.True(CompileErrors.IsEmpty,
            string.Join("\n", CompileErrors.Select(error => error.ToString())) + "\n\n" + Source);
    }
}

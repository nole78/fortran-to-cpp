using Antlr4.Runtime;
using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.CodeGen.Generation;
using Fortran2Cpp.Core.Diagnostics;
using Fortran2Cpp.Core.Grammar;
using Fortran2Cpp.Core.Parsing;
using Fortran2Cpp.Core.Semantics;

namespace Fortran2Cpp.Core;

public sealed record FrontendResult(CompilationUnit? Ast, SemanticModel? Model, DiagnosticBag Diagnostics);

public sealed record AiNameChange(string UnitName, string From, string To);

public sealed record TranspileResult(
    DiagnosticBag Diagnostics,
    string? Cpp,
    IReadOnlyList<AiNameChange>? NameChanges = null);

public sealed class Transpiler
{
    public static FrontendResult Analyze(string source, string file)
    {
        var diag = new DiagnosticBag();
        try
        {
            var tree = ParseSource(source, file, diag);
            if (diag.HasErrors)
                return new FrontendResult(null, null, diag);   // a broken parse tree is not processed further

            var ast = (CompilationUnit)new AstBuilder(file, diag).Visit(tree);
            UnsupportedDetector.Check(ast, diag);
            var model = new SemanticAnalyzer(diag).Analyze(ast);
            return new FrontendResult(ast, model, diag);
        }
        catch (Exception ex)   // a bug in the tool itself, not in the user's code
        {
            diag.Error(DiagnosticCodes.InternalError, $"Internal tool error: {ex.Message}", SourceSpan.None);
            return new FrontendResult(null, null, diag);
        }
    }

    public static TranspileResult Run(string path) =>
        RunCoreAsync(File.ReadAllText(path), Path.GetFileName(path), nameSuggester: null, CancellationToken.None)
            .GetAwaiter().GetResult();

    public static Task<TranspileResult> RunAsync(
        string path, INameSuggester? nameSuggester, CancellationToken cancellationToken = default) =>
        RunPathAsync(path, nameSuggester, cancellationToken);

    public static Task<TranspileResult> RunAsync(
        string source, string file, INameSuggester? nameSuggester, CancellationToken cancellationToken = default) =>
        RunCoreAsync(source, file, nameSuggester, cancellationToken);

    private static async Task<TranspileResult> RunPathAsync(
        string path, INameSuggester? nameSuggester, CancellationToken cancellationToken)
    {
        var source = await File.ReadAllTextAsync(path, cancellationToken);
        return await RunCoreAsync(source, Path.GetFileName(path), nameSuggester, cancellationToken);
    }

    private static async Task<TranspileResult> RunCoreAsync(
        string source, string file, INameSuggester? nameSuggester, CancellationToken cancellationToken)
    {
        var front = Analyze(source, file);
        if (front.Ast is null || front.Model is null)
            return new TranspileResult(front.Diagnostics, null);

        var names = CppNameMap.Build(front.Model);
        var nameChanges = new List<AiNameChange>();

        if (nameSuggester is not null)
        {
            foreach (var unit in front.Model.Units.SelectMany(Flatten))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var suggestions = await nameSuggester.SuggestAsync(front.Model, unit, names, cancellationToken);
                // A function result changes its name only together with the function, so it has no line of its own
                var renamable = unit.Variables.Where(v => v.Kind != VariableKind.FunctionResult).Cast<Symbol>().ToList();
                if (unit.Kind != UnitKind.Program) renamable.Insert(0, unit);

                var before = renamable.ToDictionary(symbol => symbol, names.Get);
                NameValidator.Validate(unit, suggestions, names);

                foreach (var symbol in renamable)
                {
                    var after = names.Get(symbol);
                    if (before[symbol] != after)
                        nameChanges.Add(new AiNameChange(unit.Name, before[symbol], after));
                }
            }
        }

        string? cpp = null;
        try
        {
            // Generate itself returns null if the diagnostics do not allow generation
            cpp = new CodeGenerator(front.Diagnostics, front.Model, front.Ast, names).Generate();
        }
        catch (InvalidOperationException ex)   // the model does not match the AST: a bug in the tool, not in the user's code
        {
            front.Diagnostics.Error(DiagnosticCodes.InternalError, $"Internal tool error: {ex.Message}", SourceSpan.None);
        }

        return new TranspileResult(front.Diagnostics, cpp, nameChanges);
    }

    private static IEnumerable<UnitSymbol> Flatten(UnitSymbol unit)
    {
        yield return unit;
        foreach (var inner in unit.Internal)
            foreach (var nested in Flatten(inner))
                yield return nested;
    }

    private static Antlr4.Runtime.Tree.IParseTree ParseSource(string source, string file, DiagnosticBag diag)
    {
        if (!source.EndsWith('\n')) source += "\n";

        var listener = new SyntaxErrorListener(diag, file);

        var lexer = new FortranLexer(new AntlrInputStream(source));
        lexer.RemoveErrorListeners();
        lexer.AddErrorListener(listener);

        var parser = new FortranParser(new CommonTokenStream(lexer));
        parser.RemoveErrorListeners();
        parser.AddErrorListener(listener);

        return parser.compilationUnit();
    }
}

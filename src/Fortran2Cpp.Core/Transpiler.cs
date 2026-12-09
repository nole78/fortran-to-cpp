using Antlr4.Runtime;
using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.CodeGen.Generation;
using Fortran2Cpp.Core.Diagnostics;
using Fortran2Cpp.Core.Grammar;
using Fortran2Cpp.Core.Parsing;
using Fortran2Cpp.Core.Semantics;

namespace Fortran2Cpp.Core;

public sealed record FrontendResult(CompilationUnit? Ast, SemanticModel? Model, DiagnosticBag Diagnostics);

public sealed record TranspileResult(DiagnosticBag Diagnostics, string? Cpp);

public sealed class Transpiler
{
    public static FrontendResult Analyze(string source, string file)
    {
        var diag = new DiagnosticBag();
        try
        {
            var tree = ParseSource(source, file, diag);
            if (diag.HasErrors)
                return new FrontendResult(null, null, diag);   // pokvaren parse stablo se ne gradi dalje

            var ast = (CompilationUnit)new AstBuilder(file, diag).Visit(tree);
            UnsupportedDetector.Check(ast, diag);
            var model = new SemanticAnalyzer(diag).Analyze(ast);
            return new FrontendResult(ast, model, diag);
        }
        catch (Exception ex)   // greška u samom alatu, ne u korisnikovom kodu
        {
            diag.Error(DiagnosticCodes.InternalError, $"Interna greška alata: {ex.Message}", SourceSpan.None);
            return new FrontendResult(null, null, diag);
        }
    }

    public static TranspileResult Run(string path)
    {
        var front = Analyze(File.ReadAllText(path), Path.GetFileName(path));
        if (front.Ast is null || front.Model is null)
            return new TranspileResult(front.Diagnostics, null);

        // Deterministička imena. Kasnije (--ai-names) ovde predlozi modela prolaze NameValidator.
        var names = CppNameMap.Build(front.Model);

        string? cpp = null;
        try
        {
            // Generate sam vraća null ako dijagnostike ne dozvoljavaju generisanje
            cpp = new CodeGenerator(front.Diagnostics, front.Model, front.Ast, names).Generate();
        }
        catch (InvalidOperationException ex)   // model nije saglasan sa AST-om: greška u alatu, ne u korisnikovom kodu
        {
            front.Diagnostics.Error(DiagnosticCodes.InternalError, $"Interna greška alata: {ex.Message}", SourceSpan.None);
        }

        return new TranspileResult(front.Diagnostics, cpp);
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

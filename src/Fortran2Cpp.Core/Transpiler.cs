using Antlr4.Runtime;
using Fortran2Cpp.Core.Grammar;
using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.Diagnostics;
using Fortran2Cpp.Core.Parsing;
using Fortran2Cpp.Core.Semantics;
using Fortran2Cpp.Core.CodeGen;

namespace Fortran2Cpp.Core;

public sealed record FrontendResult(CompilationUnit? Ast, SemanticModel? Model, DiagnosticBag Diagnostics);

public sealed record TranspileResult(DiagnosticBag Diagnostics, string? Cpp);

public static class Transpiler
{
    public static FrontendResult Analyze(string source, string file)
    {
        var diag = new DiagnosticBag();
        try
        {
            var tree = ParseSource(source, file, diag);
            if (diag.HasErrors) 
                return new FrontendResult(null, null, diag);

            var ast = (CompilationUnit)new AstBuilder(file, diag).Visit(tree);
            UnsupportedDetector.Check(ast, diag);
            var model = new SemanticAnalyzer(diag).Analyze(ast);
            return new FrontendResult(ast, model, diag);
        }
        catch (Exception ex)
        {
            diag.Error(DiagnosticCodes.InternalError,
                $"Internal error: {ex.Message}",
                SourceSpan.None);
            return new FrontendResult(null, null, diag);
        }
    }

    public static TranspileResult Run(string path)
    {
        var front = Analyze(File.ReadAllText(path), Path.GetFileName(path));
        if (!front.Diagnostics.CanGenerate || front.Ast is null || front.Model is null)
            return new TranspileResult(front.Diagnostics, null);

        try
        {
            var codeGenerator = new CodeGenerator(front.Diagnostics, front.Model, front.Ast);
            var content = codeGenerator.Generate();
            return new TranspileResult(front.Diagnostics, content);
        }
        catch (Exception ex)
        {
            front.Diagnostics.Error(DiagnosticCodes.InternalError,
                $"Internal error while generating the code: {ex.Message}", SourceSpan.None);
            return new TranspileResult(front.Diagnostics, null);
        }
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

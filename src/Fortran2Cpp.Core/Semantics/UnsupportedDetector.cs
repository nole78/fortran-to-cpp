using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.Diagnostics;

namespace Fortran2Cpp.Core.Semantics;

public static class UnsupportedDetector
{
    private static readonly HashSet<string> KnownUnsupported =
    [
        "goto", "go", "common", "equivalence", "format", "data", "save", "external", "intrinsic",
        "namelist", "entry", "pause", "assign", "allocate", "deallocate", "nullify", "type",
        "interface", "select", "case", "where", "forall", "open", "close", "inquire", "rewind",
        "backspace", "endfile", "flush", "use", "module", "block", "associate", "dimension",
        "complex", "optional", "pointer", "target", "allocatable", "private", "public",
    ];

    public static void Check(CompilationUnit unit, DiagnosticBag diag)
    {
        foreach (var u in unit.Units)
            CheckUnit(u, diag);
    }

    private static void CheckUnit(ProgramUnit unit, DiagnosticBag diag)
    {
        foreach (var decl in unit.Decls.OfType<TypeDecl>())
            foreach (var attr in decl.Attributes.OfType<GenericAttr>())
                diag.Unsupported(DiagnosticCodes.UnsupportedStatement,
                    "Declaration attributes are not supported in phase 1",
                    attr.Span);

        foreach (var stmt in unit.Body)
            CheckStatement(stmt, diag);

        // Otherwise e.g. "integer, save :: n" in an internal procedure would be silently lost
        foreach (var inner in unit.Contains)
            CheckUnit(inner, diag);
    }

    private static void CheckStatement(Stmt stmt,DiagnosticBag diag)
    {
        switch(stmt)
        {
            case UnsupportedStmt u:
                ReportUnsupported(u, diag);
                break;
            case IfStmt i:
                foreach (var branch in i.Branches)
                    foreach (var s in branch.Body) CheckStatement(s, diag);
                if (i.Else is { } els)
                    foreach (var s in els) CheckStatement(s, diag);
                break;
            case DoLoop d:
                foreach (var s in d.Body) CheckStatement(s, diag);
                break;
            case DoWhile w:
                foreach (var s in w.Body) CheckStatement(s, diag);
                break;
            case DoInfinite di:
                foreach (var s in di.Body) CheckStatement(s, diag);
                break;
        }
    }

    private static void ReportUnsupported(UnsupportedStmt unsupported, DiagnosticBag diag)
    {
        var keyword = unsupported.Keyword.ToLowerInvariant();

        //This one's a special case, you can declare parameters either with parameter (m=5) or
        //integer, parameter :: m = 5, only the latter is currently supported
        if (keyword == "parameter")
        {
            diag.Unsupported(DiagnosticCodes.UnsupportedStatement,
                "PARAMETER statement isn't supported; use 'integer, parameter :: m = 5'", unsupported.Span);
            return;
        }

        //First part of the if is for labels, unsupported currently
        if (keyword.Length > 0 && keyword.All(char.IsDigit) || KnownUnsupported.Contains(keyword))
        {
            diag.Unsupported(DiagnosticCodes.UnsupportedStatement,
                $"Statement {unsupported.Text.Trim()} isn't currently supported",
                unsupported.Span);
            return;
        }

        //Keyword isn't a known statement, supported or not, therefore it is a syntax error
        diag.Error(DiagnosticCodes.SyntaxError,
            $"Unknown statement: '{unsupported.Text.Trim()}'.", unsupported.Span);
    }
}

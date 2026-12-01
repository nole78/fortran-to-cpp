using System;
using System.Collections.Immutable;
using System.Globalization;
using Fortran2Cpp.Core.Diagnostics;
using Fortran2Cpp.Core.Ast;

namespace Fortran2Cpp.Core.Semantics;

public sealed partial class SemanticAnalyzer
{
    private readonly DiagnosticBag _diagnostic;
    private readonly SemanticModelBuilder _model = new();
    private List<UnitSymbol> _topLevel = [];

    public SemanticAnalyzer(DiagnosticBag diagnostic) => _diagnostic = diagnostic;

    public SemanticModel Analyze(CompilationUnit unit)
    {
        // All units first
        var symbols = new List<(ProgramUnit Node, UnitSymbol Symbol)>();
        foreach (var node in unit.Units)
            DeclareRecursively(node, host: null, symbols);

        _topLevel = symbols.Where(s => s.Symbol.Host is null)
                       .Select(s => s.Symbol)
                       .ToList();

        foreach (var (node, symbol) in symbols)
            AnalyzeDeclarations(node, symbol);

        foreach (var (node, symbol) in symbols)   // novo
            AnalyzeBody(node, symbol);

        return _model.Build();
    }
}

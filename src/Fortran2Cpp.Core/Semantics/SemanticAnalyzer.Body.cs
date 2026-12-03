using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.Diagnostics;

namespace Fortran2Cpp.Core.Semantics;

public sealed partial class SemanticAnalyzer
{
    private void AnalyzeBody(ProgramUnit node, UnitSymbol unit)
    {
        AnalyzeDeclarationExpressions(node, unit);

        foreach (var stmt in node.Body)
            VisitStmt(stmt, unit, loopDepth: 0);
    }

    //Analizes the expressions inside declarations, array bounds, string lengths... 
    private void AnalyzeDeclarationExpressions(ProgramUnit node, UnitSymbol unit)
    {
        foreach (var decl in node.Decls.OfType<TypeDecl>())
        {
            foreach (var attr in decl.Attributes.OfType<DimensionAttr>())
                AnalyzeDims(attr.Dims, unit);

            if (decl.Type.Length?.Value is { } typeLen) AnalyzeExpr(typeLen, unit);

            foreach (var entity in decl.Entities)
            {
                AnalyzeDims(entity.Dims, unit);
                if (entity.Length?.Value is { } len) AnalyzeExpr(len, unit);
                if (entity.Init is { } init) CheckInitializer(entity, init, unit);
            }
        }
    }

    private void CheckInitializer(EntityDecl entity, Expr init, UnitSymbol unit)
    {
        var initType = AnalyzeExpr(init, unit);

        if (unit.Lookup(entity.Name) is not { } variable)
            return;

        if (!AssignCompatible(variable.Type, initType))
            _diagnostic.Error(DiagnosticCodes.TypeMismatch,
                $"Can't initialize '{entity.Name}' ({Describe(variable.Type)}) with {Describe(initType)}.",
                init.Span);
    }

    private void AnalyzeDims(System.Collections.Immutable.ImmutableArray<DimSpec> dims, UnitSymbol unit)
    {
        if (dims.IsDefaultOrEmpty) return;
        foreach (var d in dims)
        {
            if (d.Lower is { } lo) AnalyzeExpr(lo, unit);
            if (d.Upper is { } up) AnalyzeExpr(up, unit);
        }
    }

    private void VisitStmt(Stmt stmt, UnitSymbol unit, int loopDepth)
    {
        switch (stmt)
        {
            case Assignment a:
                CheckAssignment(a, unit);
                break;

            case CallStmt c:
                CheckCall(c, unit);
                break;

            case IfStmt i:
                foreach (var branch in i.Branches)
                {
                    RequireLogical(branch.Condition, AnalyzeExpr(branch.Condition, unit));
                    foreach (var s in branch.Body) VisitStmt(s, unit, loopDepth);
                }
                if (i.Else is { } els)
                    foreach (var s in els) VisitStmt(s, unit, loopDepth);
                break;

            case DoLoop d:
                var loopVar = UseName(unit, d.Var, d.Span);
                _model.Bind(d, loopVar);
                CheckWritable(loopVar, d.Span);
                if (!loopVar.Type.IsNumeric || loopVar.Type.IsArray)
                    Mismatch($"Variable from loop '{d.Var}' must be a numeric scalar.", d.Span);
                RequireNumericScalar(d.Start, AnalyzeExpr(d.Start, unit), "start of the loop");
                RequireNumericScalar(d.End, AnalyzeExpr(d.End, unit), "end of the loop");
                if (d.Step is { } step) RequireNumericScalar(step, AnalyzeExpr(step, unit), "loop step");
                foreach (var s in d.Body) VisitStmt(s, unit, loopDepth + 1);
                break;

            case DoWhile w:
                RequireLogical(w.Condition, AnalyzeExpr(w.Condition, unit));
                foreach (var s in w.Body) VisitStmt(s, unit, loopDepth + 1);
                break;

            case DoInfinite di:
                foreach (var s in di.Body) VisitStmt(s, unit, loopDepth + 1);
                break;

            case PrintStmt p:
                foreach (var item in p.Items) AnalyzeExpr(item, unit);
                break;

            case ReadStmt r:
                foreach (var target in r.Targets)
                {
                    AnalyzeExpr(target, unit);
                    CheckWritable(target, unit, r.Span);
                }
                break;

            case StopStmt { Code: { } code }:
                var codeType = AnalyzeExpr(code, unit);
                if (codeType.IsArray || codeType.Base is not (BaseType.Integer or BaseType.Character))
                    Mismatch($"Code in 'stop' must be a whole number or string, but got {Describe(codeType)}.", code.Span);
                break;

            case ExitStmt or CycleStmt when loopDepth == 0:
                _diagnostic.Error(DiagnosticCodes.ExitOutsideLoop,
                    "'exit' and 'cycle' must be inside a loop.", stmt.Span);
                break;
            case ReturnStmt:
                if (unit.Kind == UnitKind.Program)
                    _diagnostic.Error(DiagnosticCodes.ReturnInMainProgram, "RETURN is not allowed in main", stmt.Span);
                break;

                // ExitStmt, CycleStmt (in a loop), ReturnStmt, UnsupportedStmt: don't have statements
        }
    }

    //Statement checks
    private void CheckAssignment(Assignment a, UnitSymbol unit)
    {
        var target = AnalyzeExpr(a.Target, unit);
        var value = AnalyzeExpr(a.Value, unit);

        if (!CheckWritable(a.Target, unit, a.Span))
            return;

        if (!AssignCompatible(target, value))
            Mismatch($"Can't assign {Describe(value)} to variable whose type is {Describe(target)}.", a.Span);
    }

    /// <summary>The goal of an assignment or reading must be a varibale which can be changed</summary>
    private bool CheckWritable(Expr target, UnitSymbol unit, SourceSpan where)
    {
        var name = target switch
        {
            NameExpr n => n.Name,
            NameOrCall nc => nc.Name,
            _ => null,
        };

        if (name is null || ResolveVariable(unit, name) is not { } v)
        {
            Mismatch("Left from '=' (or inside a 'read') has to be a variable.", where);
            return false;
        }
        return CheckWritable(v, where);
    }

    private bool CheckWritable(VariableSymbol v, SourceSpan where)
    {
        if (v.Kind == VariableKind.NamedConstant)
        {
            _diagnostic.Error(DiagnosticCodes.AssignToParameter,
                $"'{v.Name}' is a constant (parameter) and cannot be changed.", where);
            return false;
        }
        if (v.Intent == Intent.In)
        {
            _diagnostic.Error(DiagnosticCodes.AssignToIntentIn,
                $"'{v.Name}' is declared with intent(in) and cannot be changed.", where);
            return false;
        }
        return true;
    }

    private void CheckCall(CallStmt c, UnitSymbol unit)
    {
        var argTypes = c.Args.Select(arg => AnalyzeExpr(arg, unit)).ToList();
        var callee = FindUnit(unit, c.Name, UnitKind.Subroutine);

        if (callee is null)
        {
            _diagnostic.Unsupported(DiagnosticCodes.UnsupportedStatement,
                $"Call of a subunit '{c.Name}' which isn't in this file is not supported in phase 1.", c.Span);
            return;
        }

        _model.Bind(c, callee);
        CheckArguments(callee, argTypes, c.Span);
    }
}
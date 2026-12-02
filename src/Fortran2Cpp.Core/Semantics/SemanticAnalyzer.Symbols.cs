using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.Diagnostics;

namespace Fortran2Cpp.Core.Semantics;

public sealed partial class SemanticAnalyzer
{
    private static bool IsImplicitNone(UnitSymbol unit) =>
        unit.Node.Decls.OfType<ImplicitNone>().Any()
        || (unit.Host is not null && IsImplicitNone(unit.Host));

    //Searching for a variable through units
    //Note that internal procedures see varibles that are in their host procedures
    private static VariableSymbol? ResolveVariable(UnitSymbol unit, string name)
    {
        for (var scope = unit; scope is not null; scope = scope.Host)
            if (scope.Lookup(name) is { } s) return s;
        return null;
    }

    private static BaseType ImplicitBase(string name) =>
        name[0] is >= 'i' and <= 'n' ? BaseType.Integer : BaseType.Real;

    private VariableSymbol DeclareImplicit(UnitSymbol unit, string name, VariableKind kind, SourceSpan where)
    {
        if (IsImplicitNone(unit))
            _diagnostic.Error(DiagnosticCodes.UndeclaredName,
                $"'{name}' isn't declared while implicit none is present.", where);
        else
            _diagnostic.Info(DiagnosticCodes.ImplicitlyTyped,
                $"'{name}' is implicitly typed.", where);

        return _model.DeclareVariable(unit, name, new FortranType(ImplicitBase(name), []),
            kind, isImplicitlyTyped: true, declaredAt: where);
    }

    private void DeclareFunctionResult(UnitSymbol unit, Function f)
    {
        var name = f.ResultName ?? f.Name;

        if (f.Prefix is null)
        {
            DeclareImplicit(unit, name, VariableKind.FunctionResult, f.Span);
            return;
        }

        var type = new FortranType(MapBase(unit, f.Prefix), [], CharLengthOf(f.Prefix, null));
        _model.DeclareVariable(unit, name, type, VariableKind.FunctionResult, declaredAt: f.Span);
    }

    /// <summary>Varible in a unit or host, if not declared, it's implicit</summary>
    private VariableSymbol UseName(UnitSymbol unit, string name, SourceSpan where) =>
        ResolveVariable(unit, name) ?? DeclareImplicit(unit, name, VariableKind.Local, where);

    private static bool IsNumericBase(BaseType b) => b is BaseType.Integer or BaseType.Real or BaseType.DoublePrecision;

    /// <summary>Integer &lt; Real &lt; DoublePrecision.</summary>
    internal static BaseType Promote(BaseType a, BaseType b) => Math.Max(Order(a), Order(b)) switch
    {
        0 => BaseType.Integer,
        1 => BaseType.Real,
        _ => BaseType.DoublePrecision,
    };

    private static int Order(BaseType b) => b switch
    {
        BaseType.Integer => 0,
        BaseType.Real => 1,
        _ => 2,
    };

    private static bool AssignCompatible(FortranType target, FortranType value)
    {
        var baseOk = (target.IsNumeric && value.IsNumeric) || target.Base == value.Base;
        var shapeOk = value.IsArray ? target.Rank == value.Rank : true;
        return baseOk && shapeOk;
    }

    private void RequireLogical(Expr e, FortranType t)
    {
        if (t.Base != BaseType.Logical || t.IsArray)
            Mismatch($"Condition must be a logical scalar, but got {Describe(t)}.", e.Span);
    }

    private void RequireNumericScalar(Expr e, FortranType t, string what)
    {
        if (!t.IsNumeric || t.IsArray)
            Mismatch($"{char.ToUpper(what[0])}{what[1..]} must be a numeric scalar, but got {Describe(t)}.", e.Span);
    }

    private void Mismatch(string message, SourceSpan where) =>
        _diagnostic.Error(DiagnosticCodes.TypeMismatch, message, where);

    private static string Describe(FortranType t)
    {
        var name = t.Base switch
        {
            BaseType.Integer => "integer",
            BaseType.Real => "real",
            BaseType.DoublePrecision => "double precision",
            BaseType.Logical => "logical",
            _ => "character",
        };
        return t.IsArray ? $"{name} (array, rang {t.Rank})" : name;
    }
}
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

    public SemanticAnalyzer(DiagnosticBag diagnostic) => _diagnostic = diagnostic;

    public SemanticModel Analyze(CompilationUnit unit)
    {
        // All units first
        var symbols = new List<(ProgramUnit Node, UnitSymbol Symbol)>();
        foreach (var node in unit.Units)
            DeclareRecursively(node, host: null, symbols);

        foreach(var (node, symbol) in symbols)
        {
            AnalyzeDeclarations(node, symbol);
            //AnalyzeBody(); - next issue
        }

        return _model.Build();
    }

    //Declarations

    private void DeclareRecursively(ProgramUnit node, UnitSymbol? host, List<(ProgramUnit, UnitSymbol)> all)
    {
        var symbol = _model.DeclareUnit(node, host);
        all.Add((node, symbol));
        foreach (var inner in node.Contains)
            DeclareRecursively(inner, symbol, all);
    }

    private void AnalyzeDeclarations(ProgramUnit node, UnitSymbol unit)
    {
        foreach (var decl in node.Decls)
        {
            switch(decl)
            {
                case TypeDecl td:
                    foreach (var entity in td.Entities)
                        DeclareEntity(node, unit, td, entity);
                    break;
                //This is from an older version of Fortran and is therefore not supported in this version of the transpiler
                case ParameterStmt ps:
                    _diagnostic.Unsupported(DiagnosticCodes.UnsupportedStatement,
                        "Naredba 'parameter (...)' nije podržana u fazi 1; koristite 'integer, parameter :: n = 5'.",
                        ps.Span);
                    break;
            }
        }

        //Parameters without a declaration
        if(node is Procedure p)
        {
            foreach (var name in p.Params.Where(n => unit.Lookup(n) == null))
                DeclareImplicit(unit, name, VariableKind.Dummy, node.Span);
        }

        if(node is Function f && unit.Lookup(f.ResultName ?? f.Name) == null)
            DeclareFunctionResult(unit, f);
    }

    private void DeclareEntity(ProgramUnit node, UnitSymbol unit, TypeDecl decl, EntityDecl entity)
    {
        //Is the variable already declared?
        if(unit.Lookup(entity.Name) != null)
        {
            _diagnostic.Error(DiagnosticCodes.DuplicateDeclaration,
                $"'{entity.Name}' is already declared in '{unit.Name}'",
                entity.Span);
            return;
        }

        //Setting the variables kind
        var isParameter = decl.Attributes.OfType<ParameterAttr>().Any();
        var isDummy = node is Procedure p && p.Params.Contains(entity.Name);
        var isResult = node is Function f && entity.Name == (f.ResultName ?? f.Name);

        var kind = isDummy ? VariableKind.Dummy
                 : isResult ? VariableKind.FunctionResult
                 : isParameter ? VariableKind.NamedConstant
                 : VariableKind.Local;

        //Checking the intent
        var intent = decl.Attributes.OfType<IntentAttr>().FirstOrDefault()?.Intent;

        //Type + dimensions
        //Dimensions defined besides the name have priority
        var dimSpecs = !entity.Dims.IsDefaultOrEmpty
            ? entity.Dims
            : decl.Attributes.OfType<DimensionAttr>().FirstOrDefault()?.Dims ?? [];

        var type = new FortranType(
            MapBase(unit, decl.Type),
            BuildDims(dimSpecs, entity.Span),
            CharLengthOf(decl.Type, entity));

        object? constant = null;
        if (isParameter)
        {
            constant = entity.Init is null ? null : TryEvalConstant(unit, entity.Init);
            if (constant is null)
                _diagnostic.Error(DiagnosticCodes.NonConstantParameter,
                    $"Constant value '{entity.Name}' isn't a constant expression.", entity.Span);
        }

        var symbol = _model.DeclareVariable(unit, entity.Name, type, kind, intent,
            isImplicitlyTyped: false, initializer: entity.Init,
            constantValue: constant, declaredAt: entity.Span);
        _model.Bind(entity, symbol);
    }

    //Maps types such as real(8) and real(wp) to double precision,
    //and real(4) to real, everything else is a F2C3002
    private BaseType MapBase(UnitSymbol unit, TypeSpec t)
    {
        if (t.Kind == null) return t.Base;

        long? k = KindValue(unit, t.Kind);

        switch (t.Base, k)
        {
            case (BaseType.Real, 4): return BaseType.Real;
            case (BaseType.Real, 8): return BaseType.DoublePrecision;
            case (BaseType.Integer, 4): return BaseType.Integer;
        }

        _diagnostic.Unsupported(DiagnosticCodes.UnsupportedKind,
            "Kind is not supported in phase 1", t.Span);
        return t.Base;
    }

    private long? KindValue(UnitSymbol unit, Expr? kind)
    {
        // real(8): kind is a number
        if (kind is IntLiteral literal)
            return literal.Value;

        // real(wp): kind is actually a name, so we need to find what value is behind that name
        if (kind is NameExpr name)
        {
            var variable = ResolveVariable(unit, name.Name);

            if (variable != null && variable.Kind == VariableKind.NamedConstant)
            {
                if (variable.ConstantValue is long value)
                    return value;
            }
        }
        // everything else is unknown
        return null;
    }

    private ImmutableArray<ArrayDim> BuildDims(ImmutableArray<DimSpec> specs, SourceSpan where)
    {
        if (specs.IsDefaultOrEmpty) return [];

        if (specs.Length > 2)
        {
            _diagnostic.Unsupported(DiagnosticCodes.UnsupportedArrayShape,
                "Arrays whose rang is greater that 2 are not supported currently.", where);
            return [];
        }

        var dims = ImmutableArray.CreateBuilder<ArrayDim>();
        foreach (var d in specs)
        {
            if (d.Upper is null)   // a(*)
            {
                _diagnostic.Unsupported(DiagnosticCodes.UnsupportedArrayShape,
                    "Arrays with an unknown upper bound are not supported currently.", d.Span);
                return [];
            }
            dims.Add(new ArrayDim(d.Lower ?? OneLiteral(), d.Upper));
        }
        return dims.ToImmutable();
    }

    //If not specified differently, the default lower bound is 1
    private Expr OneLiteral()
    {
        var one = new IntLiteral(1, "1", SourceSpan.None);
        _model.SetType(one, new FortranType(BaseType.Integer, []));
        return one;
    }

    private static long? CharLengthOf(TypeSpec t, EntityDecl? e)
    {
        if (t.Base != BaseType.Character) return null;
        //The string length can be defined in two ways, so we need to check both
        var len = e?.Length ?? t.Length;
        if (len is null) return 1;
        //Nije podržano
        if (len.IsAssumed) return null;
        return (len.Value as IntLiteral)?.Value;
    }

    private object? TryEvalConstant(UnitSymbol unit, Expr e)
    {
        switch (e)
        {
            case IntLiteral i: return i.Value;
            case RealLiteral r:
                return double.TryParse(r.Text.Replace('d', 'e').Replace('D', 'e'),
                    NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : null;
            case LogicalLiteral l: return l.Value;
            case ParenExpr p: return TryEvalConstant(unit, p.Inner);
            case NameExpr n:
                return ResolveVariable(unit, n.Name) is { Kind: VariableKind.NamedConstant } v ? v.ConstantValue : null;
            case UnaryExpr { Op: UnaryOp.Minus or UnaryOp.Plus } u:
                var o = TryEvalConstant(unit, u.Operand);
                if (u.Op == UnaryOp.Plus) return o is long or double ? o : null;
                return o switch { long a => -a, double a => -a, _ => null };
            case BinaryExpr { Op: BinaryOp.Add or BinaryOp.Sub or BinaryOp.Mul or BinaryOp.Div } b:
                var x = TryEvalConstant(unit, b.Left);
                var y = TryEvalConstant(unit, b.Right);
                if (x is long lx && y is long ly)
                    return b.Op switch
                    {
                        BinaryOp.Add => lx + ly,
                        BinaryOp.Sub => lx - ly,
                        BinaryOp.Mul => lx * ly,
                        _ => ly == 0 ? null : (object)(lx / ly),
                    };
                if (x is long or double && y is long or double)
                {
                    var dx = Convert.ToDouble(x, CultureInfo.InvariantCulture);
                    var dy = Convert.ToDouble(y, CultureInfo.InvariantCulture);
                    return b.Op switch
                    {
                        BinaryOp.Add => dx + dy,
                        BinaryOp.Sub => dx - dy,
                        BinaryOp.Mul => dx * dy,
                        _ => dx / dy,
                    };
                }
                return null;
            default: return null;
        }
    }

    //Implicit types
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
                $"'{name}' isn't declared while implicit none isn't present.", where);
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
}

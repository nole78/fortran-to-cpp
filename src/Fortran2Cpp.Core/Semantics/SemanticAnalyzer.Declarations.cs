using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.Diagnostics;

namespace Fortran2Cpp.Core.Semantics;

public sealed partial class SemanticAnalyzer
{
    private void DeclareRecursively(ProgramUnit node, UnitSymbol? host, List<(ProgramUnit, UnitSymbol)> all)
    {
        var symbol = _model.DeclareUnit(node, host);
        all.Add((node, symbol));
        if (node is Function && host is null && Intrinsics.Exists(node.Name))
            _diagnostic.Warning(DiagnosticCodes.IntrinsicShadow,
                $"External function '{node.Name}' has the name of an intrinsic; calls use the intrinsic.", node.Span);

        // Phase 1 supports only a PROGRAM host (contract #12). Internal procedures are still declared,
        // so calls to them do not cause more errors.
        if (node is Procedure && !node.Contains.IsDefaultOrEmpty)
            _diagnostic.Unsupported(DiagnosticCodes.UnsupportedStatement,
                $"CONTAINS inside procedure '{node.Name}' is not supported in phase 1.", node.Contains[0].Span);

        foreach (var inner in node.Contains)
            DeclareRecursively(inner, symbol, all);
    }

    private void AnalyzeDeclarations(ProgramUnit node, UnitSymbol unit)
    {
        foreach (var decl in node.Decls)
        {
            switch (decl)
            {
                case TypeDecl td:
                    foreach (var entity in td.Entities)
                        DeclareEntity(node, unit, td, entity);
                    break;
                //This is from an older version of Fortran and is therefore not supported in this version of the transpiler
                case ParameterStmt ps:
                    _diagnostic.Unsupported(DiagnosticCodes.UnsupportedStatement,
                        "The 'parameter (...)' statement is not supported; use 'integer, parameter :: n = 5'.",
                        ps.Span);
                    break;
            }
        }

        //Parameters without a declaration
        if (node is Procedure p)
        {
            foreach (var name in p.Params.Where(n => unit.Lookup(n) == null))
                DeclareImplicit(unit, name, VariableKind.Dummy, node.Span);
        }

        if (node is Function f && unit.Lookup(f.ResultName ?? f.Name) == null)
            DeclareFunctionResult(unit, f);
    }

    private void DeclareEntity(ProgramUnit node, UnitSymbol unit, TypeDecl decl, EntityDecl entity)
    {
        //Is the variable already declared?
        if (unit.Lookup(entity.Name) != null)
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
            CharLengthOf(unit, decl.Type, entity));

        // len=* takes the length from the argument or the value, and a local variable has neither
        if (kind == VariableKind.Local && type.Base == BaseType.Character
            && (entity.Length ?? decl.Type.Length) is { IsAssumed: true })
            Mismatch($"'{entity.Name}' can't have len=*; only a dummy argument or a PARAMETER can.", entity.Span);

        object? constant = null;
        if (isParameter)
        {
            constant = entity.Init is null ? null : TryEvalConstant(unit, entity.Init);
            if (constant is null)
                _diagnostic.Error(DiagnosticCodes.NonConstantParameter,
                    $"Constant value '{entity.Name}' isn't a constant expression.", entity.Span);
        }

        // A string constant has exactly the declared length, and for len=* the length of the value (in bytes, like gfortran)
        if (type.Base == BaseType.Character && constant is string text)
        {
            if (type.CharLength is { } length)
                constant = FitToLength(text, length);
            else
                type = type with { CharLength = Encoding.UTF8.GetByteCount(text) };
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

    // null is len=* (and any length already reported as an error)
    private long? CharLengthOf(UnitSymbol unit, TypeSpec t, EntityDecl? e)
    {
        if (t.Base != BaseType.Character) return null;
        //The string length can be defined in two ways, so we need to check both
        var len = e?.Length ?? t.Length;
        if (len is null) return 1;
        if (len.IsAssumed) return null;

        switch (TryEvalConstant(unit, len.Value!))
        {
            // A negative length is 0 in Fortran
            case long value:
                return Math.Max(value, 0);
            case null:
                _diagnostic.Unsupported(DiagnosticCodes.UnsupportedKind,
                    "Character length must be a constant expression in phase 1", len.Span);
                return null;
            default:
                Mismatch("Character length must be an integer.", len.Span);
                return null;
        }
    }

    // Truncates or pads with blanks, like assignment to a string
    private static string FitToLength(string text, long length)
    {
        while (Encoding.UTF8.GetByteCount(text) > length)
            text = text[..^1];
        return text + new string(' ', (int)(length - Encoding.UTF8.GetByteCount(text)));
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
            case StringLiteral s: return s.Value;
            case BinaryExpr { Op: BinaryOp.Concat } c:
                return TryEvalConstant(unit, c.Left) is string left && TryEvalConstant(unit, c.Right) is string right
                    ? left + right
                    : null;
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
}
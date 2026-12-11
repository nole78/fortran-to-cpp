using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.Diagnostics;

namespace Fortran2Cpp.Core.Semantics;

public sealed partial class SemanticAnalyzer
{
    private FortranType AnalyzeExpr(Expr e, UnitSymbol unit)
    {
        var type = e switch
        {
            IntLiteral => FortranType.Integer,
            RealLiteral r => r.IsDouble ? FortranType.Double : FortranType.Real,
            LogicalLiteral => FortranType.Logical,
            StringLiteral s => FortranType.Character(s.Value.Length),
            NameExpr n => TypeOfName(n, unit),
            ParenExpr p => AnalyzeExpr(p.Inner, unit),
            UnaryExpr u => TypeOfUnary(u, unit),
            BinaryExpr b => TypeOfBinary(b, unit),
            NameOrCall nc => TypeOfNameOrCall(nc, unit),
            RangeExpr r => TypeOfRange(r, unit),
            ArrayConstructor ac => TypeOfArrayConstructor(ac, unit),
            _ => throw new InvalidOperationException($"Unknown expression: {e.GetType().Name}"),
        };

        _model.SetType(e, type);
        if (TryEvalConstant(unit, e) is { } constant)
            _model.SetConstant(e, constant);
        return type;
    }

    private FortranType TypeOfName(NameExpr n, UnitSymbol unit)
    {
        var v = UseName(unit, n.Name, n.Span);
        _model.Bind(n, v);
        return v.Type;
    }

    private FortranType TypeOfUnary(UnaryExpr u, UnitSymbol unit)
    {
        var t = AnalyzeExpr(u.Operand, unit);

        if (u.Op == UnaryOp.Not)
        {
            if (t.Base != BaseType.Logical)
                Mismatch($"Operator .not. needs a logical operand, but got {Describe(t)}.", u.Span);
            return new FortranType(BaseType.Logical, t.Dims);
        }

        if (!t.IsNumeric)
            Mismatch($"Unary +/- needs a number operand, but got {Describe(t)}.", u.Span);
        return t;
    }

    private FortranType TypeOfBinary(BinaryExpr b, UnitSymbol unit)
    {
        var l = AnalyzeExpr(b.Left, unit);
        var r = AnalyzeExpr(b.Right, unit);
        var shape = l.IsArray ? l.Dims : r.Dims;

        if (l.IsArray && r.IsArray && l.Rank != r.Rank)
            Mismatch($"Arrays of different rangs ({l.Rank} i {r.Rank}) cannot be combined.", b.Span);

        switch (b.Op)
        {
            case BinaryOp.Add or BinaryOp.Sub or BinaryOp.Mul or BinaryOp.Div or BinaryOp.Pow:
                if (!l.IsNumeric || !r.IsNumeric)
                {
                    Mismatch($"Arithmetic operators need numerical operands: {Describe(l)} i {Describe(r)}.", b.Span);
                    return l;
                }
                return new FortranType(Promote(l.Base, r.Base), shape);

            case BinaryOp.Concat:
                if (l.Base != BaseType.Character || r.Base != BaseType.Character)
                {
                    Mismatch($"Operator // needs string: {Describe(l)} and {Describe(r)}.", b.Span);
                    return FortranType.Character(null);
                }
                return FortranType.Character(l.CharLength + r.CharLength);

            case BinaryOp.Eq or BinaryOp.Ne or BinaryOp.Lt or BinaryOp.Le or BinaryOp.Gt or BinaryOp.Ge:
                var comparable = (l.IsNumeric && r.IsNumeric)
                              || (l.Base == BaseType.Character && r.Base == BaseType.Character);
                if (!comparable)
                    Mismatch($"Comparing is not possible: {Describe(l)} i {Describe(r)}.", b.Span);
                return new FortranType(BaseType.Logical, shape);

            default:   // And, Or, Eqv, Neqv
                if (l.Base != BaseType.Logical || r.Base != BaseType.Logical)
                    Mismatch($"Logical operators need logical operands: {Describe(l)} i {Describe(r)}.", b.Span);
                return new FortranType(BaseType.Logical, shape);
        }
    }

    /// <summary>Checking for range parts, and returns int so that the analysis continues
    /// Ranges aren't supported currently, so this function will be updated</summary>
    private FortranType TypeOfRange(RangeExpr r, UnitSymbol unit)
    {
        foreach (var part in new[] { r.Lower, r.Upper, r.Step })
            if (part is not null)
                RequireNumericScalar(part, AnalyzeExpr(part, unit), "range border");
        return FortranType.Integer;
    }

    private FortranType TypeOfArrayConstructor(ArrayConstructor ac, UnitSymbol unit)
    {
        var elementBase = BaseType.Integer;
        var first = true;

        foreach (var item in ac.Items)
        {
            var t = AnalyzeExpr(item, unit);
            if (first) { elementBase = t.Base; first = false; }
            else if (t.IsNumeric && IsNumericBase(elementBase)) elementBase = Promote(elementBase, t.Base);
            else if (t.Base != elementBase)
                Mismatch("Elements of the array constructor must all be the same type.", item.Span);
        }

        var count = new IntLiteral(ac.Items.Length, ac.Items.Length.ToString(), SourceSpan.None);
        _model.SetType(count, FortranType.Integer);
        return new FortranType(elementBase, [new ArrayDim(OneLiteral(), count)]);
    }

    //Name or Call
    //This function desides what f(...) is, whether it be a function call, an array
    //an intrinsic or an unknown name (for this phase)
    private FortranType TypeOfNameOrCall(NameOrCall nc, UnitSymbol unit)
    {
        var argTypes = nc.Args.Select(a => AnalyzeExpr(a, unit)).ToList();

        // 1. Variable inside given scope
        var v = ResolveVariable(unit, nc.Name);
        if (v is not null && v.Type.IsArray)
            return TypeOfArrayElement(nc, v, argTypes);

        // f(...) inside function f without RESULT: the name is the result variable, not the function
        if (v is { Kind: VariableKind.FunctionResult } && v.Name == nc.Name)
        {
            _model.SetKind(nc, NameOrCallKind.FunctionCall);
            Mismatch($"'{v.Name}' is the result variable here; direct recursion needs a RESULT clause.", nc.Span);
            return v.Type;
        }

        // 2. Function from the given file. An external function named after an intrinsic does not shadow it (like gfortran),
        // except in its own body, where it is a recursive call
        var fn = FindUnit(unit, nc.Name, UnitKind.Function);
        if (fn is not null && (fn.Host is not null || fn == unit || !Intrinsics.Exists(nc.Name)))
        {
            _model.SetKind(nc, NameOrCallKind.FunctionCall);
            _model.Bind(nc, fn);
            CheckArguments(fn, argTypes, nc.Span);
            return fn.Result!.Type;
        }

        // 3. Intrinsic
        if (Intrinsics.Exists(nc.Name))
        {
            _model.SetKind(nc, NameOrCallKind.IntrinsicCall);   // without a symbol: not in the file
            var constantDim = nc.Args.Length == 2 ? TryEvalConstant(unit, nc.Args[1]) as long? : null;
            var resolved = Intrinsics.Resolve(nc.Name, argTypes, constantDim);
            if (resolved.IsUnsupported)
            {
                _diagnostic.Unsupported(DiagnosticCodes.UnsupportedArgument, $"{nc.Name}: {resolved.Error}", nc.Span);
                return resolved.Type!;
            }
            if (resolved.Error is { } error)
            {
                _diagnostic.Error(resolved.IsCountError ? DiagnosticCodes.ArgumentCountMismatch : DiagnosticCodes.TypeMismatch,
                    $"{nc.Name}: {error}", nc.Span);
                return FortranType.Real;
            }
            return resolved.Type!;
        }

        // 4. Unknown name
        _model.SetKind(nc, NameOrCallKind.FunctionCall);
        _diagnostic.Unsupported(DiagnosticCodes.UnsupportedStatement,
            $"Function '{nc.Name}' isn't in this file and isn't a known instrinsic in phase 1", nc.Span);
        return FortranType.Real;   // this is here as a failsafe, analysis moves on without chain errors
    }

    private FortranType TypeOfArrayElement(NameOrCall nc, VariableSymbol v, List<FortranType> argTypes)
    {
        _model.SetKind(nc, NameOrCallKind.ArrayElement);
        _model.Bind(nc, v);

        if (!v.Type.IsArray)
        {
            Mismatch($"'{v.Name}' is neither an array nor a function", nc.Span);
            return v.Type;
        }

        if (nc.Args.Length != v.Type.Rank)
            _diagnostic.Error(DiagnosticCodes.ArgumentCountMismatch,
                $"Array '{v.Name}' has rang {v.Type.Rank}, but is indexed with {nc.Args.Length}.", nc.Span);

        for (var i = 0; i < nc.Args.Length; i++)
        {
            if (nc.Args[i] is RangeExpr)
                _diagnostic.Unsupported(DiagnosticCodes.UnsupportedArrayShape,
                    "Array ranges (a(1:3)) are not supported in phase 1", nc.Args[i].Span);
            else if (argTypes[i].Base != BaseType.Integer || argTypes[i].IsArray)
                Mismatch($"Array index '{v.Name}' has to be an int, but is {Describe(argTypes[i])}.",
                    nc.Args[i].Span);
        }

        return v.Type.ElementType;
    }

    //Calls
    private UnitSymbol? FindUnit(UnitSymbol from, string name, UnitKind kind)
    {
        for (var scope = from; scope is not null; scope = scope.Host)
        {
            if (scope.Kind == kind && scope.Name == name) return scope;
            var inner = scope.Internal.FirstOrDefault(u => u.Kind == kind && u.Name == name);
            if (inner is not null) return inner;
        }
        return _topLevel.FirstOrDefault(u => u.Kind == kind && u.Name == name);
    }

    private void CheckArguments(UnitSymbol callee, List<FortranType> argTypes, SourceSpan where)
    {
        var ps = callee.Params;

        if (ps.Length != argTypes.Count)
        {
            _diagnostic.Error(DiagnosticCodes.ArgumentCountMismatch,
                $"'{callee.Name}' gets {ps.Length} arguments, but was called with {argTypes.Count}.", where);
            return;
        }

        for (var i = 0; i < ps.Length; i++)
        {
            var expected = ps[i].Type;
            var actual = argTypes[i];
            if (expected.IsArray != actual.IsArray)
                _diagnostic.Unsupported(DiagnosticCodes.UnsupportedKind, "Expected an array, but got an array element", where);
            if (expected.Base != actual.Base)
                Mismatch($"Argument {i + 1} from function '{callee.Name}': expected {Describe(expected)}, but got {Describe(actual)}.",
                    where);
        }
    }
}

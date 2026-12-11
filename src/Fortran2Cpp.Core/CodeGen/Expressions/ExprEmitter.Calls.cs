using System.Text;
using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.CodeGen.Generation;
using Fortran2Cpp.Core.Diagnostics;
using Fortran2Cpp.Core.Semantics;

namespace Fortran2Cpp.Core.CodeGen.Expressions;

// Procedure calls and their arguments (decisions.md, "Subroutines and functions in CodeGen").
public partial class ExprEmitter
{
    /// <summary>
    /// A subroutine or function call, without <c>;</c>. After the arguments from Fortran come the host variables
    /// the internal procedure needs. An argument that cannot be passed exactly gives <c>CodeGenUnsupportedNode</c>
    /// (F2C4002) and a placeholder.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// The emitter has no <see cref="SemanticModel"/>, or the number or types of the arguments do not match the parameters:
    /// the analyzer rejects that (F2C2005, F2C2006), so it is a bug in the tool.
    /// </exception>
    public string EmitCall(UnitSymbol callee, IReadOnlyList<Expr> args)
    {
        if (model is null)
            throw new InvalidOperationException($"ExprEmitter has no SemanticModel, but the call to '{callee.Name}' needs one.");

        var parameters = callee.Params;
        if (parameters.Length != args.Count)
            throw new InvalidOperationException(
                $"'{callee.Name}' has {parameters.Length} parameters, but the call has {args.Count} arguments.");

        var emitted = args.Select((arg, i) => EmitArgument(model, parameters[i], arg)).ToList();
        if (scope is not null)
            emitted.AddRange(scope.Hosts.Of(callee).Select(host => scope.Hosts.NameIn(scope.Unit, host)));

        return $"{Names.Get(callee)}({string.Join(", ", emitted)})";
    }

    private string EmitArgument(SemanticModel semantics, VariableSymbol parameter, Expr argument)
    {
        // Parentheses around a variable in Fortran mean "pass a copy"
        var inner = Unparenthesize(argument);
        var type = semantics.GetType(argument);
        if (type.Base != parameter.Type.Base)
            throw new InvalidOperationException(
                $"The argument at {argument.Span} is {type}, but parameter '{parameter.Name}' is {parameter.Type}.");

        if (parameter.Type.IsArray)
            return EmitArrayArgument(semantics, parameter, argument);
        if (type.IsArray)
            return UnsupportedArgument(argument, "a whole array for a scalar parameter");

        var variable = ActualVariable(semantics, inner);
        var isCopy = variable is null || !ReferenceEquals(inner, argument);

        // gfortran does not compile this, so it must not be translated into code that runs
        if (parameter.Intent is Intent.Out or Intent.InOut && (isCopy || variable!.Intent == Intent.In))
            return UnsupportedArgument(argument,
                $"parameter '{parameter.Name}' modifies the argument, which is not a modifiable variable");

        var isConst = parameter.Intent == Intent.In;

        if (parameter.Type.Base == BaseType.Character)
        {
            var length = StringLength(semantics, inner);
            // A fixed-length parameter sees only that many characters, while FixedString& carries the argument's length
            if (variable is not null && parameter.Type.CharLength is { } expected && length != expected)
                return UnsupportedArgument(argument,
                    $"the argument length differs from the length of parameter '{parameter.Name}' ({expected})");
        }

        if (!isCopy)
        {
            // An INTENT(IN) argument passed to a parameter without INTENT: gfortran passes the same variable
            return isConst || variable!.Intent != Intent.In
                ? Emit(inner)
                : $"const_cast<{TypeMapper.ToCppType(parameter.Type)}&>({Emit(inner)})";
        }

        if (variable is not null)
            return $"Temporary({Emit(inner)})";

        var value = parameter.Type.Base == BaseType.Character
            ? EmitStringValue(semantics, parameter, inner)
            : Emit(inner);

        // A temporary binds to const T&, and to T& only through Temporary
        return isConst ? value : $"Temporary({value})";
    }

    /// <summary>
    /// A string value that is not a variable, as a <c>FixedString</c>. A constant and a function result already
    /// are one; a literal and <c>//</c> are wrapped, with the parameter's length (a longer value is truncated) or, for
    /// <c>len=*</c>, their own.
    /// </summary>
    private string EmitStringValue(SemanticModel semantics, VariableSymbol parameter, Expr value)
    {
        var length = StringLength(semantics, value);
        var expected = parameter.Type.CharLength;
        var isFixedString = value is NameExpr or NameOrCall;

        if (isFixedString && (expected is null || expected == length))
            return Emit(value);

        // A value shorter than the parameter is not valid Fortran: gfortran then reads memory past it
        if (length < expected)
            return UnsupportedArgument(value, $"the value is shorter than parameter '{parameter.Name}' ({expected})");

        return (expected ?? length) is { } size
            ? $"FixedString({size}, {Emit(value)})"
            : UnsupportedArgument(value, "the string length is not known at translation time");
    }

    // gfortran counts string length in bytes, and the analyzer in characters, so the literal is counted here
    private static long? StringLength(SemanticModel semantics, Expr expr) => expr switch
    {
        StringLiteral literal => Encoding.UTF8.GetByteCount(literal.Value),
        ParenExpr paren => StringLength(semantics, paren.Inner),
        BinaryExpr { Op: BinaryOp.Concat } concat =>
            StringLength(semantics, concat.Left) + StringLength(semantics, concat.Right),
        _ => semantics.GetType(expr).CharLength,
    };

    /// <summary>
    /// A whole array: the procedure builds a view from it and gives it the bounds from its own declaration, so the argument's
    /// bounds and rank do not have to match the parameter. A fixed string length must match, because the view shares
    /// whole elements.
    /// </summary>
    private string EmitArrayArgument(SemanticModel semantics, VariableSymbol parameter, Expr argument)
    {
        if (argument is not NameExpr name || semantics.GetVariable(name) is not { Type.IsArray: true } variable)
            return UnsupportedArgument(argument, "for an array parameter the argument must be a whole array");

        if (parameter.Type.Base == BaseType.Character
            && parameter.Type.CharLength is { } expected && variable.Type.CharLength != expected)
            return UnsupportedArgument(argument,
                $"the element length of array '{variable.Name}' differs from the length of parameter '{parameter.Name}' ({expected})");

        if (variable.Intent != Intent.In || parameter.Intent == Intent.In)
            return NameOf(variable);

        return parameter.Intent is null
            ? $"{NameOf(variable)}.asMutable()"
            : UnsupportedArgument(argument, $"parameter '{parameter.Name}' modifies an INTENT(IN) array");
    }

    // A variable or array element that can be passed by reference; null for everything else
    private static VariableSymbol? ActualVariable(SemanticModel semantics, Expr expr) => expr switch
    {
        NameExpr name => semantics.GetVariable(name) is { Kind: not VariableKind.NamedConstant } v ? v : null,
        NameOrCall element when semantics.GetNameOrCallKind(element) == NameOrCallKind.ArrayElement =>
            semantics.GetVariable(element),
        _ => null,
    };

    private static Expr Unparenthesize(Expr expr) =>
        expr is ParenExpr paren ? Unparenthesize(paren.Inner) : expr;

    private string UnsupportedArgument(Expr argument, string reason)
    {
        diagnostics.Unsupported(DiagnosticCodes.CodeGenUnsupportedNode,
            $"Argument not supported in CodeGen: {reason}", argument.Span);
        return Unsupported;
    }
}

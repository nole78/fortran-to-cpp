using System.Text;
using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.Diagnostics;
using Fortran2Cpp.Core.Semantics;

namespace Fortran2Cpp.Core.CodeGen;

// Pozivi procedura i njihovi argumenti (odluke.md, „Potprogrami i funkcije u CodeGen-u”).
public partial class ExprEmitter
{
    /// <summary>
    /// Poziv potprograma ili funkcije, bez <c>;</c>. Posle argumenata iz Fortrana idu host promenljive
    /// koje interna procedura traži. Argument koji se ne može tačno preneti daje <c>CodeGenUnsupportedNode</c>
    /// (F2C4002) i placeholder.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// Emiter nema <see cref="SemanticModel"/>, ili se broj ili tip argumenata ne slaže sa parametrima:
    /// to analizator odbija (F2C2005, F2C2006), pa je greška u alatu.
    /// </exception>
    public string EmitCall(UnitSymbol callee, IReadOnlyList<Expr> args)
    {
        if (model is null)
            throw new InvalidOperationException($"ExprEmitter nema SemanticModel, a poziv '{callee.Name}' ga traži.");

        var parameters = callee.Params;
        if (parameters.Length != args.Count)
            throw new InvalidOperationException(
                $"'{callee.Name}' ima {parameters.Length} parametara, a poziv {args.Count} argumenata.");

        var emitted = args.Select((arg, i) => EmitArgument(model, parameters[i], arg)).ToList();
        if (scope is not null)
            emitted.AddRange(scope.Hosts.Of(callee).Select(host => scope.Hosts.NameIn(scope.Unit, host)));

        return $"{callee.Name}({string.Join(", ", emitted)})";
    }

    private string EmitArgument(SemanticModel semantics, VariableSymbol parameter, Expr argument)
    {
        // Zagrade oko promenljive u Fortranu znače "prosledi kopiju"
        var inner = Unparenthesize(argument);
        var type = semantics.GetType(argument);
        if (type.Base != parameter.Type.Base)
            throw new InvalidOperationException(
                $"Argument na {argument.Span} je {type}, a parametar '{parameter.Name}' je {parameter.Type}.");

        if (parameter.Type.IsArray)
            return EmitArrayArgument(semantics, parameter, argument);
        if (type.IsArray)
            return UnsupportedArgument(argument, "ceo niz za skalarni parametar");

        var variable = ActualVariable(semantics, inner);
        var isCopy = variable is null || !ReferenceEquals(inner, argument);

        // gfortran ovo ne kompajlira, pa se ne sme prevesti u kod koji radi
        if (parameter.Intent is Intent.Out or Intent.InOut && (isCopy || variable!.Intent == Intent.In))
            return UnsupportedArgument(argument,
                $"parametar '{parameter.Name}' menja argument, a on nije promenljiva koja sme da se menja");

        var isConst = parameter.Intent == Intent.In;

        if (parameter.Type.Base == BaseType.Character)
        {
            var length = StringLength(semantics, inner);
            // Parametar fiksne dužine vidi samo toliko znakova, a FixedString& nosi dužinu argumenta
            if (variable is not null && parameter.Type.CharLength is { } expected && length != expected)
                return UnsupportedArgument(argument,
                    $"dužina argumenta nije jednaka dužini parametra '{parameter.Name}' ({expected})");
        }

        if (!isCopy)
        {
            // INTENT(IN) argument prosleđen parametru bez INTENT-a: gfortran prosleđuje istu promenljivu
            return isConst || variable!.Intent != Intent.In
                ? Emit(inner)
                : $"const_cast<{TypeMapper.ToCppType(parameter.Type)}&>({Emit(inner)})";
        }

        if (variable is not null)
            return $"Temporary({Emit(inner)})";

        var value = parameter.Type.Base == BaseType.Character
            ? EmitStringValue(semantics, parameter, inner)
            : Emit(inner);

        // Privremena vrednost se vezuje za const T&, a za T& samo preko Temporary
        return isConst ? value : $"Temporary({value})";
    }

    /// <summary>
    /// String vrednost koja nije promenljiva, kao <c>FixedString</c>. Konstanta i rezultat funkcije to već
    /// jesu; literal i <c>//</c> se pakuju, sa dužinom parametra (duža vrednost se odseca) ili, za
    /// <c>len=*</c>, svojom.
    /// </summary>
    private string EmitStringValue(SemanticModel semantics, VariableSymbol parameter, Expr value)
    {
        var length = StringLength(semantics, value);
        var expected = parameter.Type.CharLength;
        var isFixedString = value is NameExpr or NameOrCall;

        if (isFixedString && (expected is null || expected == length))
            return Emit(value);

        // Kraća vrednost od parametra nije ispravan Fortran: gfortran tada čita memoriju iza nje
        if (length < expected)
            return UnsupportedArgument(value, $"vrednost je kraća od parametra '{parameter.Name}' ({expected})");

        return (expected ?? length) is { } size
            ? $"FixedString({size}, {Emit(value)})"
            : UnsupportedArgument(value, "dužina stringa nije poznata pri prevođenju");
    }

    // gfortran dužinu stringa broji u bajtovima, a analizator u znakovima, pa se literal broji ovde
    private static long? StringLength(SemanticModel semantics, Expr expr) => expr switch
    {
        StringLiteral literal => Encoding.UTF8.GetByteCount(literal.Value),
        ParenExpr paren => StringLength(semantics, paren.Inner),
        BinaryExpr { Op: BinaryOp.Concat } concat =>
            StringLength(semantics, concat.Left) + StringLength(semantics, concat.Right),
        _ => semantics.GetType(expr).CharLength,
    };

    /// <summary>
    /// Ceo niz po referenci. <c>Array&amp;</c> nosi granice argumenta, a procedura mora da vidi granice iz
    /// svoje deklaracije, pa se prevodi samo kad su i jedne i druge konstante i jednake.
    /// </summary>
    private string EmitArrayArgument(SemanticModel semantics, VariableSymbol parameter, Expr argument)
    {
        if (argument is not NameExpr name || semantics.GetVariable(name) is not { Type.IsArray: true } variable)
            return UnsupportedArgument(argument, "za niz kao parametar argument mora da bude ceo niz");

        if (variable.Type.Rank != parameter.Type.Rank || !SameShape(semantics, parameter.Type, variable.Type))
            return UnsupportedArgument(argument,
                $"granice niza '{variable.Name}' i parametra '{parameter.Name}' moraju da budu iste konstante");

        if (variable.Intent != Intent.In || parameter.Intent == Intent.In)
            return variable.Name;

        return parameter.Intent is null
            ? $"const_cast<{TypeMapper.ToCppType(parameter.Type)}&>({variable.Name})"
            : UnsupportedArgument(argument, $"parametar '{parameter.Name}' menja INTENT(IN) niz");
    }

    private static bool SameShape(SemanticModel semantics, FortranType parameter, FortranType actual)
    {
        if (parameter.Base == BaseType.Character
            && parameter.CharLength is not null && parameter.CharLength != actual.CharLength)
            return false;

        long? Value(Expr bound) =>
            bound is IntLiteral literal ? literal.Value : semantics.GetConstantValue(bound) as long?;

        bool Same(Expr left, Expr right) => Value(left) is { } value && value == Value(right);

        return parameter.Dims.Zip(actual.Dims)
            .All(pair => Same(pair.First.Lower, pair.Second.Lower) && Same(pair.First.Upper, pair.Second.Upper));
    }

    // Promenljiva ili element niza koji se može proslediti po referenci; null za sve ostalo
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
            $"Argument nije podržan u CodeGen-u: {reason}", argument.Span);
        return Unsupported;
    }
}

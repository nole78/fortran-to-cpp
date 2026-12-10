using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.CodeGen.Generation;
using Fortran2Cpp.Core.Diagnostics;
using Fortran2Cpp.Core.Semantics;

namespace Fortran2Cpp.Core.CodeGen.Expressions;

/// <param name="names">
/// C++ imena promenljivih i procedura (#75). Bez nje se mapa gradi iz modela (<see cref="CppNameMap.Build"/>), sa istim
/// imenima koja daje <c>Transpiler</c> bez AI predloga.
/// </param>
public partial class ExprEmitter(
    DiagnosticBag diagnostics,
    SemanticModel? model = null,
    ProcedureScope? scope = null,
    CppNameMap? names = null)
{
    private const string Unsupported = "/* unsupported */";
    private CppNameMap? _names = names;

    /// <summary>Mapa C++ imena koju koriste i <c>StmtEmitter</c> i <c>DeclEmitter</c> sa ovim emiterom.</summary>
    /// <exception cref="InvalidOperationException">Emiter nema ni mapu ni <see cref="SemanticModel"/>.</exception>
    public CppNameMap Names => _names ??= CppNameMap.Build(
        model ?? throw new InvalidOperationException("ExprEmitter nema ni CppNameMap ni SemanticModel, a traži se ime promenljive."));

    /// <summary>C++ ime promenljive iz <see cref="CppNameMap"/>, nikad direktno Fortran ime (#66).</summary>
    /// <exception cref="InvalidOperationException">Promenljiva nema ime u mapi (greška u alatu).</exception>
    public string NameOf(VariableSymbol variable) => Names.Get(variable);

    // Čvor vezan za promenljivu daje ime iz mape. Bez simbola (samo ručno pravljen AST u testu, analizator
    // vezuje svako ime) ostaje Fortran ime.
    private string NameOf(Node node, string fortranName) =>
        model?.GetSymbol(node) is VariableSymbol variable ? NameOf(variable) : fortranName;

    /// <summary>
    /// Pretvara izraz u C++ izraz. Čvor koji emiter ne poznaje (npr. <c>RangeExpr</c>)
    /// ne prekida emitovanje: u <c>DiagnosticBag</c> se upisuje <c>CodeGenUnsupportedNode</c> (F2C4002),
    /// a na njegovom mestu u rezultatu stoji <c>/* unsupported */</c>. Pozivalac mora da proveri bag
    /// pre nego što iskoristi rezultat. Isto važi za ceo niz kao operand (<c>v + 1</c>, <c>mod(v, 2)</c>):
    /// operacije nad celim nizom nisu podržane (odluke.md, „Nizovi u CodeGen-u” #3).
    /// </summary>
    /// <exception cref="NotSupportedException">
    /// Ako je operator u <c>BinaryExpr</c> ili <c>UnaryExpr</c> vrednost enuma koju emiter ne poznaje
    /// (vidi <see cref="MapBinaryOp"/> i <see cref="MapUnaryOp"/>).
    /// </exception>
    public string Emit(Expr expr)
    {
        return expr switch
        {
            // Expressions
            ParenExpr parenExpr => Emit(parenExpr),
            BinaryExpr binaryExpr => Emit(binaryExpr),
            UnaryExpr unaryExpr => Emit(unaryExpr),
            NameExpr nameExpr => Emit(nameExpr),
            NameOrCall nameOrCall => Emit(nameOrCall),
            // literals
            IntLiteral intLiteral => Emit(intLiteral),
            RealLiteral realLiteral => Emit(realLiteral),
            LogicalLiteral literal => Emit(literal),
            StringLiteral stringLiteral => Emit(stringLiteral),
            _ => UnsupportedExpr(expr)
        };
    }
    
    #region Expressions
    private string Emit(ParenExpr expr)
    {
        return "(" + Emit(expr.Inner) + ")";
    }
    
    private string Emit(BinaryExpr expr)
    {
        return expr.Op switch
        {
            BinaryOp.Concat => "concat(" + EmitOperand(expr.Left) + ", " + EmitOperand(expr.Right) + ")",
            BinaryOp.Pow => EmitPow(expr),
            _ => EmitInnerExpr(expr.Left) + MapBinaryOp(expr.Op) + EmitInnerExpr(expr.Right)
        };
    }

    /// <summary>
    /// <c>**</c> po odluci o runtime-u #10. Ceo eksponent ide u <c>ipow</c> (kvadriranje i množenje),
    /// a osnova ostaje svog tipa, jer je to i tip rezultata (<c>x ** 2</c> je REAL, <c>2 ** 2</c> INTEGER).
    /// Realan eksponent ide u <c>rpow</c> (<c>std::pow</c>). <c>rpow</c> traži isti tip oba argumenta, pa se
    /// operand koji nije promovisanog tipa obuhvata sa <c>static_cast</c>, kao u Fortranu
    /// (<c>i ** 0.5</c> → <c>rpow(static_cast&lt;float&gt;(i), 0.5f)</c>; ugovor #11).
    /// Tipovi operanada se čitaju iz <see cref="SemanticModel"/> (ugovor #6).
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// Ako emiter nema <see cref="SemanticModel"/> ili model nema tip operanda: bez tipa se ne zna da li je
    /// eksponent ceo, a pogađanje bi tiho dalo pogrešan rezultat. Greška u alatu, ne u ulazu.
    /// </exception>
    private string EmitPow(BinaryExpr expr)
    {
        if (model is null)
            throw new InvalidOperationException($"ExprEmitter nema SemanticModel, a ** na {expr.Span} traži tipove operanada.");

        var baseType = model.GetType(expr.Left).Base;
        var exponentType = model.GetType(expr.Right).Base;

        if (exponentType == BaseType.Integer)
            return "ipow(" + EmitOperand(expr.Left) + ", " + EmitOperand(expr.Right) + ")";

        var promoted = SemanticAnalyzer.Promote(baseType, exponentType);
        return "rpow(" + EmitAs(expr.Left, baseType, promoted) + ", " + EmitAs(expr.Right, exponentType, promoted) + ")";
    }

    /// <summary>
    /// Emituje operand, sa <c>static_cast</c> samo kad mu se tip razlikuje od traženog (ugovor #11).
    /// Ceo niz kao operand daje F2C4002 (<see cref="EmitOperand"/>).
    /// </summary>
    private string EmitAs(Expr expr, BaseType type, BaseType target)
    {
        var cpp = EmitOperand(expr);
        return type == target
            ? cpp
            : $"static_cast<{TypeMapper.ToCppType(new FortranType(target, []))}>({cpp})";
    }

    private string Emit(UnaryExpr expr)
    {
        return MapUnaryOp(expr.Op) + EmitInnerExpr(expr.Operand);
    }

    private string Emit(NameExpr expr)
    {
        return NameOf(expr, expr.Name);
    }

    private string Emit(NameOrCall expr)
    {
        if (model is not null && model.GetNameOrCallKind(expr) == NameOrCallKind.IntrinsicCall)
            return EmitIntrinsic(model, expr);

        if (model is not null && model.GetNameOrCallKind(expr) == NameOrCallKind.ArrayElement)
            return $"{NameOf(expr, expr.Name)}({string.Join(", ", expr.Args.Select(Emit))})";

        if (model is not null && model.GetNameOrCallKind(expr) == NameOrCallKind.FunctionCall)
        {
            var callee = model.GetSymbol(expr) as UnitSymbol
                         ?? throw new InvalidOperationException($"Poziv funkcije '{expr.Name}' na {expr.Span} nema simbol.");
            return EmitCall(callee, expr.Args);
        }

        return UnsupportedExpr(expr);
    }
    #endregion
    
    #region Literals
    private static string Emit(IntLiteral literal)
    {
        return literal.Text;
    }

    private static string Emit(RealLiteral literal)
    {
        return literal.IsDouble?
            literal.Text.ToLowerInvariant().Replace('d','e') :
            literal.Text + "f";
    }

    private static string Emit(LogicalLiteral literal)
    {
        return literal.Value.ToString().ToLowerInvariant();
    }

    /// <summary>
    /// Pretvara sadržaj Fortran stringa u C++ literal pod navodnicima. Prvo se udvaja \,
    /// pa tek onda escape-uje ", inače bi se \ koji dodamo ispred " ponovo udvojio.
    /// </summary>
    private static string Emit(StringLiteral literal)
    {
        var str = literal.Value;
        var parts = str.Split('\\');
        str = string.Join(@"\\", parts);
        parts = str.Split('\"');
        return "\"" + string.Join("\\\"", parts) + "\"";
    }
    #endregion
    
    #region Helpers

    /// <summary>
    /// Emituje operand binarnog ili unarnog izraza. Ugnježdeni binarni i unarni izrazi se
    /// okružuju zagradama da C++ zadrži redosled iz stabla: Add(3, Add(5, 6)) daje "3 + (5 + 6)".
    /// ParenExpr (zagrade iz izvora) i Pow (poziv funkcije) se ne okružuju.
    /// </summary>
    private string EmitInnerExpr(Expr expr)
    {
        if (expr is not (BinaryExpr or UnaryExpr) || IsArray(expr))
            return EmitOperand(expr);
        if(expr is BinaryExpr { Op: BinaryOp.Concat or BinaryOp.Pow } binaryExpr)
            return Emit(binaryExpr);
        return "(" + Emit(expr) + ")";
    }
    /// <summary>
    /// Emituje operand operatora, poziva (<c>ipow</c>, <c>concat</c>) ili intrinsika. Operand koji je ceo niz
    /// prijavljuje F2C4002 na svom mestu.
    /// </summary>
    private string EmitOperand(Expr expr)
    {
        if (!IsArray(expr))
            return Emit(expr);

        diagnostics.Unsupported(DiagnosticCodes.CodeGenUnsupportedNode,
            "Ceo niz kao operand nije podržan u CodeGen-u", expr.Span);
        return Unsupported;
    }

    // Bez modela (unit testovi samog emitera) tip se ne zna, pa ni da li je operand niz
    private bool IsArray(Expr expr) => model is not null && model.GetType(expr).IsArray;

    /// <summary>Mapira binarni operator na C++ operator, sa razmacima oko njega.</summary>
    /// <exception cref="NotSupportedException">
    /// Za <see cref="BinaryOp"/> koji nema mapiranje. <c>Pow</c> i <c>Concat</c> se ne mapiraju ovde nego se
    /// emituju kao pozivi (<c>ipow</c>/<c>rpow</c>, <c>concat</c>), pa ne smeju da stignu do ove metode. Sve ostale
    /// vrednosti enuma su mapirane, pa se izuzetak dešava samo kad se enum proširi, a emiter ne dopuni,
    /// ili pri nevažećem castu. To je greška u kodu alata, ne u korisnikovom ulazu, pa se ne prijavljuje
    /// preko <c>DiagnosticBag</c>-a.
    /// </exception>
    private static string MapBinaryOp(BinaryOp operand)
    {
        return operand switch
        {
            // Arithmetic operands
            BinaryOp.Add => " + ",
            BinaryOp.Sub => " - ",
            BinaryOp.Mul => " * ",
            BinaryOp.Div => " / ",
            // Relational operands
            BinaryOp.Eq => " == ",
            BinaryOp.Ne => " != ",
            BinaryOp.Lt => " < ",
            BinaryOp.Le => " <= ",
            BinaryOp.Gt => " > ",
            BinaryOp.Ge => " >= ",
            // Logical operands
            BinaryOp.And => " && ",
            BinaryOp.Or => " || ",
            BinaryOp.Eqv => " == ",
            BinaryOp.Neqv => " != ",
            _ => throw new NotSupportedException("Unknown binary op")
        };
    }

    /// <summary>Mapira unarni operator na C++ operator.</summary>
    /// <exception cref="NotSupportedException">
    /// Za <see cref="UnaryOp"/> koji nema mapiranje. Sve trenutne vrednosti enuma su mapirane, pa se izuzetak
    /// dešava samo kad se enum proširi, a emiter ne dopuni, ili pri nevažećem castu. To je greška u kodu alata,
    /// ne u korisnikovom ulazu, pa se ne prijavljuje preko <c>DiagnosticBag</c>-a.
    /// </exception>
    private static string MapUnaryOp(UnaryOp operand)
    {
        return operand switch
        {
            UnaryOp.Minus => "-",
            UnaryOp.Not => "!",
            UnaryOp.Plus => "+",
            _ => throw new NotSupportedException("Unknown unary op")
        };
    }

    private string UnsupportedExpr(Expr expr)
    {
        diagnostics.Unsupported(DiagnosticCodes.CodeGenUnsupportedNode, $"{expr.GetType().Name} nije podržan u CodeGen-u", expr.Span);
        return Unsupported;
    }
    #endregion
}
using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.Diagnostics;
using Fortran2Cpp.Core.Semantics;

namespace Fortran2Cpp.Core.CodeGen.Generation;

// Potpisi procedura i provere zaglavlja procedure (odluke.md, „Potprogrami i funkcije u CodeGen-u”).
public partial class CodeGenerator
{
    // Potpis: dummy argumenti po referenci ili kao pogled na niz (const za INTENT(IN)), pa host promenljive
    private string Signature(UnitSymbol procedure, HostVariableAnalyzer hosts)
    {
        var returnType = procedure.Kind == UnitKind.Function
            ? TypeMapper.ToCppType(ResultOf(procedure).Type)
            : "void";

        var parameters = procedure.Params
            // Niz ide kao pogled po vrednosti: granice mu daje procedura, a elemente argument
            .Select(p => p.Type.IsArray
                ? $"{TypeMapper.ToCppViewType(p.Type, p.Intent == Intent.In)} {names.Get(p)}"
                : Parameter(p.Type, p.Intent == Intent.In, names.Get(p)))
            .Concat(hosts.Of(procedure).Select(host =>
                Parameter(host.Type, host.Kind == VariableKind.NamedConstant, hosts.NameIn(procedure, host))));

        return $"{returnType} {names.Get(procedure)}({string.Join(", ", parameters)})";
    }

    private static string Parameter(FortranType type, bool isConst, string name) =>
        $"{(isConst ? "const " : "")}{TypeMapper.ToCppType(type)}& {name}";

    private static VariableSymbol ResultOf(UnitSymbol function) =>
        function.Result
        ?? throw new InvalidOperationException($"Funkcija '{function.Name}' nema promenljivu rezultata u modelu.");

    private static bool IsStringWithoutLength(VariableSymbol variable) =>
        variable.Type is { Base: BaseType.Character, CharLength: null };

    /// <summary>Ispravan Fortran u zaglavlju procedure koji se ne može tačno prevesti (F2C4002).</summary>
    private void Check(UnitSymbol procedure, IReadOnlyList<ProgramUnit> topLevel)
    {
        if (procedure.Internal.Count > 0)
            throw new InvalidOperationException(
                $"'{procedure.Name}' ima CONTAINS, što je analizator morao da odbije.");

        if (procedure.Host is not null && topLevel.Any(unit => unit.Name == procedure.Name))
            Unsupported(procedure, "interna i eksterna procedura sa istim imenom");

        if (procedure.Kind == UnitKind.Function)
        {
            var result = ResultOf(procedure);
            if (result.Type.IsArray)
                Unsupported(procedure, "funkcija koja vraća niz");
            if (IsStringWithoutLength(result))
                Unsupported(procedure, "rezultat funkcije mora da ima dužinu zadatu brojem");
        }

        // Model za len=n (n je PARAMETER) i len=* daje isto (bez dužine), pa se razlika vidi samo u AST-u
        foreach (var parameter in procedure.Params.Where(IsStringWithoutLength))
        {
            if (!IsAssumedLength(procedure.Node, parameter.Name))
                Unsupported(procedure, $"dužina parametra '{parameter.Name}' mora da bude broj ili *");
        }
    }

    private static bool IsAssumedLength(ProgramUnit node, string name) =>
        node.Decls.OfType<TypeDecl>()
            .SelectMany(decl => decl.Entities, (decl, entity) => (decl, entity))
            .Any(pair => pair.entity.Name == name && (pair.entity.Length ?? pair.decl.Type.Length) is { IsAssumed: true });

    private void Unsupported(UnitSymbol procedure, string reason) =>
        diagnostics.Unsupported(DiagnosticCodes.CodeGenUnsupportedNode,
            $"'{procedure.Name}' nije podržan u CodeGen-u: {reason}", procedure.Node.Span);
}

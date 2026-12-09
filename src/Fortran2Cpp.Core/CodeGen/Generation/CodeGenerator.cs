using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.CodeGen.Declarations;
using Fortran2Cpp.Core.CodeGen.Expressions;
using Fortran2Cpp.Core.CodeGen.Statements;
using Fortran2Cpp.Core.Diagnostics;
using Fortran2Cpp.Core.Semantics;

namespace Fortran2Cpp.Core.CodeGen.Generation;

/// <summary>
/// Prevodi AST i <see cref="SemanticModel"/> u C++: zaglavlje, prototipovi svih procedura, njihove
/// definicije, pa <c>main</c>. Svaki poziv <see cref="Generate"/> počinje sa novim writer-om i emiterima,
/// pa uzastopni pozivi (npr. za više fajlova) ne dele izlaz.
/// </summary>
public class CodeGenerator(DiagnosticBag diagnostics, SemanticModel model, CompilationUnit compilationUnit)
{
    private CppWriter _cppWriter = new();
    // Standardna zaglavlja koja je tražio emitovan kod; poznata su tek kad se sve emituje
    private readonly SortedSet<string> _headers = new(StringComparer.Ordinal);

    /// <exception cref="InvalidOperationException">
    /// Model nije saglasan sa AST-om (npr. <c>CONTAINS</c> u proceduri, koji analizator odbija).
    /// </exception>
    public string? Generate()
    {
        if (!diagnostics.CanGenerate)
            return null;

        _cppWriter = new CppWriter();
        _headers.Clear();
        // Naredbe se uzimaju iz AST-a, a deklaracije iz simbola (odluka od 2026-12-02 #1)
        var units = compilationUnit.Units;
        var programs = units.OfType<MainProgram>().ToList();
        var hosts = new HostVariableAnalyzer(model, programs.Select(model.GetUnit).FirstOrDefault());
        var procedures = units
            .SelectMany(unit => unit is MainProgram ? unit.Contains.AsEnumerable() : [(Procedure)unit])
            .ToList();

        // Prototipovi, da redosled definicija ne bude bitan (međusobni pozivi i rekurzija)
        foreach (var procedure in procedures)
        {
            Check(model.GetUnit(procedure), units);
            _cppWriter.WriteLine($"{Signature(model.GetUnit(procedure), hosts)};");
        }

        foreach (var procedure in procedures)
        {
            _cppWriter.WriteEmptyLine();
            GenerateProcedure(procedure, hosts);
        }

        if (procedures.Count > 0 && programs.Count > 0)
            _cppWriter.WriteEmptyLine();
        foreach (var program in programs)
            GenerateProgram(program, hosts);

        return diagnostics.CanGenerate ? Preamble() + _cppWriter.GetCode() : null;
    }

    private void GenerateProgram(MainProgram node, HostVariableAnalyzer hosts)
    {
        var program = model.GetUnit(node);
        var variables = DeclaredVariables(node, program);

        // Promenljive programa su lokalne u main-u (odluke.md, „Čitljiviji generisani kod” #1)
        _cppWriter.OpenBlock("int main()");
        GenerateBody(node, program, hosts, variables);
        _cppWriter.CloseBlock();
    }

    private void GenerateProcedure(Procedure node, HostVariableAnalyzer hosts)
    {
        var procedure = model.GetUnit(node);
        var result = procedure.Kind == UnitKind.Function ? ResultOf(procedure) : null;
        // Rezultat len=* je već prijavljen, a DeclEmitter ga ne ume da deklariše
        var variables = DeclaredVariables(node, procedure)
            .Where(variable => variable != result || !IsStringWithoutLength(variable))
            .ToList();

        _cppWriter.OpenBlock(Signature(procedure, hosts));
        GenerateBody(node, procedure, hosts, variables);
        // RETURN na kraju tela već vraća rezultat
        if (result is not null && node.Body.LastOrDefault() is not ReturnStmt)
            _cppWriter.WriteLine($"return {result.Name};");
        _cppWriter.CloseBlock();
    }

    private void GenerateBody(ProgramUnit node, UnitSymbol unit, HostVariableAnalyzer hosts,
        IReadOnlyList<VariableSymbol> variables)
    {
        var scope = new ProcedureScope(unit, hosts);
        var exprEmitter = new ExprEmitter(diagnostics, model, scope);
        var declEmitter = new DeclEmitter(_cppWriter, exprEmitter, diagnostics, model);
        var stmtEmitter = new StmtEmitter(_cppWriter, exprEmitter, diagnostics, model, scope);

        // Redom deklarisanja: granice dummy niza mogu da koriste lokalnu konstantu, a lokalna deklaracija niz
        foreach (var variable in variables)
        {
            if (variable.Kind == VariableKind.Dummy)
                declEmitter.EmitDummyBounds(variable);
            else
                declEmitter.Emit(variable);
        }

        var hasMore = node.Body.Length > 0 || unit.Kind == UnitKind.Function;
        if (variables.Count > 0 && hasMore)
            _cppWriter.WriteEmptyLine();

        foreach (var stmt in node.Body)
            stmtEmitter.Emit(stmt);

        _headers.UnionWith(exprEmitter.RequiredHeaders);
    }

    /// <summary>
    /// Promenljive koje dobijaju red u telu: sve osim skalarnih dummy argumenata (oni su samo u potpisu) i
    /// deklaracija tipa funkcije (<c>integer :: kvadrat</c> uz eksternu funkciju), koje bi u C++-u zaklonile
    /// funkciju. Dummy niz ostaje, jer u telu dobija granice.
    /// </summary>
    private List<VariableSymbol> DeclaredVariables(ProgramUnit node, UnitSymbol unit)
    {
        var calledFunctions = AstWalker.Statements(node.Body)
            .SelectMany(AstWalker.Expressions)
            .SelectMany(AstWalker.SubExpressions)
            .OfType<NameOrCall>()
            .Where(call => model.GetSymbol(call) is UnitSymbol)
            .Select(call => call.Name)
            .ToHashSet();

        return unit.Variables
            .Where(variable => variable.Kind != VariableKind.Dummy || variable.Type.IsArray)
            .Where(variable => !(variable.Kind == VariableKind.Local && !variable.Type.IsArray
                                 && variable.Initializer is null && calledFunctions.Contains(variable.Name)))
            .ToList();
    }

    // Potpis: dummy argumenti po referenci ili kao pogled na niz (const za INTENT(IN)), pa host promenljive
    private static string Signature(UnitSymbol procedure, HostVariableAnalyzer hosts)
    {
        var returnType = procedure.Kind == UnitKind.Function
            ? TypeMapper.ToCppType(ResultOf(procedure).Type)
            : "void";

        var parameters = procedure.Params
            // Niz ide kao pogled po vrednosti: granice mu daje procedura, a elemente argument
            .Select(p => p.Type.IsArray
                ? $"{TypeMapper.ToCppViewType(p.Type, p.Intent == Intent.In)} {p.Name}"
                : Parameter(p.Type, p.Intent == Intent.In, p.Name))
            .Concat(hosts.Of(procedure).Select(host =>
                Parameter(host.Type, host.Kind == VariableKind.NamedConstant, hosts.NameIn(procedure, host))));

        return $"{returnType} {procedure.Name}({string.Join(", ", parameters)})";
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

    // Runtime, pa standardna zaglavlja koja kod koristi (odluke.md, „Intrinsici u CodeGen-u”)
    private string Preamble()
    {
        var writer = new CppWriter();
        writer.WriteLine("#include \"f2c/runtime.hpp\"");
        foreach (var header in _headers)
            writer.WriteLine($"#include <{header}>");
        writer.WriteEmptyLine();
        writer.WriteLine("using namespace f2c;");
        writer.WriteEmptyLine();
        return writer.GetCode();
    }
}

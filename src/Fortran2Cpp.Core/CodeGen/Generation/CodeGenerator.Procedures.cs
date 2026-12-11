using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.Diagnostics;
using Fortran2Cpp.Core.Semantics;

namespace Fortran2Cpp.Core.CodeGen.Generation;

// Procedure signatures and procedure header checks (decisions.md, "Subroutines and functions in CodeGen").
public partial class CodeGenerator
{
    // Signature: dummy arguments by reference or as an array view (const for INTENT(IN)), then host variables
    private string Signature(UnitSymbol procedure, HostVariableAnalyzer hosts)
    {
        var returnType = procedure.Kind == UnitKind.Function
            ? TypeMapper.ToCppType(ResultOf(procedure).Type)
            : "void";

        var parameters = procedure.Params
            // An array goes as a view by value: the procedure gives it the bounds, and the argument gives the elements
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
        ?? throw new InvalidOperationException($"Function '{function.Name}' has no result variable in the model.");

    private static bool IsStringWithoutLength(VariableSymbol variable) =>
        variable.Type is { Base: BaseType.Character, CharLength: null };

    /// <summary>Valid Fortran in a procedure header that cannot be translated exactly (F2C4002).</summary>
    private void Check(UnitSymbol procedure, IReadOnlyList<ProgramUnit> topLevel)
    {
        if (procedure.Internal.Count > 0)
            throw new InvalidOperationException(
                $"'{procedure.Name}' has CONTAINS, which the analyzer should have rejected.");

        if (procedure.Host is not null && topLevel.Any(unit => unit.Name == procedure.Name))
            Unsupported(procedure, "an internal and an external procedure with the same name");

        if (procedure.Kind == UnitKind.Function)
        {
            var result = ResultOf(procedure);
            if (result.Type.IsArray)
                Unsupported(procedure, "a function that returns an array");
            if (IsStringWithoutLength(result))
                Unsupported(procedure, "the function result must have a numeric length");
        }

        // The model gives the same for len=n (n is a PARAMETER) and len=* (no length), so the difference shows only in the AST
        foreach (var parameter in procedure.Params.Where(IsStringWithoutLength))
        {
            if (!IsAssumedLength(procedure.Node, parameter.Name))
                Unsupported(procedure, $"the length of parameter '{parameter.Name}' must be a number or *");
        }
    }

    private static bool IsAssumedLength(ProgramUnit node, string name) =>
        node.Decls.OfType<TypeDecl>()
            .SelectMany(decl => decl.Entities, (decl, entity) => (decl, entity))
            .Any(pair => pair.entity.Name == name && (pair.entity.Length ?? pair.decl.Type.Length) is { IsAssumed: true });

    private void Unsupported(UnitSymbol procedure, string reason) =>
        diagnostics.Unsupported(DiagnosticCodes.CodeGenUnsupportedNode,
            $"'{procedure.Name}' is not supported in CodeGen: {reason}", procedure.Node.Span);
}

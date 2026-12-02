using System.Text;
using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.Diagnostics;
using Fortran2Cpp.Core.Semantics;

namespace Fortran2Cpp.Core.CodeGen;

public class StmtEmitter(
    CppWriter writer,
    ExprEmitter exprEmitter,
    DiagnosticBag diagnostics,
    SemanticModel model)
{
    public void Emit(Stmt stmt)
    {
        switch(stmt)
        {
            case PrintStmt printStmt: Emit(printStmt); break;
            case ReadStmt readStmt: Emit(readStmt); break;
            case Assignment assignment: Emit(assignment); break;
            default: UnsupportedStmt(stmt); break;
        }
        
    }

    private void Emit(PrintStmt stmt)
    {
        var line = new StringBuilder("Print()");
        foreach (var item in stmt.Items)
        {
            line.Append($" << {exprEmitter.Emit(item)}");
        }

        line.Append(';');
        writer.WriteLine(line.ToString());
    }

    private void Emit(ReadStmt stmt)
    {
        var line = new StringBuilder("Read()");
        foreach (var item in stmt.Targets)
        {
            line.Append($" >> {exprEmitter.Emit(item)}");
        }

        line.Append(';');
        writer.WriteLine(line.ToString());
    }

    private void Emit(Assignment stmt)
    {
        string line;
        var targetType = model.GetType(stmt.Target);
        var valueType = model.GetType(stmt.Value);
        var targetCppType = TypeMapper.ToCppType(targetType);
        if (valueType == targetType)
            line = $"{exprEmitter.Emit(stmt.Target)} = {exprEmitter.Emit(stmt.Value)};";
        else
        {
            var conversion = TypeConversions.Get(targetType.Base, valueType.Base);
            switch (conversion)
            {
                case ConversionKind.Same:
                case ConversionKind.Implicit:
                    line = $"{exprEmitter.Emit(stmt.Target)} = {exprEmitter.Emit(stmt.Value)};";
                    break;
                case ConversionKind.Cast:
                    line = $"{exprEmitter.Emit(stmt.Target)} = static_cast<{targetCppType}>({exprEmitter.Emit(stmt.Value)});";
                    break;
                case ConversionKind.LossyCast:
                    line = $"{exprEmitter.Emit(stmt.Target)} = static_cast<{targetCppType}>({exprEmitter.Emit(stmt.Value)});";
                    diagnostics.Warning(DiagnosticCodes.LossyConversion,$"Konverzija sa gubicima iz {valueType} u {targetType}", stmt.Span);
                    break;
                case ConversionKind.Invalid:
                    throw new NotSupportedException("Conversion not supported");
                default:
                    throw new ArgumentOutOfRangeException($"Nepoznat ConversionKind: {conversion}");
            }
        }
        writer.WriteLine(line);
    }

    private void UnsupportedStmt(Stmt stmt)
    {
        diagnostics.Unsupported(DiagnosticCodes.CodeGenUnsupportedNode, $"{stmt.GetType().Name} nije podržan u CodeGen-u",
            stmt.Span);
    }
}
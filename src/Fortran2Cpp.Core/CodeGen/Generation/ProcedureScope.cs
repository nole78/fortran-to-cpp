using Fortran2Cpp.Core.Semantics;

namespace Fortran2Cpp.Core.CodeGen.Generation;

/// <summary>
/// The unit whose statements are being emitted: from it <c>RETURN</c> knows what to return, and a call to an internal procedure knows under
/// which names to pass it the host variables.
/// </summary>
public sealed record ProcedureScope(UnitSymbol Unit, HostVariableAnalyzer Hosts);

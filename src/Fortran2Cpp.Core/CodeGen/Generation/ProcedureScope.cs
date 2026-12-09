using Fortran2Cpp.Core.Semantics;

namespace Fortran2Cpp.Core.CodeGen.Generation;

/// <summary>
/// Jedinica čije se naredbe emituju: iz nje <c>RETURN</c> zna šta vraća, a poziv interne procedure pod
/// kojim imenom joj prosleđuje host promenljive.
/// </summary>
public sealed record ProcedureScope(UnitSymbol Unit, HostVariableAnalyzer Hosts);

using System.Collections.Immutable;

namespace Fortran2Cpp.Core.Ast;

// =============================================================================
// CONTRACT (draft): AST
//
// Rules:
//  - The AST is a faithful image of the SYNTAX. It does not resolve types, symbols or ambiguities;
//    SemanticAnalyzer does that and records it in the SemanticModel.
//  - All nodes are immutable and each has a SourceSpan.
//  - All names are normalized to lowercase (Fortran is case-insensitive).
//  - It depends on neither ANTLR nor C++.
//  - SemanticModel identifies nodes by REFERENCE, not by value (see SemanticModel).
// =============================================================================

public abstract record Node(SourceSpan Span);

// -----------------------------------------------------------------------------
// File and program units
// -----------------------------------------------------------------------------

/// <summary>A single source file. In phase 2 it also contains modules.</summary>
public sealed record CompilationUnit(
    string File,
    ImmutableArray<ProgramUnit> Units,
    SourceSpan Span) : Node(Span);

/// <summary>
/// The common shape of PROGRAM, SUBROUTINE and FUNCTION:
/// declarations (specification part), statements (execution part) and internal procedures (CONTAINS).
/// </summary>
public abstract record ProgramUnit(
    string Name,
    ImmutableArray<Decl> Decls,
    ImmutableArray<Stmt> Body,
    ImmutableArray<Procedure> Contains,
    SourceSpan Span) : Node(Span);

public sealed record MainProgram(
    string Name,
    ImmutableArray<Decl> Decls,
    ImmutableArray<Stmt> Body,
    ImmutableArray<Procedure> Contains,
    SourceSpan Span) : ProgramUnit(Name, Decls, Body, Contains, Span);

/// <summary>SUBROUTINE or FUNCTION, external or internal (from CONTAINS).</summary>
public abstract record Procedure(
    string Name,
    ImmutableArray<string> Params,
    ImmutableArray<Decl> Decls,
    ImmutableArray<Stmt> Body,
    ImmutableArray<Procedure> Contains,
    SourceSpan Span) : ProgramUnit(Name, Decls, Body, Contains, Span);

public sealed record Subroutine(
    string Name,
    ImmutableArray<string> Params,
    ImmutableArray<Decl> Decls,
    ImmutableArray<Stmt> Body,
    ImmutableArray<Procedure> Contains,
    SourceSpan Span) : Procedure(Name, Params, Decls, Body, Contains, Span);

/// <param name="Prefix">The type before FUNCTION, e.g. <c>real function f(x)</c>; null if there is none.</param>
/// <param name="ResultName">The name from <c>RESULT(r)</c>; null means the result is a variable named after the function.</param>
public sealed record Function(
    string Name,
    ImmutableArray<string> Params,
    TypeSpec? Prefix,
    string? ResultName,
    ImmutableArray<Decl> Decls,
    ImmutableArray<Stmt> Body,
    ImmutableArray<Procedure> Contains,
    SourceSpan Span) : Procedure(Name, Params, Decls, Body, Contains, Span);

// -----------------------------------------------------------------------------
// Declarations
// -----------------------------------------------------------------------------

public abstract record Decl(SourceSpan Span) : Node(Span);

public sealed record ImplicitNone(SourceSpan Span) : Decl(Span);

/// <summary><c>integer, parameter :: n = 10, m = 2</c> or <c>real a(5), b</c>.</summary>
public sealed record TypeDecl(
    TypeSpec Type,
    ImmutableArray<DeclAttribute> Attributes,
    ImmutableArray<EntityDecl> Entities,
    SourceSpan Span) : Decl(Span);

/// <summary>The old form: <c>PARAMETER (n = 10, pi = 3.14)</c>.</summary>
public sealed record ParameterStmt(
    ImmutableArray<NamedConstant> Constants,
    SourceSpan Span) : Decl(Span);

public sealed record NamedConstant(string Name, Expr Value, SourceSpan Span) : Node(Span);

public enum BaseType
{
    Integer,
    Real,
    DoublePrecision,
    Logical,
    Character,
}

/// <param name="Kind">
/// <c>integer(kind=8)</c>, <c>real(8)</c>. Null if not given. Phase 1 does not support it
/// (UnsupportedDetector reports it), but it stays in the AST so the exact location can be reported.
/// </param>
/// <param name="Length">For CHARACTER: <c>character(len=10)</c>, <c>character*10</c>; null means 1.</param>
public sealed record TypeSpec(
    BaseType Base,
    Expr? Kind,
    CharLength? Length,
    SourceSpan Span) : Node(Span);

/// <summary>String length: an expression, or <c>*</c> (assumed length, for dummy arguments).</summary>
public sealed record CharLength(Expr? Value, bool IsAssumed, SourceSpan Span) : Node(Span);

public abstract record DeclAttribute(SourceSpan Span) : Node(Span);
public sealed record ParameterAttr(SourceSpan Span) : DeclAttribute(Span);
public sealed record IntentAttr(Intent Intent, SourceSpan Span) : DeclAttribute(Span);
public sealed record DimensionAttr(ImmutableArray<DimSpec> Dims, SourceSpan Span) : DeclAttribute(Span);
public sealed record GenericAttr(string Name, SourceSpan Span) : DeclAttribute(Span);

public enum Intent
{
    In,
    Out,
    InOut,
}

/// <summary>One name in a declaration: <c>a(10)</c>, <c>s*20</c>, <c>n = 5</c>.</summary>
/// <param name="Dims">Dimensions given with the name; empty if there are none (then those from DIMENSION apply, if present).</param>
/// <param name="Length">Length given with the name (<c>s*20</c>); takes precedence over TypeSpec.Length.</param>
public sealed record EntityDecl(
    string Name,
    ImmutableArray<DimSpec> Dims,
    CharLength? Length,
    Expr? Init,
    SourceSpan Span) : Node(Span);

/// <summary>
/// One dimension: <c>10</c> (Lower = null, meaning 1), <c>0:9</c>, <c>n</c>.
/// Upper = null means <c>*</c> or <c>:</c>; phase 1 does not support that.
/// </summary>
public sealed record DimSpec(Expr? Lower, Expr? Upper, SourceSpan Span) : Node(Span);

// -----------------------------------------------------------------------------
// Statements
// -----------------------------------------------------------------------------

public abstract record Stmt(SourceSpan Span) : Node(Span);

/// <param name="Target">NameExpr or NameOrCall (array element).</param>
public sealed record Assignment(Expr Target, Expr Value, SourceSpan Span) : Stmt(Span);

public sealed record CallStmt(string Name, ImmutableArray<Expr> Args, SourceSpan Span) : Stmt(Span);

/// <summary>
/// IF / ELSE IF / ELSE. A one-line <c>if (c) x = 1</c> is also an IfStmt with a single branch.
/// </summary>
/// <param name="Else">null if there is no ELSE branch.</param>
public sealed record IfStmt(
    ImmutableArray<IfBranch> Branches,
    ImmutableArray<Stmt>? Else,
    SourceSpan Span) : Stmt(Span);

public sealed record IfBranch(Expr Condition, ImmutableArray<Stmt> Body, SourceSpan Span) : Node(Span);

/// <summary><c>[ime:] DO var = start, end [, step]</c>.</summary>
/// <param name="ConstructName">The construct name for <c>EXIT name</c> / <c>CYCLE name</c>; null if not given.</param>
public sealed record DoLoop(
    string? ConstructName,
    string Var,
    Expr Start,
    Expr End,
    Expr? Step,
    ImmutableArray<Stmt> Body,
    SourceSpan Span) : Stmt(Span);

/// <summary><c>DO WHILE (cond)</c>. <c>DO</c></summary>
public sealed record DoWhile(
    string? ConstructName,
    Expr Condition,
    ImmutableArray<Stmt> Body,
    SourceSpan Span) : Stmt(Span);

/// <summary>
/// <c>DO ... END DO</c> without loop control. Runs until EXIT, STOP or RETURN ends it.
/// </summary>
public sealed record DoInfinite(
    string? ConstructName,
    ImmutableArray<Stmt> Body,
    SourceSpan Span) : Stmt(Span);

public sealed record ExitStmt(string? ConstructName, SourceSpan Span) : Stmt(Span);
public sealed record CycleStmt(string? ConstructName, SourceSpan Span) : Stmt(Span);
public sealed record ContinueStmt(SourceSpan Span) : Stmt(Span);

/// <summary>
/// <c>PRINT *, ...</c> and <c>WRITE(*,*) ...</c>. Both are list-directed output to stdout,
/// so they are the same node. AstBuilder reports any other unit or format as Unsupported.
/// </summary>
public sealed record PrintStmt(ImmutableArray<Expr> Items, SourceSpan Span) : Stmt(Span);

/// <summary><c>READ *, ...</c> and <c>READ(*,*) ...</c>. The targets are NameExpr or NameOrCall.</summary>
public sealed record ReadStmt(ImmutableArray<Expr> Targets, SourceSpan Span) : Stmt(Span);

public sealed record ReturnStmt(SourceSpan Span) : Stmt(Span);

/// <param name="Code">The integer or string code from <c>STOP 1</c>; null if not given.</param>
public sealed record StopStmt(Expr? Code, SourceSpan Span) : Stmt(Span);

/// <summary>
/// A statement the parser recognizes but the phase does not support (GOTO, COMMON...).
/// It is kept in the AST so UnsupportedDetector can report the exact location; CodeGen never gets it
/// when there is an Unsupported diagnostic.
/// </summary>
public sealed record UnsupportedStmt(string Keyword, string Text, SourceSpan Span) : Stmt(Span);

// -----------------------------------------------------------------------------
// Expressions
// -----------------------------------------------------------------------------

public abstract record Expr(SourceSpan Span) : Node(Span);

/// <param name="Text">The original spelling (e.g. <c>10</c>), so nothing is lost when printing.</param>
public sealed record IntLiteral(long Value, string Text, SourceSpan Span) : Expr(Span);

/// <summary>
/// A real literal. The value is NOT parsed into a double here, so no precision is lost;
/// CodeGen turns Text into a C++ literal (<c>1.0</c> → <c>1.0f</c>, <c>1.0d0</c> → <c>1.0</c>).
/// </summary>
/// <param name="Text">The original spelling, e.g. <c>1.5e3</c>, <c>2.0d0</c>, <c>.5</c>.</param>
/// <param name="IsDouble">true if the exponent uses <c>d</c>/<c>D</c>.</param>
public sealed record RealLiteral(string Text, bool IsDouble, SourceSpan Span) : Expr(Span);

public sealed record LogicalLiteral(bool Value, SourceSpan Span) : Expr(Span);

/// <param name="Value">The content without quotes, with doubled quotes already resolved (<c>'it''s'</c> → <c>it's</c>).</param>
public sealed record StringLiteral(string Value, SourceSpan Span) : Expr(Span);

/// <summary>Just a name, without parentheses: <c>x</c>.</summary>
public sealed record NameExpr(string Name, SourceSpan Span) : Expr(Span);

/// <summary>
/// A name with parentheses: <c>a(i)</c>, <c>f(x)</c>, <c>f()</c>. Whether it is an array element or a function
/// call is resolved by SemanticAnalyzer (SemanticModel.GetNameOrCallKind).
/// </summary>
public sealed record NameOrCall(string Name, ImmutableArray<Expr> Args, SourceSpan Span) : Expr(Span);

public sealed record UnaryExpr(UnaryOp Op, Expr Operand, SourceSpan Span) : Expr(Span);

public sealed record BinaryExpr(BinaryOp Op, Expr Left, Expr Right, SourceSpan Span) : Expr(Span);

/// <summary>
/// Parentheses from the source are kept: in Fortran they change the evaluation order
/// (which matters for real numbers), and CodeGen keeps them.
/// </summary>
public sealed record ParenExpr(Expr Inner, SourceSpan Span) : Expr(Span);

public sealed record RangeExpr(Expr? Lower, Expr? Upper, Expr? Step, SourceSpan Span) : Expr(Span);

public sealed record ArrayConstructor(ImmutableArray<Expr> Items, SourceSpan Span) : Expr(Span);

public enum UnaryOp
{
    Plus,
    Minus,
    Not,
}

public enum BinaryOp
{
    // arithmetic
    Add,
    Sub,
    Mul,
    Div,
    Pow,

    // string
    Concat,

    // relational (.eq. and == are the same operator)
    Eq,
    Ne,
    Lt,
    Le,
    Gt,
    Ge,

    // logical
    And,
    Or,
    Eqv,
    Neqv,
}

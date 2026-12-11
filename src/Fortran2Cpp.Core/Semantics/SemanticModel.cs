using System.Collections.Immutable;
using Fortran2Cpp.Core.Ast;

namespace Fortran2Cpp.Core.Semantics;

// =============================================================================
// CONTRACT (draft): SemanticModel
//
// SemanticAnalyzer (front end) builds it through SemanticModelBuilder, and CodeGen (back end)
// only reads it. CodeGen never infers types or symbols on its own: it asks here for everything
// it needs.
//
// Nodes are identified by REFERENCE (ReferenceEqualityComparer). AST records have
// value equality, so two identical `i` expressions on the same line would otherwise be the same key.
// =============================================================================

// -----------------------------------------------------------------------------
// Tipovi
// -----------------------------------------------------------------------------

/// <summary>One array dimension. Lower is always set (IntLiteral 1 by default).</summary>
/// <remarks>
/// The bounds are expressions, because a dummy argument can be <c>real :: a(n)</c>.
/// For constant bounds SemanticModel.GetConstantValue returns the value.
/// </remarks>
public sealed record ArrayDim(Expr Lower, Expr Upper);

/// <param name="Dims">Empty for a scalar. Phase 1: rank 1 or 2.</param>
/// <param name="CharLength">
/// Character only: the length; null means assumed length (<c>character(len=*)</c>).
/// Ignored for other types.
/// </param>
public sealed record FortranType(
    BaseType Base,
    ImmutableArray<ArrayDim> Dims,
    long? CharLength = null)
{
    public int Rank => Dims.IsDefault ? 0 : Dims.Length;
    public bool IsArray => Rank > 0;
    public bool IsNumeric => Base is BaseType.Integer or BaseType.Real or BaseType.DoublePrecision;

    /// <summary>The same type without dimensions, e.g. the element type of an array.</summary>
    public FortranType ElementType => IsArray ? this with { Dims = [] } : this;

    public static readonly FortranType Integer = new(BaseType.Integer, []);
    public static readonly FortranType Real = new(BaseType.Real, []);
    public static readonly FortranType Double = new(BaseType.DoublePrecision, []);
    public static readonly FortranType Logical = new(BaseType.Logical, []);
    public static FortranType Character(long? length) => new(BaseType.Character, [], length);

    public FortranType WithDims(params ArrayDim[] dims) => this with { Dims = [.. dims] };

    // Value equality for ImmutableArray compares references, so here we compare by hand
    // only the base type, the length and the rank (bounds are expressions and are not compared).
    public bool Equals(FortranType? other) =>
        other is not null && Base == other.Base && Rank == other.Rank && CharLength == other.CharLength;

    public override int GetHashCode() => HashCode.Combine(Base, Rank, CharLength);

    // A hand-written ToString keeps the record from printing all public properties on its own
    // (ElementType returns this for a scalar, so printing recursed forever).
    public override string ToString()
    {
        var name = Base switch
        {
            BaseType.Integer => "INTEGER",
            BaseType.Real => "REAL",
            BaseType.DoublePrecision => "DOUBLE PRECISION",
            BaseType.Logical => "LOGICAL",
            BaseType.Character => CharLength is { } n ? $"CHARACTER(len={n})" : "CHARACTER(len=*)",
            _ => Base.ToString().ToUpperInvariant(),
        };
        return IsArray ? $"{name}, rank {Rank}" : name;
    }
}

// -----------------------------------------------------------------------------
// Simboli
// -----------------------------------------------------------------------------

/// <summary>
/// Symbols are classes (not records), because they contain cycles (variable → unit → variables)
/// and are compared by reference. They are created only through SemanticModelBuilder.
/// </summary>
public abstract class Symbol
{
    private protected Symbol(string name, SourceSpan declaredAt)
    {
        Name = name;
        DeclaredAt = declaredAt;
    }

    /// <summary>The name in lowercase, as in the AST.</summary>
    public string Name { get; }

    public SourceSpan DeclaredAt { get; }

    public override string ToString() => $"{GetType().Name}({Name})";
}

public enum VariableKind
{
    Local,

    /// <summary>A procedure's dummy argument. Passed by reference.</summary>
    Dummy,

    /// <summary>The function result variable (the function name or the name from RESULT).</summary>
    FunctionResult,

    /// <summary>A PARAMETER constant. The value is in ConstantValue.</summary>
    NamedConstant,
}

public sealed class VariableSymbol : Symbol
{
    internal VariableSymbol(
        string name,
        FortranType type,
        VariableKind kind,
        UnitSymbol owner,
        SourceSpan declaredAt,
        Intent? intent,
        bool isImplicitlyTyped,
        Expr? initializer,
        object? constantValue)
        : base(name, declaredAt)
    {
        Type = type;
        Kind = kind;
        Owner = owner;
        Intent = intent;
        IsImplicitlyTyped = isImplicitlyTyped;
        Initializer = initializer;
        ConstantValue = constantValue;
    }

    public FortranType Type { get; }
    public VariableKind Kind { get; }

    /// <summary>The unit it is declared in. If it differs from the current one, that is host association.</summary>
    public UnitSymbol Owner { get; }

    /// <summary>Dummy only; null means INTENT was not given.</summary>
    public Intent? Intent { get; }

    /// <summary>Not declared; the type comes from the first letter (I–N → INTEGER, otherwise REAL).</summary>
    public bool IsImplicitlyTyped { get; }

    /// <summary>The expression from the declaration (<c>integer :: x = 0</c>) or the PARAMETER value.</summary>
    public Expr? Initializer { get; }

    /// <summary>
    /// For NamedConstant: the computed value (long, double, bool or string).
    /// REAL and DOUBLE PRECISION are both double; the type comes from Type.
    /// </summary>
    public object? ConstantValue { get; }

    /// <summary>
    /// Fortran: a local variable initialized in its declaration implicitly has SAVE,
    /// i.e. it keeps its value between calls. In C++ it must be <c>static</c>.
    /// </summary>
    public bool IsSaved =>
        Kind == VariableKind.Local && Initializer is not null && Owner.Kind != UnitKind.Program;
}

public enum UnitKind
{
    Program,
    Subroutine,
    Function,
    // Module comes in phase 2
}

public sealed class UnitSymbol : Symbol
{
    private readonly Dictionary<string, VariableSymbol> _variables = new(StringComparer.Ordinal);
    private readonly List<VariableSymbol> _orderedVariables = [];
    private readonly List<UnitSymbol> _internal = [];

    internal UnitSymbol(ProgramUnit node, UnitKind kind, UnitSymbol? host)
        : base(node.Name, node.Span)
    {
        Node = node;
        Kind = kind;
        Host = host;
    }

    public ProgramUnit Node { get; }
    public UnitKind Kind { get; }

    /// <summary>The unit that contains this one in CONTAINS; null for an external procedure and the program.</summary>
    public UnitSymbol? Host { get; }

    /// <summary>Internal procedures from CONTAINS, in source order.</summary>
    public IReadOnlyList<UnitSymbol> Internal => _internal;

    /// <summary>
    /// ALL variables of this unit in declaration order, including dummy arguments,
    /// the function result, constants and implicitly typed variables (which have no Decl
    /// in the AST, so CodeGen builds declarations from here, not from the AST).
    /// </summary>
    public IReadOnlyList<VariableSymbol> Variables => _orderedVariables;

    /// <summary>Dummy arguments in the order of the procedure header.</summary>
    public ImmutableArray<VariableSymbol> Params =>
        Node is Procedure p ? [.. p.Params.Select(n => _variables[n])] : [];

    /// <summary>The result variable; null if the unit is not a function.</summary>
    public VariableSymbol? Result =>
        Node is Function f ? _variables.GetValueOrDefault(f.ResultName ?? f.Name) : null;

    /// <summary>Only the variables of this unit; does not look into the host.</summary>
    public VariableSymbol? Lookup(string name) => _variables.GetValueOrDefault(name);

    internal void AddVariable(VariableSymbol v)
    {
        if (!_variables.TryAdd(v.Name, v))
            throw new InvalidOperationException($"'{v.Name}' is already declared in '{Name}'.");
        _orderedVariables.Add(v);
    }

    internal void AddInternal(UnitSymbol u) => _internal.Add(u);
}

// -----------------------------------------------------------------------------
// Model
// -----------------------------------------------------------------------------

public enum NameOrCallKind
{
    ArrayElement,
    FunctionCall,
    IntrinsicCall
}

public sealed class SemanticModel
{
    private readonly Dictionary<Node, Symbol> _symbols;
    private readonly Dictionary<Expr, FortranType> _types;
    private readonly Dictionary<NameOrCall, NameOrCallKind> _kinds;
    private readonly Dictionary<Expr, object> _constants;

    internal SemanticModel(
        ImmutableArray<UnitSymbol> units,
        Dictionary<Node, Symbol> symbols,
        Dictionary<Expr, FortranType> types,
        Dictionary<NameOrCall, NameOrCallKind> kinds,
        Dictionary<Expr, object> constants)
    {
        Units = units;
        _symbols = symbols;
        _types = types;
        _kinds = kinds;
        _constants = constants;
    }

    /// <summary>Top-level units (the program and external procedures), in source order.</summary>
    public ImmutableArray<UnitSymbol> Units { get; }

    /// <summary>
    /// The symbol a node refers to. These are bound:
    /// NameExpr, NameOrCall, CallStmt, DoLoop (the loop variable), EntityDecl,
    /// NamedConstant and ProgramUnit.
    /// </summary>
    public Symbol? GetSymbol(Node node) => _symbols.GetValueOrDefault(node);

    public VariableSymbol GetVariable(Node node) =>
        GetSymbol(node) as VariableSymbol
        ?? throw Missing(node, "variable");

    public UnitSymbol GetUnit(Node node) =>
        GetSymbol(node) as UnitSymbol
        ?? throw Missing(node, "unit");

    /// <summary>The type of EVERY expression, including literals and intermediate results.</summary>
    public FortranType GetType(Expr expr) =>
        _types.TryGetValue(expr, out var t) ? t : throw Missing(expr, "type");

    public NameOrCallKind GetNameOrCallKind(NameOrCall node) =>
        _kinds.TryGetValue(node, out var k) ? k : throw Missing(node, "kind (array or call)");

    /// <summary>The value of a constant expression (long, double, bool or string); null if it is not constant.</summary>
    public object? GetConstantValue(Expr expr) => _constants.GetValueOrDefault(expr);

    // Missing data is a bug in SemanticAnalyzer, not an input error, so an exception is justified.
    private static InvalidOperationException Missing(Node node, string what) =>
        new($"SemanticModel has no '{what}' for {node.GetType().Name} at {node.Span}.");
}

/// <summary>
/// The only way to create a SemanticModel. SemanticAnalyzer uses it, and CodeGen
/// tests use it to build a model by hand without the parser.
/// </summary>
public sealed class SemanticModelBuilder
{
    private readonly List<UnitSymbol> _units = [];
    private readonly Dictionary<Node, Symbol> _symbols = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Expr, FortranType> _types = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<NameOrCall, NameOrCallKind> _kinds = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Expr, object> _constants = new(ReferenceEqualityComparer.Instance);

    /// <summary>Declares a unit and binds it to its AST node.</summary>
    public UnitSymbol DeclareUnit(ProgramUnit node, UnitSymbol? host = null)
    {
        var kind = node switch
        {
            MainProgram => UnitKind.Program,
            Subroutine => UnitKind.Subroutine,
            Function => UnitKind.Function,
            _ => throw new ArgumentException($"Unknown unit: {node.GetType().Name}"),
        };

        var unit = new UnitSymbol(node, kind, host);
        if (host is null) _units.Add(unit);
        else host.AddInternal(unit);

        _symbols[node] = unit;
        return unit;
    }

    public VariableSymbol DeclareVariable(
        UnitSymbol owner,
        string name,
        FortranType type,
        VariableKind kind = VariableKind.Local,
        Intent? intent = null,
        bool isImplicitlyTyped = false,
        Expr? initializer = null,
        object? constantValue = null,
        SourceSpan? declaredAt = null)
    {
        var v = new VariableSymbol(
            name, type, kind, owner, declaredAt ?? SourceSpan.None,
            intent, isImplicitlyTyped, initializer, constantValue);
        owner.AddVariable(v);
        return v;
    }

    public SemanticModelBuilder Bind(Node node, Symbol symbol)
    {
        _symbols[node] = symbol;
        return this;
    }

    public SemanticModelBuilder SetType(Expr expr, FortranType type)
    {
        _types[expr] = type;
        return this;
    }

    public SemanticModelBuilder SetKind(NameOrCall node, NameOrCallKind kind)
    {
        _kinds[node] = kind;
        return this;
    }

    public SemanticModelBuilder SetConstant(Expr expr, object value)
    {
        _constants[expr] = value;
        return this;
    }

    public SemanticModel Build() =>
        new([.. _units], new(_symbols, ReferenceEqualityComparer.Instance),
            new(_types, ReferenceEqualityComparer.Instance),
            new(_kinds, ReferenceEqualityComparer.Instance),
            new(_constants, ReferenceEqualityComparer.Instance));
}

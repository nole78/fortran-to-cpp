using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.Semantics;

namespace Fortran2Cpp.Tests.CodeGen;

/// <summary>
/// A small program that is not a sample from <c>samples/</c> (samples are not changed): the Fortran source and a hand-made AST
/// of the same program. The E2E test writes the source to a temporary folder and compares gfortran with the translation.
/// </summary>
internal sealed record ProgramCase(string Name, string Source, SampleAst Ast);

/// <summary>
/// Samples from the acceptance criterion of issue #15 (control flow) and small programs for edge cases of the
/// <c>DO</c> loop. <c>04_do</c> and <c>05_do_while</c> use <c>mod</c>, which the analyzer marks as
/// <see cref="NameOrCallKind.IntrinsicCall"/>, without a symbol (decision "Intrinsics" #1).
/// </summary>
internal static partial class Phase1Samples
{
    private static readonly FortranType Int = FortranType.Integer;
    private static readonly FortranType Bool = FortranType.Logical;

    /// <summary>
    /// <code>
    /// program test_if
    ///     implicit none
    ///     integer :: x
    ///     x = 5
    ///     if (x > 10) then
    ///         print *, 'veliko'
    ///     else if (x > 3) then
    ///         print *, 'srednje'
    ///     else
    ///         print *, 'malo'
    ///     end if
    ///     if (x == 5) print *, 'jednako pet'
    ///     if (x /= 5) print *, 'ovo se ne ispisuje'
    /// end program test_if
    /// </code>
    /// A one-line IF is an IfStmt with one branch and no ELSE (AstNodes, IfStmt).
    /// </summary>
    public static SampleAst If()
    {
        var s = new SampleBuilder("03_if.f90", "test_if");
        var x = s.Local("x", Int, 3);

        return s.Build("03_if",
        [
            s.Assign(4, s.Ref(x), s.Int(5)),
            s.IfElse(5,
                [
                    s.Branch(5, s.Bin(BinaryOp.Gt, s.Ref(x), s.Int(10), Bool), s.Print(6, s.Str("veliko"))),
                    s.Branch(7, s.Bin(BinaryOp.Gt, s.Ref(x), s.Int(3), Bool), s.Print(8, s.Str("srednje"))),
                ],
                s.Print(10, s.Str("malo"))),
            s.If(12, s.Bin(BinaryOp.Eq, s.Ref(x), s.Int(5), Bool), s.Print(12, s.Str("jednako pet"))),
            s.If(13, s.Bin(BinaryOp.Ne, s.Ref(x), s.Int(5), Bool), s.Print(13, s.Str("ovo se ne ispisuje"))),
        ]);
    }

    /// <summary>
    /// <code>
    /// program logika
    ///     implicit none
    ///     logical :: p, q
    ///     integer :: x
    ///     x = 4
    ///     p = .true.
    ///     q = .false.
    ///     print *, p .and. q
    ///     print *, p .or. q
    ///     print *, .not. p .and. q        ! (.not. p) .and. q
    ///     print *, p .eqv. q
    ///     print *, p .neqv. q
    ///     print *, x .gt. 3 .and. x .lt. 10
    ///     print *, x >= 4, x &lt;= 3, x == 4, x /= 4
    /// end program logika
    /// </code>
    /// The PRINT items are logical expressions and comparisons, which bind weaker than <c>&lt;&lt;</c> in C++.
    /// </summary>
    public static SampleAst Logika()
    {
        var s = new SampleBuilder("06_logika.f90", "logika");
        var p = s.Local("p", Bool, 3);
        var q = s.Local("q", Bool, 3);
        var x = s.Local("x", Int, 4);

        return s.Build("06_logika",
        [
            s.Assign(5, s.Ref(x), s.Int(4)),
            s.Assign(6, s.Ref(p), s.Bool(true)),
            s.Assign(7, s.Ref(q), s.Bool(false)),
            s.Print(8, s.Bin(BinaryOp.And, s.Ref(p), s.Ref(q), Bool)),
            s.Print(9, s.Bin(BinaryOp.Or, s.Ref(p), s.Ref(q), Bool)),
            s.Print(10, s.Bin(BinaryOp.And, s.Un(UnaryOp.Not, s.Ref(p), Bool), s.Ref(q), Bool)),
            s.Print(11, s.Bin(BinaryOp.Eqv, s.Ref(p), s.Ref(q), Bool)),
            s.Print(12, s.Bin(BinaryOp.Neqv, s.Ref(p), s.Ref(q), Bool)),
            s.Print(13, s.Bin(BinaryOp.And,
                s.Bin(BinaryOp.Gt, s.Ref(x), s.Int(3), Bool),
                s.Bin(BinaryOp.Lt, s.Ref(x), s.Int(10), Bool), Bool)),
            s.Print(14,
                s.Bin(BinaryOp.Ge, s.Ref(x), s.Int(4), Bool),
                s.Bin(BinaryOp.Le, s.Ref(x), s.Int(3), Bool),
                s.Bin(BinaryOp.Eq, s.Ref(x), s.Int(4), Bool),
                s.Bin(BinaryOp.Ne, s.Ref(x), s.Int(4), Bool)),
        ]);
    }

    /// <summary>
    /// <code>
    /// PROGRAM Mixed
    ///     IMPLICIT NONE
    ///     INTEGER :: Counter
    ///     Counter = 0
    ///     DO WHILE (Counter .LT. 3)
    ///         Counter = Counter + 1
    ///         PRINT *, Counter
    ///     END DO
    ///     IF (Counter == 3) THEN
    ///         PRINT *, 'ok'
    ///     ENDIF
    /// END PROGRAM Mixed
    /// </code>
    /// Names are lowercase in the AST (contract #2).
    /// </summary>
    public static SampleAst VelikoMalo()
    {
        var s = new SampleBuilder("13_veliko_malo.f90", "mixed");
        var counter = s.Local("counter", Int, 3);

        return s.Build("13_veliko_malo",
        [
            s.Assign(4, s.Ref(counter), s.Int(0)),
            s.DoWhile(5, s.Bin(BinaryOp.Lt, s.Ref(counter), s.Int(3), Bool),
                s.Assign(6, s.Ref(counter), s.Bin(BinaryOp.Add, s.Ref(counter), s.Int(1), Int)),
                s.Print(7, s.Ref(counter))),
            s.If(9, s.Bin(BinaryOp.Eq, s.Ref(counter), s.Int(3), Bool), s.Print(10, s.Str("ok"))),
        ]);
    }

    /// <summary>
    /// <code>
    /// ! Cita n, pa n celih brojeva, i ispisuje njihov zbir
    /// program zbir
    ///     implicit none
    ///     integer :: n, i, x, s
    ///     read *, n
    ///     s = 0
    ///     do i = 1, n
    ///         read *, x
    ///         s = s + x
    ///     end do
    ///     print *, 'zbir =', s
    /// end program zbir
    /// </code>
    /// The input <c>02_los_unos.txt</c> interrupts READ in the middle of the loop (exit code 2, runtime decisions #9).
    /// </summary>
    public static SampleAst Zbir()
    {
        var b = new SampleBuilder("main.f90", "zbir");
        var n = b.Local("n", Int, 4);
        var i = b.Local("i", Int, 4);
        var x = b.Local("x", Int, 4);
        var s = b.Local("s", Int, 4);

        return b.Build("14_zbir",
        [
            b.Read(5, b.Ref(n)),
            b.Assign(6, b.Ref(s), b.Int(0)),
            b.Do(7, i, b.Int(1), b.Ref(n), null,
                b.Read(8, b.Ref(x)),
                b.Assign(9, b.Ref(s), b.Bin(BinaryOp.Add, b.Ref(s), b.Ref(x), Int))),
            b.Print(11, b.Str("zbir ="), b.Ref(s)),
        ]);
    }

    /// <summary>
    /// <code>
    /// program petlje
    ///     implicit none
    ///     integer :: i, s
    ///     s = 0
    ///     do i = 1, 10
    ///         s = s + i
    ///     end do
    ///     print *, 'suma 1..10 =', s
    ///
    ///     do i = 10, 1, -3
    ///         print *, i
    ///     end do
    ///
    ///     do i = 1, 100
    ///         if (mod(i, 2) == 0) cycle
    ///         if (i > 7) exit
    ///         print *, 'neparan', i
    ///     end do
    ///     print *, 'i posle petlje =', i
    /// end program petlje
    /// </code>
    /// </summary>
    public static SampleAst Do()
    {
        var b = new SampleBuilder("04_do.f90", "petlje");
        var i = b.Local("i", Int, 3);
        var s = b.Local("s", Int, 3);

        return b.Build("04_do",
        [
            b.Assign(4, b.Ref(s), b.Int(0)),
            b.Do(5, i, b.Int(1), b.Int(10), null,
                b.Assign(6, b.Ref(s), b.Bin(BinaryOp.Add, b.Ref(s), b.Ref(i), Int))),
            b.Print(8, b.Str("suma 1..10 ="), b.Ref(s)),
            b.Do(10, i, b.Int(10), b.Int(1), b.Negative(3),
                b.Print(11, b.Ref(i))),
            b.Do(14, i, b.Int(1), b.Int(100), null,
                b.If(15, b.Bin(BinaryOp.Eq, b.Intrinsic("mod", Int, b.Ref(i), b.Int(2)), b.Int(0), Bool),
                    b.Cycle(15)),
                b.If(16, b.Bin(BinaryOp.Gt, b.Ref(i), b.Int(7), Bool),
                    b.Exit(16)),
                b.Print(17, b.Str("neparan"), b.Ref(i))),
            b.Print(19, b.Str("i posle petlje ="), b.Ref(i)),
        ]);
    }

    /// <summary>
    /// <code>
    /// program test_while
    ///     implicit none
    ///     integer :: n, steps
    ///     n = 27
    ///     steps = 0
    ///     do while (n /= 1)
    ///         if (mod(n, 2) == 0) then
    ///             n = n / 2
    ///         else
    ///             n = 3 * n + 1
    ///         end if
    ///         steps = steps + 1
    ///     end do
    ///     print *, 'koraka:', steps
    /// end program test_while
    /// </code>
    /// </summary>
    public static SampleAst DoWhile()
    {
        var b = new SampleBuilder("05_do_while.f90", "test_while");
        var n = b.Local("n", Int, 3);
        var steps = b.Local("steps", Int, 3);

        return b.Build("05_do_while",
        [
            b.Assign(4, b.Ref(n), b.Int(27)),
            b.Assign(5, b.Ref(steps), b.Int(0)),
            b.DoWhile(6, b.Bin(BinaryOp.Ne, b.Ref(n), b.Int(1), Bool),
                b.IfElse(7,
                    [
                        b.Branch(7, b.Bin(BinaryOp.Eq, b.Intrinsic("mod", Int, b.Ref(n), b.Int(2)), b.Int(0), Bool),
                            b.Assign(8, b.Ref(n), b.Bin(BinaryOp.Div, b.Ref(n), b.Int(2), Int))),
                    ],
                    b.Assign(10, b.Ref(n),
                        b.Bin(BinaryOp.Add, b.Bin(BinaryOp.Mul, b.Int(3), b.Ref(n), Int), b.Int(1), Int))),
                b.Assign(12, b.Ref(steps), b.Bin(BinaryOp.Add, b.Ref(steps), b.Int(1), Int))),
            b.Print(14, b.Str("koraka:"), b.Ref(steps)),
        ]);
    }

    // ---------------------------------------------------------------------
    // DO loop edge cases (#15). The expected output was checked with gfortran 14.2.
    // Fortran computes the trip count in advance, max((end - start + step) / step, 0), and the loop
    // variable after the loop has the value start + trip_count * step.
    // ---------------------------------------------------------------------

    public static IEnumerable<ProgramCase> DoLoopCases() =>
    [
        NegativeStep(), EmptyRange(), EmptyRangeNegativeStep(), LowerBoundNotOne(), BoundsEvaluatedOnce(),
        StepNotDividingRange(), VariableNegativeStep(), ExitKeepsValue(), CycleAdvancesLoop(),
        ExitLeavesInnerLoopOnly(), InfiniteLoopWithExit(), EndReadsLoopVariable(),
    ];

    /// <summary>
    /// Prints <c>10 7 4 1</c>, then <c>-2</c>: the step does not have to hit the end, and after the loop
    /// <c>i</c> is one step past the last iteration.
    /// </summary>
    private static ProgramCase NegativeStep()
    {
        const string source = """
            program negativan_korak
                implicit none
                integer :: i
                do i = 10, 1, -3
                    print *, i
                end do
                print *, i
            end program negativan_korak

            """;
        var s = new SampleBuilder("negativan_korak.f90", "negativan_korak");
        var i = s.Local("i", Int, 3);
        return new ProgramCase("negativan_korak", source, s.Build("negativan_korak",
        [
            s.Do(4, i, s.Int(10), s.Int(1), s.Un(UnaryOp.Minus, s.Int(3), Int), s.Print(5, s.Ref(i))),
            s.Print(7, s.Ref(i)),
        ]));
    }

    /// <summary>The body never runs, and <c>i</c> after the loop is start: prints only <c>5</c>.</summary>
    private static ProgramCase EmptyRange()
    {
        const string source = """
            program prazna_petlja
                implicit none
                integer :: i
                do i = 5, 1
                    print *, 'telo'
                end do
                print *, i
            end program prazna_petlja

            """;
        var s = new SampleBuilder("prazna_petlja.f90", "prazna_petlja");
        var i = s.Local("i", Int, 3);
        return new ProgramCase("prazna_petlja", source, s.Build("prazna_petlja",
        [
            s.Do(4, i, s.Int(5), s.Int(1), null, s.Print(5, s.Str("telo"))),
            s.Print(7, s.Ref(i)),
        ]));
    }

    /// <summary>A negative step, and start is below the end: no iterations, prints only <c>1</c>.</summary>
    private static ProgramCase EmptyRangeNegativeStep()
    {
        const string source = """
            program prazna_negativan_korak
                implicit none
                integer :: i
                do i = 1, 5, -1
                    print *, 'telo'
                end do
                print *, i
            end program prazna_negativan_korak

            """;
        var s = new SampleBuilder("prazna_negativan_korak.f90", "prazna_negativan_korak");
        var i = s.Local("i", Int, 3);
        return new ProgramCase("prazna_negativan_korak", source, s.Build("prazna_negativan_korak",
        [
            s.Do(4, i, s.Int(1), s.Int(5), s.Un(UnaryOp.Minus, s.Int(1), Int), s.Print(5, s.Str("telo"))),
            s.Print(7, s.Ref(i)),
        ]));
    }

    /// <summary>Start below zero: prints <c>-2 -1 0 1 2</c>, then <c>3</c>.</summary>
    private static ProgramCase LowerBoundNotOne()
    {
        const string source = """
            program donja_granica
                implicit none
                integer :: i
                do i = -2, 2
                    print *, i
                end do
                print *, i
            end program donja_granica

            """;
        var s = new SampleBuilder("donja_granica.f90", "donja_granica");
        var i = s.Local("i", Int, 3);
        return new ProgramCase("donja_granica", source, s.Build("donja_granica",
        [
            s.Do(4, i, s.Un(UnaryOp.Minus, s.Int(2), Int), s.Int(2), null, s.Print(5, s.Ref(i))),
            s.Print(7, s.Ref(i)),
        ]));
    }

    /// <summary>
    /// The end is computed once, before the first iteration: changing <c>n</c> in the body does not shorten the loop.
    /// Prints <c>1 2 3</c>, then <c>0 4</c>.
    /// </summary>
    private static ProgramCase BoundsEvaluatedOnce()
    {
        const string source = """
            program granice_jednom
                implicit none
                integer :: i, n
                n = 3
                do i = 1, n
                    n = 0
                    print *, i
                end do
                print *, n, i
            end program granice_jednom

            """;
        var s = new SampleBuilder("granice_jednom.f90", "granice_jednom");
        var i = s.Local("i", Int, 3);
        var n = s.Local("n", Int, 3);
        return new ProgramCase("granice_jednom", source, s.Build("granice_jednom",
        [
            s.Assign(4, s.Ref(n), s.Int(3)),
            s.Do(5, i, s.Int(1), s.Ref(n), null,
                s.Assign(6, s.Ref(n), s.Int(0)),
                s.Print(7, s.Ref(i))),
            s.Print(9, s.Ref(n), s.Ref(i)),
        ]));
    }

    /// <summary>
    /// The end reads the loop variable: Fortran computes it with the old value (<c>3 + 5</c>), before it
    /// sets <c>i = 1</c>. Prints <c>1 2 3 4 5 6 7 8</c>, then <c>9</c>. So the translation computes <c>_stop</c>
    /// before <c>i = 1</c> (addendum to decision More readable generated code #2).
    /// </summary>
    private static ProgramCase EndReadsLoopVariable()
    {
        const string source = """
            program kraj_cita_i
                implicit none
                integer :: i
                i = 3
                do i = 1, i + 5
                    print *, i
                end do
                print *, i
            end program kraj_cita_i

            """;
        var s = new SampleBuilder("kraj_cita_i.f90", "kraj_cita_i");
        var i = s.Local("i", Int, 3);
        return new ProgramCase("kraj_cita_i", source, s.Build("kraj_cita_i",
        [
            s.Assign(4, s.Ref(i), s.Int(3)),
            s.Do(5, i, s.Int(1), s.Bin(BinaryOp.Add, s.Ref(i), s.Int(5), Int), null, s.Print(6, s.Ref(i))),
            s.Print(8, s.Ref(i)),
        ]));
    }

    /// <summary>
    /// <c>do i = 1, 10, 4</c> prints <c>1 5 9</c>, then <c>13</c>: after the loop <c>i</c> is not <c>end + step</c>
    /// (14), but <c>start + trip_count * step</c>.
    /// </summary>
    private static ProgramCase StepNotDividingRange()
    {
        const string source = """
            program korak_ne_deli
                implicit none
                integer :: i
                do i = 1, 10, 4
                    print *, i
                end do
                print *, i
            end program korak_ne_deli

            """;
        var s = new SampleBuilder("korak_ne_deli.f90", "korak_ne_deli");
        var i = s.Local("i", Int, 3);
        return new ProgramCase("korak_ne_deli", source, s.Build("korak_ne_deli",
        [
            s.Do(4, i, s.Int(1), s.Int(10), s.Int(4), s.Print(5, s.Ref(i))),
            s.Print(7, s.Ref(i)),
        ]));
    }

    /// <summary>
    /// The loop direction is known only at run time: the step is a variable with a negative value.
    /// Prints <c>6 4 2</c>, then <c>0</c>.
    /// </summary>
    private static ProgramCase VariableNegativeStep()
    {
        const string source = """
            program korak_promenljiva
                implicit none
                integer :: i, k
                k = -2
                do i = 6, 1, k
                    print *, i
                end do
                print *, i
            end program korak_promenljiva

            """;
        var s = new SampleBuilder("korak_promenljiva.f90", "korak_promenljiva");
        var i = s.Local("i", Int, 3);
        var k = s.Local("k", Int, 3);
        return new ProgramCase("korak_promenljiva", source, s.Build("korak_promenljiva",
        [
            s.Assign(4, s.Ref(k), s.Un(UnaryOp.Minus, s.Int(2), Int)),
            s.Do(5, i, s.Int(6), s.Int(1), s.Ref(k), s.Print(6, s.Ref(i))),
            s.Print(8, s.Ref(i)),
        ]));
    }

    /// <summary>EXIT leaves the loop variable at the value of that iteration: prints <c>4</c>.</summary>
    private static ProgramCase ExitKeepsValue()
    {
        const string source = """
            program exit_vrednost
                implicit none
                integer :: i
                do i = 1, 10
                    if (i == 4) exit
                end do
                print *, i
            end program exit_vrednost

            """;
        var s = new SampleBuilder("exit_vrednost.f90", "exit_vrednost");
        var i = s.Local("i", Int, 3);
        return new ProgramCase("exit_vrednost", source, s.Build("exit_vrednost",
        [
            s.Do(4, i, s.Int(1), s.Int(10), null,
                s.If(5, s.Bin(BinaryOp.Eq, s.Ref(i), s.Int(4), Bool), s.Exit(5))),
            s.Print(7, s.Ref(i)),
        ]));
    }

    /// <summary>
    /// CYCLE skips the rest of the body, but the loop still advances: prints <c>1 2 4 5</c>, then <c>6</c>.
    /// A translation that moves the variable at the end of the body, which <c>continue</c> skips, loops forever here.
    /// </summary>
    private static ProgramCase CycleAdvancesLoop()
    {
        const string source = """
            program cycle_napreduje
                implicit none
                integer :: i
                do i = 1, 5
                    if (i == 3) cycle
                    print *, i
                end do
                print *, i
            end program cycle_napreduje

            """;
        var s = new SampleBuilder("cycle_napreduje.f90", "cycle_napreduje");
        var i = s.Local("i", Int, 3);
        return new ProgramCase("cycle_napreduje", source, s.Build("cycle_napreduje",
        [
            s.Do(4, i, s.Int(1), s.Int(5), null,
                s.If(5, s.Bin(BinaryOp.Eq, s.Ref(i), s.Int(3), Bool), s.Cycle(5)),
                s.Print(6, s.Ref(i))),
            s.Print(8, s.Ref(i)),
        ]));
    }

    /// <summary>
    /// EXIT without a name leaves only the inner loop: prints <c>1 1</c>, <c>2 1</c>, <c>3 1</c>, then <c>4 2</c>.
    /// </summary>
    private static ProgramCase ExitLeavesInnerLoopOnly()
    {
        const string source = """
            program exit_unutrasnje
                implicit none
                integer :: i, j
                do i = 1, 3
                    do j = 1, 3
                        if (j == 2) exit
                        print *, i, j
                    end do
                end do
                print *, i, j
            end program exit_unutrasnje

            """;
        var s = new SampleBuilder("exit_unutrasnje.f90", "exit_unutrasnje");
        var i = s.Local("i", Int, 3);
        var j = s.Local("j", Int, 3);
        return new ProgramCase("exit_unutrasnje", source, s.Build("exit_unutrasnje",
        [
            s.Do(4, i, s.Int(1), s.Int(3), null,
                s.Do(5, j, s.Int(1), s.Int(3), null,
                    s.If(6, s.Bin(BinaryOp.Eq, s.Ref(j), s.Int(2), Bool), s.Exit(6)),
                    s.Print(7, s.Ref(i), s.Ref(j)))),
            s.Print(10, s.Ref(i), s.Ref(j)),
        ]));
    }

    /// <summary><c>DO</c> without control (DoInfinite) ended by EXIT: prints <c>1 2 3</c>, then <c>4</c>.</summary>
    private static ProgramCase InfiniteLoopWithExit()
    {
        const string source = """
            program do_bez_kontrole
                implicit none
                integer :: i
                i = 0
                do
                    i = i + 1
                    if (i > 3) exit
                    print *, i
                end do
                print *, i
            end program do_bez_kontrole

            """;
        var s = new SampleBuilder("do_bez_kontrole.f90", "do_bez_kontrole");
        var i = s.Local("i", Int, 3);
        return new ProgramCase("do_bez_kontrole", source, s.Build("do_bez_kontrole",
        [
            s.Assign(4, s.Ref(i), s.Int(0)),
            s.DoForever(5,
                s.Assign(6, s.Ref(i), s.Bin(BinaryOp.Add, s.Ref(i), s.Int(1), Int)),
                s.If(7, s.Bin(BinaryOp.Gt, s.Ref(i), s.Int(3), Bool), s.Exit(7)),
                s.Print(8, s.Ref(i))),
            s.Print(10, s.Ref(i)),
        ]));
    }

    /// <summary>
    /// REAL bounds and step with an INTEGER loop variable. Not standard Fortran (gfortran accepts it
    /// with "Deleted feature"), and the SemanticAnalyzer lets it through. Start, end and step are converted to the
    /// variable's type by truncation before the loop: step 2.7 is 2, and <c>do i = 1.9, 4.9</c> is <c>do i = 1, 4</c>.
    /// Prints <c>1 3 5 7 9</c>, <c>11</c>, <c>1 2 3 4</c>, <c>5</c>. It is not in <see cref="DoLoopCases"/>, because
    /// every truncation gives F2C4001 (decision from 2026-12-02 #7).
    /// </summary>
    public static ProgramCase RealBounds()
    {
        const string source = """
            program realne_granice
                implicit none
                integer :: i
                real :: r
                r = 2.7
                do i = 1, 10, r
                    print *, i
                end do
                print *, i
                do i = 1.9, 4.9
                    print *, i
                end do
                print *, i
            end program realne_granice

            """;
        var s = new SampleBuilder("realne_granice.f90", "realne_granice");
        var i = s.Local("i", Int, 3);
        var r = s.Local("r", FortranType.Real, 4);
        return new ProgramCase("realne_granice", source, s.Build("realne_granice",
        [
            s.Assign(5, s.Ref(r), s.Real("2.7")),
            s.Do(6, i, s.Int(1), s.Int(10), s.Ref(r), s.Print(7, s.Ref(i))),
            s.Print(9, s.Ref(i)),
            s.Do(10, i, s.Real("1.9"), s.Real("4.9"), null, s.Print(11, s.Ref(i))),
            s.Print(13, s.Ref(i)),
        ]));
    }

    /// <summary>Control flow statements. A DO loop is bound to the symbol of its variable, as in the SemanticAnalyzer.</summary>
    private sealed partial class SampleBuilder
    {
        /// <summary>A one-line IF or an IF without ELSE IF and ELSE.</summary>
        public Stmt If(int line, Expr condition, params Stmt[] body)
        {
            _line = line;
            return new IfStmt([Branch(line, condition, body)], null, L(line));
        }

        public IfBranch Branch(int line, Expr condition, params Stmt[] body) =>
            new(condition, [.. body], L(line));

        /// <summary>An IF with branches in order (IF, then ELSE IF) and an ELSE branch.</summary>
        public Stmt IfElse(int line, IfBranch[] branches, params Stmt[] elseBody)
        {
            _line = line;
            return new IfStmt([.. branches], [.. elseBody], L(line));
        }

        public Stmt Do(int line, VariableSymbol variable, Expr start, Expr end, Expr? step, params Stmt[] body)
        {
            _line = line;
            var loop = new DoLoop(null, variable.Name, start, end, step, [.. body], L(line));
            _model.Bind(loop, variable);
            return loop;
        }

        public Stmt DoWhile(int line, Expr condition, params Stmt[] body)
        {
            _line = line;
            return new DoWhile(null, condition, [.. body], L(line));
        }

        public Stmt DoForever(int line, params Stmt[] body)
        {
            _line = line;
            return new DoInfinite(null, [.. body], L(line));
        }

        public Stmt Exit(int line) => new ExitStmt(null, L(line));

        public Stmt Cycle(int line) => new CycleStmt(null, L(line));

        /// <summary>An intrinsic call: <see cref="NameOrCallKind.IntrinsicCall"/>, without a symbol (decision "Intrinsics" #1).</summary>
        public Expr Intrinsic(string name, FortranType type, params Expr[] args)
        {
            var call = Typed(new NameOrCall(name, [.. args], L(_line)), type);
            _model.SetKind(call, NameOrCallKind.IntrinsicCall);
            return call;
        }
    }
}

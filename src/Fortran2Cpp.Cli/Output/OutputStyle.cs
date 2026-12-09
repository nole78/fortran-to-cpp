namespace Fortran2Cpp.Cli.Output;

/// <summary>Izgled ispisa dijagnostika i izveštaja provere (odluke, „Čitljiv ispis i <c>explain</c> (#79)”).</summary>
public enum OutputStyle
{
    /// <summary><c>Pretty</c> samo kad je izlaz na koji ide taj deo ispisa terminal, inače <c>Plain</c>.</summary>
    Auto,

    /// <summary>Isečak koda, savet i sažetak; boje samo na terminalu i bez <c>NO_COLOR</c>.</summary>
    Pretty,

    /// <summary>Jedan red po dijagnostici i izveštaju, za skripte, CI i agente.</summary>
    Plain
}

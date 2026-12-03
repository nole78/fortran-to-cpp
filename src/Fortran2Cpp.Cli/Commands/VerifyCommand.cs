using System.CommandLine;
using Fortran2Cpp.Core;

namespace Fortran2Cpp.Cli.Commands;

public static class VerifyCommand
{
    public static Command Create(TextWriter stdout, TextWriter stderr)
    {
        var fileArg = new Argument<FileInfo>("file") { Description = "Fortran source file (.f90)" };

        var verify = new Command("verify", "Verify Fortran to C++ translation") { fileArg };
        
        // TODO: mora se prepraviti transpajler da ima svoj diagnostics bag da bi ovo radilo
        verify.SetAction(parse =>
        {
            var file = parse.GetValue(fileArg);

            if(file is null || !file.Exists)
            {
                stderr.WriteLine($"File does not exist: {file.FullName}");
                return 2;
            }

            var result = Transpiler.Run(file.FullName);

            //Ispisuje se na stderr jer su to ipak poruke vezane za samo prevodjenje
            //te stdout ostaje "cist" za c++
            foreach (var d in result.Diagnostics)
                stderr.WriteLine(d);

            if (result.Cpp is null)
                return 1;

            return 0;
        });
        return verify;
    }
}
using System.CommandLine;
using Fortran2Cpp.Core;

var fileArg = new Argument<FileInfo>("file") { Description = "Fortran source file (.f90)" };
var outOpt = new Option<FileInfo?>("--output", "-o") { Description = "Write the C++ code in a specified file, not stdout" };

var convert = new Command("convert", "Translate Fortran to C++") { fileArg, outOpt };

convert.SetAction(parse =>
{
    var file = parse.GetValue(fileArg);
    var output = parse.GetValue(outOpt);

    if(file is null || !file.Exists)
    {
        Console.Error.WriteLine($"File does not exist: {file.FullName}");
        return 2;
    }

    var result = Transpiler.Run(file.FullName);

    //Ispisuje se na stderr jer su to ipak poruke vezane za samo prevodjenje
    //te stdout ostaje "cist" za c++
    foreach (var d in result.Diagnostics)
        Console.Error.WriteLine(d);

    if (result.Cpp is null)
        return 1;

    if (output is null)
        Console.Out.Write(result.Cpp);
    else 
    {
        output.Directory?.Create();
        File.WriteAllText(output.FullName, result.Cpp);
        Console.Error.WriteLine($"Results written in: {output.FullName}");
    }

    return 0;
});

return new RootCommand("fortran2cpp") { convert }.Parse(args).Invoke();
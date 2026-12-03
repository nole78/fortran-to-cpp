using System.Text;

namespace Fortran2Cpp.Core.CodeGen;

public class CppWriter
{
    private readonly StringBuilder _cppCode = new StringBuilder();
    private int _tabCount = 0;

    public string GetCode()
    {
        return _cppCode.ToString();
    }
    
    public void WriteLine(string line)
    {
        var tab = new string('\t', _tabCount);
        _cppCode.Append(tab);
        _cppCode.Append(line + "\n");
    }

    public void WriteEmptyLine()
    {
        _cppCode.Append('\n');
    }

    public void OpenBlock(string? line)
    {
        if(line is not null)
            WriteLine(line);
        WriteLine("{");
        _tabCount++;
    }

    public void CloseBlock()
    {
        _tabCount--;
        if (_tabCount < 0)
            throw new Exception("Unexpected block close");
        WriteLine("}");
    }
}
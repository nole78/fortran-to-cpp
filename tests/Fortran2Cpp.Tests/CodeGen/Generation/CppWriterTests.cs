using Fortran2Cpp.Core.CodeGen.Generation;
using Shouldly;

namespace Fortran2Cpp.Tests.CodeGen.Generation;

public class CppWriterTests
{
    private const string Indent = "\t";

    [Fact]
    public void GetCode_NothingWritten_ShouldReturnEmptyString()
    {
        // Arrange
        var writer = new CppWriter();

        // Act
        var code = writer.GetCode();

        // Assert
        code.ShouldBeEmpty();
    }

    [Fact]
    public void WriteLine_TopLevel_ShouldWriteLineWithoutIndentation()
    {
        // Arrange
        var writer = new CppWriter();

        // Act
        writer.WriteLine("int a = 0;");

        // Assert
        writer.GetCode().ShouldBe("int a = 0;\n");
    }

    [Fact]
    public void WriteLine_CalledTwice_ShouldKeepOrder()
    {
        // Arrange
        var writer = new CppWriter();

        // Act
        writer.WriteLine("int a = 0;");
        writer.WriteLine("int b = 0;");

        // Assert
        writer.GetCode().ShouldBe("int a = 0;\nint b = 0;\n");
    }

    [Fact]
    public void WriteLine_AnyPlatform_ShouldNotWriteCarriageReturn()
    {
        // Arrange
        var writer = new CppWriter();

        // Act
        writer.OpenBlock("int main()");
        writer.WriteLine("int a = 0;");
        writer.WriteEmptyLine();
        writer.CloseBlock();

        // Assert
        writer.GetCode().ShouldNotContain("\r");
    }

    [Theory]
    [InlineData("f2c::Print() << \"{\";")]
    [InlineData("f2c::Print() << \"}\";")]
    [InlineData("{")]
    [InlineData("}")]
    public void WriteLine_TextWithBrace_ShouldNotChangeIndentation(string line)
    {
        // Arrange
        var writer = new CppWriter();

        // Act
        writer.WriteLine(line);
        writer.WriteLine("int a = 0;");

        // Assert
        writer.GetCode().ShouldBe($"{line}\nint a = 0;\n");
    }

    [Fact]
    public void WriteEmptyLine_BetweenLines_ShouldWriteOnlyLineFeed()
    {
        // Arrange
        var writer = new CppWriter();

        // Act
        writer.WriteLine("#include \"f2c/runtime.hpp\"");
        writer.WriteEmptyLine();
        writer.WriteLine("int main()");

        // Assert
        writer.GetCode().ShouldBe("#include \"f2c/runtime.hpp\"\n\nint main()\n");
    }

    [Fact]
    public void WriteEmptyLine_InsideNestedBlock_ShouldNotBeIndented()
    {
        // Arrange
        var writer = new CppWriter();
        writer.OpenBlock("int main()");
        writer.OpenBlock("if (a > 0)");
        var before = writer.GetCode();

        // Act
        writer.WriteEmptyLine();

        // Assert
        writer.GetCode().ShouldBe(before + "\n");
    }

    [Fact]
    public void OpenBlock_Header_ShouldWriteHeaderAndBraceOnSeparateLines()
    {
        // Arrange
        var writer = new CppWriter();

        // Act
        writer.OpenBlock("int main()");

        // Assert
        writer.GetCode().ShouldBe("int main()\n{\n");
    }

    [Fact]
    public void WriteLine_InsideBlock_ShouldIndentOneLevel()
    {
        // Arrange
        var writer = new CppWriter();
        writer.OpenBlock("int main()");

        // Act
        writer.WriteLine("int a = 0;");
        writer.WriteLine("int b = 0;");

        // Assert
        writer.GetCode().ShouldBe(
            "int main()\n" +
            "{\n" +
            $"{Indent}int a = 0;\n" +
            $"{Indent}int b = 0;\n");
    }

    [Fact]
    public void CloseBlock_EmptyBlock_ShouldWriteBraceAtOuterLevel()
    {
        // Arrange
        var writer = new CppWriter();
        writer.OpenBlock("int main()");

        // Act
        writer.CloseBlock();

        // Assert
        writer.GetCode().ShouldBe("int main()\n{\n}\n");
    }

    [Fact]
    public void WriteLine_AfterCloseBlock_ShouldReturnToOuterLevel()
    {
        // Arrange
        var writer = new CppWriter();
        writer.OpenBlock("namespace");
        writer.CloseBlock();

        // Act
        writer.WriteLine("int a = 0;");

        // Assert
        writer.GetCode().ShouldBe("namespace\n{\n}\nint a = 0;\n");
    }

    [Fact]
    public void OpenBlock_Nested_ShouldIndentEachLevel()
    {
        // Arrange
        var writer = new CppWriter();

        // Act
        writer.OpenBlock("int main()");
        writer.OpenBlock("if (a > 0)");
        writer.WriteLine("a = 0;");
        writer.CloseBlock();
        writer.WriteLine("b = 0;");
        writer.CloseBlock();

        // Assert
        writer.GetCode().ShouldBe(
            "int main()\n" +
            "{\n" +
            $"{Indent}if (a > 0)\n" +
            $"{Indent}{{\n" +
            $"{Indent}{Indent}a = 0;\n" +
            $"{Indent}}}\n" +
            $"{Indent}b = 0;\n" +
            "}\n");
    }

    [Fact]
    public void OpenBlock_AfterClosedBlock_ShouldStartAtSameLevel()
    {
        // Arrange
        var writer = new CppWriter();

        // Act
        writer.OpenBlock("namespace");
        writer.CloseBlock();
        writer.OpenBlock("int main()");
        writer.CloseBlock();

        // Assert
        writer.GetCode().ShouldBe("namespace\n{\n}\nint main()\n{\n}\n");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    public void CloseBlock_MoreClosesThanOpens_ShouldThrow(int blocks)
    {
        // Arrange
        var writer = new CppWriter();
        for (var i = 0; i < blocks; i++)
            writer.OpenBlock("if (true)");
        for (var i = 0; i < blocks; i++)
            writer.CloseBlock();

        // Act
        var act = () => writer.CloseBlock();

        // Assert
        Should.Throw<InvalidOperationException>(act);
    }

    [Fact]
    public void CloseBlock_NoOpenBlock_ShouldNotWriteBrace()
    {
        // Arrange
        var writer = new CppWriter();
        writer.WriteLine("int a = 0;");

        // Act
        Should.Throw<InvalidOperationException>(() => writer.CloseBlock());

        // Assert
        writer.GetCode().ShouldBe("int a = 0;\n");
    }
}

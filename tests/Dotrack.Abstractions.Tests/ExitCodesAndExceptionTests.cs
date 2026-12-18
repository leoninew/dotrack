using Dotrack.Abstractions.Commands;
using Xunit;

namespace Dotrack.Abstractions.Tests;

public sealed class ExitCodesAndExceptionTests
{
    [Fact]
    public void ExitCodes_MustMatchStandardContractValues()
    {
        Assert.Equal(0, ExitCodes.Success);
        Assert.Equal(1, ExitCodes.RuntimeError);
        Assert.Equal(2, ExitCodes.UsageError);
        Assert.Equal(130, ExitCodes.Cancelled);
    }

    [Fact]
    public void CommandUsageException_DefaultAndStandardConstructors_PreserveState()
    {
        var empty = new CommandUsageException();
        Assert.Null(empty.CommandName);
        Assert.Null(empty.MemberName);
        Assert.Null(empty.InnerException);

        var withMessage = new CommandUsageException("Invalid argument.");
        Assert.Equal("Invalid argument.", withMessage.Message);
        Assert.Null(withMessage.CommandName);
        Assert.Null(withMessage.MemberName);

        var inner = new FormatException("bad format");
        var withInner = new CommandUsageException("Parse failed.", inner);
        Assert.Equal("Parse failed.", withInner.Message);
        Assert.Same(inner, withInner.InnerException);
    }

    [Fact]
    public void CommandUsageException_AttributionConstructor_PreservesCommandAndMember()
    {
        var inner = new InvalidOperationException("inner");
        var ex = new CommandUsageException("Missing required key.", "config set", "--key", inner);

        Assert.Equal("Missing required key.", ex.Message);
        Assert.Equal("config set", ex.CommandName);
        Assert.Equal("--key", ex.MemberName);
        Assert.Same(inner, ex.InnerException);
    }
}

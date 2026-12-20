using TaskFlow.Application.Common;

namespace TaskFlow.Application.Tests.Common;

public class ResultTests
{
    [Fact]
    public void Success_exposes_value()
    {
        Result<int> result = 42;

        Assert.True(result.IsSuccess);
        Assert.Equal(42, result.Value);
        Assert.Null(result.Error);
    }

    [Fact]
    public void Failure_carries_error_and_hides_value()
    {
        Result<int> result = Error.NotFound("project.not_found", "missing");

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorType.NotFound, result.Error!.Type);
        Assert.Throws<InvalidOperationException>(() => result.Value);
    }

    [Fact]
    public void Non_generic_result_reports_state()
    {
        Assert.True(Result.Success().IsSuccess);
        Assert.False(Result.Failure(Error.Conflict("c", "m")).IsSuccess);
    }
}

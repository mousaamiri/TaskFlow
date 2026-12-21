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

    /// <summary>
    /// The pipeline behaviors build a failure from the response type alone, so both response shapes
    /// must keep exposing a static <c>Failure(Error)</c> with the same name and signature.
    /// </summary>
    [Fact]
    public void Failure_is_exposed_by_both_response_shapes()
    {
        var error = Error.PreconditionFailed("project.version_mismatch", "The project was modified.");

        var outcome = Result.Failure(error);
        var typed = Result<int>.Failure(error);

        Assert.False(outcome.IsSuccess);
        Assert.Equal(error, outcome.Error);
        Assert.False(typed.IsSuccess);
        Assert.Equal(error, typed.Error);
    }

    [Fact]
    public void WithErrors_returns_success_for_no_errors_and_the_first_error_otherwise()
    {
        var error = Error.Validation("project.name.empty", "Project name must not be blank.");

        Assert.True(Result.WithErrors([]).IsSuccess);
        Assert.Equal(error, Result.WithErrors([error]).Error);
        Assert.True(Result<int>.WithErrors([]).IsSuccess);
        Assert.Equal(error, Result<int>.WithErrors([error]).Error);
    }
}

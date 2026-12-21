using TaskFlow.Application.Projects.Commands.DeleteProject;

namespace TaskFlow.Application.Tests.Projects;

public class DeleteProjectCommandValidatorTests
{
    private static readonly DeleteProjectCommandValidator Validator = new();

    [Fact]
    public void Validate_accepts_a_row_version_the_caller_supplied()
    {
        var result = Validator.Validate(new DeleteProjectCommand(Guid.NewGuid(), [1, 2, 3]));

        Assert.True(result.IsValid);
        Assert.Empty(result.Errors);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Validate_requires_the_precondition_when_the_row_version_is_missing(bool empty)
    {
        var result = Validator.Validate(new DeleteProjectCommand(Guid.NewGuid(), empty ? [] : null));

        var failure = Assert.Single(result.Errors);
        Assert.Equal("ExpectedRowVersion", failure.PropertyName);
        Assert.Equal("If-Match is required.", failure.ErrorMessage);
    }
}

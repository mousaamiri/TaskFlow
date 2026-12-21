using TaskFlow.Application.Projects.Commands.UpdateProject;

namespace TaskFlow.Application.Tests.Projects;

public class UpdateProjectCommandValidatorTests
{
    private static readonly UpdateProjectCommandValidator Validator = new();

    [Fact]
    public void Validate_accepts_a_row_version_the_caller_supplied()
    {
        var result = Validator.Validate(new UpdateProjectCommand(Guid.NewGuid(), "A", null, [1, 2, 3]));

        Assert.True(result.IsValid);
        Assert.Empty(result.Errors);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Validate_requires_the_precondition_when_the_row_version_is_missing(bool empty)
    {
        var result = Validator.Validate(
            new UpdateProjectCommand(Guid.NewGuid(), "A", null, empty ? [] : null));

        var failure = Assert.Single(result.Errors);
        Assert.Equal("ExpectedRowVersion", failure.PropertyName);
        Assert.Equal("If-Match is required.", failure.ErrorMessage);
    }
}

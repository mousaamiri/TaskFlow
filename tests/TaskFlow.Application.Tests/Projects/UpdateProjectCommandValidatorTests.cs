using TaskFlow.Application.Common;
using TaskFlow.Application.Projects.Commands.UpdateProject;

namespace TaskFlow.Application.Tests.Projects;

public class UpdateProjectCommandValidatorTests
{
    private static readonly UpdateProjectCommandValidator Validator = new();

    [Fact]
    public void Validate_accepts_a_row_version_the_caller_supplied()
    {
        Assert.Empty(Validator.Validate(new UpdateProjectCommand(Guid.NewGuid(), "A", null, [1, 2, 3])));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Validate_requires_the_precondition_when_the_row_version_is_missing(bool empty)
    {
        var error = Assert.Single(
            Validator.Validate(new UpdateProjectCommand(Guid.NewGuid(), "A", null, empty ? [] : null)));

        Assert.Equal(ErrorType.PreconditionRequired, error.Type);
        Assert.Equal("project.if_match.required", error.Code);
    }
}

using TaskFlow.Application.Common;
using TaskFlow.Application.Projects.Commands.DeleteProject;

namespace TaskFlow.Application.Tests.Projects;

public class DeleteProjectCommandValidatorTests
{
    private static readonly DeleteProjectCommandValidator Validator = new();

    [Fact]
    public void Validate_accepts_a_row_version_the_caller_supplied()
    {
        Assert.Empty(Validator.Validate(new DeleteProjectCommand(Guid.NewGuid(), [1, 2, 3])));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Validate_requires_the_precondition_when_the_row_version_is_missing(bool empty)
    {
        var error = Assert.Single(Validator.Validate(new DeleteProjectCommand(Guid.NewGuid(), empty ? [] : null)));

        Assert.Equal(ErrorType.PreconditionRequired, error.Type);
        Assert.Equal("project.if_match.required", error.Code);
    }
}

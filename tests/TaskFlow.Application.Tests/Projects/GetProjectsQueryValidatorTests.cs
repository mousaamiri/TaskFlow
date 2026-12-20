using TaskFlow.Application.Common;
using TaskFlow.Application.Projects.Queries.GetProjects;

namespace TaskFlow.Application.Tests.Projects;

public class GetProjectsQueryValidatorTests
{
    private static readonly GetProjectsQueryValidator Validator = new();

    [Fact]
    public void Validate_accepts_the_default_paging()
    {
        Assert.Empty(Validator.Validate(new GetProjectsQuery(null, null)));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(0, 100)]
    [InlineData(15, 10)]
    [InlineData(int.MaxValue, 100)]
    public void Validate_accepts_the_paging_inside_the_contract(int offset, int pageSize)
    {
        Assert.Empty(Validator.Validate(new GetProjectsQuery(offset, pageSize)));
    }

    [Theory]
    [InlineData(int.MinValue, 10, "paging.offset.invalid")]
    [InlineData(-1, 10, "paging.offset.invalid")]
    [InlineData(1, 0, "paging.page_size.invalid")]
    [InlineData(1, 101, "paging.page_size.invalid")]
    public void Validate_reports_the_paging_error_outside_the_contract(int offset, int pageSize, string code)
    {
        var error = Assert.Single(Validator.Validate(new GetProjectsQuery(offset, pageSize)));

        Assert.Equal(ErrorType.Validation, error.Type);
        Assert.Equal(code, error.Code);
    }
}

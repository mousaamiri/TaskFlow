using System.Reflection;
using TaskFlow.Application;
using TaskFlow.Domain.Projects;
using TaskFlow.Domain.Tasks;

namespace TaskFlow.Application.Tests.Common;

public class EnumParsingTests
{
    private static (bool Success, TEnum Value) Parse<TEnum>(string? input)
        where TEnum : struct, Enum
    {
        var parser = ApplicationAssemblyReference.Assembly.GetType("TaskFlow.Application.Common.EnumParsing")!;
        var method = parser.GetMethod("TryParseDefined", BindingFlags.Static | BindingFlags.NonPublic)!
            .MakeGenericMethod(typeof(TEnum));
        object?[] arguments = [input, default(TEnum)];
        var success = (bool)method.Invoke(null, arguments)!;
        return (success, (TEnum)arguments[1]!);
    }

    [Theory]
    [InlineData("ProjectManager, TeamLeader")]
    [InlineData("1")]
    [InlineData("-1")]
    [InlineData("+1")]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Project_responsibility_rejects_invalid_names(string? input)
    {
        Assert.False(Parse<ProjectResponsibility>(input).Success);
    }

    [Theory]
    [InlineData("Todo, InProgress")]
    [InlineData("1")]
    [InlineData("-1")]
    [InlineData("+1")]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Task_status_rejects_invalid_names(string? input)
    {
        Assert.False(Parse<TaskItemStatus>(input).Success);
    }

    [Theory]
    [InlineData("projectmanager", ProjectResponsibility.ProjectManager)]
    [InlineData(" Employee ", ProjectResponsibility.Employee)]
    public void Project_responsibility_accepts_single_names(string input, ProjectResponsibility expected)
    {
        var (success, value) = Parse<ProjectResponsibility>(input);
        Assert.True(success);
        Assert.Equal(expected, value);
    }

    [Theory]
    [InlineData("inprogress", TaskItemStatus.InProgress)]
    [InlineData(" Todo ", TaskItemStatus.Todo)]
    public void Task_status_accepts_single_names(string input, TaskItemStatus expected)
    {
        var (success, value) = Parse<TaskItemStatus>(input);
        Assert.True(success);
        Assert.Equal(expected, value);
    }
}

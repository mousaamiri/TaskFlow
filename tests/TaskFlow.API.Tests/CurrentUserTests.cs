using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using TaskFlow.API.Authentication;
using TaskFlow.Application.Common.Security;

namespace TaskFlow.API.Tests;

public sealed class CurrentUserTests
{
    private static ClaimsPrincipal CreatePrincipal(params Claim[] claims) =>
        new(new ClaimsIdentity(
            claims,
            authenticationType: "Bearer",
            nameType: CustomClaimTypes.Name,
            roleType: CustomClaimTypes.Role));

    private static CurrentUser CreateSut(ClaimsPrincipal? principal)
    {
        var accessor = new HttpContextAccessor
        {
            HttpContext = new DefaultHttpContext { User = principal ?? new ClaimsPrincipal(new ClaimsIdentity()) },
        };
        return new CurrentUser(accessor);
    }

    [Fact]
    public void Authenticated_user_information_is_read_from_the_principal()
    {
        var userId = Guid.NewGuid();
        var sut = CreateSut(CreatePrincipal(
            new Claim(CustomClaimTypes.Subject, userId.ToString()),
            new Claim(CustomClaimTypes.Name, "demo-user"),
            new Claim(CustomClaimTypes.Role, "Employee"),
            new Claim(CustomClaimTypes.Role, "Viewer"),
            new Claim(CustomClaimTypes.Department, "Engineering"),
            new Claim(CustomClaimTypes.OrganizationalScope, "Internal"),
            new Claim(CustomClaimTypes.EmailVerified, "true")));

        Assert.True(sut.IsAuthenticated);
        Assert.Equal(userId, sut.UserId);
        Assert.Equal("demo-user", sut.UserName);
        Assert.Equal(["Employee", "Viewer"], sut.Roles);
        Assert.Contains(sut.Claims, claim => claim.Type == "department" && claim.Value == "Engineering");
        Assert.Contains(sut.Claims, claim => claim.Type == "organizational_scope" && claim.Value == "Internal");
        Assert.Contains(sut.Claims, claim => claim.Type == "email_verified" && claim.Value == "true");
    }

    [Fact]
    public void Only_approved_claims_are_exposed()
    {
        var sut = CreateSut(CreatePrincipal(
            new Claim(CustomClaimTypes.Subject, Guid.NewGuid().ToString()),
            new Claim(CustomClaimTypes.JwtId, "jti"),
            new Claim(CustomClaimTypes.Role, "Employee"),
            new Claim(CustomClaimTypes.Name, "demo-user"),
            new Claim(CustomClaimTypes.Department, "Engineering"),
            new Claim("security_stamp", "stamp"),
            new Claim("email", "user@example.com")));

        Assert.Equal(["department"], sut.Claims.Select(claim => claim.Type).ToArray());
    }

    [Fact]
    public void Missing_optional_claims_are_handled_safely()
    {
        var userId = Guid.NewGuid();
        var sut = CreateSut(CreatePrincipal(new Claim(CustomClaimTypes.Subject, userId.ToString())));

        Assert.True(sut.IsAuthenticated);
        Assert.Equal(userId, sut.UserId);
        Assert.Null(sut.UserName);
        Assert.Empty(sut.Roles);
        Assert.Empty(sut.Claims);
    }

    [Fact]
    public void Anonymous_request_does_not_produce_a_fake_user_id()
    {
        var sut = CreateSut(null);

        Assert.False(sut.IsAuthenticated);
        Assert.Null(sut.UserId);
        Assert.Null(sut.UserName);
        Assert.Empty(sut.Roles);
        Assert.Empty(sut.Claims);
    }

    [Theory]
    [InlineData("not-a-guid")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    public void Invalid_subject_does_not_produce_a_user_id(string subject)
    {
        var sut = CreateSut(CreatePrincipal(new Claim(CustomClaimTypes.Subject, subject)));

        Assert.Null(sut.UserId);
    }

    [Fact]
    public void Multiple_roles_are_returned_without_duplicates()
    {
        var sut = CreateSut(CreatePrincipal(
            new Claim(CustomClaimTypes.Subject, Guid.NewGuid().ToString()),
            new Claim(CustomClaimTypes.Role, "Employee"),
            new Claim(CustomClaimTypes.Role, "Employee"),
            new Claim(CustomClaimTypes.Role, "Viewer")));

        Assert.Equal(["Employee", "Viewer"], sut.Roles);
    }

    [Fact]
    public void Request_specific_identity_does_not_leak_between_users()
    {
        var firstId = Guid.NewGuid();
        var secondId = Guid.NewGuid();
        var accessor = new HttpContextAccessor
        {
            HttpContext = new DefaultHttpContext
            {
                User = CreatePrincipal(new Claim(CustomClaimTypes.Subject, firstId.ToString())),
            },
        };
        var sut = new CurrentUser(accessor);

        Assert.Equal(firstId, sut.UserId);

        accessor.HttpContext = new DefaultHttpContext
        {
            User = CreatePrincipal(new Claim(CustomClaimTypes.Subject, secondId.ToString())),
        };

        Assert.Equal(secondId, sut.UserId);
    }

    [Fact]
    public void Configured_role_claim_type_supports_is_in_role()
    {
        var principal = CreatePrincipal(
            new Claim(CustomClaimTypes.Subject, Guid.NewGuid().ToString()),
            new Claim(CustomClaimTypes.Role, "Employee"));

        Assert.True(principal.IsInRole("Employee"));
        Assert.False(principal.IsInRole("Admin"));
    }
}

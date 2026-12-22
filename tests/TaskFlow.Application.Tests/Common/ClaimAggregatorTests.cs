using TaskFlow.Application.Common.Security;
using TaskFlow.Application.Contracts;

namespace TaskFlow.Application.Tests.Common;

public sealed class ClaimAggregatorTests
{
    private static UserClaims Aggregate(
        string? displayName = "Demo User",
        bool emailConfirmed = true,
        string[]? roles = null,
        UserClaim[]? userClaims = null,
        UserClaim[]? roleClaims = null) =>
        ClaimAggregator.Aggregate(displayName, emailConfirmed, roles ?? [], userClaims ?? [], roleClaims ?? []);

    private static string[] Values(UserClaims claims, string type) =>
        claims.Claims.Where(claim => claim.Type == type).Select(claim => claim.Value).ToArray();

    [Fact]
    public void User_claims_are_included()
    {
        var result = Aggregate(userClaims: [new UserClaim("department", "Engineering")]);

        Assert.Equal(["Engineering"], Values(result, "department"));
    }

    [Fact]
    public void Role_memberships_are_included()
    {
        var result = Aggregate(roles: ["Employee", "Viewer"]);

        Assert.Equal(["Employee", "Viewer"], result.Roles);
    }

    [Fact]
    public void Role_claims_are_included()
    {
        var result = Aggregate(roles: ["Employee"], roleClaims: [new UserClaim("organizational_scope", "Internal")]);

        Assert.Equal(["Internal"], Values(result, "organizational_scope"));
    }

    [Theory]
    [InlineData(true, "true")]
    [InlineData(false, "false")]
    public void Email_verified_is_generated_from_identity_state(bool emailConfirmed, string expected)
    {
        var result = Aggregate(emailConfirmed: emailConfirmed);

        Assert.Equal([expected], Values(result, "email_verified"));
    }

    [Fact]
    public void Name_is_generated_from_the_display_name()
    {
        var result = Aggregate(displayName: "Demo User");

        Assert.Equal(["Demo User"], Values(result, "name"));
    }

    [Fact]
    public void Name_is_omitted_when_no_display_name_exists()
    {
        var result = Aggregate(displayName: null);

        Assert.Empty(Values(result, "name"));
    }

    [Fact]
    public void User_with_no_roles_is_supported()
    {
        var result = Aggregate(roles: []);

        Assert.Empty(result.Roles);
        Assert.Equal(["true"], Values(result, "email_verified"));
    }

    [Fact]
    public void Role_with_no_claims_is_supported()
    {
        var result = Aggregate(roles: ["Employee"], roleClaims: []);

        Assert.Equal(["Employee"], result.Roles);
        Assert.Empty(Values(result, "organizational_scope"));
    }

    [Fact]
    public void User_with_multiple_roles_is_supported()
    {
        var result = Aggregate(
            roles: ["Employee", "Viewer", "Employee"],
            roleClaims:
            [
                new UserClaim("organizational_scope", "Internal"),
                new UserClaim("team_category", "Backend"),
            ]);

        Assert.Equal(["Employee", "Viewer"], result.Roles);
        Assert.Equal(["Internal"], Values(result, "organizational_scope"));
        Assert.Equal(["Backend"], Values(result, "team_category"));
    }

    [Fact]
    public void Duplicate_user_claims_are_removed()
    {
        var result = Aggregate(userClaims:
        [
            new UserClaim("department", "Engineering"),
            new UserClaim("department", "Engineering"),
        ]);

        Assert.Equal(["Engineering"], Values(result, "department"));
    }

    [Fact]
    public void Duplicate_role_claims_are_removed()
    {
        var result = Aggregate(roleClaims:
        [
            new UserClaim("organizational_scope", "Internal"),
            new UserClaim("organizational_scope", "Internal"),
        ]);

        Assert.Equal(["Internal"], Values(result, "organizational_scope"));
    }

    [Fact]
    public void Duplicate_claims_from_multiple_roles_are_removed()
    {
        var result = Aggregate(
            roles: ["Employee", "Viewer"],
            roleClaims:
            [
                new UserClaim("organizational_scope", "Internal"),
                new UserClaim("organizational_scope", "Internal"),
            ]);

        Assert.Equal(["Internal"], Values(result, "organizational_scope"));
    }

    [Fact]
    public void Same_claim_type_with_different_legitimate_values_is_preserved()
    {
        var result = Aggregate(roleClaims:
        [
            new UserClaim("team_category", "Backend"),
            new UserClaim("team_category", "Platform"),
        ]);

        Assert.Equal(["Backend", "Platform"], Values(result, "team_category"));
    }

    [Fact]
    public void Reserved_claims_cannot_be_overridden()
    {
        var result = Aggregate(
            displayName: "Demo User",
            emailConfirmed: true,
            roles: ["Employee"],
            userClaims:
            [
                new UserClaim("sub", Guid.NewGuid().ToString()),
                new UserClaim("role", "SuperAdmin"),
                new UserClaim("email_verified", "false"),
                new UserClaim("name", "Attacker"),
                new UserClaim("access_version", "999"),
                new UserClaim("jti", "forged"),
            ],
            roleClaims:
            [
                new UserClaim("role", "Admin"),
                new UserClaim("email_verified", "false"),
            ]);

        Assert.Equal(["Employee"], result.Roles);
        Assert.Equal(["Demo User"], Values(result, "name"));
        Assert.Equal(["true"], Values(result, "email_verified"));
        Assert.Empty(Values(result, "sub"));
        Assert.Empty(Values(result, "role"));
        Assert.Empty(Values(result, "access_version"));
        Assert.Empty(Values(result, "jti"));
    }

    [Fact]
    public void Unapproved_claims_are_excluded()
    {
        var result = Aggregate(userClaims:
        [
            new UserClaim("department", "Engineering"),
            new UserClaim("email", "user@example.com"),
            new UserClaim("unexpected", "value"),
        ]);

        Assert.Equal(["Engineering"], Values(result, "department"));
        Assert.Empty(Values(result, "email"));
        Assert.Empty(Values(result, "unexpected"));
    }

    [Fact]
    public void Arbitrary_stored_role_claims_cannot_grant_role_membership()
    {
        var result = Aggregate(
            roles: ["Viewer"],
            roleClaims:
            [
                new UserClaim("role", "SuperAdmin"),
                new UserClaim("organizational_scope", "Internal"),
            ]);

        Assert.Equal(["Viewer"], result.Roles);
        Assert.Empty(Values(result, "role"));
    }

    [Fact]
    public void Conflicting_single_valued_user_claims_are_omitted()
    {
        var result = Aggregate(userClaims:
        [
            new UserClaim("department", "Engineering"),
            new UserClaim("department", "Product"),
        ]);

        Assert.Empty(Values(result, "department"));
    }

    [Fact]
    public void Conflicting_single_valued_role_claims_are_omitted()
    {
        var result = Aggregate(
            roles: ["Employee", "Viewer"],
            roleClaims:
            [
                new UserClaim("organizational_scope", "Internal"),
                new UserClaim("organizational_scope", "External"),
            ]);

        Assert.Empty(Values(result, "organizational_scope"));
    }

    [Fact]
    public void Sensitive_claims_are_excluded()
    {
        var result = Aggregate(
            userClaims:
            [
                new UserClaim("security_stamp", "stamp"),
                new UserClaim("password_hash", "hash"),
                new UserClaim("refresh_token", "token"),
                new UserClaim("email", "user@example.com"),
            ],
            roleClaims:
            [
                new UserClaim("security_stamp", "stamp"),
                new UserClaim("password_hash", "hash"),
            ]);

        Assert.DoesNotContain(result.Claims, claim => claim.Type is "security_stamp" or "password_hash" or "refresh_token" or "email");
        Assert.Equal(["email_verified", "name"], result.Claims.Select(claim => claim.Type).OrderBy(type => type, StringComparer.Ordinal).ToArray());
        Assert.Empty(result.Roles);
    }
}

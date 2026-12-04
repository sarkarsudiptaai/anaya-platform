using Anaya.Identity.Application.Commands.Auth;
using Anaya.Identity.Application.Commands.Roles;
using Anaya.Identity.Application.Commands.Tenants;
using Anaya.Identity.Application.Commands.Users;
using FluentAssertions;
using Xunit;

namespace Anaya.Identity.Tests;

/// <summary>
/// Pure unit tests for the FluentValidation validators, one per command.
/// Validators are exercised directly (Validate(command)); in the running
/// service the ValidationBehavior pipeline (blueprint section 4) is what
/// guarantees they run before any handler logic. No database needed.
///
/// Validator surface VERIFIED against Anaya.Identity.Application (read
/// 2026-11-21 — each validator sits in the same file as its command):
///   CreateTenantCommandValidator : AbstractValidator&lt;CreateTenantCommand&gt;
///   RegisterUserCommandValidator : AbstractValidator&lt;RegisterUserCommand&gt;
///   OAuthLoginCommandValidator   : AbstractValidator&lt;OAuthLoginCommand&gt;
///   CreateRoleCommandValidator   : AbstractValidator&lt;CreateRoleCommand&gt;
///   SetRolePermissionsCommandValidator
///                              : AbstractValidator&lt;SetRolePermissionsCommand&gt;
/// Rules verified: required strings non-empty, email format, GUIDs
/// non-empty. Login takes exactly one path — an authorization code with a
/// redirect URI, or an ID token; both paths or neither is invalid, and a
/// code without its redirect URI is invalid. There is no password rule
/// anywhere: no password is stored or checked on this platform.
/// Uniqueness is NOT a validator rule — the handler checks it against the
/// repository (blueprint section 5).
///
/// NOTE on SetRolePermissions: the validator has NO rule that the permission
/// list itself is non-empty — only RuleForEach(PermissionIds).NotEmpty().
/// An empty list therefore passes validation (the handler then clears the
/// role's permissions). The invalid case below is a list containing an
/// empty Guid, which is what the validator actually rejects.
/// </summary>
public sealed class ValidatorTests
{
    [Fact]
    public void CreateTenant_Valid_Passes()
    {
        var validator = new CreateTenantCommandValidator();

        var result = validator.Validate(new CreateTenantCommand(
            Code: "ANAYA",
            Name: "Anaya Living",
            Subdomain: "anaya",
            LegalName: "Anaya Living Pvt Ltd",
            Gstin: null,
            Pan: null,
            AdminEmail: "admin@anaya.local",
            AdminFullName: "Admin User"));

        result.IsValid.Should().BeTrue();
        result.Errors.Should().BeEmpty();
    }

    [Fact]
    public void CreateTenant_BlankCode_FailsOnCode()
    {
        var validator = new CreateTenantCommandValidator();

        var result = validator.Validate(new CreateTenantCommand(
            Code: "",
            Name: "Anaya Living",
            Subdomain: null,
            LegalName: null,
            Gstin: null,
            Pan: null,
            AdminEmail: "admin@anaya.local",
            AdminFullName: "Admin User"));

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.PropertyName == "Code");
    }

    [Fact]
    public void RegisterUser_Valid_Passes()
    {
        var validator = new RegisterUserCommandValidator();

        var result = validator.Validate(new RegisterUserCommand(
            Email: "user@anaya.local",
            FullName: "Test User",
            Phone: null,
            RoleIds: null));

        result.IsValid.Should().BeTrue();
        result.Errors.Should().BeEmpty();
    }

    [Fact]
    public void RegisterUser_BadEmailFormat_FailsOnEmail()
    {
        var validator = new RegisterUserCommandValidator();

        var result = validator.Validate(new RegisterUserCommand(
            Email: "not-an-email",
            FullName: "Test User",
            Phone: null,
            RoleIds: null));

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.PropertyName == "Email");
    }

    [Fact]
    public void RegisterUser_RoleIdsWithEmptyGuid_FailsOnRoleIds()
    {
        var validator = new RegisterUserCommandValidator();

        var result = validator.Validate(new RegisterUserCommand(
            Email: "user@anaya.local",
            FullName: "Test User",
            Phone: null,
            RoleIds: new[] { Guid.Empty }));

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.PropertyName == "RoleIds");
    }

    [Fact]
    public void OAuthLogin_CodePath_Valid_Passes()
    {
        var validator = new OAuthLoginCommandValidator();

        var result = validator.Validate(new OAuthLoginCommand(
            AuthorizationCode: "auth-code",
            RedirectUri: "https://localhost/callback",
            IdToken: null));

        result.IsValid.Should().BeTrue();
        result.Errors.Should().BeEmpty();
    }

    [Fact]
    public void OAuthLogin_IdTokenPath_Valid_Passes()
    {
        var validator = new OAuthLoginCommandValidator();

        var result = validator.Validate(new OAuthLoginCommand(
            AuthorizationCode: null,
            RedirectUri: null,
            IdToken: "provider-id-token"));

        result.IsValid.Should().BeTrue();
        result.Errors.Should().BeEmpty();
    }

    [Fact]
    public void OAuthLogin_NeitherPath_Fails()
    {
        var validator = new OAuthLoginCommandValidator();

        var result = validator.Validate(new OAuthLoginCommand(
            AuthorizationCode: null,
            RedirectUri: null,
            IdToken: null));

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e =>
            e.ErrorMessage.Contains("either an authorization code"));
    }

    [Fact]
    public void OAuthLogin_BothPaths_Fails()
    {
        var validator = new OAuthLoginCommandValidator();

        var result = validator.Validate(new OAuthLoginCommand(
            AuthorizationCode: "auth-code",
            RedirectUri: "https://localhost/callback",
            IdToken: "provider-id-token"));

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e =>
            e.ErrorMessage.Contains("either an authorization code"));
    }

    [Fact]
    public void OAuthLogin_CodeWithoutRedirectUri_FailsOnRedirectUri()
    {
        var validator = new OAuthLoginCommandValidator();

        var result = validator.Validate(new OAuthLoginCommand(
            AuthorizationCode: "auth-code",
            RedirectUri: null,
            IdToken: null));

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.PropertyName == "RedirectUri");
    }

    [Fact]
    public void OAuthLogin_RelativeRedirectUri_FailsOnRedirectUri()
    {
        // Regression: Uri.TryCreate("/callback", UriKind.Absolute) returns true
        // in .NET, so the check must also require an http(s) scheme.
        var validator = new OAuthLoginCommandValidator();

        var result = validator.Validate(new OAuthLoginCommand(
            AuthorizationCode: "auth-code",
            RedirectUri: "/callback",
            IdToken: null));

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.PropertyName == "RedirectUri");
    }

    [Fact]
    public void CreateRole_Valid_Passes()
    {
        var validator = new CreateRoleCommandValidator();

        var result = validator.Validate(new CreateRoleCommand(
            Code: "TEST-ROLE",
            Name: "Test Role",
            Description: null));

        result.IsValid.Should().BeTrue();
        result.Errors.Should().BeEmpty();
    }

    [Fact]
    public void CreateRole_BlankCode_FailsOnCode()
    {
        var validator = new CreateRoleCommandValidator();

        var result = validator.Validate(new CreateRoleCommand(
            Code: "  ",
            Name: "Test Role",
            Description: null));

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.PropertyName == "Code");
    }

    [Fact]
    public void SetRolePermissions_Valid_Passes()
    {
        var validator = new SetRolePermissionsCommandValidator();

        var result = validator.Validate(new SetRolePermissionsCommand(
            RoleId: Guid.NewGuid(),
            PermissionIds: new[] { Guid.NewGuid(), Guid.NewGuid() }));

        result.IsValid.Should().BeTrue();
        result.Errors.Should().BeEmpty();
    }

    [Fact]
    public void SetRolePermissions_ListWithEmptyGuid_FailsOnPermissionIds()
    {
        var validator = new SetRolePermissionsCommandValidator();

        var result = validator.Validate(new SetRolePermissionsCommand(
            RoleId: Guid.NewGuid(),
            PermissionIds: new[] { Guid.Empty }));

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.PropertyName == "PermissionIds");
    }
}

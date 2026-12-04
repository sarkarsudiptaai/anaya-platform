using Anaya.Shared.Kernel;
using FluentAssertions;
using Xunit;

namespace Anaya.Integration.Tests;

/// <summary>Pure unit tests for the shared Result/Error/Pagination kernel. No database needed.</summary>
public sealed class ResultTests
{
    [Fact]
    public void Success_IsSuccess()
    {
        var result = Result.Success();

        result.IsSuccess.Should().BeTrue();
        result.IsFailure.Should().BeFalse();
    }

    [Fact]
    public void Failure_WithNotFound_IsFailureWithNotFoundCode()
    {
        var result = Result.Failure(Errors.NotFound("x"));

        result.IsFailure.Should().BeTrue();
        result.IsSuccess.Should().BeFalse();
        result.Error.Should().NotBeNull();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public void GenericSuccess_ReturnsValue()
    {
        var result = Result<int>.Success(5);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Should().Be(5);
    }

    [Fact]
    public void GenericSuccessReplay_MarksReplay()
    {
        var result = Result<int>.SuccessReplay(5);

        result.IsSuccess.Should().BeTrue();
        result.IsReplay.Should().BeTrue();
        result.Value!.Should().Be(5);
    }

    [Fact]
    public void PaginationParams_ZeroPageAndSize_NormalizesToOneAndTwenty()
    {
        var pagination = new PaginationParams(0, 0);

        pagination.NormalizedPage.Should().Be(1);
        pagination.NormalizedPageSize.Should().Be(20);
    }

    [Fact]
    public void PaginationParams_OversizedPageSize_ClampsToOneHundred()
    {
        var pagination = new PaginationParams(1, 500);

        pagination.NormalizedPage.Should().Be(1);
        pagination.NormalizedPageSize.Should().Be(100);
    }

    [Fact]
    public void Conflict_PreservesMessage()
    {
        var error = Errors.Conflict("Integration entity already exists");

        error.Code.Should().Be("conflict");
        error.Message.Should().Be("Integration entity already exists");
    }
}

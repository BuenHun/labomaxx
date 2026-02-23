using FluentAssertions;
using LaboMax.Shared;
using Xunit;

namespace LaboMax.Tests.UnitTests;

public class ResultTests
{
    [Fact]
    public void Success_ShouldCreateSuccessResult()
    {
        // Arrange & Act
        var result = Result.Success(42);

        // Assert
        result.IsSuccess.Should().BeTrue();
        result.IsFailure.Should().BeFalse();
        result.Value.Should().Be(42);
    }

    [Fact]
    public void Failure_ShouldCreateFailureResult()
    {
        // Arrange
        var error = Error.NotFound("Item not found");

        // Act
        Result<int> result = error;

        // Assert
        result.IsSuccess.Should().BeFalse();
        result.IsFailure.Should().BeTrue();
        result.Error.Should().Be(error);
    }

    [Fact]
    public void Map_OnSuccess_ShouldTransformValue()
    {
        // Arrange
        var result = Result.Success(10);

        // Act
        var mapped = result.Map(x => x * 2);

        // Assert
        mapped.IsSuccess.Should().BeTrue();
        mapped.Value.Should().Be(20);
    }

    [Fact]
    public void Map_OnFailure_ShouldPropagateError()
    {
        // Arrange
        Result<int> result = Error.NotFound("Item not found");

        // Act
        var mapped = result.Map(x => x * 2);

        // Assert
        mapped.IsFailure.Should().BeTrue();
        mapped.Error.Code.Should().Be("ERR_NOT_FOUND");
    }

    [Fact]
    public void Bind_OnSuccess_ShouldChainOperations()
    {
        // Arrange
        var result = Result.Success(10);

        // Act
        var bound = result.Bind(x => Result.Success(x.ToString()));

        // Assert
        bound.IsSuccess.Should().BeTrue();
        bound.Value.Should().Be("10");
    }

    [Fact]
    public void Bind_OnFailure_ShouldShortCircuit()
    {
        // Arrange
        Result<int> result = Error.Validation("Invalid input");

        // Act
        var bound = result.Bind(x => Result.Success(x.ToString()));

        // Assert
        bound.IsFailure.Should().BeTrue();
        bound.Error.Code.Should().Be("ERR_VALIDATION");
    }

    [Fact]
    public void Match_OnSuccess_ShouldCallSuccessFunc()
    {
        // Arrange
        var result = Result.Success(42);

        // Act
        var output = result.Match(
            x => $"Success: {x}",
            e => $"Error: {e.Message}");

        // Assert
        output.Should().Be("Success: 42");
    }

    [Fact]
    public void Match_OnFailure_ShouldCallErrorFunc()
    {
        // Arrange
        Result<int> result = Error.NotFound("Item not found");

        // Act
        var output = result.Match(
            x => $"Success: {x}",
            e => $"Error: {e.Message}");

        // Assert
        output.Should().Be("Error: Item not found");
    }

    [Fact]
    public void Unit_Success_ShouldReturnSuccessUnit()
    {
        // Act
        var result = Result.Success();

        // Assert
        result.IsSuccess.Should().BeTrue();
    }

    [Fact]
    public void ImplicitConversion_FromValue_ShouldCreateSuccess()
    {
        // Act
        Result<string> result = "hello";

        // Assert
        result.IsSuccess.Should().BeTrue();
        result.Value.Should().Be("hello");
    }

    [Fact]
    public void ImplicitConversion_FromError_ShouldCreateFailure()
    {
        // Arrange
        var error = Error.Internal("Server error");

        // Act
        Result<string> result = error;

        // Assert
        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("ERR_INTERNAL");
    }
}

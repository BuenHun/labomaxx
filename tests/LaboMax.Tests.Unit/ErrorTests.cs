using FluentAssertions;
using LaboMax.Shared;
using Xunit;

namespace LaboMax.Tests.UnitTests;

public class ErrorTests
{
    [Fact]
    public void NotFound_ShouldCreateCorrectError()
    {
        // Act
        var error = Error.NotFound("User not found");

        // Assert
        error.Code.Should().Be(ErrorCodes.NotFound);
        error.Message.Should().Be("User not found");
        error.Category.Should().Be(ErrorCategory.NotFound);
    }

    [Fact]
    public void Validation_ShouldCreateCorrectError()
    {
        // Arrange
        var fieldErrors = new Dictionary<string, string[]>
        {
            ["email"] = ["Email is required"]
        };

        // Act
        var error = Error.Validation("Validation failed", fieldErrors);

        // Assert
        error.Code.Should().Be(ErrorCodes.ValidationFailed);
        error.Message.Should().Be("Validation failed");
        error.Category.Should().Be(ErrorCategory.Validation);
        error.Details.Should().ContainKey("email");
    }

    [Fact]
    public void Unauthorized_ShouldCreateCorrectError()
    {
        // Act
        var error = Error.Unauthorized("Invalid token");

        // Assert
        error.Code.Should().Be(ErrorCodes.Unauthorized);
        error.Category.Should().Be(ErrorCategory.Authentication);
    }

    [Fact]
    public void Forbidden_ShouldCreateCorrectError()
    {
        // Act
        var error = Error.Forbidden("Access denied");

        // Assert
        error.Code.Should().Be(ErrorCodes.Forbidden);
        error.Category.Should().Be(ErrorCategory.Authorization);
    }

    [Fact]
    public void Timeout_ShouldCreateCorrectErrorWithDuration()
    {
        // Act
        var error = Error.Timeout("Request timed out", 30000);

        // Assert
        error.Code.Should().Be(ErrorCodes.Timeout);
        error.Category.Should().Be(ErrorCategory.Timeout);
        error.Details.Should().ContainKey("timeoutMs");
    }

    [Fact]
    public void RateLimited_ShouldCreateCorrectError()
    {
        // Act
        var error = Error.RateLimited("Too many requests", 60);

        // Assert
        error.Code.Should().Be(ErrorCodes.RateLimited);
        error.Category.Should().Be(ErrorCategory.RateLimit);
        error.Details.Should().ContainKey("retryAfterSeconds");
    }

    [Fact]
    public void PluginError_ShouldCreateCorrectError()
    {
        // Act
        var error = Error.PluginError("slack", "Connection failed", "send_message");

        // Assert
        error.Code.Should().Be(ErrorCodes.PluginError);
        error.Category.Should().Be(ErrorCategory.Plugin);
        error.Details.Should().ContainKey("pluginId");
        error.Details.Should().ContainKey("actionName");
    }

    [Fact]
    public void LlmError_ShouldCreateCorrectError()
    {
        // Act
        var error = Error.LlmError("openai", "API rate limit exceeded");

        // Assert
        error.Code.Should().Be(ErrorCodes.LlmError);
        error.Category.Should().Be(ErrorCategory.Llm);
        error.Details.Should().ContainKey("provider");
    }

    [Fact]
    public void SafetyBudgetExceeded_ShouldCreateCorrectError()
    {
        // Act
        var error = Error.SafetyBudgetExceeded("Daily budget exhausted");

        // Assert
        error.Code.Should().Be(ErrorCodes.SafetyBudgetExceeded);
        error.Category.Should().Be(ErrorCategory.Security);
    }

    [Fact]
    public void Internal_ShouldCreateCorrectError()
    {
        // Act
        var error = Error.Internal("Unexpected error occurred");

        // Assert
        error.Code.Should().Be(ErrorCodes.Internal);
        error.Category.Should().Be(ErrorCategory.Internal);
    }

    [Fact]
    public void Conflict_ShouldCreateCorrectError()
    {
        // Act
        var error = Error.Conflict("Resource already exists");

        // Assert
        error.Code.Should().Be(ErrorCodes.Conflict);
        error.Category.Should().Be(ErrorCategory.Conflict);
    }

    [Fact]
    public void Error_ShouldSupportEquality()
    {
        // Arrange
        var error1 = Error.NotFound("User not found");
        var error2 = Error.NotFound("User not found");

        // Assert - comparing code and message, timestamps may differ
        error1.Code.Should().Be(error2.Code);
        error1.Message.Should().Be(error2.Message);
        error1.Category.Should().Be(error2.Category);
    }

    [Fact]
    public void Error_Wrap_ShouldChainErrors()
    {
        // Arrange
        var innerError = Error.NotFound("User not found");

        // Act
        var wrappedError = innerError.Wrap("Failed to process request");

        // Assert
        wrappedError.Message.Should().Be("Failed to process request");
        wrappedError.InnerError.Should().Be(innerError);
    }

    [Fact]
    public void Error_WithTraceId_ShouldSetTraceId()
    {
        // Arrange
        var error = Error.Internal("Error");
        var traceId = Guid.NewGuid().ToString();

        // Act
        var errorWithTrace = error.WithTraceId(traceId);

        // Assert
        errorWithTrace.TraceId.Should().Be(traceId);
    }

    [Fact]
    public void FromException_ArgumentNullException_ShouldCreateValidationError()
    {
        // Arrange
        var exception = new ArgumentNullException("param");

        // Act
        var error = Error.FromException(exception);

        // Assert
        error.Category.Should().Be(ErrorCategory.Validation);
    }

    [Fact]
    public void FromException_TimeoutException_ShouldCreateTimeoutError()
    {
        // Arrange
        var exception = new TimeoutException();

        // Act
        var error = Error.FromException(exception);

        // Assert
        error.Category.Should().Be(ErrorCategory.Timeout);
    }

    [Fact]
    public void ExternalService_ShouldCreateCorrectError()
    {
        // Act
        var error = Error.ExternalService("api-service", "Connection refused", 503);

        // Assert
        error.Code.Should().Be(ErrorCodes.ExternalServiceError);
        error.Category.Should().Be(ErrorCategory.External);
        error.Details.Should().ContainKey("serviceName");
        error.Details.Should().ContainKey("statusCode");
    }

    [Fact]
    public void CircuitBreakerOpen_ShouldCreateCorrectError()
    {
        // Act
        var error = Error.CircuitBreakerOpen("database", TimeSpan.FromSeconds(30));

        // Assert
        error.Code.Should().Be(ErrorCodes.CircuitBreakerOpen);
        error.Category.Should().Be(ErrorCategory.CircuitBreaker);
        error.Details.Should().ContainKey("serviceName");
        error.Details.Should().ContainKey("retryAfterMs");
    }
}

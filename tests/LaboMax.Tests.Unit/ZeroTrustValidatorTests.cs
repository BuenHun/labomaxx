using FluentAssertions;
using LaboMax.Core;
using LaboMax.Shared.Models;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace LaboMax.Tests.UnitTests;

/// <summary>
/// Tests for Zero Trust security configuration.
/// </summary>
public class ZeroTrustValidatorTests
{
    [Fact]
    public void SecurityOptions_EnableZeroTrust_ShouldBeTrue()
    {
        // Arrange & Act
        var options = new SecurityOptions();

        // Assert
        options.EnableZeroTrust.Should().BeTrue();
    }

    [Fact]
    public void SecurityOptions_RequirePluginSignatures_ShouldBeTrue()
    {
        // Arrange & Act
        var options = new SecurityOptions();

        // Assert
        options.RequirePluginSignatures.Should().BeTrue();
    }

    [Fact]
    public void SecurityOptions_UseMtls_ShouldBeFalseByDefault()
    {
        // Arrange & Act
        var options = new SecurityOptions();

        // Assert
        options.UseMtls.Should().BeFalse();
    }

    [Fact]
    public void SecurityOptions_TokenSigningKey_ShouldBeNullByDefault()
    {
        // Arrange & Act
        var options = new SecurityOptions();

        // Assert
        options.TokenSigningKey.Should().BeNull();
    }

    [Fact]
    public void SecurityOptions_AllowedNetworkHosts_ShouldBeEmptyByDefault()
    {
        // Arrange & Act
        var options = new SecurityOptions();

        // Assert
        options.AllowedNetworkHosts.Should().BeEmpty();
    }

    [Fact]
    public void SecurityOptions_WithCustomSettings_ShouldOverrideDefaults()
    {
        // Arrange & Act
        var options = new SecurityOptions
        {
            EnableZeroTrust = false,
            UseMtls = true,
            TokenSigningKey = "test-key",
            AllowedNetworkHosts = ["api.example.com", "data.example.com"]
        };

        // Assert
        options.EnableZeroTrust.Should().BeFalse();
        options.UseMtls.Should().BeTrue();
        options.TokenSigningKey.Should().Be("test-key");
        options.AllowedNetworkHosts.Should().HaveCount(2);
    }
}

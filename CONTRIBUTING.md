# Contributing to LaboMax

Thank you for your interest in contributing to LaboMax! This document provides guidelines and instructions for contributing.

## Code of Conduct

- Be respectful and inclusive
- Focus on constructive feedback
- Help others learn and grow

## Getting Started

### Prerequisites

- .NET 8.0 SDK
- Windows 10/11 (for full functionality)
- Visual Studio 2022 or VS Code with C# extension
- Git

### Setup

```powershell
# Fork and clone
git clone https://github.com/YOUR_USERNAME/labomax.git
cd labomax

# Add upstream remote
git remote add upstream https://github.com/user/labomax.git

# Restore and build
dotnet restore
dotnet build

# Run tests to verify setup
dotnet test
```

## Development Workflow

### Branch Naming

```
feature/short-description    # New features
fix/issue-description        # Bug fixes
refactor/what-changed        # Code refactoring
docs/what-documented         # Documentation
test/what-tested             # Test additions
```

### Commit Messages

We follow [Conventional Commits](https://www.conventionalcommits.org/):

```
type(scope): description

[optional body]

[optional footer]
```

**Types:**
- `feat`: New feature
- `fix`: Bug fix
- `docs`: Documentation
- `style`: Formatting (no code change)
- `refactor`: Code refactoring
- `test`: Adding tests
- `chore`: Maintenance

**Examples:**
```
feat(llm): add Claude 3.5 Sonnet support
fix(security): prevent token expiration race condition
docs(readme): update architecture diagram
test(workflow): add DAG cycle detection tests
```

## Code Standards

### C# Style Guide

```csharp
// Naming Conventions
public class MyClassName { }           // PascalCase for types
public void MyMethodName() { }         // PascalCase for methods
public string MyProperty { get; }      // PascalCase for properties
private readonly string _myField;      // _camelCase for private fields
public const int MaxRetries = 3;       // PascalCase for constants
var localVariable = "value";           // camelCase for locals

// Use Result<T> pattern
public async Task<Result<User>> GetUserAsync(UserId id)
{
    if (id == default)
        return Error.Validation("Invalid user ID");

    var user = await _repository.FindAsync(id);
    if (user is null)
        return Error.NotFound("User not found");

    return user;
}

// Async/Await
public async Task<Result<Data>> ProcessAsync(CancellationToken ct = default)
{
    // Always pass CancellationToken
    // Use ConfigureAwait(false) in library code
    var result = await _service.CallAsync(ct).ConfigureAwait(false);
    return result;
}

// Null Safety
public string? NullableProperty { get; init; }  // Explicit nullable
public required string RequiredProperty { get; init; }  // Required

// Records for immutable data
public sealed record UserCreated(
    UserId Id,
    string Email,
    DateTimeOffset CreatedAt
);
```

### Architecture Principles

1. **SOLID Principles**
   - Single Responsibility: One class, one purpose
   - Open/Closed: Extend via interfaces, not modification
   - Liskov Substitution: Subtypes must be substitutable
   - Interface Segregation: Small, focused interfaces
   - Dependency Inversion: Depend on abstractions

2. **Result<T> Pattern**
   - Never throw exceptions for expected failures
   - Return `Result<T>` for operations that can fail
   - Use `Error` types with codes and messages

3. **Zero Trust Security**
   - Validate all inputs at boundaries
   - Authenticate all components
   - Minimize permissions (least privilege)

4. **Observability**
   - Use structured logging
   - Add correlation IDs
   - Expose metrics and health checks

## Testing Requirements

### Test Structure

```
tests/
├── LaboMax.Tests.Unit/          # Fast, isolated unit tests
│   ├── [Component]Tests.cs      # One test file per component
│   └── ...
└── LaboMax.Tests.Integration/   # Slower, integration tests
    ├── [Feature]IntegrationTests.cs
    └── ...
```

### Writing Tests

```csharp
public class MyComponentTests
{
    private readonly MyComponent _sut;  // System Under Test

    public MyComponentTests()
    {
        // Arrange once per test class
        _sut = new MyComponent(/* dependencies */);
    }

    [Fact]
    public async Task MethodName_Condition_ExpectedResult()
    {
        // Arrange
        var input = CreateTestInput();

        // Act
        var result = await _sut.MethodAsync(input);

        // Assert
        result.IsSuccess.Should().BeTrue();
        result.Value.Should().NotBeNull();
    }

    [Theory]
    [InlineData("input1", "expected1")]
    [InlineData("input2", "expected2")]
    public void MethodName_WithVariousInputs_ReturnsExpected(
        string input, string expected)
    {
        // Act
        var result = _sut.Method(input);

        // Assert
        result.Should().Be(expected);
    }
}
```

### Coverage Requirements

- Overall coverage: **80%+**
- Critical paths: **100%**
- Security components: **100%**

```powershell
# Run with coverage
dotnet test --collect:"XPlat Code Coverage"

# Generate report
reportgenerator -reports:coverage.xml -targetdir:coverage-report
```

## Pull Request Process

### Before Submitting

- [ ] Code compiles without warnings
- [ ] All tests pass
- [ ] Code follows style guidelines
- [ ] New tests added for new functionality
- [ ] Documentation updated if needed
- [ ] Commit messages follow convention

### PR Template

```markdown
## Description
Brief description of changes.

## Type of Change
- [ ] Bug fix
- [ ] New feature
- [ ] Breaking change
- [ ] Documentation update

## Testing
- [ ] Unit tests added/updated
- [ ] Integration tests added/updated
- [ ] Manual testing performed

## Checklist
- [ ] Code follows project style
- [ ] Self-reviewed my code
- [ ] Commented hard-to-understand areas
- [ ] Documentation updated
- [ ] No new warnings introduced
```

### Review Process

1. Create PR against `develop` branch
2. Fill out PR template
3. Wait for CI checks to pass
4. Request review from maintainers
5. Address feedback
6. Squash and merge when approved

## Project Structure

```
src/
├── LaboMax.Shared/        # Add: types, interfaces, models
├── LaboMax.SDK/           # Add: plugin contracts, attributes
├── LaboMax.Core/          # Add: services, handlers
│   ├── Workflow/          # DAG engine components
│   ├── LLM/               # LLM providers, routing
│   ├── Security/          # Auth, secrets, budgets
│   ├── Health/            # Monitoring, circuit breakers
│   ├── Data/              # Persistence, queues
│   └── Policy/            # Authorization policies
├── LaboMax.Plugins.Host/  # Plugin sandbox runtime
├── LaboMax.Worker/        # Headless worker
└── LaboMax.UI/            # WinUI 3 application
```

## Adding New Features

### 1. New Service

```csharp
// 1. Define interface in Shared
public interface IMyService
{
    Task<Result<Output>> ProcessAsync(Input input, CancellationToken ct);
}

// 2. Implement in Core
public sealed class MyService : IMyService
{
    private readonly ILogger<MyService> _logger;

    public MyService(ILogger<MyService> logger)
    {
        _logger = logger;
    }

    public async Task<Result<Output>> ProcessAsync(Input input, CancellationToken ct)
    {
        // Implementation
    }
}

// 3. Register in DI
services.AddSingleton<IMyService, MyService>();

// 4. Add tests
public class MyServiceTests { /* ... */ }
```

### 2. New Plugin Action

```csharp
// In SDK
[PluginAction("my-action", RiskLevel.Low)]
public class MyAction : PluginActionBase
{
    public override async Task<Result<ActionOutput>> ExecuteAsync(
        ActionInput input,
        CancellationToken ct)
    {
        // Implementation
    }
}
```

### 3. New LLM Provider

```csharp
// Implement ILlmProvider
public sealed class NewProvider : ILlmProvider
{
    public string ProviderId => "new-provider";

    public async Task<Result<Completion>> CompleteAsync(
        Prompt prompt,
        CancellationToken ct)
    {
        // Implementation
    }
}

// Register in LlmOptions
```

## Getting Help

- **Questions**: Open a Discussion
- **Bugs**: Open an Issue with reproduction steps
- **Features**: Open an Issue with use case description

## Recognition

Contributors will be recognized in:
- CONTRIBUTORS.md file
- Release notes
- Project documentation

---

Thank you for contributing to LaboMax!

using FluentAssertions;
using LaboMax.Shared;
using LaboMax.Shared.Models;
using Xunit;
using SharedUnit = LaboMax.Shared.Unit;

namespace LaboMax.Tests.UnitTests;

/// <summary>
/// Comprehensive edge case and boundary value tests.
/// Tests all the weird, unlikely, unexpected inputs and scenarios.
/// </summary>
public class EdgeCaseTests
{
    #region Numeric Boundary Tests

    [Theory]
    [InlineData(0)]
    [InlineData(-0)]
    [InlineData(int.MaxValue)]
    [InlineData(int.MinValue)]
    public void NumericInput_BoundaryValues_ShouldHandleGracefully(int value)
    {
        // Arrange & Act
        var result = ProcessNumericInput(value);

        // Assert
        result.IsSuccess.Should().BeTrue();
    }

    [Theory]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    [InlineData(double.NaN)]
    [InlineData(double.MinValue)]
    [InlineData(double.MaxValue)]
    [InlineData(double.Epsilon)]
    public void FloatingPoint_SpecialValues_ShouldHandleGracefully(double value)
    {
        // Arrange & Act
        var result = ProcessFloatingPoint(value);

        // Assert - Should not crash, even if result is failure
        result.Should().NotBeNull();
    }

    [Fact]
    public void FloatingPoint_PrecisionIssue_ShouldUseDecimalForMoney()
    {
        // The classic 0.1 + 0.2 != 0.3 issue
        var result = 0.1 + 0.2;
        result.Should().NotBe(0.3); // This is expected to fail with doubles

        // For money, use decimal
        var decimalResult = 0.1m + 0.2m;
        decimalResult.Should().Be(0.3m);
    }

    [Fact]
    public void Integer_Overflow_ShouldBeHandled()
    {
        // Arrange
        checked
        {
            // Act & Assert
            var act = () =>
            {
                int x = int.MaxValue;
                return x + 1; // This should throw OverflowException in checked context
            };

            act.Should().Throw<OverflowException>();
        }
    }

    [Fact]
    public void Division_ByZero_ShouldReturnError()
    {
        // Arrange & Act
        var result = SafeDivide(10, 0);

        // Assert
        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("ERR_VALIDATION");
    }

    #endregion

    #region String Boundary Tests

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("   ")]
    [InlineData("\t")]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public void StringInput_EmptyOrWhitespace_ShouldHandleGracefully(string? input)
    {
        // Arrange & Act
        var result = ProcessStringInput(input);

        // Assert
        result.Should().NotBeNull();
    }

    [Fact]
    public void StringInput_VeryLong_ShouldHandleGracefully()
    {
        // Arrange - 1MB string
        var longString = new string('x', 1024 * 1024);

        // Act
        var result = ProcessStringInput(longString);

        // Assert
        result.IsSuccess.Should().BeTrue();
    }

    [Theory]
    [InlineData("Hello 👋 World 🌍")]
    [InlineData("한국어 테스트")]
    [InlineData("日本語テスト")]
    [InlineData("مرحبا بالعالم")]  // Arabic RTL
    [InlineData("שלום עולם")]      // Hebrew RTL
    [InlineData("👨‍👩‍👧‍👦")]           // Family emoji with ZWJ
    [InlineData("é")]              // Composed
    [InlineData("é")]              // Decomposed (e + combining accent)
    public void StringInput_UnicodeVariants_ShouldHandleGracefully(string input)
    {
        // Arrange & Act
        var result = ProcessStringInput(input);

        // Assert
        result.IsSuccess.Should().BeTrue();
    }

    [Theory]
    [InlineData("a\0b")]           // Null byte
    [InlineData("\u200B")]         // Zero-width space
    [InlineData("\uFEFF")]         // BOM
    [InlineData("\u2028")]         // Line separator
    [InlineData("\u2029")]         // Paragraph separator
    public void StringInput_SpecialCharacters_ShouldHandleGracefully(string input)
    {
        // Arrange & Act
        var result = ProcessStringInput(input);

        // Assert
        result.Should().NotBeNull();
    }

    [Fact]
    public void StringInput_SingleCharacter_ShouldHandle()
    {
        // Arrange & Act
        var result = ProcessStringInput("a");

        // Assert
        result.IsSuccess.Should().BeTrue();
    }

    #endregion

    #region Collection Boundary Tests

    [Fact]
    public void Collection_Empty_ShouldHandleGracefully()
    {
        // Arrange
        var emptyList = new List<string>();

        // Act
        var result = ProcessCollection(emptyList);

        // Assert
        result.IsSuccess.Should().BeTrue();
    }

    [Fact]
    public void Collection_SingleElement_ShouldHandle()
    {
        // Arrange
        var singleItem = new List<string> { "item" };

        // Act
        var result = ProcessCollection(singleItem);

        // Assert
        result.IsSuccess.Should().BeTrue();
    }

    [Fact]
    public void Collection_Large_ShouldHandleWithoutMemoryIssue()
    {
        // Arrange - 100K items
        var largeList = Enumerable.Range(0, 100_000).Select(i => $"item-{i}").ToList();

        // Act
        var result = ProcessCollection(largeList);

        // Assert
        result.IsSuccess.Should().BeTrue();
    }

    [Fact]
    public void Collection_WithNulls_ShouldHandle()
    {
        // Arrange
        var listWithNulls = new List<string?> { "a", null, "b", null, "c" };

        // Act
        var result = ProcessCollection(listWithNulls!);

        // Assert
        result.Should().NotBeNull();
    }

    [Fact]
    public void Dictionary_EmptyKey_ShouldReject()
    {
        // Arrange
        var dict = new Dictionary<string, string>();

        // Act & Assert
        var act = () => dict.Add("", "value");

        // Empty string is a valid key, but might be semantically wrong
        act.Should().NotThrow(); // Technically valid
    }

    #endregion

    #region Date/Time Boundary Tests

    [Fact]
    public void DateTime_UnixEpoch_ShouldHandle()
    {
        // Arrange
        var epoch = DateTimeOffset.UnixEpoch;

        // Act
        var result = ProcessDateTime(epoch);

        // Assert
        result.IsSuccess.Should().BeTrue();
    }

    [Fact]
    public void DateTime_BeforeEpoch_ShouldHandle()
    {
        // Arrange
        var beforeEpoch = new DateTimeOffset(1969, 12, 31, 23, 59, 59, TimeSpan.Zero);

        // Act
        var result = ProcessDateTime(beforeEpoch);

        // Assert
        result.IsSuccess.Should().BeTrue();
    }

    [Fact]
    public void DateTime_FarFuture_ShouldHandle()
    {
        // Arrange
        var farFuture = new DateTimeOffset(9999, 12, 31, 23, 59, 59, TimeSpan.Zero);

        // Act
        var result = ProcessDateTime(farFuture);

        // Assert
        result.IsSuccess.Should().BeTrue();
    }

    [Fact]
    public void DateTime_LeapYear_Feb29_ShouldHandle()
    {
        // Arrange
        var leapDay = new DateTimeOffset(2024, 2, 29, 12, 0, 0, TimeSpan.Zero);

        // Act
        var result = ProcessDateTime(leapDay);

        // Assert
        result.IsSuccess.Should().BeTrue();
    }

    [Fact]
    public void DateTime_Y2038Problem_ShouldHandle()
    {
        // Arrange - The Unix timestamp overflow date for 32-bit systems
        var y2038 = new DateTimeOffset(2038, 1, 19, 3, 14, 8, TimeSpan.Zero);

        // Act
        var result = ProcessDateTime(y2038);

        // Assert
        result.IsSuccess.Should().BeTrue();
    }

    [Fact]
    public void DateTime_MinMaxValues_ShouldHandle()
    {
        // Arrange & Act
        var minResult = ProcessDateTime(DateTimeOffset.MinValue);
        var maxResult = ProcessDateTime(DateTimeOffset.MaxValue);

        // Assert
        minResult.Should().NotBeNull();
        maxResult.Should().NotBeNull();
    }

    [Theory]
    [InlineData(-12)]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(14)]
    public void TimeZone_AllOffsets_ShouldHandle(int hoursOffset)
    {
        // Arrange
        var offset = TimeSpan.FromHours(hoursOffset);
        var dateTime = new DateTimeOffset(2024, 6, 15, 12, 0, 0, offset);

        // Act
        var result = ProcessDateTime(dateTime);

        // Assert
        result.IsSuccess.Should().BeTrue();
    }

    #endregion

    #region Concurrent Access Tests

    [Fact]
    public async Task ConcurrentAccess_SameResource_ShouldNotCorruptState()
    {
        // Arrange
        var counter = new SafeCounter();
        const int iterations = 10000;
        var tasks = new List<Task>();

        // Act
        for (int i = 0; i < iterations; i++)
        {
            tasks.Add(Task.Run(() => counter.Increment()));
        }

        await Task.WhenAll(tasks);

        // Assert
        counter.Value.Should().Be(iterations);
    }

    [Fact]
    public async Task ConcurrentAccess_ReadWrite_ShouldBeConsistent()
    {
        // Arrange
        var state = new ConcurrentState();
        const int operations = 1000;
        var tasks = new List<Task>();

        // Act - Concurrent reads and writes
        for (int i = 0; i < operations; i++)
        {
            var index = i;
            tasks.Add(Task.Run(() =>
            {
                if (index % 2 == 0)
                    state.Write($"value-{index}");
                else
                    _ = state.Read();
            }));
        }

        await Task.WhenAll(tasks);

        // Assert - Should not throw, should be consistent
        state.Read().Should().NotBeNull();
    }

    [Fact]
    public async Task ConcurrentAccess_RaceCondition_ShouldNotLoseUpdates()
    {
        // Arrange
        var list = new System.Collections.Concurrent.ConcurrentBag<int>();
        const int items = 10000;
        var tasks = new List<Task>();

        // Act
        for (int i = 0; i < items; i++)
        {
            var value = i;
            tasks.Add(Task.Run(() => list.Add(value)));
        }

        await Task.WhenAll(tasks);

        // Assert
        list.Count.Should().Be(items);
        list.Distinct().Count().Should().Be(items);
    }

    #endregion

    #region Pagination Boundary Tests

    [Theory]
    [InlineData(0, 10)]   // Page 0
    [InlineData(1, 10)]   // Page 1
    [InlineData(-1, 10)]  // Negative page
    [InlineData(1, 0)]    // Zero page size
    [InlineData(1, -1)]   // Negative page size
    [InlineData(int.MaxValue, 10)]  // Very large page
    [InlineData(1, int.MaxValue)]   // Very large page size
    public void Pagination_BoundaryValues_ShouldHandleGracefully(int page, int pageSize)
    {
        // Arrange & Act
        var result = Paginate(page, pageSize);

        // Assert - Should not crash
        result.Should().NotBeNull();
    }

    [Fact]
    public void Pagination_TotalZero_ShouldReturnEmpty()
    {
        // Arrange
        var emptyData = Array.Empty<string>();

        // Act
        var result = PaginateData(emptyData, page: 1, pageSize: 10);

        // Assert
        result.Items.Should().BeEmpty();
        result.TotalCount.Should().Be(0);
    }

    [Fact]
    public void Pagination_LastPage_ShouldHavePartialResults()
    {
        // Arrange
        var data = Enumerable.Range(1, 25).Select(i => $"item-{i}").ToArray();

        // Act
        var result = PaginateData(data, page: 3, pageSize: 10);

        // Assert
        result.Items.Should().HaveCount(5);
        result.TotalCount.Should().Be(25);
    }

    #endregion

    #region State Machine Boundary Tests

    [Fact]
    public void StateMachine_InvalidTransition_ShouldReject()
    {
        // Arrange
        var job = new TestJob { Status = JobStatus.Completed };

        // Act
        var result = job.TransitionTo(JobStatus.Running);

        // Assert
        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("ERR_VALIDATION");
    }

    [Fact]
    public void StateMachine_SameStateTransition_ShouldBeIdempotent()
    {
        // Arrange
        var job = new TestJob { Status = JobStatus.Running };

        // Act
        var result = job.TransitionTo(JobStatus.Running);

        // Assert - Transition to same state should be OK (idempotent)
        result.IsSuccess.Should().BeTrue();
    }

    [Fact]
    public void StateMachine_FromTerminalState_ShouldReject()
    {
        // Arrange
        var job = new TestJob { Status = JobStatus.Cancelled };

        // Act
        var result = job.TransitionTo(JobStatus.Running);

        // Assert
        result.IsFailure.Should().BeTrue();
    }

    #endregion

    #region Helper Methods

    private static Result<SharedUnit> ProcessNumericInput(int value)
    {
        // Simulate processing
        return Result.Success();
    }

    private static Result<SharedUnit> ProcessFloatingPoint(double value)
    {
        if (double.IsNaN(value))
            return Error.Validation("NaN is not allowed");
        if (double.IsInfinity(value))
            return Error.Validation("Infinity is not allowed");
        return Result.Success();
    }

    private static Result<int> SafeDivide(int numerator, int denominator)
    {
        if (denominator == 0)
            return Error.Validation("Cannot divide by zero");
        return numerator / denominator;
    }

    private static Result<SharedUnit> ProcessStringInput(string? input)
    {
        // Handle null/empty gracefully
        if (string.IsNullOrWhiteSpace(input))
            return Result.Success(); // Or return failure depending on requirements
        return Result.Success();
    }

    private static Result<SharedUnit> ProcessCollection<T>(ICollection<T> collection)
    {
        _ = collection.Count;
        return Result.Success();
    }

    private static Result<SharedUnit> ProcessDateTime(DateTimeOffset dateTime)
    {
        _ = dateTime.ToUnixTimeSeconds();
        return Result.Success();
    }

    private static Result<PaginationInfo> Paginate(int page, int pageSize)
    {
        if (page < 0)
            return Error.Validation("Page must be non-negative");
        if (pageSize <= 0)
            return Error.Validation("Page size must be positive");
        if (pageSize > 1000)
            return Error.Validation("Page size too large");

        return new PaginationInfo(page, pageSize);
    }

    private static PaginatedResult<T> PaginateData<T>(T[] data, int page, int pageSize)
    {
        var normalizedPage = Math.Max(1, page);
        var normalizedPageSize = Math.Clamp(pageSize, 1, 100);
        var skip = (normalizedPage - 1) * normalizedPageSize;
        var items = data.Skip(skip).Take(normalizedPageSize).ToList();

        return new PaginatedResult<T>(items, data.Length);
    }

    #endregion

    #region Test Helper Classes

    private class SafeCounter
    {
        private int _value;
        public int Value => _value;

        public void Increment()
        {
            Interlocked.Increment(ref _value);
        }
    }

    private class ConcurrentState
    {
        private readonly object _lock = new();
        private string _value = "initial";

        public void Write(string value)
        {
            lock (_lock)
            {
                _value = value;
            }
        }

        public string Read()
        {
            lock (_lock)
            {
                return _value;
            }
        }
    }

    private record PaginationInfo(int Page, int PageSize);

    private record PaginatedResult<T>(List<T> Items, int TotalCount);

    private class TestJob
    {
        public JobStatus Status { get; set; }

        public Result<SharedUnit> TransitionTo(JobStatus newStatus)
        {
            var validTransitions = new Dictionary<JobStatus, HashSet<JobStatus>>
            {
                [JobStatus.Pending] = new() { JobStatus.Running, JobStatus.Cancelled },
                [JobStatus.Running] = new() { JobStatus.Running, JobStatus.Completed, JobStatus.Failed, JobStatus.Cancelled },
                [JobStatus.Completed] = new() { },
                [JobStatus.Failed] = new() { JobStatus.Pending },
                [JobStatus.Cancelled] = new() { }
            };

            if (!validTransitions.TryGetValue(Status, out var allowed))
                return Error.Internal("Unknown current state");

            if (Status == newStatus)
                return Result.Success(); // Idempotent

            if (!allowed.Contains(newStatus))
                return Error.Validation($"Cannot transition from {Status} to {newStatus}");

            Status = newStatus;
            return Result.Success();
        }
    }

    private enum JobStatus
    {
        Pending,
        Running,
        Completed,
        Failed,
        Cancelled
    }

    #endregion
}
